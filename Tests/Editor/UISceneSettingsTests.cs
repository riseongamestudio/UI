using System;
using System.Collections;
using System.Linq;
using NUnit.Framework;
using RiseOn.UI.Editor;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using RiseOn.Core.Editor.SearchWindow;

namespace RiseOn.UI.Editor.Tests {
    public sealed class UISceneSettingsTests {
        private UISettings settings;

        [SetUp]
        public void SetUp() { settings = ScriptableObject.CreateInstance<UISettings>(); }

        [TearDown]
        public void TearDown() {
            if (pickerFolder != null) AssetDatabase.DeleteAsset(pickerFolder);
            if (settings != null && !EditorUtility.IsPersistent(settings)) UnityEngine.Object.DestroyImmediate(settings);
            pickerFolder = null;
        }

        private string pickerFolder;

        private void PersistPickerOwner() {
            if (UISettingsProvider.Find(true) != null) Assert.Ignore("Picker tests require a project without another active UI settings asset.");
            pickerFolder = "Assets/UIPicker_" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", System.IO.Path.GetFileName(pickerFolder));
            AssetDatabase.CreateAsset(settings, pickerFolder + "/" + UISettings.ResourceName + ".asset");
            Assert.That(UISettingsProvider.Find(true), Is.SameAs(settings));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        // The lower bound is the stable release. Its prereleases sort below 4.0.0.
        [TestCase("4.0.0", true)]

        [TestCase("4.0.1", true)]

        [TestCase("4.1.0-preview.1", true)]

        [TestCase("4.0.0-preview.1", false)]

        [TestCase("3.9.9", false)]

        [TestCase("5.0.0", false)]

        [TestCase("4.0.0-preview", false)]
        [TestCase("1.9.9", false)]
        [TestCase("garbage", false)]
        public void SceneVersionRangeMatchesTheAssemblyGate(string version, bool expected) {
            Assert.That(UISceneSettings.Supports(version), Is.EqualTo(expected));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void DuplicateScenesBlockBuildWithoutChangingTheRows() {
            if (!UISceneSettings.Available) Assert.Ignore("The optional Scene pack is absent.");
            var guid = Guid.NewGuid().ToString("N");
            settings.scenePreloads.Add(new UISettings.ScenePreload { sceneGuid = guid });
            settings.scenePreloads.Add(new UISettings.ScenePreload { sceneGuid = guid });
            var before = JsonUtility.ToJson(settings);
            var issues = UISceneSettings.Issues(settings).ToArray();
            Assert.That(issues.Count(issue => issue.Message.Contains("Duplicate")), Is.EqualTo(1));
            Assert.That(issues.Single(issue => issue.Message.Contains("Duplicate")).Blocking, Is.True);
            Assert.Throws<BuildFailedException>(() => UIBuildCheck.Validate(issues, BuildTarget.Android));
            Assert.That(JsonUtility.ToJson(settings), Is.EqualTo(before));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void MissingBuildSceneHasTheSameBlockingLevelAsSceneOverrides() {
            if (!UISceneSettings.Available) Assert.Ignore("The optional Scene pack is absent.");
            settings.scenePreloads.Add(new UISettings.ScenePreload { sceneGuid = Guid.NewGuid().ToString("N") });
            var issue = UISceneSettings.Issues(settings).Single();
            Assert.That(issue.Message, Does.Contain("missing or disabled scene"));
            Assert.That(issue.Blocking, Is.True);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void MissingGroupStaysVisibleUntilTheExplicitRemoveFixAndUndoRestoresIt() {
            if (!UISceneSettings.Available) Assert.Ignore("The optional Scene pack is absent.");
            var row = new UISettings.ScenePreload { sceneGuid = Guid.NewGuid().ToString("N"), groups = new() { (UIGroup)773 } };
            settings.scenePreloads.Add(row);
            var before = JsonUtility.ToJson(settings);
            var issue = UISceneSettings.Issues(settings).Single(value => value.Message.Contains("missing UI group"));
            Assert.That(issue.Blocking, Is.True);
            Assert.That(JsonUtility.ToJson(settings), Is.EqualTo(before));
            issue.Fix();
            Assert.That(settings.scenePreloads[0].groups, Is.Empty);
            Undo.PerformUndo();
            Assert.That(settings.scenePreloads[0].groups, Is.EqualTo(new[] { (UIGroup)773 }));
            Undo.ClearAll();
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void UninstalledSceneLeavesSavedRowsUntouchedAndDoesNotBlockBuild() {
            if (UISceneSettings.Available) Assert.Ignore("This case runs in the UI-only sandbox.");
            settings.scenePreloads.Add(new UISettings.ScenePreload { sceneGuid = "saved", groups = new() { (UIGroup)773 } });
            var before = JsonUtility.ToJson(settings);
            Assert.That(UISceneSettings.Issues(settings), Is.Empty);
            Assert.That(JsonUtility.ToJson(settings), Is.EqualTo(before));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void MissingGroupFixUsesItsDisplayedRowAndRejectsAReplacement() {
            if (!UISceneSettings.Available) Assert.Ignore("The optional Scene pack is absent.");
            var guid = Guid.NewGuid().ToString("N");
            settings.scenePreloads.Add(new UISettings.ScenePreload { sceneGuid = guid, groups = new() { (UIGroup)773 } });
            settings.scenePreloads.Add(new UISettings.ScenePreload { sceneGuid = guid, groups = new() { (UIGroup)773 } });
            var issues = UISceneSettings.Issues(settings).Where(value => value.Message.Contains("missing UI group")).ToArray();
            issues[0].Fix();
            Assert.That(settings.scenePreloads[0].groups, Is.Empty);
            Assert.That(settings.scenePreloads[1].groups, Is.EqualTo(new[] { (UIGroup)773 }));
            settings.scenePreloads[1] = new UISettings.ScenePreload { sceneGuid = guid, groups = new() { (UIGroup)773 } };
            issues[1].Fix();
            Assert.That(settings.scenePreloads[1].groups, Is.EqualTo(new[] { (UIGroup)773 }));
            Undo.ClearAll();
        }

        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator SceneDrawerSelectionChangesTheSettingsAndSupportsUndo() {
            RiseOn.UI.Tests.UITestLane.RequireGraphics();
            if (!UISceneSettings.Available) Assert.Ignore("The optional Scene pack is absent.");
            var scene = EditorBuildSettings.globalScenes.FirstOrDefault(item => item.enabled && !string.IsNullOrEmpty(AssetDatabase.AssetPathToGUID(item.path)));
            if (scene == null) Assert.Ignore("The Scene GUI acceptance fixture requires an enabled build scene.");
            PersistPickerOwner();
            var original = AssetDatabase.AssetPathToGUID(scene.path);
            settings.scenePreloads.Add(new UISettings.ScenePreload { sceneGuid = original });
            SessionState.SetBool(UISceneSettings.Key, true);
            var window = ScriptableObject.CreateInstance<UISettingsDrawProbe>();
            window.settings = settings;
            EditorWindow popup = null;
            var priorNativePickers = NativeScenePickers();
            try {
                window.position = new Rect(40, 40, 700, 1000);
                window.Show();
                yield return UISettingsDrawProbe.EditorUpdate();
                window.Draw();
                Assert.That(NativeScenePickers(), Is.EqualTo(priorNativePickers),
                    "Drawing the UI scene row must not instantiate Scene's inventory-enumerating property drawer.");
                Assert.That(window.controls["Preload scene: 0"].Rect.yMax, Is.LessThan(window.position.height - window.contentOffset.y), "The Scene field must be inside the test window before clicking it.");
                var previousWindows = Resources.FindObjectsOfTypeAll<EditorWindow>().Select(item => item.GetEntityId()).ToHashSet();
                popup = window.OpenPopup("ChoiceSearchWindow", "Preload scene: 0", static rect => new Vector2(rect.xMax - 15, rect.center.y));
                ListView list;
                do {
                    Assert.That(popup != null, Is.True, "The real Scene drawer must keep its choice window open.");
                    // Core renders drop-down rows in a separate window from its search controls.
                    list = Resources.FindObjectsOfTypeAll<EditorWindow>().Where(item => !previousWindows.Contains(item.GetEntityId()))
                        .Select(item => item.rootVisualElement.Q<ListView>()).FirstOrDefault(value => value?.itemsSource?.Count > 0);
                    if (list?.itemsSource?.Count > 0) break;
                    yield return UISettingsDrawProbe.EditorUpdate();
                } while (true);
                var index = Enumerable.Range(0, list.itemsSource.Count).Single(at => list.itemsSource[at] is SearchNode node && node.Label is "None");
                VisualElement row;
                do {
                    row = list.Query<VisualElement>(className: "search-window__row").ToList().SingleOrDefault(value => value.userData is int at && at == index);
                    if (row != null && row.worldBound.height > 0) break;
                    yield return UISettingsDrawProbe.EditorUpdate();
                } while (true);
                // Target the public search field and key handler: direct pooled pointer events do not
                // enter the hidden Editor's UI Toolkit mouse dispatcher.
                var wanted = ((SearchNode)list.itemsSource[index]).Label;
                var search = popup.rootVisualElement.Q<UnityEditor.UIElements.ToolbarSearchField>();
                search.value = wanted;
                yield return UISettingsDrawProbe.EditorUpdate();
                using (var key = KeyDownEvent.GetPooled('\n', KeyCode.Return, EventModifiers.None)) popup.rootVisualElement.SendEvent(key);
                yield return UISettingsDrawProbe.EditorUpdate();
                Assert.That(settings.scenePreloads[0].sceneGuid, Is.Null.Or.Empty);
                Undo.PerformUndo();
                Assert.That(settings.scenePreloads[0].sceneGuid, Is.EqualTo(original));
            } finally {
                if (popup != null) popup.Close();
                window.Close();
                UISettingsProvider.ReleasePreview();
                Undo.ClearAll();
            }

            static int NativeScenePickers() {
                return Resources.FindObjectsOfTypeAll<ScriptableObject>()
                    .Count(value => value.GetType().FullName is "RiseOn.UI.Scene.Editor.UISceneSelection");
            }
        }

        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator HudPickerWritesRegisteredTypeAndNoneAndUndoRestoresBoth() {
            RiseOn.UI.Tests.UITestLane.RequireGraphics();
            if (!UISceneSettings.Available) Assert.Ignore("The optional Scene pack is absent.");
            PersistPickerOwner();
            settings.scenePreloads.Add(new UISettings.ScenePreload { sceneGuid = Guid.NewGuid().ToString("N") });
            settings.catalog.Add(new UISettings.Element {
                guid = AssetDatabase.AssetPathToGUID("Packages/com.riseon.ui/Runtime/Elements/Hud/Hud.prefab"),
                typeName = typeof(StubHud).FullName, assemblyName = typeof(StubHud).Assembly.GetName().Name
            });
            SessionState.SetBool(UISceneSettings.Key, true);
            var window = ScriptableObject.CreateInstance<UISettingsDrawProbe>();
            window.settings = settings;
            window.sceneOnly = true;
            EditorWindow popup = null;
            try {
                window.position = new Rect(40, 40, 700, 600);
                window.Show();
                yield return UISettingsDrawProbe.EditorUpdate();
                foreach (var choice in new[] { typeof(StubHud).Name, "None" }) {
                    window.Draw();
                    var previousWindows = Resources.FindObjectsOfTypeAll<EditorWindow>().Select(item => item.GetEntityId()).ToHashSet();
                    popup = window.OpenPopup("ChoiceSearchWindow", "HUD: 0", static rect => new Vector2(rect.xMax - 15, rect.center.y));
                    ListView list;
                    do {
                        Assert.That(popup != null, Is.True, "The HUD drawer must keep its choice window open while its rows load.");
                        list = Resources.FindObjectsOfTypeAll<EditorWindow>().Where(item => !previousWindows.Contains(item.GetEntityId()))
                            .Select(item => item.rootVisualElement.Q<ListView>()).FirstOrDefault(value => value?.itemsSource?.Count > 0);
                        if (list?.itemsSource?.Count > 0) break;
                        yield return UISettingsDrawProbe.EditorUpdate();
                    } while (true);
                    var index = Enumerable.Range(0, list.itemsSource.Count).Single(at => list.itemsSource[at] is SearchNode node && node.Label == choice);
                    VisualElement row;
                    do {
                        Assert.That(popup != null, Is.True, "The HUD drawer must keep its choice window open while its rows lay out.");
                        row = list.Query<VisualElement>(className: "search-window__row").ToList().SingleOrDefault(value => value.userData is int at && at == index);
                        if (row != null && row.worldBound.height > 0) break;
                        yield return UISettingsDrawProbe.EditorUpdate();
                    } while (true);
                    // Target the public search field and key handler: direct pooled pointer events do not
                    // enter the hidden Editor's UI Toolkit mouse dispatcher.
                    var wanted = ((SearchNode)list.itemsSource[index]).Label;
                    var search = popup.rootVisualElement.Q<UnityEditor.UIElements.ToolbarSearchField>();
                    search.value = wanted;
                    yield return UISettingsDrawProbe.EditorUpdate();
                    using (var key = KeyDownEvent.GetPooled('\n', KeyCode.Return, EventModifiers.None)) popup.rootVisualElement.SendEvent(key);
                    yield return UISettingsDrawProbe.EditorUpdate();
                    Assert.That(settings.scenePreloads[0].hud.Type, Is.EqualTo(choice is "None" ? null : typeof(StubHud)));
                    if (popup != null) popup.Close();
                    popup = null;
                }
                Undo.PerformUndo();
                Assert.That(settings.scenePreloads[0].hud.Type, Is.EqualTo(typeof(StubHud)));
                Undo.PerformUndo();
                Assert.That(settings.scenePreloads[0].hud.IsNull, Is.True);
            } finally {
                if (popup != null) popup.Close();
                window.Close();
                UISettingsProvider.ReleasePreview();
                Undo.ClearAll();
            }
        }

        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator SceneSectionDrawsWithoutChangingSavedMappingsAtNarrowAndWideWidths() {
            RiseOn.UI.Tests.UITestLane.RequireGraphics();
            settings.groups.Add(new UISettings.Group { number = 741, name = "Acceptance" });
            settings.scenePreloads.Add(new UISettings.ScenePreload { sceneGuid = Guid.NewGuid().ToString("N"), groups = new() { (UIGroup)741, (UIGroup)999 } });
            SessionState.SetBool(UISceneSettings.Key, true);
            var before = JsonUtility.ToJson(settings);
            var window = ScriptableObject.CreateInstance<UISettingsDrawProbe>();
            window.settings = settings;
            try {
                window.position = new Rect(40, 40, 700, 1000);
                window.Show();
                yield return UISettingsDrawProbe.EditorUpdate();
                foreach (var width in new[] { 700, 340 }) {
                    window.position = new Rect(40, 40, width, 1000);
                    window.Draw();
                    Assert.That(window.failure, Is.Null);
                    Assert.That(window.controls["Preload scene: 0"].Enabled, Is.EqualTo(UISceneSettings.Available));
                    Assert.That(window.controls.Keys.Any(label => label.Contains("Missing group: 999")), Is.True);
                    Assert.That(window.controls["HUD: 0"].Enabled, Is.EqualTo(UISceneSettings.Available));
                    Assert.That(JsonUtility.ToJson(settings), Is.EqualTo(before));
                }
            } finally { window.Close(); UISettingsProvider.ReleasePreview(); }
        }
    }
}