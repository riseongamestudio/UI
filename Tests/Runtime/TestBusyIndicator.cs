namespace RiseOn.UI.Tests {
    public sealed class TestBusyIndicator : BusyIndicator {
        public static System.Action Creating;
        protected override void Awake() {
            base.Awake();
            Creating?.Invoke();
        }

        public void Configure(float duration = .04f) {
            SetupEditor();
            transDuration = duration;
        }
    }
}