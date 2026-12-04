using Cysharp.Threading.Tasks;

namespace RiseOn.UI {
    public sealed class PanelSession<TResult> {
        private readonly UniTaskCompletionSource<TResult> result = new();
        private readonly UniTaskCompletionSource<bool> shown = new();
        private readonly UniTaskCompletionSource<bool> hidden = new();

        /// <summary>
        /// Gets the result set when the panel starts closing.<br/>
        /// Closing without a value, Back, and destruction supply the panel's <see cref="Panel{TResult}.DismissResult"/>.
        /// </summary>
        public UniTask<TResult> Result => result.Task;

        /// <summary>
        /// Gets whether the show transition ran to its end.<br/>
        /// Completes with false if the panel was closed while opening or destroyed before the transition ended.
        /// </summary>
        public UniTask<bool> Shown => shown.Task;

        /// <summary>
        /// Gets whether the hide transition ran to its end.<br/>
        /// Completes with false if the panel was reopened while closing or destroyed before the transition ended.
        /// </summary>
        public UniTask<bool> Hidden => hidden.Task;

        internal PanelSession() { }

        internal bool TrySetResult(TResult value) {
            return result.TrySetResult(value);
        }

        internal bool TrySetShown(bool value) {
            return shown.TrySetResult(value);
        }

        internal bool TrySetHidden(bool value) {
            return hidden.TrySetResult(value);
        }
    }
}