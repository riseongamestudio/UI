using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using RiseOn.UI.Editor;
using RiseOn.Core.Editor;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;
using UnityEngine.TestTools;

namespace RiseOn.UI.Editor.Tests {
    public sealed class ReviewPresentationTests {
        private string renameFolder;
        private RenamePreviewProbe renameWindow;
        private bool reloadLocked;

        [TearDown]
        public void RemoveRenamePreviewFixture() {
            // The Unity runner can stop an iterator after a native error without resuming its finally.
            try {
                if (renameWindow != null) renameWindow.Close();
            } finally {
                renameWindow = null;
                try {
                    if (renameFolder != null) {
                        if (AssetDatabase.IsValidFolder(renameFolder)) AssetDatabase.DeleteAsset(renameFolder);
                        Assert.That(Directory.Exists(renameFolder), Is.False, "The rename preview left script inputs behind.");
                    }
                } finally {
                    renameFolder = null;
                    if (reloadLocked) {
                        reloadLocked = false;
                        EditorApplication.UnlockReloadAssemblies();
                    }
                }
            }
        }

        [Test]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public void DuplicateGroupNumbersKeepIndependentFoldsAcrossRenameAndReorder() {
            var settings = ScriptableObject.CreateInstance<UISettings>();
            try {
                var first = new UISettings.FloatTextGroupDefinition { number = 7, name = "Alpha" };
                var second = new UISettings.FloatTextGroupDefinition { number = 7, name = "Alpha" };
                settings.floatTextGroups.Add(first);
                settings.floatTextGroups.Add(second);
                var id = settings.GetEntityId();
                var initial = FloatTextSettings.FoldKeys(settings, id);
                Assert.That(initial[0], Is.Not.EqualTo(initial[1]));
                first.name = "Beta";
                CollectionAssert.AreEqual(initial, FloatTextSettings.FoldKeys(settings, id));
                settings.floatTextGroups.Reverse();
                CollectionAssert.AreEqual(new[] { initial[1], initial[0] }, FloatTextSettings.FoldKeys(settings, id));
                second.number = 8;
                CollectionAssert.AreEqual(new[] { $"{FloatTextSettings.Key}.{id}.8", $"{FloatTextSettings.Key}.{id}.7" },
                    FloatTextSettings.FoldKeys(settings, id));
            } finally { UnityEngine.Object.DestroyImmediate(settings); }
        }

        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator QueueShowsAnAlignedGap() => RiseOn.UI.Tests.UITestLane.Gui(() => Gap(FloatTextOverlap.Queue));

        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator FreeHidesTheUnusedGap() => RiseOn.UI.Tests.UITestLane.Gui(() => Gap(FloatTextOverlap.Free));

        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator ReplaceHidesTheUnusedGap() => RiseOn.UI.Tests.UITestLane.Gui(() => Gap(FloatTextOverlap.Replace));

        private static IEnumerator Gap(FloatTextOverlap overlap) {
            var settings = ScriptableObject.CreateInstance<UISettings>();
            var window = ScriptableObject.CreateInstance<UISettingsDrawProbe>();
            var key = $"{FloatTextSettings.Key}.{settings.GetEntityId()}.78112";
            var listOpen = SessionState.GetBool(FloatTextSettings.Key, true);
            var rowOpen = SessionState.GetBool(key, false);
            try {
                settings.floatTextGroups.Add(new UISettings.FloatTextGroupDefinition { name = "Example", number = 78112, overlap = overlap, gap = .2f });
                SessionState.SetBool(FloatTextSettings.Key, true);
                SessionState.SetBool(key, true);
                window.settings = settings;
                window.position = new Rect(10000, 10000, 340, 1500);
                window.Show();
                yield return UISettingsDrawProbe.EditorUpdate();
                window.Draw();
                Assert.That(window.controls.ContainsKey("Gap"), Is.EqualTo(overlap is FloatTextOverlap.Queue));
                var arrow = window.controls["FloatText fold"].Rect;
                var title = window.controls["FloatText name"].Rect;
                Assert.That(arrow.width, Is.InRange(12f, 16f));
                Assert.That(title.xMin, Is.EqualTo(arrow.xMax).Within(1f / EditorGUIUtility.pixelsPerPoint));
                Assert.That(title.xMin, Is.LessThan(window.controls["Overlap value"].Rect.xMin));
                Assert.That(title.width, Is.GreaterThan(0));
                if (overlap is FloatTextOverlap.Queue) Assert.That(window.controls["Gap"].Rect.x, Is.EqualTo(window.controls["Overlap"].Rect.x).Within(1f / EditorGUIUtility.pixelsPerPoint));
            } finally {
                SessionState.SetBool(FloatTextSettings.Key, listOpen);
                SessionState.SetBool(key, rowOpen);
                window.Close();
                UnityEngine.Object.DestroyImmediate(settings);
            }
        }

        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator AddElementMenuHasRoomForItsChoices() => RiseOn.UI.Tests.UITestLane.Gui(() => HeaderMenu(false));

        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator AddSceneMenuHasRoomForItsChoices() => RiseOn.UI.Tests.UITestLane.Gui(() => HeaderMenu(true));

        private static IEnumerator HeaderMenu(bool scene) {
            if (scene && !UISceneSettings.Available) Assert.Ignore("Scene module is absent.");
            var folder = "Assets/UIReviewMenu_" + Guid.NewGuid().ToString("N");
            UISettings settings = null;
            UISettingsDrawProbe window = null;
            var oldScenes = EditorBuildSettings.globalScenes;
            var sceneSetup = UnityEditor.SceneManagement.EditorSceneManager.GetSceneManagerSetup();
            EditorWindow picker = null;
            var shown = false;
            var configured = false;
            const string ConfigKey = AddressableAssetSettingsDefaultObject.kDefaultConfigObjectName;
            EditorBuildSettings.TryGetConfigObject(ConfigKey, out AddressableAssetSettingsDefaultObject previous);
            try {
                if (!scene && !AddressableAssetSettingsDefaultObject.SettingsExists) {
                    // Add element requires a resource configuration. Keep the empty-project
                    // fixture independent of the user's default settings and registration.
                    AssetDatabase.CreateFolder("Assets", Path.GetFileName(folder));
                    var config = AddressableAssetSettings.Create(folder + "/Addressables", "MenuSettings", true, true);
                    var wrapper = ScriptableObject.CreateInstance<AddressableAssetSettingsDefaultObject>();
                    AssetDatabase.CreateAsset(wrapper, folder + "/DefaultObject.asset");
                    EditorBuildSettings.AddConfigObject(ConfigKey, wrapper, true);
                    configured = true;
                    AddressableAssetSettingsDefaultObject.Settings = config;
                    UISettingsValidation.Invalidate();
                }
                if (scene) {
                    Assert.That(AssetDatabase.IsValidFolder(folder), Is.False);
                    AssetDatabase.CreateFolder("Assets", Path.GetFileName(folder));
                    var created = UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Single);
                    UnityEditor.SceneManagement.EditorSceneManager.SaveScene(created, folder + "/Destination.unity");
                    EditorBuildSettings.globalScenes = new[] { new EditorBuildSettingsScene(folder + "/Destination.unity", true) };
                }
                settings = ScriptableObject.CreateInstance<UISettings>();
                window = ScriptableObject.CreateInstance<UISettingsDrawProbe>();
                window.settings = settings;
                window.position = new Rect(10000, 10000, 340, 1000);
                window.Show(); shown = true;
                yield return UISettingsDrawProbe.EditorUpdate();
                picker = window.OpenPopup("ChoiceSearchWindow", scene ? "Scene" : "Add element",
                    scene ? rect => new Vector2(rect.xMax - 15, rect.center.y) : null);
                yield return UISettingsDrawProbe.EditorUpdate();
                Assert.That(picker.position.width, Is.GreaterThanOrEqualTo(250f - 1f / EditorGUIUtility.pixelsPerPoint), "A header icon must not constrain its menu to icon width.");
            } finally {
                if (picker != null) picker.Close();
                if (window != null) { if (shown) window.Close(); else UnityEngine.Object.DestroyImmediate(window); }
                EditorBuildSettings.globalScenes = oldScenes;
                if (scene) {
                    if (sceneSetup.Any(item => item.isLoaded && item.isActive && !string.IsNullOrEmpty(item.path))) UnityEditor.SceneManagement.EditorSceneManager.RestoreSceneManagerSetup(sceneSetup);
                    else UnityEditor.SceneManagement.EditorSceneManager.NewScene(UnityEditor.SceneManagement.NewSceneSetup.EmptyScene, UnityEditor.SceneManagement.NewSceneMode.Single);
                }
                if (configured) {
                    AddressableAssetSettingsDefaultObject.Settings = null;
                    EditorBuildSettings.RemoveConfigObject(ConfigKey);
                    if (previous != null) EditorBuildSettings.AddConfigObject(ConfigKey, previous, true);
                    UISettingsValidation.Invalidate();
                }
                if (AssetDatabase.IsValidFolder(folder)) AssetDatabase.DeleteAsset(folder);
                UnityEngine.Object.DestroyImmediate(settings);
            }
        }

        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator LargeRenamePreviewKeepsItsActionVisible() {
            RiseOn.UI.Tests.UITestLane.RequireGraphics();
            var folder = "Assets/UIRenamePreview_" + Guid.NewGuid().ToString("N");
            var window = renameWindow = ScriptableObject.CreateInstance<RenamePreviewProbe>();
            EditorApplication.LockReloadAssemblies();
            reloadLocked = true;
            try {
                renameFolder = folder;
                Assert.That(AssetDatabase.CreateFolder("Assets", Path.GetFileName(folder)), Is.Not.Empty);
                File.WriteAllText(folder + "/Preview.asmdef", "{\"name\":\"UIRenamePreviewFixture\",\"references\":[\"RiseOn.UI.Editor.Tests\"],\"includePlatforms\":[\"Editor\"],\"optionalUnityReferences\":[\"TestAssemblies\"]}");
                for (var index = 0; index < 40; ++index)
                    File.WriteAllText(folder + "/Consumer" + index + ".cs", "using RiseOn.UI.Editor.Tests; internal class Consumer" + index + " { const GroupPreviewFixture Value = GroupPreviewFixture.Original; }");
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                window.plan = CodeRename.Preview(typeof(GroupPreviewFixture), new[] { ("Original", "Renamed") });
                Assert.That(window.plan.Paths.Count, Is.GreaterThanOrEqualTo(40));
                var preview = UIRefactorPreview.Prepare(window.plan);
                Assert.That(UIRefactorPreview.Prepare(window.plan), Is.SameAs(preview));
                var visible = new HashSet<string>();
                UISettingsProvider.Drawn += Observe;
                try {
                    window.position = new Rect(60, 60, 340, 340);
                    window.ShowUtility();
                    window.Focus();
                    if (window.repaints is 0)
                        yield return UISettingsDrawProbe.RepaintWindow(window, () => window.repaints);
                } finally { UISettingsProvider.Drawn -= Observe; }
                Assert.That(visible, Is.Not.Empty);
                Assert.That(visible.Count, Is.LessThanOrEqualTo(14));
                Assert.That(window.action.height, Is.GreaterThan(0));
                Assert.That(window.action.yMax, Is.LessThanOrEqualTo(window.position.height));

                void Observe(string label, Rect _, bool enabled) {
                    if (!window.drawing || !label.EndsWith(" references", StringComparison.Ordinal)) return;
                    visible.Add(label);
                    Assert.That(window.plan.Paths.Any(path => label == path + ": " + window.plan.ReferenceCounts[path] + " references"), Is.True);
                }
            } finally { RemoveRenamePreviewFixture(); }
        }

        private sealed class RenamePreviewProbe : EditorWindow {
            internal CodeRename.Plan plan;
            private bool measured;
            private Vector2 scroll;
            internal Rect action;
            internal int repaints;
            internal bool drawing;
            private void OnGUI() {
                drawing = true;
                try {
                    if (!measured) { UIRefactorPreview.Prepare(plan).MeasureWidth(); measured = true; }
                    UISettingsProvider.DrawRefactorPreview(plan, ref scroll);
                    GUILayout.Button("Refactor");
                    if (Event.current.type is EventType.Repaint) {
                        action = GUILayoutUtility.GetLastRect();
                        repaints++;
                    }
                } finally { drawing = false; }
            }
        }

        private static string Source(string path) {
            return File.ReadAllText(Path.Combine(PackageRoot(), path)).Replace("\r\n", "\n");

            static string PackageRoot() {
                return UnityEditor.PackageManager.PackageInfo.FindForPackageName("com.riseon.ui").resolvedPath;
            }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void PackageInspectorsHideTheTechnicalScriptField() {
            var types = typeof(UISdk).Assembly.GetTypes().Where(type => !type.IsAbstract
                && (typeof(MonoBehaviour).IsAssignableFrom(type) || typeof(ScriptableObject).IsAssignableFrom(type)));
            foreach (var type in types) Assert.That(Attribute.IsDefined(type, typeof(Sirenix.OdinInspector.HideMonoScriptAttribute), true), Is.True, type.FullName);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void OverlapUsesThePackageChoicePicker() {
            Assert.That(Source("Editor/FloatTextSettings.cs"), Does.Not.Contain("EnumPopup"));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void SampleBackIsOfferedOnlyOnTheResultPopup() {
            var page = Source("Samples~/GettingStarted/Prefabs/DemoPage.prefab");
            var popup = Source("Samples~/GettingStarted/Prefabs/ResultPopup.prefab");
            Assert.That(page, Does.Contain(nameof(OpenPanelButton)).And.Not.Contain(nameof(BackButton)));
            Assert.That(popup, Does.Contain(nameof(BackButton)).And.Contain("m_MethodName: Back"));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void ResultFrameAndButtonsLiveInsideSafeArea() {
            var blocks = Regex.Split(Source("Samples~/GettingStarted/Prefabs/ResultPopup.prefab"), @"(?m)^--- !u!");
            var safeObject = blocks.Single(block => block.StartsWith("1 &") && block.Contains("  m_Name: SafeArea\n"));
            var safeId = Regex.Match(safeObject, @"component: \{fileID: (\d+)\}").Groups[1].Value;
            var frameObject = blocks.Single(block => block.StartsWith("1 &") && block.Contains("  m_Name: Content\n"));
            var frameId = Regex.Match(frameObject, @"component: \{fileID: (\d+)\}").Groups[1].Value;
            var frame = blocks.Single(block => block.StartsWith("224 &" + frameId + "\n"));
            Assert.That(frame, Does.Contain("m_Father: {fileID: " + safeId + "}"));
            var safe = blocks.Single(block => block.StartsWith("224 &" + safeId + "\n"));
            Assert.That(safe, Does.Contain("- {fileID: " + frameId + "}"));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void ResultCloseHasAVisibleLabelAndTheHeadingHasRoom() {
            var text = Source("Samples~/GettingStarted/Prefabs/ResultPopup.prefab");
            Assert.That(text, Does.Contain("m_Text: Close"));
            var heading = Regex.Split(text, @"(?m)^--- !u!").Single(block => block.StartsWith("224 &") && block.Contains("m_GameObject: {fileID: 6922001195127727254}"));
            Assert.That(heading, Does.Not.Contain("m_SizeDelta: {x: 0, y: 0}"));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void RootLayerImplementationTypesAreInternal() {
            Assert.That(typeof(ToastLayer).IsPublic, Is.False);
            Assert.That(typeof(BusyIndicatorLayer).IsPublic, Is.False);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void PanelPickersOnlyOfferComponentsInEverySelectedHierarchy() {
            var first = new GameObject("First", typeof(RectTransform));
            var second = new GameObject("Second", typeof(RectTransform));
            var child = new GameObject("Child", typeof(RectTransform), typeof(CanvasGroup));
            child.transform.SetParent(first.transform, false);
            try {
                Assert.That(PanelMemberDrawer<CanvasGroup>.Choices(new[] { first.transform }).Count(), Is.EqualTo(2));
                Assert.That(PanelMemberDrawer<RectTransform>.Choices(new[] { first.transform }).Count(), Is.EqualTo(3));
                Assert.That(PanelMemberDrawer<CanvasGroup>.Choices(new[] { first.transform, second.transform }).Count(), Is.EqualTo(1));
                Assert.That(Source("Editor/PanelMembers.cs"), Does.Contain("ChoiceSearchWindow.Open").And.Contain("ChoiceFieldUtility.Enum").And.Not.Contain("EditorGUI.ObjectField"));
            } finally {
                UnityEngine.Object.DestroyImmediate(first);
                UnityEngine.Object.DestroyImmediate(second);
            }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void EditorPanelMembersHaveCompilerCheckedNames() {
            Assert.That(Source("Editor/PanelMembers.cs"), Does.Not.Contain("\"backdrop\"").And.Not.Contain("\"content\""));
            Assert.That(Source("Editor/UITransitionAssets.cs"), Does.Not.Contain("FindProperty(\"transition\")"));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void StateHelpersBelongToTheirOnlyOperation() {
            Assert.That(Source("Runtime/FloatText/FloatTextService.cs"), Does.Not.Contain("private static void Advance("));
            Assert.That(Source("Runtime/UIOwnedElements.cs"), Does.Not.Contain("private void OrderWidgets("));
        }
    }
}