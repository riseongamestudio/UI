using Sirenix.OdinInspector;
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace RiseOn.UI {
    /// <summary>The root owns the dim and the shared content swap configuration.</summary>
    [HideMonoScript]
    internal sealed class BusyIndicatorLayer : MonoBehaviour {
        internal enum SwapStyle { FadeThrough, SlideUp, ScalePop, CrossFade, None }

        [SerializeField, PanelMember(false)] internal Image dim;
        [SerializeField] private Color dimColor = new(0f, 0f, 0f, .35f);
        [SerializeField] private SwapStyle swap = SwapStyle.FadeThrough;
        [SerializeField, ShowIf(nameof(HasSwap)), Indent, MinValue(0f)] private float swapSeconds = .3f;
        [SerializeField, ShowIf(nameof(UsesFade)), Indent] internal RiseOn.Transition.SuppliedTransition<UIElement> fade = new();
        [SerializeField, ShowIf(nameof(UsesSlide)), Indent] internal RiseOn.Transition.SuppliedTransition<UIElement> slideIn = new();
        [SerializeField, ShowIf(nameof(UsesSlide)), Indent] internal RiseOn.Transition.SuppliedTransition<UIElement> slideOut = new();
        [SerializeField, ShowIf(nameof(UsesScale)), Indent] internal RiseOn.Transition.SuppliedTransition<UIElement> scale = new();
        internal static Action<BusyIndicatorLayer> setupTransitions;
        private bool HasSwap => swap is not SwapStyle.None;
        private bool UsesFade => swap is SwapStyle.FadeThrough or SwapStyle.CrossFade;
        private bool UsesSlide => swap is SwapStyle.SlideUp;
        private bool UsesScale => swap is SwapStyle.ScalePop;

        internal SwapStyle Swap { get => swap; set => swap = value; }
        internal float SwapSeconds { get => swapSeconds; set => swapSeconds = Mathf.Max(0f, value); }
        internal IEnumerable<string> Problems() {
            if (UsesFade && fade == null) yield return "BusyIndicatorLayer.fade is not set for the selected swap.";
            if (UsesSlide && slideIn == null) yield return "BusyIndicatorLayer.slideIn is not set for the selected swap.";
            if (UsesSlide && slideOut == null) yield return "BusyIndicatorLayer.slideOut is not set for the selected swap.";
            if (UsesScale && scale == null) yield return "BusyIndicatorLayer.scale is not set for the selected swap.";
            if (dim == null) yield return "BusyIndicatorLayer.dim is not set.";
            else if (dim.transform == transform || !dim.transform.IsChildOf(transform)) yield return "BusyIndicatorLayer.dim must be a child of its layer.";
        }

        internal void SetDim(bool visible) {
            dim.color = dimColor;
            dim.raycastTarget = false;
            dim.gameObject.SetActive(visible);
            dim.transform.SetAsFirstSibling();
        }

        [Button]
        public void SetupEditor() {
            fade ??= new RiseOn.Transition.SuppliedTransition<UIElement>();
            slideIn ??= new RiseOn.Transition.SuppliedTransition<UIElement>();
            slideOut ??= new RiseOn.Transition.SuppliedTransition<UIElement>();
            scale ??= new RiseOn.Transition.SuppliedTransition<UIElement>();
            setupTransitions?.Invoke(this);
            var rect = NotificationPrefabUtils.Child(transform, "Dim");
            NotificationPrefabUtils.Stretch(rect);
            dim = rect.GetComponent<Image>();
            if (dim == null) dim = rect.gameObject.AddComponent<Image>();
            SetDim(false);
        }

        private void Reset() {
            SetupEditor();
        }
    }
}