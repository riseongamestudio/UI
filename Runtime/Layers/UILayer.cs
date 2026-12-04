using UnityEngine;

namespace RiseOn.UI {
    [RequireComponent(typeof(RectTransform))]
    public sealed class UILayer : MonoBehaviour {
        [SerializeField] internal UILayerKind kind;
        public UILayerKind Kind => kind;
    }
}