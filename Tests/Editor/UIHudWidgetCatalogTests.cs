using System;
using System.Linq;
using NUnit.Framework;
using RiseOn.Serialization;
using RiseOn.UI.Editor;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RiseOn.UI.Editor.Tests {
    public sealed class UIHudWidgetCatalogTests {
        private string folder;
        private UISettings settings;

        [SetUp]
        public void SetUp() {
            folder = "Assets/UIHudWidgetCatalog_" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", System.IO.Path.GetFileName(folder));
            settings = ScriptableObject.CreateInstance<UISettings>();
        }

        [TearDown]
        public void TearDown() {
            AssetDatabase.DeleteAsset(folder);
            settings.backAction.Dispose();
            Object.DestroyImmediate(settings);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void CatalogAcceptsHudAndWidgetAndRejectsMixedRootsAndChildren() {
            var hud = Prefab<StubHud>("Hud");
            var widget = Prefab<StubWidget>("Widget");
            Assert.That(UICatalogEditor.Panel(hud), Is.TypeOf<StubHud>());
            Assert.That(UICatalogEditor.Panel(widget), Is.TypeOf<StubWidget>());
            var root = new GameObject("Mixed", typeof(RectTransform), typeof(CanvasGroup));
            root.SetActive(false);
            try {
                root.AddComponent<StubHud>().SetupEditor();
                var child = new GameObject("Child", typeof(RectTransform), typeof(CanvasGroup));
                child.SetActive(false);
                child.transform.SetParent(root.transform);
                child.AddComponent<StubWidget>().SetupEditor();
                var asset = UnityEditor.PrefabUtility.SaveAsPrefabAsset(root, folder + "/Mixed.prefab");
                Assert.That(UICatalogEditor.Panel(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(asset))), Is.Null);
            } finally { Object.DestroyImmediate(root); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void WidgetDeclarationIssueDisappearsOnlyWhenItsTypeIsRegistered() {
            var hudGuid = Prefab<StubHud>("Hud");
            var hud = UICatalogEditor.Panel(hudGuid);
            // Mutate a loaded prefab contents instance, never the package's templates.
            var contents = UnityEditor.PrefabUtility.LoadPrefabContents(AssetDatabase.GUIDToAssetPath(hudGuid));
            try {
                var host = contents.GetComponent<StubHud>();
                host.widgets.Add(new SerType<Widget>(typeof(StubWidget)));
                Assert.That(UIWidgetValidation.Issues(settings, host).Single().Message, Does.Contain("unregistered widget"));
                var widgetGuid = Prefab<StubWidget>("Widget");
                settings.catalog.Add(new UISettings.Element { guid = widgetGuid, typeName = typeof(StubWidget).FullName, assemblyName = typeof(StubWidget).Assembly.GetName().Name });
                Assert.That(UIWidgetValidation.Issues(settings, host), Is.Empty);
                host.widgets.Add(default);
                Assert.That(UIWidgetValidation.Issues(settings, host).Count(), Is.EqualTo(1));
            } finally { UnityEditor.PrefabUtility.UnloadPrefabContents(contents); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void RegisteredSerTypePolicyRestrictsPickerWithoutReplacingTheDrawer() {
            var previous = RegisteredUITypeAttribute.isRegistered;
            try {
                RegisteredUITypeAttribute.isRegistered = type => type == typeof(StubWidget);
                var policy = new RegisteredUITypeAttribute(typeof(Widget));
                Assert.That(policy.Allows(typeof(StubWidget)), Is.True);
                Assert.That(policy.Allows(typeof(StubHud)), Is.False);
                Assert.That(policy.Allows(typeof(RiseOn.UI.Tests.TestWidget)), Is.False);
            } finally { RegisteredUITypeAttribute.isRegistered = previous; }
        }

        private string Prefab<T>(string name) where T : UIElement {
            var go = new GameObject(name, typeof(RectTransform), typeof(CanvasGroup));
            go.SetActive(false);
            try {
                go.AddComponent<T>().SetupEditor();
                var prefab = UnityEditor.PrefabUtility.SaveAsPrefabAsset(go, folder + "/" + name + ".prefab");
                return AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(prefab));
            } finally { Object.DestroyImmediate(go); }
        }
    }
}