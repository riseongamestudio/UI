using NUnit.Framework;
using RiseOn.Core.UI;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace RiseOn.UI.Editor.Tests {
    public sealed class NotificationPrefabTests {
        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void ToastTemplateHasAssignedAssetAndTwoLineBody() {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.riseon.ui/Runtime/Elements/Toasts/Concretes/SimpleToast.prefab").GetComponent<SimpleToast>();
            Assert.That(prefab, Is.Not.Null);
            Assert.That(prefab.gameObject.activeSelf, Is.False);
            using var serialized = new SerializedObject(prefab);
            using var propertyHandle1 = serialized.FindProperty(nameof(UIElement.transition));
            var animation = (RiseOn.Transition.AssignedTransition)propertyHandle1.boxedValue;
            Assert.That((int)animation.Source, Is.Zero);
            Assert.That(animation.Asset, Is.EqualTo(AssetDatabase.LoadAssetAtPath<ScriptableObject>("Packages/com.riseon.ui/Runtime/Transitions/UI Toast Show.asset")));
            using var propertyHandle2 = serialized.FindProperty(nameof(Toast.displaySeconds));
            Assert.That(propertyHandle2.floatValue, Is.EqualTo(5f));
            var body = prefab.transform.Find("Body").GetComponent<Text>();
            Assert.That(body.horizontalOverflow, Is.EqualTo(HorizontalWrapMode.Wrap));
            Assert.That(body.verticalOverflow, Is.EqualTo(VerticalWrapMode.Truncate));
            Assert.That(((RectTransform)body.transform).rect.height, Is.LessThan(3f * body.fontSize));
            Assert.That(prefab.GetComponent<Image>().raycastTarget, Is.True);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void BusyIndicatorTemplateHasAnimationButNoDim() {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.riseon.ui/Runtime/Elements/BusyIndicators/Concretes/SimpleBusyIndicator.prefab").GetComponent<SimpleBusyIndicator>();
            Assert.That(prefab, Is.Not.Null);
            Assert.That(prefab.gameObject.activeSelf, Is.False);
            var animation = prefab.transition;
            Assert.That(animation.Asset, Is.EqualTo(AssetDatabase.LoadAssetAtPath<ScriptableObject>("Packages/com.riseon.ui/Runtime/Transitions/UI BusyIndicator Fade.asset")));
            Assert.That(prefab.transform.Find("Dim"), Is.Null);
            Assert.That(((IUIElement)prefab).Group.blocksRaycasts, Is.False);
            Assert.That(prefab.transform.Find("Spinner").childCount, Is.EqualTo(12));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void RootOwnsSafeAreaCloseAllAndBusyIndicatorConfiguration() {
            var root = Resources.Load<GameObject>(UIRoot.PrefabResourceName).GetComponent<UIRoot>();
            var toast = root.toast.GetComponent<ToastLayer>();
            Assert.That(toast, Is.Not.Null);
            Assert.That(toast.Container.GetComponent<UnityEngine.UI.SafeArea>(), Is.Not.Null);
            Assert.That(toast.Container.GetComponent<UnityEngine.UI.SafeArea>().enabled, Is.False);
            Assert.That(toast.Container.GetComponent<UnityEngine.UI.SafeArea>().Edges, Is.EqualTo(UnityEngine.UI.SafeArea.SafeAreaMode.Top | UnityEngine.UI.SafeArea.SafeAreaMode.Right | UnityEngine.UI.SafeArea.SafeAreaMode.Bottom | UnityEngine.UI.SafeArea.SafeAreaMode.Left));
            Assert.That(toast.CloseAll, Is.Not.Null);
            Assert.That(toast.CloseAll.navigation.mode, Is.EqualTo(Navigation.Mode.None));
            var indicator = root.busyIndicator.GetComponent<BusyIndicatorLayer>();
            Assert.That(indicator, Is.Not.Null);
            Assert.That(indicator.Swap, Is.EqualTo(BusyIndicatorLayer.SwapStyle.FadeThrough));
            Assert.That(indicator.dim.color.a, Is.EqualTo(.35f));
            Assert.That(indicator.transform.Find("Dim").GetComponent<Image>().raycastTarget, Is.False);
        }
    }
}