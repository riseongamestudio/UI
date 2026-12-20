using System.Linq;
using NUnit.Framework;
using RiseOn.Serialization;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace RiseOn.UI.Editor.Tests {
    public sealed partial class UISettingsTests {
        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase(false)]
        [TestCase(true)]
        public void CatalogRemovalKeepsTheStoredIdentityWhenPrefabResolutionChanges(bool staleType) {
            UICatalogEditor.Add(settings, guid);
            var targetType = staleType ? typeof(StubPage) : typeof(StubPopup);
            settings.catalog[0].typeName = targetType.FullName;
            settings.catalog[0].assemblyName = targetType.Assembly.GetName().Name;
            var path = folder + "/StoredIdentityConsumer.prefab";
            var go = new GameObject("Stored identity consumer", typeof(RectTransform), typeof(Image), typeof(Button));
            go.SetActive(false);
            try {
                go.AddComponent<OpenPanelButton>().panelType = new SerType<IPanel>(targetType);
                UnityEditor.PrefabUtility.SaveAsPrefabAsset(go, path);
            } finally { Object.DestroyImmediate(go); }
            if (!staleType) Assert.That(AssetDatabase.DeleteAsset(AssetDatabase.GUIDToAssetPath(guid)), Is.True);
            var uses = UIGroupUsage.FindElement(settings, settings.catalog[0]);
            Assert.That(uses.Any(use => use.Contains(path)), Is.True, "Catalog removal must retain the stored type identity when its prefab is missing or has a different type.");
            string message = null;
            UICatalogEditor.confirmRemoval = (_, text, _, _) => { message = text; return false; };
            try {
                UICatalogEditor.Remove(settings, 0);
                Assert.That(message, Does.Contain(path));
                Assert.That(settings.catalog.Count, Is.EqualTo(1));
            } finally { UICatalogEditor.confirmRemoval = null; }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void InPlayerDoesNotRequeryAssembliesBetweenEvents() {
            Assert.That(UICatalogEditor.InPlayer(typeof(StubPopup)), Is.True);
            var reads = UICatalogEditor.PlayerAssemblyReads;
            Assert.That(UICatalogEditor.InPlayer(typeof(StubPage)), Is.True);
            Assert.That(UICatalogEditor.InPlayer(typeof(UISettingsTests)), Is.False);
            Assert.That(UICatalogEditor.PlayerAssemblyReads, Is.EqualTo(reads));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void TransitionTargetContractDoesNotRequireAnAbstractCatalogElement() {
            var path = folder + "/AbstractTransition.asset";
            Assert.That(AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(UITransitionAssets.Load("Widget Show")), path), Is.True);
            UIGroupUsage.Invalidate();
            UIGroupUsage.Rebuild();
            Assert.That(UIGroupUsage.Issues(settings).Any(issue => issue.Message.Contains(path)), Is.False,
                "A transition's abstract UIElement target contract is not a concrete catalog identity.");
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void CatalogRemovalListsConsumersInALocalPackage() {
            var path = "Packages/com.riseon.ui/Tests/Editor/UIFixConsumer_" + System.Guid.NewGuid().ToString("N") + ".prefab";
            UICatalogEditor.Add(settings, guid);
            var go = new GameObject("Package consumer", typeof(RectTransform), typeof(Image), typeof(Button));
            go.SetActive(false);
            try {
                go.AddComponent<OpenPanelButton>().panelType = new SerType<IPanel>(typeof(StubPopup));
                Assert.That(UnityEditor.PrefabUtility.SaveAsPrefabAsset(go, path), Is.Not.Null, "Fixture must create a real local-package prefab.");
                var uses = UIGroupUsage.FindElement(settings, settings.catalog[0]);
                Assert.That(uses.Any(use => use.Contains(path)), Is.True, "Local packages can ship serialized UI consumers too.");
            } finally { Object.DestroyImmediate(go); AssetDatabase.DeleteAsset(path); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void CatalogRemovalListsOpenPanelButtonConsumersWithoutPreloadMembership() {
            UICatalogEditor.Add(settings, guid);
            var go = new GameObject("Consumer", typeof(RectTransform), typeof(Image), typeof(Button));
            go.SetActive(false);
            var path = folder + "/Consumer.prefab";
            try {
                go.AddComponent<OpenPanelButton>().panelType = new SerType<IPanel>(typeof(StubPopup));
                UnityEditor.PrefabUtility.SaveAsPrefabAsset(go, path);
            } finally { Object.DestroyImmediate(go); }
            string message = null;
            UICatalogEditor.confirmRemoval = (_, text, _, _) => { message = text; return false; };
            try {
                UICatalogEditor.Remove(settings, 0);
                Assert.That(message, Is.Not.Null, "Removing a used element must ask before changing the catalog.");
                Assert.That(message, Does.Contain(path));
                Assert.That(settings.catalog.Count, Is.EqualTo(1));
            } finally { UICatalogEditor.confirmRemoval = null; }
        }
    }
}