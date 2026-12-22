using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RiseOn.UI.Editor.Tests {
    public sealed class FloatTextEditorTests {
        private string fixtureFolder;
        private string parkedSettings;
        private bool createdSettings;
        private string StylePath => fixtureFolder + "/Style.asset";
        private readonly Dictionary<string, byte[]> backups = new();
        private UISettings settings;
        private readonly Dictionary<string, bool> newDirectories = new();

        [SetUp]
        public void SetUp() {
            foreach (var path in new[] { FloatTextGroupsFile.Path }) {
                backups[path] = File.Exists(path) ? File.ReadAllBytes(path) : null;
                backups[path + ".meta"] = File.Exists(path + ".meta") ? File.ReadAllBytes(path + ".meta") : null;
            }
            newDirectories.Clear();
            foreach (var path in backups.Keys) {
                for (var parent = Path.GetDirectoryName(path); !Directory.Exists(parent); parent = Path.GetDirectoryName(parent))
                    newDirectories.TryAdd(parent, File.Exists(parent + ".meta"));
            }
            SessionState.EraseString(FloatTextGroupPicker.PendingKey);
            fixtureFolder = "Assets/UIFloatTextTests_" + Guid.NewGuid().ToString("N");
            Assert.That(AssetDatabase.CreateFolder("Assets", Path.GetFileName(fixtureFolder)), Is.Not.Empty);
            if (File.Exists(UISettingsProvider.AssetPath)) {
                var destination = fixtureFolder + "/Previous.asset";
                Assert.That(AssetDatabase.MoveAsset(UISettingsProvider.AssetPath, destination), Is.Empty);
                parkedSettings = destination;
            }
            for (var path = Path.GetDirectoryName(UISettingsProvider.AssetPath); !Directory.Exists(path); path = Path.GetDirectoryName(path))
                newDirectories.TryAdd(path, File.Exists(path + ".meta"));
            Directory.CreateDirectory(Path.GetDirectoryName(UISettingsProvider.AssetPath)!);
            AssetDatabase.Refresh();
            settings = ScriptableObject.CreateInstance<UISettings>();
            AssetDatabase.CreateAsset(settings, UISettingsProvider.AssetPath);
            createdSettings = true;
            FloatTextGroupsFile.Apply(settings);
        }

        [TearDown]
        public void TearDown() {
            SessionState.EraseString(FloatTextGroupPicker.PendingKey);
            if (createdSettings) AssetDatabase.DeleteAsset(UISettingsProvider.AssetPath);
            createdSettings = false;
            if (parkedSettings != null) {
                Assert.That(AssetDatabase.MoveAsset(parkedSettings, UISettingsProvider.AssetPath), Is.Empty);
                parkedSettings = null;
            }
            if (fixtureFolder != null) AssetDatabase.DeleteAsset(fixtureFolder);
            fixtureFolder = null;
            foreach (var backup in backups) {
                if (backup.Value == null) { if (File.Exists(backup.Key)) File.Delete(backup.Key); } else { Directory.CreateDirectory(Path.GetDirectoryName(backup.Key)!); File.WriteAllBytes(backup.Key, backup.Value); }
            }
            backups.Clear();
            foreach (var directory in newDirectories.OrderByDescending(item => item.Key.Length)) {
                if (!Directory.Exists(directory.Key) || Directory.EnumerateFileSystemEntries(directory.Key).Any()) continue;
                Directory.Delete(directory.Key);
                if (!directory.Value) File.Delete(directory.Key + ".meta");
                Assert.That(Directory.Exists(directory.Key), Is.False, "The fixture must restore its publication parents.");
            }
            AssetDatabase.Refresh();
        }

        private enum PreviewIdentity { Before = 1 }

        [UnityEngine.TestTools.UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public System.Collections.IEnumerator RenamePreviewIdleDrawingDoesNotHashProjectFiles() {
            RiseOn.UI.Tests.UITestLane.RequireGraphics();
            var paths = new[] { UIGroupsFile.Path, UIGroupsFile.Path + ".meta" };
            var saved = paths.ToDictionary(path => path, path => File.Exists(path) ? File.ReadAllBytes(path) : null);
            var window = ScriptableObject.CreateInstance<UISettingsDrawProbe>();
            try {
                settings.groups.Add(new UISettings.Group { number = 810713, name = nameof(PreviewIdentity.Before) });
                UIGroupsFile.Apply(settings);
                settings.groups[0].name = "After";
                UISettingsProvider.RenameTarget = typeof(PreviewIdentity);
                foreach (var key in new[] { UISettingsProvider.RootKey, UISettingsProvider.ElementsKey, UISettingsProvider.GroupsKey, FloatTextSettings.Key, UISceneSettings.Key, "RiseOn.UI.Input" }) SessionState.SetBool(key, false);
                window.settings = settings;
                window.position = new Rect(60, 60, 700, 800);
                window.ShowUtility();
                window.Focus();
                yield return UISettingsDrawProbe.EditorUpdate();
                window.Draw();
                window.Click("Preview renames");
                Assert.That(UISettingsProvider.RenamePreview, Is.Not.Null, "Exercise a real compiler preview before idle drawing.");
                // Preview publishes fixture files; finish their event-driven invalidation before measuring idle.
                yield return UISettingsDrawProbe.EditorUpdate();
                UIResourceRules.Rebuild();
                var hashes = UIGroupsFile.HashedFiles;
                var scans = UIResourceRules.InventoryScans;
                var unrelated = new GameObject("Unrelated scene inventory probe");
                var published = false;
                ObjectChangeEvents.changesPublished += ObserveSceneEdit;
                try {
                    // Flush a real Undo edit; constructing an object alone need not publish a change.
                    Undo.RecordObject(unrelated.transform, "Move unrelated scene object");
                    unrelated.transform.localPosition = Vector3.one;
                    Undo.FlushUndoRecordObjects();
                    yield return UISettingsDrawProbe.EditorUpdate();
                    Assert.That(published, Is.True, "The inventory guard must observe the actual published scene edit.");
                    // Explicit validation synchronously consumes any invalidation queued by the
                    // witnessed event; an unrelated scene edit must leave this cache current.
                    UIResourceRules.Rebuild();
                    yield return UISettingsDrawProbe.RepaintWindow(window, () => window.repaintCount);
                } finally {
                    ObjectChangeEvents.changesPublished -= ObserveSceneEdit;
                    Undo.ClearUndo(unrelated.transform);
                    Object.DestroyImmediate(unrelated);
                }

                void ObserveSceneEdit(ref ObjectChangeEventStream changes) {
                    for (var i = 0; i < changes.length; i++) {
                        if (changes.GetEventType(i) is not ObjectChangeKind.ChangeGameObjectOrComponentProperties) continue;
                        changes.GetChangeGameObjectOrComponentPropertiesEvent(i, out var change);
                        if (EditorUtility.EntityIdToObject(change.entityId) != unrelated.transform) continue;
                        published = true;
                    }
                }
                Assert.That(window.failure, Is.Null);
                Assert.That(UIResourceRules.InventoryScans, Is.EqualTo(scans), "Idle drawing must not enumerate the project inventory.");
                Assert.That(UIGroupsFile.HashedFiles, Is.EqualTo(hashes), "Layout and Repaint must use event-invalidated state without reading script or DLL bytes.");
            } finally {
                UISettingsProvider.RenameTarget = null;
                UISettingsProvider.ReleasePreview();
                window.Close();
                foreach (var pair in saved) {
                    if (pair.Value == null) { if (File.Exists(pair.Key)) File.Delete(pair.Key); }
                    else { Directory.CreateDirectory(Path.GetDirectoryName(pair.Key)!); File.WriteAllBytes(pair.Key, pair.Value); }
                }
            }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void InvalidatingTwiceRebuildsInventoryOnceUntilAnotherChange() {
            UIResourceRules.Invalidate();
            UIResourceRules.Invalidate();
            var before = UIResourceRules.InventoryScans;
            UIResourceRules.Rebuild();
            UIResourceRules.Rebuild();
            Assert.That(UIResourceRules.InventoryScans, Is.EqualTo(before + 1));
        }

        [Test]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public void DuplicateResourcesKeyIsBlockingEvenWithCanonicalSettings() {
            const string Folder = "Assets/UIReviewDuplicate";
            try {
                Directory.CreateDirectory(Folder + "/Resources");
                AssetDatabase.Refresh();
                var duplicate = ScriptableObject.CreateInstance<UISettings>();
                AssetDatabase.CreateAsset(duplicate, Folder + "/Resources/" + UISettings.ResourceName + ".asset");
                AssetDatabase.Refresh();
                var issues = UISettingsProvider.Issues(settings).Where(issue => issue.Message.Contains("Resources key") && issue.Blocking).ToArray();
                Assert.That(issues.Length, Is.EqualTo(1));
                Assert.That(issues[0].Message, Does.Contain(UISettingsProvider.AssetPath).And.Contain(Folder));
                Assert.Throws<UnityEditor.Build.BuildFailedException>(() => UIBuildCheck.Validate(issues, BuildTarget.Android));
            } finally { AssetDatabase.DeleteAsset(Folder); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase(FloatTextOverlap.Free)]
        [TestCase(FloatTextOverlap.Replace)]
        public void GapIsNotValidatedWhenOverlapDoesNotUseIt(FloatTextOverlap overlap) {
            settings.floatTextGroups.Add(new UISettings.FloatTextGroupDefinition { name = "NoGap", number = 9477, overlap = overlap, gap = float.NaN });
            Assert.That(FloatTextGroupsFile.Issues(settings).Any(issue => issue.Message.Contains("Gap")), Is.False);
        }

        [UnityEngine.TestTools.UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public System.Collections.IEnumerator ValidPreloadItemCanApplyBesideInvalidPendingAuthoring() => RiseOn.UI.Tests.UITestLane.Gui(() => ItemAction(false));

        [UnityEngine.TestTools.UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public System.Collections.IEnumerator ValidFloatTextItemCanApplyBesideInvalidPendingAuthoring() => RiseOn.UI.Tests.UITestLane.Gui(() => ItemAction(true));

        private System.Collections.IEnumerator ItemAction(bool floatText) {
            var paths = new[] { UIGroupsFile.Path, UIGroupsFile.Path + ".meta", FloatTextGroupsFile.Path, FloatTextGroupsFile.Path + ".meta" };
            var previous = paths.ToDictionary(path => path, path => File.Exists(path) ? File.ReadAllBytes(path) : null);
            var window = ScriptableObject.CreateInstance<UISettingsDrawProbe>();
            var folds = new Dictionary<string, bool> {
                [UISettingsProvider.GroupsKey] = SessionState.GetBool(UISettingsProvider.GroupsKey, true),
                [FloatTextSettings.Key] = SessionState.GetBool(FloatTextSettings.Key, true)
            };
            try {
                if (floatText) {
                    settings.floatTextGroups.Add(new UISettings.FloatTextGroupDefinition { name = "Damage", number = 17 });
                    settings.floatTextGroups.Add(new UISettings.FloatTextGroupDefinition { name = "Experience", number = 18 });
                    FloatTextGroupsFile.Apply(settings);
                    settings.floatTextGroups[0].gap = .7f;
                    Assert.That(FloatTextGroupsFile.IsCurrent(settings, 17), Is.True, "Runtime Gap edits do not publish an identity.");
                    settings.floatTextGroups[0].name = "Hit";
                    settings.floatTextGroups[1].name = "not a valid identifier";
                    foreach (var key in FloatTextSettings.FoldKeys(settings, settings.GetEntityId())) {
                        folds[key] = SessionState.GetBool(key, false);
                        SessionState.SetBool(key, true);
                    }
                } else {
                    settings.groups.Add(new UISettings.Group { name = "UI", number = 17 });
                    settings.groups.Add(new UISettings.Group { name = "Other", number = 18 });
                    UIGroupsFile.Apply(settings);
                    settings.groups[0].name = "Menus";
                    settings.groups[1].name = "not a valid identifier";
                }
                SessionState.SetBool(UISettingsProvider.GroupsKey, !floatText);
                SessionState.SetBool(FloatTextSettings.Key, floatText);
                window.settings = settings;
                window.position = new Rect(10000, 10000, 340, 1500);
                window.Show();
                yield return UISettingsDrawProbe.EditorUpdate();
                window.Draw();
                Assert.That(window.controls["Apply group: 17"].Enabled, Is.True, "Only the actual merged published output may disable this action.");
                Assert.That(window.controls["Apply group: 18"].Enabled, Is.False);
            } finally {
                foreach (var fold in folds) SessionState.SetBool(fold.Key, fold.Value);
                window.Close();
                foreach (var pair in previous) {
                    if (pair.Value == null) { if (File.Exists(pair.Key)) File.Delete(pair.Key); }
                    else File.WriteAllBytes(pair.Key, pair.Value);
                }
            }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void ItemApplyAndRevertPreserveAnotherPendingRename() {
            var first = new UISettings.FloatTextGroupDefinition { name = "Damage", number = 81001 };
            var second = new UISettings.FloatTextGroupDefinition { name = "Score", number = 81002, overlap = FloatTextOverlap.Queue, gap = .2f };
            settings.floatTextGroups.AddRange(new[] { first, second });
            FloatTextGroupsFile.Apply(settings);
            first.name = "Hit";
            second.gap = .4f;
            second.name = "Points";
            Assert.That(FloatTextGroupsFile.IsCurrent(settings, second.number), Is.False);
            FloatTextGroupsFile.Apply(settings, second.number);
            Assert.That(File.ReadAllText(FloatTextGroupsFile.Path), Does.Contain("Damage").And.Not.Contain("Hit"));
            Assert.That(FloatTextGroupsFile.IsCurrent(settings, second.number), Is.True);
            Assert.That(FloatTextGroupsFile.IsCurrent(settings, first.number), Is.False);
            second.gap = .8f;
            FloatTextGroupsFile.Revert(settings, second.number);
            Assert.That(settings.floatTextGroups.Single(group => group.number == second.number).gap, Is.EqualTo(.8f));
            Assert.That(first.name, Is.EqualTo("Hit"));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase(false)]
        [TestCase(true)]
        public void ItemApplyValidatesThePublishedMerge(bool floatText) {
            var paths = new[] { UIGroupsFile.Path, UIGroupsFile.Path + ".meta", FloatTextGroupsFile.Path, FloatTextGroupsFile.Path + ".meta" };
            var saved = paths.ToDictionary(path => path, path => File.Exists(path) ? File.ReadAllBytes(path) : null);
            try {
                if (floatText) settings.floatTextGroups.AddRange(new[] {
                    new UISettings.FloatTextGroupDefinition { name = "First", number = 71 },
                    new UISettings.FloatTextGroupDefinition { name = "Second", number = 72 }
                });
                else settings.groups.AddRange(new[] {
                    new UISettings.Group { name = "First", number = 71 },
                    new UISettings.Group { name = "Second", number = 72 }
                });
                if (floatText) FloatTextGroupsFile.Apply(settings); else UIGroupsFile.Apply(settings);
                var path = floatText ? FloatTextGroupsFile.Path : UIGroupsFile.Path;
                var before = File.ReadAllBytes(path);
                if (floatText) { settings.floatTextGroups[0].name = "Third"; settings.floatTextGroups[1].name = "First"; } else { settings.groups[0].name = "Third"; settings.groups[1].name = "First"; }
                Assert.Throws<InvalidOperationException>(() => {
                    if (floatText) FloatTextGroupsFile.Apply(settings, 72); else UIGroupsFile.Apply(settings, 72);
                }, "The merged output must not duplicate the other group's applied name.");
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
                if (floatText) { settings.floatTextGroups[0].name = ""; settings.floatTextGroups[1].name = "Third"; } else { settings.groups[0].name = ""; settings.groups[1].name = "Third"; }
                Assert.DoesNotThrow(() => {
                    if (floatText) FloatTextGroupsFile.Apply(settings, 72); else UIGroupsFile.Apply(settings, 72);
                }, "Another item's invalid pending edit must not block this valid output.");
                Assert.That(File.ReadAllText(path), Is.EqualTo("71 First\n72 Third\n"));
            } finally {
                foreach (var pair in saved) {
                    if (pair.Value == null) File.Delete(pair.Key); else File.WriteAllBytes(pair.Key, pair.Value);
                }
            }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase(false)]
        [TestCase(true)]
        public void CreationTreePreservesExistingDirtyFiles(bool fail) {
            var tree = "Assets/UIEditTree_" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", System.IO.Path.GetFileName(tree));
            AssetDatabase.CreateFolder(tree, "ExistingEmpty");
            var unrelatedPath = tree + "/Unrelated.asset";
            var unrelated = ScriptableObject.CreateInstance<FloatTextStyleAsset>();
            var declared = ScriptableObject.CreateInstance<FloatTextStyleAsset>();
            try {
                AssetDatabase.CreateAsset(unrelated, unrelatedPath);
                AssetDatabase.CreateAsset(declared, StylePath);
                AssetDatabase.SaveAssets();
                var original = File.ReadAllBytes(unrelatedPath);
                unrelated.style.fontSize = 91;
                EditorUtility.SetDirty(unrelated);
                var plan = new UIEditPlan("Scoped SDK creation tree");
                plan.Touch(declared);
                plan.Tree(tree);
                plan.GuardGlobalSaves();
                var created = tree + "/Created.txt";
                plan.Change(() => {
                    declared.style.fontSize = 73;
                    EditorUtility.SetDirty(declared);
                    File.WriteAllText(created, "Only this file is new in the declared tree.");
                    AssetDatabase.SaveAssets();
                    if (fail) throw new InvalidOperationException("Rollback creation tree");
                });
                if (fail) Assert.Throws<InvalidOperationException>(plan.Apply); else Assert.DoesNotThrow(plan.Apply);
                Assert.That(File.ReadAllBytes(unrelatedPath), Is.EqualTo(original));
                Assert.That(unrelated.style.fontSize, Is.EqualTo(91));
                Assert.That(EditorUtility.IsDirty(unrelated), Is.True);
                Assert.That(File.Exists(created), Is.EqualTo(!fail));
                Assert.That(Directory.Exists(tree + "/ExistingEmpty"), Is.True);
                Assert.That(File.Exists(tree + "/ExistingEmpty.meta"), Is.True);
            } finally { AssetDatabase.DeleteAsset(tree); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void CreationTreeDoesNotReadUnrelatedExistingFileBytes() {
            var tree = "Assets/UIEditTree_" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", System.IO.Path.GetFileName(tree));
            var unrelated = tree + "/Unrelated.txt";
            File.WriteAllText(unrelated, "This existing file is outside the edit.");
            try {
                using var locked = File.Open(unrelated, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                Assert.DoesNotThrow(() => new UIEditPlan("Creation tree inventory").Tree(tree));
            } finally { AssetDatabase.DeleteAsset(tree); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void SuccessfulSdkSavePreservesUnrelatedDirtyAsset() {
            var unrelatedPath = "Assets/UIFix1Unrelated_" + Guid.NewGuid().ToString("N") + ".asset";
            var unrelated = ScriptableObject.CreateInstance<FloatTextStyleAsset>();
            var declared = ScriptableObject.CreateInstance<FloatTextStyleAsset>();
            try {
                AssetDatabase.CreateAsset(unrelated, unrelatedPath);
                AssetDatabase.CreateAsset(declared, StylePath);
                AssetDatabase.SaveAssets();
                var original = File.ReadAllBytes(unrelatedPath);
                unrelated.style.fontSize = 91;
                EditorUtility.SetDirty(unrelated);
                var plan = new UIEditPlan("SDK scoped successful save");
                plan.Touch(declared);
                plan.GuardGlobalSaves();
                plan.Change(() => {
                    declared.style.fontSize = 73;
                    EditorUtility.SetDirty(declared);
                    AssetDatabase.SaveAssets();
                });
                plan.Apply();
                Assert.That(File.ReadAllBytes(unrelatedPath), Is.EqualTo(original));
                Assert.That(EditorUtility.IsDirty(unrelated), Is.True);
                Assert.That(unrelated.style.fontSize, Is.EqualTo(91));
                Assert.That(EditorUtility.IsDirty(declared), Is.False);
                AssetDatabase.ImportAsset(StylePath, ImportAssetOptions.ForceUpdate);
                Assert.That(AssetDatabase.LoadAssetAtPath<FloatTextStyleAsset>(StylePath).style.fontSize, Is.EqualTo(73));
            } finally { AssetDatabase.DeleteAsset(unrelatedPath); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void FloatTextRemovalListsTheSerializedStylePath() {
            var group = new UISettings.FloatTextGroupDefinition { name = "Damage", number = 7345 };
            settings.floatTextGroups.Add(group);
            var style = ScriptableObject.CreateInstance<FloatTextStyleAsset>();
            style.style.group = (FloatTextGroup)group.number;
            AssetDatabase.CreateAsset(style, StylePath);
            Assert.That(FloatTextSettings.RemovalMessage(group), Does.Contain(StylePath));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void UnknownFloatTextUsageIsBlockingInSettingsValidation() {
            var style = ScriptableObject.CreateInstance<FloatTextStyleAsset>();
            style.style.group = (FloatTextGroup)7345;
            AssetDatabase.CreateAsset(style, StylePath);
            UISettingsValidation.Refresh();
            Assert.That(UISettingsProvider.Issues(settings).Any(issue => issue.Blocking && issue.Message.Contains(StylePath) && issue.Message.Contains("7345")), Is.True);
        }

        [UnityEngine.TestTools.UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public System.Collections.IEnumerator DrawingAnUnassignedStyleLeavesItsAuthoringUntouched() {
            RiseOn.UI.Tests.UITestLane.RequireGraphics();
            var asset = ScriptableObject.CreateInstance<FloatTextStyleAsset>();
            AssetDatabase.CreateAsset(asset, StylePath);
            var editor = UnityEditor.Editor.CreateEditor(asset, typeof(Sirenix.OdinInspector.Editor.OdinEditor));
            var window = ScriptableObject.CreateInstance<FloatTextStyleDrawProbe>();
            try {
                var before = EditorJsonUtility.ToJson(asset);
                var bytes = File.ReadAllBytes(StylePath);
                var dirty = EditorUtility.IsDirty(asset);
                window.editor = editor;
                window.position = new Rect(10000, 10000, 340, 1000);
                window.ShowUtility();
                window.Focus();
                yield return UISettingsDrawProbe.RepaintWindow(window, () => window.repaintCount);
                Assert.That(EditorJsonUtility.ToJson(asset), Is.EqualTo(before), "Inspecting a style must not assign Show/Hold/Hide defaults.");
                Assert.That(EditorUtility.IsDirty(asset), Is.EqualTo(dirty));
                Assert.That(File.ReadAllBytes(StylePath), Is.EqualTo(bytes));
            } finally { window.Close(); Object.DestroyImmediate(editor); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void NewStylesUseTheConfiguredRootVariantTransitionReferences() {
            var folder = "Assets/FloatTextVariant_" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", System.IO.Path.GetFileName(folder));
            try {
                var gamePath = folder + "/Game Fade.asset";
                Assert.That(AssetDatabase.CopyAsset(UITransitionAssets.Folder + "UI FloatText Fade.asset", gamePath), Is.True);
                var gameAsset = AssetDatabase.LoadAssetAtPath<RiseOn.Transition.TransitionAsset>(gamePath);
                var variant = UIRootRules.CreateVariant(folder + "/Root.prefab");
                var contents = UnityEditor.PrefabUtility.LoadPrefabContents(AssetDatabase.GetAssetPath(variant));
                try {
                    contents.GetComponent<UIRoot>().floatTextShow.Asset = gameAsset;
                    UnityEditor.PrefabUtility.SaveAsPrefabAsset(contents, AssetDatabase.GetAssetPath(variant));
                } finally { UnityEditor.PrefabUtility.UnloadPrefabContents(contents); }
                settings.customRootView = variant;
                EditorUtility.SetDirty(settings);
                var style = new FloatTextStyle();
                style.EnsureDefaults();
                Assert.That(style.show.Asset, Is.SameAs(gameAsset));
                Assert.That(UIRootRules.PackPrefab.GetComponent<UIRoot>().floatTextShow.Asset, Is.Not.SameAs(gameAsset));
            } finally {
                settings.customRootView = null;
                AssetDatabase.DeleteAsset(folder);
            }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase("Damage", true)]
        [TestCase("CửaHàng", true)]
        [TestCase("_xp2", true)]
        [TestCase("1Damage", false)]
        [TestCase("class", false)]
        [TestCase("None", false)]
        [TestCase("FloatTextGroup", false)]
        [TestCase("UIGroup", false)]
        [TestCase("value__", false)]
        [TestCase("two words", false)]
        public void NameRulesMatchUIGroupAndReserveTheFloatTextEnum(string name, bool valid) {
            Assert.That(FloatTextGroupsFile.ValidName(name), Is.EqualTo(valid));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void DuplicateNamesInvalidNamesNumbersAndGapsProduceSettingsIssues() {
            settings.floatTextGroups.Add(new UISettings.FloatTextGroupDefinition { name = "Damage", number = 1 });
            settings.floatTextGroups.Add(new UISettings.FloatTextGroupDefinition { name = "Damage", number = 2 });
            settings.floatTextGroups.Add(new UISettings.FloatTextGroupDefinition { name = "class", number = 1, overlap = FloatTextOverlap.Queue, gap = float.NaN });
            Assert.That(FloatTextGroupsFile.Issues(settings).Count(), Is.EqualTo(4));
            Assert.That(UISettingsProvider.Issues(settings).Count(), Is.GreaterThanOrEqualTo(4));
            Assert.Throws<InvalidOperationException>(() => FloatTextGroupsFile.Apply(settings));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void RuntimeMembersDoNotTrackPendingIdentityChanges() {
            var paths = new[] { UIGroupsFile.Path, UIGroupsFile.Path + ".meta", FloatTextGroupsFile.Path, FloatTextGroupsFile.Path + ".meta" };
            var previous = paths.ToDictionary(path => path, path => File.Exists(path) ? File.ReadAllBytes(path) : null);
            settings.catalog.Add(new UISettings.Element { guid = "P" });
            settings.catalog.Add(new UISettings.Element { guid = "Q" });
            settings.groups.Add(new UISettings.Group { number = 17, name = "UI", elementGuids = new() { "P" } });
            try {
                UIGroupsFile.Apply(settings);
                settings.groups[0].elementGuids[0] = "Q";
                Assert.That(UIGroupsFile.IsCurrent(settings), Is.True);
                UIGroupsFile.Apply(settings);
                settings.groups[0].name = "NewUI";
                UIGroupsFile.Revert(settings);
                Assert.That(settings.groups[0].elementGuids, Is.EqualTo(new[] { "Q" }));
            } finally {
                foreach (var pair in previous) {
                    if (pair.Value == null) File.Delete(pair.Key);
                    else File.WriteAllBytes(pair.Key, pair.Value);
                }
            }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void AddGroupDoesNotPublishAnotherGroupsPendingRename() {
            settings.floatTextGroups.Add(new UISettings.FloatTextGroupDefinition { name = "Damage", number = 17 });
            FloatTextGroupsFile.Apply(settings);
            settings.floatTextGroups[0].name = "Hit";
            var before = File.ReadAllBytes(FloatTextGroupsFile.Path);
            Assert.Throws<InvalidOperationException>(() => FloatTextGroupPicker.AddAndApply("XP", new()));
            Assert.That(File.ReadAllBytes(FloatTextGroupsFile.Path), Is.EqualTo(before));
            Assert.That(settings.floatTextGroups.Count, Is.EqualTo(1));
            Assert.That(settings.floatTextGroups[0].name, Is.EqualTo("Hit"));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase("overlap")]
        [TestCase("gap")]
        public void RuntimeFloatTextFieldsDoNotTrackPendingIdentityChanges(string field) {
            settings.floatTextGroups.Add(new UISettings.FloatTextGroupDefinition { name = "Damage", number = 17 });
            FloatTextGroupsFile.Apply(settings);
            if (field is "overlap") settings.floatTextGroups[0].overlap = FloatTextOverlap.Queue;
            else settings.floatTextGroups[0].gap = .25f;
            Assert.That(FloatTextGroupsFile.IsCurrent(settings), Is.True);
            FloatTextGroupsFile.Apply(settings);
            Assert.That(FloatTextGroupsFile.IsCurrent(settings), Is.True);
            settings.floatTextGroups[0].name = "Hit";
            FloatTextGroupsFile.Revert(settings);
            Assert.That(settings.floatTextGroups[0].overlap, Is.EqualTo(field is "overlap" ? FloatTextOverlap.Queue : FloatTextOverlap.Free));
            Assert.That(settings.floatTextGroups[0].gap, Is.EqualTo(field is "gap" ? .25f : 0));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void PlainSettingsPlanDoesNotReadAnUnrelatedLoadedAsset() {
            var unrelated = ScriptableObject.CreateInstance<FloatTextStyleAsset>();
            AssetDatabase.CreateAsset(unrelated, StylePath);
            var snapshots = new List<Object>();
            var paths = new List<string>();
            var previousSnapshotting = UIEditPlan.snapshotting;
            var previousCapturing = UIEditPlan.capturingFile;
            UIEditPlan.snapshotting = snapshots.Add;
            UIEditPlan.capturingFile = paths.Add;
            try {
                UIEditPlan.Settings(settings, "Edit one settings field", () => settings.resourceGroupGuid = "test").Apply();
                Assert.That(snapshots, Is.EqualTo(new[] { settings }), "The package may snapshot only this action's declared asset.");
                Assert.That(paths, Does.Not.Contain(StylePath));
                Assert.That(paths, Does.Contain(UISettingsProvider.AssetPath));
                Assert.That(unrelated, Is.Not.Null);
            } finally {
                UIEditPlan.snapshotting = previousSnapshotting;
                UIEditPlan.capturingFile = previousCapturing;
            }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void GeneratedTextIsSortedAndRenamesKeepPersistentNumbers() {
            settings.floatTextGroups.Add(new UISettings.FloatTextGroupDefinition { name = "XP", number = 81 });
            settings.floatTextGroups.Add(new UISettings.FloatTextGroupDefinition { name = "Damage", number = 17 });
            Assert.That(FloatTextGroupsFile.Text(settings), Is.EqualTo("17 Damage\n81 XP\n"));
            FloatTextGroupsFile.Apply(settings);
            settings.floatTextGroups[0].name = "Experience";
            settings.floatTextGroups.Reverse();
            Assert.That(FloatTextGroupsFile.Text(settings), Is.EqualTo("17 Damage\n81 Experience\n"));
            Assert.That(FloatTextGroupsFile.Renames(settings), Is.EqualTo(new[] { ("XP", "Experience") }));
            for (var i = 0; i < 100; i++) Assert.That(FloatTextGroupsFile.NewNumber(settings), Is.Positive.And.Not.EqualTo(17).And.Not.EqualTo(81));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void RevertRestoresPublishedNamesAndPreservesRuntimeData() {
            settings.floatTextGroups.Add(new UISettings.FloatTextGroupDefinition { name = "Damage", number = 17, overlap = FloatTextOverlap.Queue, gap = .2f });
            FloatTextGroupsFile.Apply(settings);
            Assert.That(FloatTextGroupsFile.IsCurrent(settings), Is.True);
            settings.floatTextGroups[0].name = "Changed";
            settings.floatTextGroups[0].overlap = FloatTextOverlap.Replace;
            settings.floatTextGroups[0].gap = 2;
            FloatTextGroupsFile.Revert(settings);
            var restored = settings.floatTextGroups[0];
            Assert.That(restored.name, Is.EqualTo("Damage"));
            Assert.That(restored.number, Is.EqualTo(17));
            Assert.That(restored.overlap, Is.EqualTo(FloatTextOverlap.Replace));
            Assert.That(restored.gap, Is.EqualTo(2f));
            File.WriteAllText(FloatTextGroupsFile.Path, "18 Elsewhere\n");
            Assert.That(FloatTextGroupsFile.RevertProblem(), Is.Null);
            FloatTextGroupsFile.Revert(settings);
            Assert.That(settings.floatTextGroups.Single().name, Is.EqualTo("Elsewhere"));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void ApplyRollbackRestoresPublishedFileAndSettingsWhenTheFileIsLocked() {
            settings.floatTextGroups.Add(new UISettings.FloatTextGroupDefinition { name = "Damage", number = 17 });
            FloatTextGroupsFile.Apply(settings);
            var previous = File.ReadAllBytes(FloatTextGroupsFile.Path);
            // Only the additionalfile is published; no local receipt is required.
            settings.floatTextGroups[0].name = "Changed";
            using (File.Open(FloatTextGroupsFile.Path, FileMode.Open, FileAccess.Read, FileShare.Read))
                Assert.Throws<IOException>(() => FloatTextGroupsFile.Apply(settings));
            Assert.That(File.ReadAllBytes(FloatTextGroupsFile.Path), Is.EqualTo(previous));
            Assert.That(settings.floatTextGroups[0].name, Is.EqualTo("Changed"));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void AddGroupPersistsIntentAndRestoresSelectionByNumberAfterSimulatedReload() {
            var style = ScriptableObject.CreateInstance<FloatTextStyleAsset>();
            AssetDatabase.CreateAsset(style, StylePath);
            using (var serialized = new SerializedObject(style)) {
                using var propertyHandle1 = serialized.FindProperty(nameof(FloatTextStyleAsset.style) + "." + nameof(FloatTextStyle.group));
                var targets = FloatTextGroupPicker.Capture(propertyHandle1);
                FloatTextGroupPicker.AddAndApply("Damage", targets);
            }
            var number = settings.floatTextGroups.Single().number;
            Assert.That((int)style.style.group, Is.Zero, "Assignment waits for the generated enum.");
            Assert.That(File.ReadAllText(FloatTextGroupsFile.Path), Is.EqualTo($"{number} Damage\n"));
            var intent = SessionState.GetString(FloatTextGroupPicker.PendingKey, "");
            Assert.That(JsonUtility.FromJson<FloatTextGroupPicker.Pending>(intent).Number, Is.EqualTo(number));
            AssetDatabase.ImportAsset(StylePath, ImportAssetOptions.ForceUpdate);
            Assert.That(FloatTextGroupPicker.RestorePending(requireCompiled: false), Is.True);
            var reloaded = AssetDatabase.LoadAssetAtPath<FloatTextStyleAsset>(StylePath);
            Assert.That((int)reloaded.style.group, Is.EqualTo(number));
            Assert.That(SessionState.GetString(FloatTextGroupPicker.PendingKey, ""), Is.Empty);
            Assert.That(FloatTextGroupPicker.RestorePending(requireCompiled: false), Is.False);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void PendingSelectionDoesNotOverwriteAStyleEditedDuringCompilation() {
            var style = ScriptableObject.CreateInstance<FloatTextStyleAsset>();
            AssetDatabase.CreateAsset(style, StylePath);
            using (var serialized = new SerializedObject(style)) {
                using var property = serialized.FindProperty(nameof(FloatTextStyleAsset.style) + "." + nameof(FloatTextStyle.group));
                FloatTextGroupPicker.AddAndApply("Damage", FloatTextGroupPicker.Capture(property));
            }
            style.style.fontSize = 88;
            EditorUtility.SetDirty(style);
            FloatTextGroupPicker.RestorePending(requireCompiled: false);
            Assert.That((int)style.style.group, Is.Zero);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void AddGroupRejectsDuplicateNamesWithoutChangingPublishedFiles() {
            FloatTextGroupPicker.AddAndApply("Damage", new List<FloatTextGroupPicker.Target>());
            var original = File.ReadAllBytes(FloatTextGroupsFile.Path);
            Assert.Throws<ArgumentException>(() => FloatTextGroupPicker.AddAndApply("Damage", new List<FloatTextGroupPicker.Target>()));
            Assert.That(settings.floatTextGroups.Count, Is.EqualTo(1));
            Assert.That(File.ReadAllBytes(FloatTextGroupsFile.Path), Is.EqualTo(original));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void AddGroupCreatesMissingUISettingsWithoutLeavingTheField() {
            AssetDatabase.DeleteAsset(UISettingsProvider.AssetPath);
            FloatTextGroupPicker.AddAndApply("CreatedHere", new List<FloatTextGroupPicker.Target>());
            settings = UISettingsProvider.Find();
            Assert.That(settings, Is.Not.Null);
            Assert.That(settings.floatTextGroups.Single().name, Is.EqualTo("CreatedHere"));
            Assert.That(FloatTextGroupsFile.IsCurrent(settings), Is.True);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void SettingsProviderIncludesFloatTextSearchKeyword() {
            Assert.That(UISettingsProvider.Create().keywords, Does.Contain("FloatText"));
        }
    }
}