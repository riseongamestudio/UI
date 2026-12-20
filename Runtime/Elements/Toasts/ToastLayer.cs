using System.Collections.Generic;
using RiseOn.Core.UI;
using Sirenix.OdinInspector;
using UnityEngine;
using UnityEngine.UI;
using SafeArea = UnityEngine.UI.SafeArea;

namespace RiseOn.UI {
    /// <summary>The root-owned safe area, stack container, and close-all control.</summary>
    [HideMonoScript]
    internal sealed class ToastLayer : MonoBehaviour {
        [SerializeField, PanelMember(false)] internal RectTransform container;
        [SerializeField, PanelMember(false)] internal Button closeAll;
        internal RectTransform Container => container;
        internal Button CloseAll => closeAll;

        internal IEnumerable<string> Problems() {
            if (container == null) yield return "ToastLayer.container is not set.";
            else {
                if (container.transform == transform || !container.IsChildOf(transform)) yield return "ToastLayer.container must be a child of its layer.";
                if (container.GetComponent<SafeArea>() == null) yield return "ToastLayer.container needs a SafeArea component.";
            }
            if (closeAll == null) yield return "ToastLayer.closeAll is not set.";
            else if (container != null && !closeAll.transform.IsChildOf(container)) yield return "ToastLayer.closeAll must be inside container.";
        }

        private void Awake() {
            if (Application.isPlaying && container != null && container.TryGetComponent<SafeArea>(out var safeArea)) safeArea.enabled = true;
        }

        [Button]
        public void SetupEditor() {
            container = NotificationPrefabUtils.Child(transform, "SafeArea");
            NotificationPrefabUtils.Stretch(container);
            var safeArea = container.GetComponent<SafeArea>();
            if (safeArea == null) safeArea = container.gameObject.AddComponent<SafeArea>();
            // Prefab preview scenes have no device bounds; only the live root drives this container.
            safeArea.enabled = false;
            safeArea.Edges = SafeArea.SafeAreaMode.Top | SafeArea.SafeAreaMode.Right | SafeArea.SafeAreaMode.Bottom | SafeArea.SafeAreaMode.Left;
            var control = NotificationPrefabUtils.Child(container, "CloseAll");
            control.anchorMin = control.anchorMax = new Vector2(.5f, 1f);
            control.pivot = new Vector2(.5f, 1f);
            control.anchoredPosition = new Vector2(0f, -188f);
            control.sizeDelta = new Vector2(160f, 44f);
            var image = control.GetComponent<Image>();
            if (image == null) image = control.gameObject.AddComponent<Image>();
            image.color = new Color(.12f, .14f, .18f, .95f);
            closeAll = control.GetComponent<Button>();
            if (closeAll == null) closeAll = control.gameObject.AddComponent<Button>();
            closeAll.targetGraphic = image;
            closeAll.navigation = new Navigation { mode = Navigation.Mode.None };
            var label = NotificationPrefabUtils.Text(control, "Label", 24);
            NotificationPrefabUtils.Stretch((RectTransform)label.transform);
            label.alignment = TextAnchor.MiddleCenter;
            label.text = "Clear all";
            control.gameObject.SetActive(false);
        }

        private void Reset() {
            SetupEditor();
        }
    }
}