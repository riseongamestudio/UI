using Cysharp.Threading.Tasks;
using RiseOn.Transition;
using UnityEngine;

namespace RiseOn.UI {
    /// <summary>
    /// Provides the package's non-generic panel view for its stack, covering, and prefab maps.<br/>
    /// Not intended for implementation outside the package.<br/>
    /// The user contract is <see cref="Panel{TResult}"/>, <see cref="Page"/>, and <see cref="Popup"/>.
    /// </summary>
    public interface IPanel : IUIElement {
        [TransitionMember]
        CanvasGroup Backdrop { get; }

        [TransitionMember]
        RectTransform Content { get; }

        protected internal UniTask BackAsync(bool isAlone);
        internal void Attach(UIRoot root);
        internal UISession Open(bool instant = false);
        internal UISession OpenSession { get; }
        void Close();
        void Close(bool instant);
        void Dispose();
    }
}