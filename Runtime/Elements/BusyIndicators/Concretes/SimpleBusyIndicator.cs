using UnityEngine;
using UnityEngine.UI;

namespace RiseOn.UI {
    /// <summary>A rotating twelve-spoke indicator without its own dim.</summary>
    public class SimpleBusyIndicator : BusyIndicator {
        [SerializeField, PanelMember(false)] protected internal RectTransform spinner;
        [SerializeField] protected float degreesPerSecond = 240f;

        internal override System.Collections.Generic.IEnumerable<string> Problems() {
            foreach (var problem in base.Problems()) yield return problem;
            if (spinner == null) yield return $"{name}.{nameof(spinner)} is not set. Run SetupEditor.";
        }

        protected virtual void Update() {
            spinner.Rotate(0f, 0f, -degreesPerSecond * Time.unscaledDeltaTime);
        }

        public override void SetupEditor() {
            base.SetupEditor();
            ((IUIElement)this).Group.interactable = false;
            ((IUIElement)this).Group.blocksRaycasts = false;
            RectTF.anchorMin = RectTF.anchorMax = new Vector2(.5f, .5f);
            RectTF.sizeDelta = new Vector2(120f, 120f);
            RectTF.anchoredPosition = Vector2.zero;
            spinner = NotificationPrefabUtils.Child(transform, "Spinner");
            NotificationPrefabUtils.Stretch(spinner);
            for (var i = 0; i < 12; i++) {
                var spoke = NotificationPrefabUtils.Child(spinner, "Spoke" + i);
                spoke.anchorMin = spoke.anchorMax = new Vector2(.5f, .5f);
                spoke.pivot = new Vector2(.5f, -1f);
                spoke.sizeDelta = new Vector2(7f, 22f);
                spoke.anchoredPosition = Vector2.zero;
                spoke.localRotation = Quaternion.Euler(0f, 0f, -30f * i);
                var image = spoke.GetComponent<Image>();
                if (image == null) image = spoke.gameObject.AddComponent<Image>();
                image.color = new Color(1f, 1f, 1f, .2f + .8f * i / 11f);
                image.raycastTarget = false;
            }
            transBlocker.transform.SetAsLastSibling();
        }
    }
}