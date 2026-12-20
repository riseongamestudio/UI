using System;
using Cysharp.Threading.Tasks;

namespace RiseOn.UI {
    /// <summary>Tracks one opening and closing cycle, with support for multiple awaiters.</summary>
    public class UISession {
        private readonly UniTaskCompletionSource<bool> shown = new();
        private readonly UniTaskCompletionSource<bool> hidden = new();

        /// <summary>True when fully shown; false when interrupted or disposed before that point.</summary>
        public UniTask<bool> Shown => shown.Task;
        /// <summary>True when fully hidden; false when reopened or disposed before that point.</summary>
        public UniTask<bool> Hidden => hidden.Task;

        internal UISession() { }

        internal void Fail(Exception error) {
            shown.TrySetException(error);
            hidden.TrySetResult(false);
        }

        internal bool TrySetShown(bool value) {
            return shown.TrySetResult(value);
        }

        internal bool TrySetHidden(bool value) {
            return hidden.TrySetResult(value);
        }
    }

    public sealed class UISession<TResult> : UISession {
        private readonly UniTaskCompletionSource<TResult> result = new();
        private bool resultReserved;
        private TResult reservedResult;
        private Exception reservedException;

        internal bool HasResult => resultReserved;

        /// <summary>
        /// Completes when logically closed, using DismissResult for dismissal or disposal.<br/>
        /// Faults if disposal or opening rollback cannot obtain DismissResult.
        /// </summary>
        public UniTask<TResult> Result => result.Task;

        internal UISession() { }

        internal void ReserveResult(TResult value) {
            if (resultReserved) return;
            resultReserved = true;
            reservedResult = value;
        }

        internal void ReserveException(Exception error) {
            if (resultReserved) return;
            resultReserved = true;
            reservedException = error;
        }

        internal void CompleteResult() {
            if (!resultReserved) throw new InvalidOperationException("The session result must be reserved before completion.");
            if (reservedException is not null) result.TrySetException(reservedException);
            else result.TrySetResult(reservedResult);
        }
    }
}