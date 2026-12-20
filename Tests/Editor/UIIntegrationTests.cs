using System;
using System.Linq;
using NUnit.Framework;
using RiseOn.Transition;
using RiseOn.UI.Editor;
using UnityEditor;
using UnityEngine;

namespace RiseOn.UI.Editor.Tests {
    public sealed class UIIntegrationTests {
        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase("Runtime/Elements/Hud/Hud.prefab")]
        [TestCase("Runtime/Elements/Widgets/Widget.prefab")]
        [TestCase("Runtime/Elements/Toasts/Concretes/SimpleToast.prefab")]
        [TestCase("Runtime/Elements/BusyIndicators/Concretes/SimpleBusyIndicator.prefab")]
        public void EveryElementOwnsTheAssignedShowFormAndDuration(string path) {
            var element = AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.riseon.ui/" + path).GetComponent<UIElement>();
            using var serialized = new SerializedObject(element);
            using var propertyHandle1 = serialized.FindProperty(nameof(UIElement.transition));
            var field = (AssignedTransition)propertyHandle1.boxedValue;
            Assert.That(field.Source, Is.EqualTo(TransitionSource.Asset));
            Assert.That(field.Target, Is.SameAs(element));
            Assert.That(field.Asset, Is.Not.Null);
            Assert.That(AssetDatabase.GetAssetPath(field.Asset), Does.StartWith(UITransitionAssets.Folder));
            using var propertyHandle2 = serialized.FindProperty(nameof(UIElement.transDuration));
            Assert.That(propertyHandle2.floatValue, Is.GreaterThan(0f));
            using var propertyHandle3 = serialized.FindProperty("elementAnimation");
            Assert.That(propertyHandle3, Is.Null);
            using var propertyHandle4 = serialized.FindProperty("bannerTransition");
            Assert.That(propertyHandle4, Is.Null);
            using var propertyHandle5 = serialized.FindProperty("indicatorTransition");
            Assert.That(propertyHandle5, Is.Null);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void RootReferencesFloatTextAndBusyIndicatorSwapFormsOutsideResources() {
            var root = UIRootRules.PackPrefab.GetComponent<UIRoot>();
            var layer = root.busyIndicator.GetComponent<BusyIndicatorLayer>();
            foreach (var field in new[] { layer.fade, layer.slideIn, layer.slideOut, layer.scale }) {
                Assert.That(field.Asset, Is.Not.Null);
                Assert.That(AssetDatabase.GetAssetPath(field.Asset), Does.StartWith(UITransitionAssets.Folder));
            }
            foreach (var field in new[] { root.floatTextShow, root.floatTextHold, root.floatTextHide }) {
                Assert.That(field.Asset, Is.Not.Null);
                Assert.That(AssetDatabase.GetAssetPath(field.Asset), Does.StartWith(UITransitionAssets.Folder));
            }
            Assert.That(RiseOn.Core.Editor.AssetFindUtility.Paths(""), Does.Contain("Packages/com.riseon.ui/Runtime/Resources/RiseOnUIRoot.prefab"));
            Assert.That(UIResourceRules.Issues(), Is.Empty);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase("Packages/com.riseon.ui/Runtime/Resources/Unexpected.asset", true)]
        [TestCase("Packages/com.riseon.ui/Runtime/Resources/Nested/Unexpected.prefab", true)]
        [TestCase("Packages/com.riseon.ui/Runtime/Resources/RiseOnUIRoot.prefab", false)]
        [TestCase("Packages/com.riseon.ui/Runtime/Transitions/UI Toast Show.asset", false)]
        [TestCase("Assets/Resources/Game.asset", false)]
        public void ResourcesRuleOnlyPermitsTheNamedPackageRoot(string path, bool forbidden) {
            Assert.That(UIResourceRules.IsForbidden(path), Is.EqualTo(forbidden));
        }
    }

    // Catalog mutations use the same isolated Addressables configuration as the settings tests.
    public sealed partial class UISettingsTests {
        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase("Runtime/Elements/Toasts/Concretes/SimpleToast.prefab", typeof(SimpleToast))]
        [TestCase("Runtime/Elements/BusyIndicators/Concretes/SimpleBusyIndicator.prefab", typeof(SimpleBusyIndicator))]
        public void CatalogUsesTheExistingRegistrationAndIssuePipeline(string path, Type type) {
            var guid = AssetDatabase.AssetPathToGUID("Packages/com.riseon.ui/" + path);
            var settings = ScriptableObject.CreateInstance<UISettings>();
            try {
                Assert.That(UICatalogEditor.Panel(guid).GetType(), Is.EqualTo(type));
                UIAddressables.RepairAll(settings);
                UICatalogEditor.Add(settings, guid);
                Assert.That(settings.catalog.Single().typeName, Is.EqualTo(type.FullName));
                Assert.That(UICatalogEditor.Issues(settings).Where(issue => issue.Blocking), Is.Empty);
                Assert.Throws<InvalidOperationException>(() => UICatalogEditor.Add(settings, guid));
                settings.catalog[0].typeName = "Missing.Type";
                Assert.That(UICatalogEditor.Issues(settings).Any(issue => issue.Blocking), Is.True);
                UICatalogEditor.RemoveConfirmed(settings, 0);
            } finally {
                UIAddressables.Remove(settings, guid);
                UnityEngine.Object.DestroyImmediate(settings);
            }
        }
    }
}