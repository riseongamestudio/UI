namespace RiseOn.UI.Samples {
    public sealed class ResultPopup : Popup<bool> {
        public override bool DismissResult => false;
        public void Accept() {
            Close(true, instant: false);
        }
    }
}