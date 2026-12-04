using System;
using Cysharp.Threading.Tasks;

namespace RiseOn.UI {
    public abstract class Panel<TResult> : UIElement, IPanel, IDisposable {
        public virtual TResult DismissResult => default;
        internal PanelSession<TResult> Session { get; set; }

        void IPanel.CompleteDestroyedSession() {
            var session = Session;
            if (session == null) return;

            session.TrySetResult(DismissResult);
            session.TrySetShown(false);
            session.TrySetHidden(false);
        }

        UniTask IPanel.BackAsync(bool isAlone) {
            return OnBackAsync(isAlone);
        }

        protected virtual UniTask OnBackAsync(bool isAlone) {
            Close();
            return UniTask.CompletedTask;
        }

        public PanelSession<TResult> Open(bool instant = false) {
            return IUIManager.Ins.Open(this, instant);
        }

        public void Close() {
            Close(DismissResult);
        }

        public void Close(TResult result) {
            Close(result, instant: false);
        }

        public void Close(TResult result, bool instant) {
            IUIManager.Ins.Close(this, result, instant);
        }

        public void Back() {
            IUIManager.Ins.BackAsync(this).Forget();
        }

        public void Dispose() {
            IUIManager.Ins.Destroy(this);
        }
    }
}