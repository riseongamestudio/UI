using Sirenix.OdinInspector;
using System;
using Cysharp.Threading.Tasks;
using RiseOn.Serialization;
using UnityEngine;
using UnityEngine.UI;

namespace RiseOn.UI {
    /// <summary>Owns one panel from creation through Hidden, including destruction of this button.</summary>
    [RequireComponent(typeof(Button))]
    [HideMonoScript]
    public sealed class OpenPanelButton : MonoBehaviour {
        [SerializeField, RegisteredUIType(typeof(IPanel))] internal SerType<IPanel> panelType;
        private Button button;
        private IPanel ownedPanel;
        internal bool opening;

        private void Awake() {
            button = GetComponent<Button>();
            button.onClick.AddListener(Clicked);
        }

        private void OnDestroy() {
            if (button != null) button.onClick.RemoveListener(Clicked);
            Release();
        }

        private void Clicked() {
            if (opening || UISdk.IsInputBlocked) return;
            var type = panelType.Type;
            if (type is null || type.IsAbstract || !typeof(Component).IsAssignableFrom(type)) {
                Debug.LogWarning("Choose a registered concrete panel type on OpenPanelButton.", this);
                return;
            }
            opening = true;
            OpenAsync(this, type).Forget(Debug.LogException);

            static async UniTask OpenAsync(OpenPanelButton @this, Type type) {
                try {
                    var created = await UIRoot.Current.CreatePanelAsync(type, @this.destroyCancellationToken);
                    if (@this == null) { created.Dispose(); return; }
                    @this.ownedPanel = created;
                    await created.Open().Hidden;
                } catch (OperationCanceledException) {
                    // Destruction cancels creation; its owner rolls back the unreturned clone.
                } finally {
                    @this.Release();
                    @this.opening = false;
                }
            }
        }

        private void Release() {
            var panel = ownedPanel;
            ownedPanel = null;
            panel?.Dispose();
        }
    }
}