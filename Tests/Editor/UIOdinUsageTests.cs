using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using RiseOn.Serialization;
using RiseOn.UI.Tests;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace RiseOn.UI.Editor.Tests {
    public sealed class UIOdinUsageTests {
        private string folder;
        [SetUp] public void SetUp() {
            folder = "Assets/OdinUsage_" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", folder.Substring("Assets/".Length));
        }
        [TearDown] public void TearDown() {
            AssetDatabase.DeleteAsset(folder);
            UIGroupUsage.Invalidate();
        }

        [UnityTest, Timeout(int.MaxValue)]
        public System.Collections.IEnumerator ClosedPageNeverQueuesWorkAndOpenPageIgnoresMoves() {
            var page = UISettingsProvider.Create();
            var other = UISettingsProvider.Create();
            var go = new GameObject("Usage probe");
            var probe = go.AddComponent<OdinUsageComponent>();
            var settings = ScriptableObject.CreateInstance<UISettings>();
            var reads = new List<string>();
            UIGroupUsage.inspecting = reads.Add;
            try {
                Change(probe, 9401);
                Move(go.transform);
                var path = folder + "/Unrelated.asset";
                AssetDatabase.CreateAsset(ScriptableObject.CreateInstance<GroupUsageAsset>(), path);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                yield return UISettingsDrawProbe.EditorUpdate();
                yield return UISettingsDrawProbe.EditorUpdate();
                Assert.That(UISettingsValidation.Scheduled, Is.False);
                Assert.That(reads, Is.Empty);

                UISettingsValidation.Activate(page);
                UISettingsValidation.Activate(other);
                UISettingsValidation.Deactivate(page);
                Assert.That(UISettingsValidation.Scheduled, Is.True);
                yield return Settled();
                Assert.That(HasGroup(9401), Is.True);
                reads.Clear();
                Move(go.transform);
                yield return Settled();
                Assert.That(reads, Is.Empty);

                Change(probe, 9402);
                yield return Settled();
                Assert.That(HasGroup(9402), Is.True);
                Assert.That(HasGroup(9401), Is.False);
                Assert.That(reads.Any(line => line.Contains(path)), Is.False);
                UIGroupUsage.Invalidate();
                UISettingsValidation.Deactivate(other);
                Assert.That(UISettingsValidation.Scheduled, Is.False);
            } finally {
                UIGroupUsage.inspecting = null;
                UISettingsValidation.Deactivate(page);
                UISettingsValidation.Deactivate(other);
                settings.backAction.Dispose();
                Object.DestroyImmediate(settings);
                Object.DestroyImmediate(go);
            }

            bool HasGroup(int id) => UIGroupUsage.Issues(settings).Any(issue => issue.Message.Contains("UIGroup " + id));
            static void Move(Transform target) {
                Undo.RecordObject(target, "Move");
                target.localPosition += Vector3.right;
                Undo.FlushUndoRecordObjects();
            }
        }

        [UnityTest, Timeout(int.MaxValue)]
        public System.Collections.IEnumerator IncrementalResultsMatchFreshChecksForEditsUndoDeletionAndSceneUnload() {
            var page = UISettingsProvider.Create();
            var settings = ScriptableObject.CreateInstance<UISettings>();
            var path = folder + "/Usage.asset";
            var asset = ScriptableObject.CreateInstance<GroupUsageAsset>();
            asset.Group = (UIGroup)9403;
            AssetDatabase.CreateAsset(asset, path);
            var setup = EditorSceneManager.GetSceneManagerSetup();
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            try {
                var go = new GameObject("Saved probe");
                SceneManager.MoveGameObjectToScene(go, scene);
                var component = go.AddComponent<OdinUsageComponent>();
                component.Group = (UIGroup)9405;
                Assert.That(EditorSceneManager.SaveScene(scene, folder + "/Probe.unity"), Is.True);
                UISettingsValidation.Activate(page);
                yield return Settled();
                var hash = AssetDatabase.GetAssetDependencyHash(path);
                Undo.IncrementCurrentGroup();
                Change(asset, 9404);
                yield return Settled();
                Assert.That(AssetDatabase.GetAssetDependencyHash(path), Is.EqualTo(hash));
                Check(9404, 9405);
                Undo.PerformUndo();
                yield return Settled();
                Check(9403, 9405);
                Assert.That(AssetDatabase.DeleteAsset(path), Is.True);
                yield return Settled();
                Check(9405);
                Change(component, 9406);
                yield return Settled();
                Check(9406);
                EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                Assert.That(scene.isLoaded, Is.False);
                yield return Settled();
                Check(9405);
            } finally {
                UISettingsValidation.Deactivate(page);
                if (setup.Any(item => item.isLoaded && item.isActive) && setup.All(item => !string.IsNullOrEmpty(item.path))) EditorSceneManager.RestoreSceneManagerSetup(setup);
                else if (scene.isLoaded) EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                settings.backAction.Dispose();
                Object.DestroyImmediate(settings);
            }

            string[] Messages() => UIGroupUsage.Issues(settings).Select(issue => issue.Message).Where(message => message.Contains(folder)).ToArray();
            void Check(params int[] groups) {
                var cached = Messages();
                UIGroupUsage.Rebuild();
                Assert.That(cached, Is.EquivalentTo(Messages()));
                Assert.That(cached.Length, Is.EqualTo(groups.Length));
                foreach (var group in groups) Assert.That(cached.Any(message => message.Contains("UIGroup " + group)), Is.True);
            }
        }

        private static void Change(Object target, int number) {
            using var serialized = new SerializedObject(target);
            serialized.FindProperty("Group").intValue = number;
            serialized.ApplyModifiedProperties();
            Undo.FlushUndoRecordObjects();
        }

        private static System.Collections.IEnumerator Settled() {
            // Unity publishes serialized edits at the end of the editor update.
            yield return UISettingsDrawProbe.EditorUpdate();
            yield return UISettingsDrawProbe.EditorUpdate();
            // Test Runner can defer compilation until after the suite and keep isCompiling set.
            while (UISettingsValidation.Scheduled) UISettingsValidation.RunSlice();
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase("scalar", "")]
        [TestCase("vector", "[1]")]
        [TestCase("matrix", "[1,0]")]
        [TestCase("nested", "[0][0,1]")]
        public void SavedArraysUseActualCoordinatesInRemovalAndBuildValidation(string shape, string coordinate) {
            const int Group = 9480;
            var identity = (FloatTextGroup)Group;
            var asset = ScriptableObject.CreateInstance<OdinUsageAsset>();
            asset.Collection = shape switch {
                "vector" => new[] { default(FloatTextGroup), identity },
                "matrix" => new[,] { { default(FloatTextGroup) }, { identity } },
                "nested" => new object[] { new[,] { { default(FloatTextGroup), identity } }, new[] { 7 } },
                _ => new[,] { { 4, 8 } }
            };
            var path = SaveAndReload(asset, out var loaded);
            Assert.That(loaded.Collection, Is.TypeOf(shape switch {
                "vector" => typeof(FloatTextGroup[]), "matrix" => typeof(FloatTextGroup[,]),
                "nested" => typeof(object[]), _ => typeof(int[,])
            }));
            var settings = ScriptableObject.CreateInstance<UISettings>();
            try {
                var removal = UIGroupUsage.FindFloatText(Group, null).Where(use => use.StartsWith(path, StringComparison.Ordinal)).ToArray();
                if (shape is "scalar") Assert.That(removal, Is.Empty);
                else Assert.That(removal.Single(), Does.EndWith(".Collection" + coordinate));
                var build = BuildMessage(settings);
                if (shape is "scalar") Assert.That(build, Does.Not.Contain(path));
                else Assert.That(build, Does.Contain(".Collection" + coordinate + $": FloatTextGroup {Group} is not registered."));
            } finally {
                settings.backAction.Dispose();
                Object.DestroyImmediate(settings);
            }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void SavedConcreteSerTypesFromUnityAndOdinAppearInRemovalAndBuildValidation() {
            var asset = ScriptableObject.CreateInstance<OdinUsageAsset>();
            asset.concreteWidget = new SerType<StubWidget>(typeof(StubWidget));
            asset.ConcreteWidgets.Add("specific", asset.concreteWidget);
            var path = SaveAndReload(asset, out var loaded);
            Assert.That(loaded.concreteWidget.Type, Is.SameAs(typeof(StubWidget)));
            Assert.That(loaded.ConcreteWidgets["specific"].Type, Is.SameAs(typeof(StubWidget)));
            var settings = ScriptableObject.CreateInstance<UISettings>();
            try {
                var type = typeof(StubWidget);
                var removed = new UISettings.Element { typeName = type.FullName, assemblyName = type.Assembly.GetName().Name };
                var removal = UIGroupUsage.FindElement(settings, removed).Where(use => use.StartsWith(path, StringComparison.Ordinal)).ToArray();
                Assert.That(removal.Select(use => use.Substring(use.LastIndexOf(':') + 1).Trim()),
                    Is.EquivalentTo(new[] { loaded.name + ".concreteWidget", loaded.name + ".ConcreteWidgets[0].Value" }));
                Assert.That(BuildMessage(settings).Split('\n').Count(line => line.Contains(path) && line.Contains(type.FullName)), Is.EqualTo(2));
            } finally {
                settings.backAction.Dispose();
                Object.DestroyImmediate(settings);
            }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void BuildReportsOneUsePerOwnerAndPathEvenForIdenticallyNamedComponents() {
            var path = folder + "/Duplicates.prefab";
            var root = new GameObject("Owner");
            try {
                for (var i = 0; i < 2; ++i) {
                    var child = new GameObject("Same name", typeof(RectTransform), typeof(UnityEngine.UI.Image), typeof(UnityEngine.UI.Button));
                    child.transform.SetParent(root.transform, false);
                    child.AddComponent<OpenPanelButton>().panelType = new SerType<IPanel>(typeof(StubPopup));
                }
                Assert.That(UnityEditor.PrefabUtility.SaveAsPrefabAsset(root, path), Is.Not.Null);
            } finally { Object.DestroyImmediate(root); }
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
            Assert.That(prefab.GetComponentsInChildren<OpenPanelButton>(true).Length, Is.EqualTo(2));
            var settings = ScriptableObject.CreateInstance<UISettings>();
            try {
                var issues = BuildMessage(settings).Split('\n').Where(line => line.Contains(path) && line.Contains(".panelType:")).ToArray();
                Assert.That(issues.Length, Is.EqualTo(2), "Two distinct component owners each contribute one persisted path.");
            } finally {
                settings.backAction.Dispose();
                Object.DestroyImmediate(settings);
            }
        }

        private string SaveAndReload(OdinUsageAsset asset, out OdinUsageAsset loaded) {
            var path = folder + "/Shapes.asset";
            AssetDatabase.CreateAsset(asset, path);
            AssetDatabase.SaveAssetIfDirty(asset);
            Resources.UnloadAsset(asset);
            loaded = AssetDatabase.LoadAssetAtPath<OdinUsageAsset>(path);
            Assert.That(loaded, Is.Not.Null);
            return path;
        }

        private static string BuildMessage(UISettings settings) {
            var failure = Assert.Throws<UnityEditor.Build.BuildFailedException>(() => UIBuildCheck.Validate(settings, BuildTarget.StandaloneWindows64));
            return failure.Message;
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void FormatterOwnedCollectionsPersistAndExposeTheirElements(
            [Values("set", "queue", "stack", "linked")] string collection) {
            var value = new OdinUsageAsset.Values { Group = (FloatTextGroup)9474 };
            var asset = ScriptableObject.CreateInstance<OdinUsageAsset>();
            asset.Collection = collection switch {
                "set" => new HashSet<OdinUsageAsset.Values> { value },
                "queue" => new Queue<OdinUsageAsset.Values>(new[] { value }),
                "stack" => new Stack<OdinUsageAsset.Values>(new[] { value }),
                _ => new LinkedList<OdinUsageAsset.Values>(new[] { value })
            };
            var path = folder + "/Collection.asset";
            AssetDatabase.CreateAsset(asset, path);
            AssetDatabase.SaveAssets();
            Resources.UnloadAsset(asset);
            var loaded = AssetDatabase.LoadAssetAtPath<OdinUsageAsset>(path);
            Assert.That(((System.Collections.IEnumerable)loaded.Collection).Cast<OdinUsageAsset.Values>().Single().Group,
                Is.EqualTo((FloatTextGroup)9474), "The collection element must survive Odin's real formatter.");
            var found = new List<UIGroupUsage.Use>();
            UIGroupUsage.Inspect(loaded, path, found);
            Assert.That(found.Any(use => use.kind == typeof(FloatTextGroup) && use.number == 9474), Is.True,
                "An Odin collection formatter serializes elements even when its collection has no policy-visible fields.");
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void ArbitraryEnumeratorsDoNotTurnComputedValuesIntoSerializedDependencies() {
            var asset = ScriptableObject.CreateInstance<OdinUsageAsset>();
            var computed = new OdinUsageAsset.ComputedValues();
            asset.Collection = computed;
            try {
                var found = new List<UIGroupUsage.Use>();
                UIGroupUsage.Inspect(asset, "Computed.asset", found);
                Assert.That(computed.Enumerations, Is.Zero);
                Assert.That(found.Any(use => use.number == 9473), Is.False);
            } finally { Object.DestroyImmediate(asset); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void RemovalAndIssuesShareTheOdinIndexWithoutScanningOnRead() {
            var asset = ScriptableObject.CreateInstance<OdinUsageAsset>();
            asset.Data["style"] = new() { Style = new FloatTextStyle { group = (FloatTextGroup)9472 } };
            var path = folder + "/Indexed.asset";
            AssetDatabase.CreateAsset(asset, path);
            AssetDatabase.SaveAssets();
            var settings = ScriptableObject.CreateInstance<UISettings>();
            try {
                var removal = UIGroupUsage.FindFloatText(9472, null);
                Assert.That(removal.Any(use => use.Contains(path)), Is.True);
                var reads = 0;
                UIGroupUsage.inspecting = _ => reads++;
                var first = UIGroupUsage.Issues(settings).Select(issue => issue.Message).ToArray();
                var validated = UIGroupUsage.ValidatedUses;
                var second = UIGroupUsage.Issues(settings).Select(issue => issue.Message).ToArray();
                Assert.That(first.Any(message => message.Contains(path) && message.Contains("FloatTextGroup 9472")), Is.True);
                Assert.That(second, Is.EqualTo(first));
                Assert.That(reads, Is.Zero, "Reading the cached index must not traverse project assets.");
                Assert.That(UIGroupUsage.ValidatedUses, Is.EqualTo(validated), "Idle Issues reads must not revisit every indexed use.");
                settings.floatTextGroups.Add(new() { number = 9472, name = "Registered" });
                Assert.That(UIGroupUsage.Issues(settings).Any(issue => issue.Message.Contains("FloatTextGroup 9472")), Is.False,
                    "Changing this settings asset must invalidate its derived validation immediately.");
            } finally {
                UIGroupUsage.inspecting = null;
                settings.backAction.Dispose();
                Object.DestroyImmediate(settings);
            }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void PersistedOdinOnlyDictionariesIncludeNestedListsAndCycles(
            [Values("asset", "prefab", "scene")] string owner,
            [Values("group", "style", "widget", "panel")] string identity) {
            var leaf = new OdinUsageAsset.Values {
                Group = (FloatTextGroup)9471,
                Style = new FloatTextStyle { group = (FloatTextGroup)9472 },
                Widget = new SerType<Widget>(typeof(StubWidget)),
                Panel = new SerType<IPanel>(typeof(StubPopup))
            };
            leaf.Children.Add(leaf);
            var data = new Dictionary<string, OdinUsageAsset.Values> {
                ["nested"] = new() { Children = new() { leaf } }
            };
            var path = folder + "/Owner." + (owner is "asset" ? "asset" : owner is "prefab" ? "prefab" : "unity");
            var found = new List<UIGroupUsage.Use>();
            if (owner is "asset") {
                var asset = ScriptableObject.CreateInstance<OdinUsageAsset>();
                asset.Data = data;
                asset.Unsaved = (FloatTextGroup)9473;
                AssetDatabase.CreateAsset(asset, path);
                AssetDatabase.SaveAssets();
                Resources.UnloadAsset(asset);
                var loaded = AssetDatabase.LoadAssetAtPath<OdinUsageAsset>(path);
                Assert.That(loaded.Data["nested"].Children[0].Group, Is.EqualTo((FloatTextGroup)9471), "Fixture must survive actual Odin serialization.");
                UIGroupUsage.Inspect(loaded, path, found);
            } else {
                var active = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
                var setup = EditorSceneManager.GetSceneManagerSetup();
                var scene = owner is "prefab" ? EditorSceneManager.NewPreviewScene()
                    : EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                try {
                    var go = new GameObject("Odin owner");
                    UnityEngine.SceneManagement.SceneManager.MoveGameObjectToScene(go, scene);
                    go.AddComponent<OdinUsageComponent>().Data = data;
                    if (owner is "prefab") UnityEditor.PrefabUtility.SaveAsPrefabAsset(go, path);
                    else Assert.That(EditorSceneManager.SaveScene(scene, path), Is.True);
                } finally {
                    if (owner is "prefab") {
                        UnityEngine.SceneManagement.SceneManager.SetActiveScene(active);
                        EditorSceneManager.ClosePreviewScene(scene);
                    } else if (setup.Any(item => item.isLoaded && item.isActive) && setup.All(item => !string.IsNullOrEmpty(item.path))) EditorSceneManager.RestoreSceneManagerSetup(setup);
                    else EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                }
                if (owner is "prefab") UIGroupUsage.Inspect(AssetDatabase.LoadAssetAtPath<GameObject>(path), path, found);
                else {
                    scene = EditorSceneManager.OpenPreviewScene(path);
                    try {
                        foreach (var root in scene.GetRootGameObjects()) UIGroupUsage.Inspect(root, path, found);
                    } finally { EditorSceneManager.ClosePreviewScene(scene); }
                }
            }
            {
                if (identity is "group") Assert.That(found.Any(use => use.kind == typeof(FloatTextGroup) && use.number == 9471), Is.True, "Odin-only enum in a nested dictionary/list");
                if (identity is "style") Assert.That(found.Any(use => use.kind == typeof(FloatTextGroup) && use.number == 9472), Is.True, "Odin-only FloatTextStyle");
                if (identity is "widget") Assert.That(found.Any(use => use.element == typeof(StubWidget)), Is.True, "Odin-only SerType<Widget>");
                if (identity is "panel") Assert.That(found.Any(use => use.element == typeof(StubPopup)), Is.True, "Odin-only SerType<IPanel>");
                Assert.That(found.Any(use => use.number == 9473), Is.False, "Nonserialized data is not a dependency");
                Assert.That(found.All(use => use.path.Contains(path)), Is.True);
                Assert.That(found.Count, Is.LessThan(30), "Cycle traversal terminates without duplication");
            }
        }
    }
}