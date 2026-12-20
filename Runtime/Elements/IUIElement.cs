using Cysharp.Threading.Tasks;
using UnityEngine;
using RiseOn.Transition;

namespace RiseOn.UI {
    public interface IUIElement {
        [TransitionMember]
        RectTransform RectTF { get; }

        /// <summary>
        /// Gets the logical state, independent of <see cref="GameObject.activeInHierarchy"/>.<br/>
        /// An element stays <see cref="UIElementState.Shown"/> while an ancestor is inactive.<br/>
        /// The package activates and deactivates the element's own GameObject, so outside code must not call <see cref="GameObject.SetActive"/> on it.
        /// </summary>
        protected internal UIElementState State { get; }
        [TransitionMember]
        CanvasGroup Group { get; }

        protected internal UniTask<bool> ShowAsync();
        protected internal UniTask<bool> HideAsync();
        protected internal void ShowImmediate();
        protected internal void HideImmediate();
    }
}