using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RiseOn.UI.Editor.Tests {
    public sealed class ReviewRootTests {
        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void UsageScanVisitsEachManagedObjectOnce() {
            var asset = ScriptableObject.CreateInstance<UsageGraphAsset>();
            asset.Graph = new UsageGraphAsset.Node { Group = (UIGroup)741 };
            asset.Graph.Next = new UsageGraphAsset.Node { Group = (UIGroup)742, Next = asset.Graph };
            var visits = 0;
            UIGroupUsage.propertyVisited = _ => Assert.That(++visits, Is.LessThan(40), "A two-node cycle must have a finite traversal.");
            try {
                var found = new System.Collections.Generic.List<UIGroupUsage.Use>();
                UIGroupUsage.Inspect(asset, "Cyclic usage graph", found);
                Assert.That(found.Where(use => use.kind == typeof(UIGroup)).Select(use => use.number), Is.EquivalentTo(new[] { 741, 742 }));
            } finally { UIGroupUsage.propertyVisited = null; Object.DestroyImmediate(asset); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void UsageScanSkipsStringCharacters() {
            var asset = ScriptableObject.CreateInstance<UsageGraphAsset>();
            asset.Text = new string('x', 10000);
            var visits = 0;
            UIGroupUsage.propertyVisited = _ => Assert.That(++visits, Is.LessThan(40), "Text is one value, not a graph of possible UI identities.");
            try { UIGroupUsage.Inspect(asset, "Long text", new System.Collections.Generic.List<UIGroupUsage.Use>()); } finally { UIGroupUsage.propertyVisited = null; Object.DestroyImmediate(asset); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void UsageScanDoesNotCreateAPropertyTreeForAnUnrelatedCanvas() {
            var go = new GameObject("Plain canvas", typeof(RectTransform), typeof(Canvas));
            try {
                var count = UIGroupUsage.PropertyTreeCount;
                UIGroupUsage.Inspect(go.GetComponent<Canvas>(), "Bounded Canvas", new System.Collections.Generic.List<UIGroupUsage.Use>());
                Assert.That(UIGroupUsage.PropertyTreeCount, Is.EqualTo(count), "Only serialized UI identities need an Odin tree.");
            } finally { Object.DestroyImmediate(go); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void PageSetupAssignsCoverAlongsideShow() {
            var go = new GameObject("NewPage", typeof(RectTransform), typeof(CanvasGroup));
            go.SetActive(false);
            try {
                var page = go.AddComponent<StubPage>();
                page.SetupEditor();
                using var serialized = new SerializedObject(page);
                using var propertyHandle1 = serialized.FindProperty(nameof(Page<Unit>.coverTransition));
                var cover = (RiseOn.Transition.SuppliedTransition<IPanel>)propertyHandle1.boxedValue;
                Assert.That(cover.Asset, Is.SameAs(UITransitionAssets.Load("Page Cover")));
            } finally { Object.DestroyImmediate(go); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase(nameof(UIElement.transBlocker))]
        [TestCase(nameof(UIElement.transition))]
        [TestCase(nameof(SimpleToast.icon))]
        [TestCase(nameof(SimpleToast.title))]
        [TestCase(nameof(SimpleToast.body))]
        public void NotificationValidationCoversFirstUseReferences(string field) {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.riseon.ui/Runtime/Elements/Toasts/Concretes/SimpleToast.prefab");
            var go = Object.Instantiate(source);
            go.SetActive(false);
            try {
                var element = go.GetComponent<SimpleToast>();
                if (field is nameof(UIElement.transition)) element.transition = null;
                else {
                    using var serialized = new SerializedObject(element);
                    using var propertyHandle2 = serialized.FindProperty(field);
                    propertyHandle2.objectReferenceValue = null;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                }
                var issues = PanelMembers.Issues(element).ToArray();
                Assert.That(issues.Any(issue => issue.Blocking && issue.Message.Contains(field)), Is.True);
                Assert.Throws<UnityEditor.Build.BuildFailedException>(() => UIBuildCheck.Validate(issues, BuildTarget.Android));
            } finally { Object.DestroyImmediate(go); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void SpinnerValidationCoversTheUpdateReference() {
            var source = AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.riseon.ui/Runtime/Elements/BusyIndicators/Concretes/SimpleBusyIndicator.prefab");
            var go = Object.Instantiate(source);
            go.SetActive(false);
            try {
                var element = go.GetComponent<SimpleBusyIndicator>();
                element.spinner = null;
                Assert.That(PanelMembers.Issues(element).Any(issue => issue.Blocking && issue.Message.Contains(nameof(SimpleBusyIndicator.spinner))), Is.True);
            } finally { Object.DestroyImmediate(go); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase((int)BusyIndicatorLayer.SwapStyle.FadeThrough, nameof(BusyIndicatorLayer.fade))]
        [TestCase((int)BusyIndicatorLayer.SwapStyle.CrossFade, nameof(BusyIndicatorLayer.fade))]
        [TestCase((int)BusyIndicatorLayer.SwapStyle.SlideUp, nameof(BusyIndicatorLayer.slideIn))]
        [TestCase((int)BusyIndicatorLayer.SwapStyle.SlideUp, nameof(BusyIndicatorLayer.slideOut))]
        [TestCase((int)BusyIndicatorLayer.SwapStyle.ScalePop, nameof(BusyIndicatorLayer.scale))]
        public void RootValidationCoversTheActiveSwapField(int mode, string field) {
            var go = Object.Instantiate(UIRootRules.PackPrefab);
            go.SetActive(false);
            try {
                var layer = go.GetComponent<UIRoot>().busyIndicator.GetComponent<BusyIndicatorLayer>();
                layer.Swap = (BusyIndicatorLayer.SwapStyle)mode;
                if (field is nameof(BusyIndicatorLayer.fade)) layer.fade = null;
                if (field is nameof(BusyIndicatorLayer.slideIn)) layer.slideIn = null;
                if (field is nameof(BusyIndicatorLayer.slideOut)) layer.slideOut = null;
                if (field is nameof(BusyIndicatorLayer.scale)) layer.scale = null;
                Assert.That(UIRoot.Problems(go).Any(problem => problem.Contains("BusyIndicatorLayer." + field)), Is.True);
            } finally { Object.DestroyImmediate(go); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase(nameof(UIRoot.floatTextShow))]
        [TestCase(nameof(UIRoot.floatTextHold))]
        [TestCase(nameof(UIRoot.floatTextHide))]
        public void RootValidationCoversFloatTextDefaultFields(string field) {
            var go = Object.Instantiate(UIRootRules.PackPrefab);
            go.SetActive(false);
            try {
                var root = go.GetComponent<UIRoot>();
                if (field is nameof(UIRoot.floatTextShow)) root.floatTextShow = null;
                if (field is nameof(UIRoot.floatTextHold)) root.floatTextHold = null;
                if (field is nameof(UIRoot.floatTextHide)) root.floatTextHide = null;
                Assert.That(UIRoot.Problems(go).Any(problem => problem.Contains(field)), Is.True);
            } finally { Object.DestroyImmediate(go); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase(typeof(StubPage))]
        [TestCase(typeof(StubPopup))]
        [TestCase(typeof(StubHud))]
        [TestCase(typeof(StubWidget))]
        [TestCase(typeof(SimpleToast))]
        [TestCase(typeof(SimpleBusyIndicator))]
        public void SetupRepairsMissingTransitionFieldObjects(Type kind) {
            var go = new GameObject("Missing transition fields", typeof(RectTransform), typeof(CanvasGroup));
            go.SetActive(false);
            try {
                var element = (UIElement)go.AddComponent(kind);
                element.transition = null;
                if (element is Page<Unit> page) page.coverTransition = null;
                Assert.DoesNotThrow(element.SetupEditor);
                Assert.That(element.transition?.Asset, Is.Not.Null);
                if (element is IPage) Assert.That(element.Cover?.Asset, Is.Not.Null);
            } finally { Object.DestroyImmediate(go); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void DisabledRootComponentIsBlocking() {
            var go = Object.Instantiate(UIRootRules.PackPrefab);
            var settings = ScriptableObject.CreateInstance<UISettings>();
            go.SetActive(false);
            try {
                go.GetComponent<UIRoot>().enabled = false;
                settings.customRootView = go;
                Assert.That(UIRoot.Problems(go).Any(problem => problem.Contains("enabled")), Is.True);
                Assert.That(UIRootRules.Issues(settings).Any(issue => issue.Blocking && issue.Message.Contains("enabled")), Is.True);
            } finally { Object.DestroyImmediate(go); Object.DestroyImmediate(settings); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void DuplicateDefaultRootResourcesKeyIsBlocking() {
            const string Folder = "Assets/UIFixDuplicateRoot";
            try {
                Directory.CreateDirectory(Folder + "/Resources");
                AssetDatabase.Refresh();
                Assert.That(AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(UIRootRules.PackPrefab), Folder + "/Resources/" + UIRoot.PrefabResourceName + ".prefab"), Is.True);
                AssetDatabase.Refresh();
                var issues = UIResourceRules.Issues().Where(issue => issue.Blocking && issue.Message.Contains("Resources key") && issue.Message.Contains(UIRoot.PrefabResourceName)).ToArray();
                Assert.That(issues.Length, Is.EqualTo(1));
                Assert.That(issues[0].Message, Does.Contain(Folder).And.Contain("Packages/com.riseon.ui/Runtime/Resources/"));
                Assert.Throws<UnityEditor.Build.BuildFailedException>(() => UIBuildCheck.Validate(issues, BuildTarget.Android));
            } finally { AssetDatabase.DeleteAsset(Folder); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase(nameof(ToastLayer.closeAll))]
        [TestCase(nameof(ToastLayer.container))]
        [TestCase(nameof(BusyIndicatorLayer.dim))]
        public void RootValidationIncludesNotificationLayerReferences(string field) {
            var go = Object.Instantiate(UIRootRules.PackPrefab);
            go.SetActive(false);
            try {
                var root = go.GetComponent<UIRoot>();
                Component layer = field is nameof(BusyIndicatorLayer.dim) ? root.busyIndicator.GetComponent<BusyIndicatorLayer>() : root.toast.GetComponent<ToastLayer>();
                using var serialized = new SerializedObject(layer);
                using var propertyHandle3 = serialized.FindProperty(field);
                propertyHandle3.objectReferenceValue = null;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                Assert.That(UIRoot.Problems(go).Any(problem => problem.Contains(field, StringComparison.OrdinalIgnoreCase)), Is.True, field);
            } finally { Object.DestroyImmediate(go); }
        }
    }
}