using System;
using RiseOn.TextEffect;
using RiseOn.Transition;
using UnityEngine;

namespace RiseOn.UI {
    public enum FloatTextLayer { Low, High }
    public enum FloatTextOverlap { Free, Replace, Queue }

    [Serializable]
    public sealed class FloatTextStyle : TextEffectStyle {
        // Forward the caller-facing options without duplicating serialized state.
        public new Func<TMPro.TMP_Text, string, IDisposable> present { get => base.present; set => base.present = value; }
        public new TMPro.TMP_FontAsset font { get => base.font; set => base.font = value; }
        public new Material fontMaterial { get => base.fontMaterial; set => base.fontMaterial = value; }
        public new float fontSize { get => base.fontSize; set => base.fontSize = value; }
        public new Color color { get => base.color; set => base.color = value; }
        public new bool useGradient { get => base.useGradient; set => base.useGradient = value; }
        public new TMPro.VertexGradient gradient { get => base.gradient; set => base.gradient = value; }
        public new Vector2 offset { get => base.offset; set => base.offset = value; }
        public new AnimationCurve motion { get => base.motion; set => base.motion = value; }
        public new float showDuration { get => base.showDuration; set => base.showDuration = value; }
        public new float holdDuration { get => base.holdDuration; set => base.holdDuration = value; }
        public new float hideDuration { get => base.hideDuration; set => base.hideDuration = value; }

        public FloatTextGroup group = FloatTextGroup.None;
        public bool clampToLayer;
        [Sirenix.OdinInspector.ShowIf(nameof(clampToLayer)), Min(0)] public float edgePadding;
        internal static Func<UIRoot> editorDefaults;

        internal FloatTextStyle Resolve(UIRoot root) {
            var resolved = (FloatTextStyle)MemberwiseClone();
            resolved.EnsureDefaults(root);
            return resolved;
        }

        // Called only by explicit setup or on a request-owned copy, never while drawing.
        internal void EnsureDefaults(UIRoot defaults = null) {
            defaults ??= Application.isPlaying ? UIRoot.Current : editorDefaults?.Invoke();
            if (defaults == null) return;
            Fill(ref show, defaults.floatTextShow);
            Fill(ref hold, defaults.floatTextHold);
            Fill(ref hide, defaults.floatTextHide);

            static void Fill(ref SuppliedTransition<CanvasGroup> field, SuppliedTransition<CanvasGroup> template) {
                field ??= new SuppliedTransition<CanvasGroup>();
                if (field.Source is TransitionSource.Asset && field.Asset == null && template != null) {
                    field = JsonUtility.FromJson<SuppliedTransition<CanvasGroup>>(JsonUtility.ToJson(template));
                }
            }
        }
    }
}