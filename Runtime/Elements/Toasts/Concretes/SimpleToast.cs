using UnityEngine;
using UnityEngine.UI;

namespace RiseOn.UI {
    /// <summary>A banner with an optional icon, title, and at most two visible body lines.</summary>
    public class SimpleToast : Toast {
        [SerializeField, PanelMember(false)] protected internal Image icon;
        [SerializeField, PanelMember(false)] protected internal Text title;
        [SerializeField, PanelMember(false)] protected internal Text body;

        internal override System.Collections.Generic.IEnumerable<string> Problems() {
            foreach (var problem in base.Problems()) yield return problem;
            if (icon == null) yield return $"{name}.{nameof(icon)} is not set. Run SetupEditor.";
            if (title == null) yield return $"{name}.{nameof(title)} is not set. Run SetupEditor.";
            if (body == null) yield return $"{name}.{nameof(body)} is not set. Run SetupEditor.";
        }

        public Sprite Icon {
            get => icon.sprite;
            set { icon.sprite = value; icon.enabled = value != null; }
        }
        public string Title { get => title.text; set => title.text = value; }
        public string Body { get => body.text; set => body.text = value; }

        public override void SetupEditor() {
            base.SetupEditor();
            RectTF.anchorMin = RectTF.anchorMax = new Vector2(.5f, 1f);
            RectTF.pivot = new Vector2(.5f, 1f);
            RectTF.sizeDelta = new Vector2(700f, 140f);
            RectTF.anchoredPosition = new Vector2(0f, -12f);
            var background = GetComponent<Image>();
            if (background == null) background = gameObject.AddComponent<Image>();
            background.color = new Color(.12f, .14f, .18f, .98f);
            background.raycastTarget = true;
            var iconRect = NotificationPrefabUtils.Child(transform, "Icon");
            iconRect.anchorMin = iconRect.anchorMax = new Vector2(0f, .5f);
            iconRect.anchoredPosition = new Vector2(52f, 0f);
            iconRect.sizeDelta = new Vector2(64f, 64f);
            icon = iconRect.GetComponent<Image>();
            if (icon == null) icon = iconRect.gameObject.AddComponent<Image>();
            icon.raycastTarget = false;
            icon.preserveAspect = true;
            icon.enabled = icon.sprite != null;
            title = NotificationPrefabUtils.Text(transform, "Title", 30);
            var titleRect = (RectTransform)title.transform;
            titleRect.anchorMin = titleRect.anchorMax = new Vector2(0f, 1f);
            titleRect.pivot = new Vector2(0f, 1f);
            titleRect.anchoredPosition = new Vector2(104f, -14f);
            titleRect.sizeDelta = new Vector2(576f, 38f);
            title.text = "Notification";
            title.horizontalOverflow = HorizontalWrapMode.Wrap;
            title.verticalOverflow = VerticalWrapMode.Truncate;
            body = NotificationPrefabUtils.Text(transform, "Body", 26);
            var bodyRect = (RectTransform)body.transform;
            bodyRect.anchorMin = bodyRect.anchorMax = new Vector2(0f, 1f);
            bodyRect.pivot = new Vector2(0f, 1f);
            bodyRect.anchoredPosition = new Vector2(104f, -58f);
            bodyRect.sizeDelta = new Vector2(576f, 64f);
            body.text = "Notification details";
            body.horizontalOverflow = HorizontalWrapMode.Wrap;
            body.verticalOverflow = VerticalWrapMode.Truncate;
            transBlocker.transform.SetAsLastSibling();
        }
    }
}