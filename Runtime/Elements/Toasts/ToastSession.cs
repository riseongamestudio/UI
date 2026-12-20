using System;
using Cysharp.Threading.Tasks;

namespace RiseOn.UI {
    public enum ToastResult { Tapped, Swiped, TimedOut, Expired, Dropped, Canceled }

    /// <summary>One toast presentation, including its time in the queue.</summary>
    public sealed class ToastSession : UISession {
        private readonly UniTaskCompletionSource<ToastResult> result = new();
        private Action onTap;
        private bool ended;
        private bool finished;
        private ToastResult value;

        public UniTask<ToastResult> Result => result.Task;

        internal ToastSession(Action onTap) {
            this.onTap = onTap;
        }

        internal void End(ToastResult reason) {
            if (ended) return;
            ended = true;
            value = reason;
            TrySetShown(false);
            result.TrySetResult(reason);
        }

        internal void Finish(bool animated) {
            if (finished) return;
            finished = true;
            var callback = value is ToastResult.Tapped ? onTap : null;
            onTap = null;
            TrySetHidden(animated);
            callback?.Invoke();
        }
    }
}