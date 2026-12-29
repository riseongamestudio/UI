using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using RiseOn.UI.Editor;
using RiseOn.Core.Editor;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UIElements;
using Object = UnityEngine.Object;

namespace RiseOn.UI.Editor.Tests {
    public sealed class UIPageLifetimeTests {
        private string folder;
        private string previousPath;
        private UISettings settings;
        private UISettingsDrawProbe pageWindow;
        private readonly System.Collections.Generic.List<(string Path, bool HadMeta)> createdFolders = new();
        private System.Collections.Generic.Dictionary<string, byte[]> previousAddressablesBytes;

        // Resolver-only cases must not create a window, including during SetUp or TearDown.
        private UISettingsDrawProbe window {
            get {
                if (!ReferenceEquals(pageWindow, null)) return pageWindow;
                pageWindow = ScriptableObject.CreateInstance<UISettingsDrawProbe>();
                pageWindow.settings = settings;
                pageWindow.provider = UISettingsProvider.Create();
                pageWindow.provider.OnActivate("", pageWindow.rootVisualElement);
                pageWindow.empty = true;
                pageWindow.position = new Rect(10000, 10000, 1000, 1800);
                pageWindow.Show();
                return pageWindow;
            }
        }

        [SetUp]
        public void SetUp() {
            // Native Undo invalidates Addressables caches even when the test edits only a root prefab.
            _ = AddressableAssetSettingsDefaultObject.Settings;
            previousAddressablesBytes = Resources.FindObjectsOfTypeAll<AddressableAssetSettings>()
                .Select(AssetDatabase.GetAssetPath).Where(File.Exists).Distinct().ToDictionary(path => path, File.ReadAllBytes);
            UISettingsProvider.ReleasePreview();
            folder = "Assets/UIPageTests_" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(folder));
            var previous = UISettingsProvider.Find();
            previousPath = previous != null ? AssetDatabase.GetAssetPath(previous) : null;
            if (previousPath != null) Assert.That(AssetDatabase.MoveAsset(previousPath, folder + "/Previous.asset"), Is.Empty);
            createdFolders.Clear();
            for (var path = Path.GetDirectoryName(UISettingsProvider.AssetPath); !Directory.Exists(path); path = Path.GetDirectoryName(path)) {
                createdFolders.Add((path, File.Exists(path + ".meta")));
            }
            Directory.CreateDirectory(Path.GetDirectoryName(UISettingsProvider.AssetPath));
            AssetDatabase.Refresh();
            settings = ScriptableObject.CreateInstance<UISettings>();
            settings.customRootView = UIRootRules.CreateVariant(folder + "/Root.prefab");
            AssetDatabase.CreateAsset(settings, UISettingsProvider.AssetPath);
            SessionState.SetBool(UISettingsProvider.RootKey, true);
            SessionState.SetBool("RiseOn.UI.Input", true);
            SessionState.SetBool(UISettingsProvider.GroupsKey, true);
        }

        [TearDown]
        public void TearDown() {
            EditorGUIUtility.editingTextField = false;
            if (pageWindow?.provider is { } provider) UISettingsValidation.Deactivate(provider);
            pageWindow?.Close();
            pageWindow = null;
            UISettingsProvider.ReleasePreview();
            Undo.ClearAll();
            if (settings != null) AssetDatabase.DeleteAsset(UISettingsProvider.AssetPath);
            if (previousPath != null && File.Exists(folder + "/Previous.asset")) Assert.That(AssetDatabase.MoveAsset(folder + "/Previous.asset", previousPath), Is.Empty);
            if (folder != null) AssetDatabase.DeleteAsset(folder);
            // Only remove empty folders owned by this setup; preserve pre-existing folders and metas.
            foreach (var item in createdFolders) {
                if (!Directory.Exists(item.Path) || Directory.EnumerateFileSystemEntries(item.Path).Any()) continue;
                Directory.Delete(item.Path);
                if (!item.HadMeta) File.Delete(item.Path + ".meta");
            }
            createdFolders.Clear();
            AssetDatabase.Refresh();
            foreach (var pair in previousAddressablesBytes ?? new()) {
                var asset = AssetDatabase.LoadAssetAtPath<AddressableAssetSettings>(pair.Key);
                if (File.Exists(pair.Key) && File.ReadAllBytes(pair.Key).SequenceEqual(pair.Value) && (asset == null || !EditorUtility.IsDirty(asset))) continue;
                File.WriteAllBytes(pair.Key, pair.Value);
                AssetDatabase.ImportAsset(pair.Key, ImportAssetOptions.ForceUpdate);
                Assert.That(File.ReadAllBytes(pair.Key), Is.EqualTo(pair.Value), "Preserve pre-existing Addressables configuration through native Undo and SaveAssets.");
            }
            SessionState.SetBool(UISettingsProvider.RootKey, true);
            SessionState.SetBool("RiseOn.UI.Input", true);
        }

        private void Draw() {
            window.Draw();
        }

        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator DeletedSettingsReleasesTheInputSessionBeforeDraw() {
            RiseOn.UI.Tests.UITestLane.RequireGraphics();
            yield return UISettingsDrawProbe.EditorUpdate();
            Draw();
            Assert.That(UISettingsProvider.InputSettings, Is.Not.Null);
            Assert.That(UISettingsProvider.ObservingInput, Is.True);
            EditorGUIUtility.editingTextField = true;
            window.paused = true;
            Assert.That(AssetDatabase.DeleteAsset(UISettingsProvider.AssetPath), Is.True);
            yield return UISettingsDrawProbe.EditorUpdate();
            // The event/update boundary must release even before another page draw.
            Assert.That(UISettingsProvider.InputSettings, Is.Null);
            Assert.That(UISettingsProvider.ObservingInput, Is.False);
            EditorGUIUtility.editingTextField = false;
            window.paused = false;
            Draw();
            Assert.That(UISettingsProvider.Issues(null).Single().Message, Does.Contain("missing"));
        }

        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator DeactivateCommitsRealDelayedSettingsTextWithRootNeverOpened() {
            RiseOn.UI.Tests.UITestLane.RequireGraphics();
            SessionState.SetBool(UISettingsProvider.RootKey, false);
            SessionState.SetBool("RiseOn.UI.Input", false);
            settings.groups.Add(new UISettings.Group { name = "Before", number = 8176 });
            EditorUtility.SetDirty(settings);
            Draw();
            Assert.That(window.controls.ContainsKey("Back"), Is.False);
            window.Click("0 elements", static rect => new Vector2(rect.x - 60, rect.center.y));
            SendKey(window, KeyCode.A, 'a', EventModifiers.Control);
            foreach (var c in "Changed") SendKey(window, KeyCode.None, c);
            Assert.That(EditorGUIUtility.editingTextField, Is.True);
            Assert.That(settings.groups.Single().name, Is.EqualTo("Before"));
            // A genuine pack callback also leaves a DeferredSave request pending during that edit.
            Undo.RecordObject(settings, "Pending page edit");
            settings.resourceGroupGuid = "pending-close";
            EditorUtility.SetDirty(settings);
            DeferredSave.Request(settings);
            Assert.That(EditorUtility.IsDirty(settings), Is.True);
            window.provider.OnDeactivate();
            window.Close();
            Assert.That(settings.groups.Single().name, Is.EqualTo("Changed"));
            Assert.That(File.ReadAllText(UISettingsProvider.AssetPath), Does.Contain("Changed").And.Contain("pending-close"));
            Assert.That(EditorUtility.IsDirty(settings), Is.False);
            Assert.That(UISettingsProvider.InputSettings, Is.Null);
            Assert.That(UISettingsProvider.ObservingInput, Is.False);
            yield break;
        }

        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator DeactivateCommitsDelayedToolkitSettingsText() {
            RiseOn.UI.Tests.UITestLane.RequireGraphics();
            SessionState.SetBool(UISettingsProvider.RootKey, false);
            SessionState.SetBool("RiseOn.UI.Input", false);
            settings.groups.Add(new UISettings.Group { name = "Before", number = 8176 });
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssetIfDirty(settings);
            yield return UISettingsDrawProbe.EditorUpdate();
            Draw();
            window.Close();
            var toolkit = ScriptableObject.CreateInstance<UISettingsTextProbe>();
            toolkit.position = new Rect(10000, 10000, 500, 150);
            toolkit.Show();
            toolkit.Bind(settings);
            try {
                yield return UISettingsDrawProbe.EditorUpdate();
                toolkit.Focus();
                toolkit.Field.Focus();
                Assert.That(toolkit.Field.Contains(toolkit.rootVisualElement.panel.focusController.focusedElement as VisualElement)
                    || toolkit.rootVisualElement.panel.focusController.focusedElement == toolkit.Field, Is.True);
                toolkit.Field.SelectAll();
                foreach (var c in "Toolkit") {
                    using var key = KeyDownEvent.GetPooled(new Event { type = EventType.KeyDown, character = c });
                    ((VisualElement)toolkit.rootVisualElement.panel.focusController.focusedElement).SendEvent(key);
                }
                Assert.That(toolkit.Field.text, Is.EqualTo("Toolkit"));
                Assert.That(settings.groups.Single().name, Is.EqualTo("Before"));
                window.provider.OnDeactivate();
                Assert.That(settings.groups.Single().name, Is.EqualTo("Toolkit"));
                Assert.That(File.ReadAllText(UISettingsProvider.AssetPath), Does.Contain("Toolkit"));
                Assert.That(EditorUtility.IsDirty(settings), Is.False);
            } finally { toolkit.Close(); }
        }

        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator MissingRootKeepsInputIdentityAndBindingPopupAcrossDraws() {
            RiseOn.UI.Tests.UITestLane.RequireGraphics();
            Draw();
            var input = UISettingsProvider.InputSettings;
            Assert.That(input, Is.Not.Null);
            Assert.That(AssetDatabase.DeleteAsset(folder + "/Root.prefab"), Is.True);
            Draw();
            Assert.That(UIRootRules.Missing(settings), Is.True);
            Assert.That(UISettingsProvider.InputSettings, Is.SameAs(input), "Losing Root must leave the independent Input session alive.");
            var popup = window.OpenPopup("PropertiesViewPopup", "Back", static rect => new Vector2(rect.x + 90, rect.yMax - 10), 2);
            try {
                popup.position = new Rect(10000, 10000, 400, 400);
                // Exercise repeated real draws without yielding ownership of a native popup to the OS.
                for (var gesture = 0; gesture < 8; gesture++) {
                    Draw();
                    Assert.That(UISettingsProvider.InputSettings, Is.SameAs(input));
                    popup.SendEvent(new Event { type = EventType.Layout });
                    popup.SendEvent(new Event { type = EventType.Repaint });
                }
                // The popup's Path field edits the same binding through the original serialized property.
                popup.Focus();
                var togglePoint = new Vector2(popup.position.width - 16, 30);
                UISettingsDrawProbe.ClickWindow(popup, togglePoint);
                popup.SendEvent(new Event { type = EventType.Layout });
                popup.SendEvent(new Event { type = EventType.Repaint });
                var editPoint = new Vector2(230, 30);
                UISettingsDrawProbe.ClickWindow(popup, editPoint);
                Assert.That(EditorGUIUtility.editingTextField, Is.True, "The real popup Path field must receive focus.");
                SendKey(popup, KeyCode.A, 'a', EventModifiers.Control);
                foreach (var c in "<Keyboard>/escape") SendKey(popup, KeyCode.None, c);
                SendKey(popup, KeyCode.Return, '\n');
                Draw();
                Assert.That(settings.backAction.bindings[0].path, Is.EqualTo("<Keyboard>/escape"));
                Assert.That(UISettingsProvider.InputSettings, Is.SameAs(input));
                LogAssert.NoUnexpectedReceived();
            } finally { if (popup != null) popup.Close(); }
            yield break;
        }

        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator RowsAndCallbacksDoNotRetainSettingsOrGroups([Values(false, true)] bool close) {
            RiseOn.UI.Tests.UITestLane.RequireGraphics();
            settings.groups.Add(new UISettings.Group { name = "Lifetime", number = 8176 });
            settings.floatTextGroups.Add(new UISettings.FloatTextGroupDefinition { name = "FloatingLifetime", number = 8177 });
            SessionState.SetBool(FloatTextSettings.Key, true);
            SessionState.SetBool(UISettingsProvider.ElementsKey, true);
            Draw();
            Assert.That(window.controls.ContainsKey("0 elements"), Is.True, "Exercise group and member rows before release.");
            var references = ForgetSettings(this, close);
            // Drain editor callbacks and finalizers, then collect objects they released.
            yield return UISettingsDrawProbe.EditorUpdate();
            Draw();
            GC.Collect(); GC.WaitForPendingFinalizers();
            yield return UISettingsDrawProbe.EditorUpdate();
            GC.Collect();
            Assert.That(UISettingsProvider.InputSettings, Is.Null);
            foreach (var reference in references) Assert.That(reference.IsAlive, Is.False, "Rows, fade keys, and callbacks must not keep settings or its groups alive.");

            [MethodImpl(MethodImplOptions.NoInlining)]
            static WeakReference[] ForgetSettings(UIPageLifetimeTests fixture, bool close) {
                var references = new[] { new WeakReference(fixture.settings), new WeakReference(fixture.settings.groups[0]), new WeakReference(fixture.settings.floatTextGroups[0]) };
                if (close) fixture.window.provider.OnDeactivate();
                Assert.That(AssetDatabase.DeleteAsset(UISettingsProvider.AssetPath), Is.True);
                fixture.window.settings = null;
                fixture.settings = null;
                Undo.ClearAll();
                return references;
            }
        }

        private static void SendKey(EditorWindow target, KeyCode key, char character, EventModifiers modifiers = EventModifiers.None) {
            target.SendEvent(new Event { type = EventType.KeyDown, keyCode = key, character = character, modifiers = modifiers });
            target.SendEvent(new Event { type = EventType.KeyUp, keyCode = key, character = character, modifiers = modifiers });
        }

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator FallbackSettingsMustResolveUniquely() {
            Assert.That(AssetDatabase.MoveAsset(UISettingsProvider.AssetPath, folder + "/" + UISettings.ResourceName + ".asset"), Is.Empty);
            AssetDatabase.CreateFolder(folder, "Duplicate");
            var duplicate = ScriptableObject.CreateInstance<UISettings>();
            var otherPath = folder + "/Duplicate/" + UISettings.ResourceName + ".asset";
            AssetDatabase.CreateAsset(duplicate, otherPath);
            yield return UISettingsDrawProbe.EditorUpdate(); // Deliver projectChanged before resolving the cache.
            Assert.That(RiseOn.Core.Editor.AssetFindUtility.Paths("t:" + nameof(UISettings)), Does.Contain(otherPath));
            Assert.That(UISettingsProvider.Find(), Is.Null);
        }

        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator DuplicateNumbersDrawActualMembersAndAllowHeaderRepair([Values(false, true)] bool renumber) {
            RiseOn.UI.Tests.UITestLane.RequireGraphics();
            settings.groups.Add(new UISettings.Group { number = 8176, name = "First" });
            settings.groups.Add(new UISettings.Group { number = 8176, name = "Second", elementGuids = new() { "second-one", "second-two" } });
            SessionState.SetBool("RiseOn.UI.Group.8176", true);
            yield return UISettingsDrawProbe.EditorUpdate();
            Draw();
            Assert.That(window.controls["0 elements"].Enabled, Is.False);
            Assert.That(window.controls["2 elements"].Enabled, Is.False);
            Assert.That(window.controls["Missing element: second-one"].Enabled, Is.False);
            Assert.That(window.controls["Missing element: second-two"].Enabled, Is.False);
            Assert.That(window.controls["Group number: Second"].Enabled, Is.True);
            Assert.That(UISettingsProvider.ResolveGroup(settings.GetEntityId(), 8176), Is.Null);
            Assert.That(UIGroupsFile.Issues(settings).Any(issue => issue.Message.Contains("share number")), Is.True);
            var first = settings.groups[0];
            var second = settings.groups[1];
            if (renumber) {
                UISettingsProvider.ChangeGroupNumber(settings.GetEntityId(), 1, 8177);
                Assert.That(first.number, Is.EqualTo(8176));
                Assert.That(second.number, Is.EqualTo(8177));
                Assert.That(UISettingsProvider.ResolveGroup(settings.GetEntityId(), 8177), Is.SameAs(second));
            } else {
                UISettingsProvider.RemoveGroup(settings.GetEntityId(), 1);
                Assert.That(settings.groups, Is.EqualTo(new[] { first }));
            }
            Assert.That(first.elementGuids, Is.Empty);
            Assert.That(second.elementGuids.Count, Is.EqualTo(2));
        }

        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator RootPickerRejectsDeletedChoiceAndExplicitDefaultStillWorks() {
            RiseOn.UI.Tests.UITestLane.RequireGraphics();
            var choice = UIRootRules.CreateVariant(folder + "/Choice.prefab");
            var guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(choice));
            yield return UISettingsDrawProbe.EditorUpdate();
            Draw();
            var picker = window.OpenPopup("ChoiceSearchWindow", "Root", static rect => new Vector2(rect.xMax + 10, rect.center.y));
            var original = settings.customRootView;
            window.paused = true;
            AssetDatabase.SaveAssets();
            Undo.ClearAll();
            var before = File.ReadAllBytes(UISettingsProvider.AssetPath);
            Assert.That(AssetDatabase.DeleteAsset(folder + "/Choice.prefab"), Is.True);
            UISettingsProvider.SelectRoot(settings.GetEntityId(), guid);
            Assert.That(settings.customRootView, Is.SameAs(original));
            Assert.That(EditorUtility.IsDirty(settings), Is.False);
            Assert.That(File.ReadAllBytes(UISettingsProvider.AssetPath), Is.EqualTo(before));
            picker.Close();
            UISettingsProvider.SelectRoot(settings.GetEntityId(), "");
            Assert.That(settings.customRootView, Is.Null);
            Assert.That(UIRootRules.Source(settings), Is.SameAs(UIRootRules.PackPrefab));
            Assert.That(File.ReadAllBytes(UISettingsProvider.AssetPath), Is.Not.EqualTo(before));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void MemberCallbacksCancelMissingOrAmbiguousIdentity([Values("missing", "duplicate", "index")] string reason) {
            var first = new UISettings.Group { number = 8176, name = "First", elementGuids = new() { "first" } };
            var second = new UISettings.Group { number = 8176, name = "Second", elementGuids = new() { "second" } };
            settings.groups.Add(first);
            if (reason is "duplicate") settings.groups.Add(second);
            if (reason is "missing") settings.groups.Clear();
            AssetDatabase.SaveAssets();
            Undo.ClearAll();
            var before = File.ReadAllBytes(UISettingsProvider.AssetPath);
            UISettingsProvider.RemoveMember(settings.GetEntityId(), 8176, reason is "index" ? 7 : 0);
            UISettingsProvider.ToggleMember(settings.GetEntityId(), 8176, "lost-guid");
            Assert.That(first.elementGuids, Is.EqualTo(new[] { "first" }));
            Assert.That(second.elementGuids, Is.EqualTo(new[] { "second" }));
            Assert.That(EditorUtility.IsDirty(settings), Is.False);
            Assert.That(File.ReadAllBytes(UISettingsProvider.AssetPath), Is.EqualTo(before));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void CatalogAndHeaderCallbacksCancelMissingTargets([Values("add", "remove", "move", "group", "number", "root", "toggle", "member")] string action) {
            var id = settings.GetEntityId();
            AssetDatabase.DeleteAsset(UISettingsProvider.AssetPath);
            Assert.DoesNotThrow(() => {
                switch (action) {
                    case "add": UISettingsProvider.AddElement(id, "lost-guid"); break;
                    case "remove": UISettingsProvider.RemoveElement(id, 0); break;
                    case "move": UISettingsProvider.MoveGroup(id, 0, 1); break;
                    case "group": UISettingsProvider.RemoveGroup(id, 0); break;
                    case "number": UISettingsProvider.ChangeGroupNumber(id, 0, 99); break;
                    case "root": UISettingsProvider.SelectRoot(id, ""); break;
                    case "toggle": UISettingsProvider.ToggleMember(id, 1, "lost-guid"); break;
                    case "member": UISettingsProvider.RemoveMember(id, 1, 0); break;
                }
            });
            Assert.That(File.Exists(UISettingsProvider.AssetPath), Is.False);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void CatalogAndHeaderCallbacksCancelRemovedRows([Values("add", "remove", "move", "group", "number")] string action) {
            AssetDatabase.SaveAssets();
            Undo.ClearAll();
            switch (action) {
                case "add": UISettingsProvider.AddElement(settings.GetEntityId(), "deleted-guid"); break;
                case "remove": UISettingsProvider.RemoveElement(settings.GetEntityId(), 0); break;
                case "move": UISettingsProvider.MoveGroup(settings.GetEntityId(), 0, 1); break;
                case "group": UISettingsProvider.RemoveGroup(settings.GetEntityId(), 0); break;
                case "number": UISettingsProvider.ChangeGroupNumber(settings.GetEntityId(), 0, 99); break;
            }
            Assert.That(EditorUtility.IsDirty(settings), Is.False);
            Assert.That(settings.groups, Is.Empty);
            Assert.That(settings.catalog, Is.Empty);
        }

    }
}