using UnityEngine;

namespace RiseOn.UI.Tests {
    public sealed class TestHud : Hud {
        public int BackCount { get; private set; }
        public int CoveredCount { get; private set; }
        public static System.Action Creating;
        public System.Action<float> Transitioned;

        protected override void Awake() {
            base.Awake();
            Creating?.Invoke();
        }

        protected override void OnBack() {
            BackCount++;
        }

        protected override void OnCoveredChanged(bool covered) {
            CoveredCount++;
        }

        protected override void OnTransition(float progress) {
            Transitioned?.Invoke(progress);
        }

    }
}