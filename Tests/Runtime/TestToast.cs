using UnityEngine;
using UnityEngine.UI;

namespace RiseOn.UI.Tests {
    public sealed class TestToast : Toast {
        public static System.Action Creating;
        protected override void Awake() {
            base.Awake();
            Creating?.Invoke();
        }

        public void Configure(float seconds = 0f, float duration = .04f) {
            SetupEditor();
            displaySeconds = seconds;
            transDuration = duration;
            RectTF.anchorMin = RectTF.anchorMax = new Vector2(.5f, 1f);
            RectTF.pivot = new Vector2(.5f, 1f);
            RectTF.sizeDelta = new Vector2(600f, 140f);
            RectTF.anchoredPosition = new Vector2(0f, -12f);
            if (GetComponent<Image>() == null) gameObject.AddComponent<Image>();
        }
    }
}