namespace RiseOn.UI.Tests {
    public sealed class TestWidget : Widget {
        public int ShownCount { get; private set; }
        public int HiddenCount { get; private set; }
        private bool shown;
        public System.Action<float> Transitioned;

        protected override void OnTransition(float progress) {
            Transitioned?.Invoke(progress);
            if (progress >= 1 && !shown) { ShownCount++; shown = true; }
        }

        protected override void OnHidden() {
            HiddenCount++;
            shown = false;
        }
    }
}