using Cysharp.Threading.Tasks;

namespace RiseOn.UI {
    /// <summary>
    /// Provides the package's non-generic panel view for its stack, covering, and prefab maps.<br/>
    /// Not intended for implementation outside the package.<br/>
    /// The user contract is <see cref="Panel{TResult}"/>, <see cref="Page"/>, and <see cref="Popup"/>.
    /// </summary>
    public interface IPanel : IUIElement {
        protected internal UniTask BackAsync(bool isAlone);
        protected internal void CompleteDestroyedSession();
    }
}