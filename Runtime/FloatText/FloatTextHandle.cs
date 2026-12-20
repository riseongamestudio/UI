using Cysharp.Threading.Tasks;

namespace RiseOn.UI {
    /// <summary>A copyable request handle. Completion supports multiple awaiters and succeeds on cancellation or lost targets.</summary>
    public readonly struct FloatTextHandle {
        private readonly FloatTextService.Request request;
        internal FloatTextHandle(FloatTextService.Request request) => this.request = request;
        public UniTask Completion => request?.completion.Task ?? UniTask.CompletedTask;
        public void Cancel(bool instant = false) => request?.service?.Cancel(request, instant);
    }
}