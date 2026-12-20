using Sirenix.OdinInspector;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.UI;

namespace RiseOn.UI {
    /// <summary>Dispatches Back through the SDK's input and transition guards.</summary>
    [RequireComponent(typeof(Button))]
    [HideMonoScript]
    public sealed class BackButton : MonoBehaviour {
        private Button button;

        private void Awake() {
            button = GetComponent<Button>();
            button.onClick.AddListener(Clicked);
        }

        private void OnDestroy() {
            if (button != null) button.onClick.RemoveListener(Clicked);
        }

        private void Clicked() {
            UISdk.BackAsync().Forget(Debug.LogException);
        }
    }
}