using System;
using System.Runtime.ExceptionServices;

namespace RiseOn.UI {
    internal struct UIErrors {
        private Exception error;

        internal void Add(Exception value) {
            error = error is null ? value : new AggregateException(error, value);
        }

        internal void ThrowIfAny() {
            if (error is not null) ExceptionDispatchInfo.Capture(error).Throw();
        }
    }
}