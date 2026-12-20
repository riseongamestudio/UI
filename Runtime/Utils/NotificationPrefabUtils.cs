using UnityEngine;
using UnityEngine.UI;

namespace RiseOn.UI {
    internal static class NotificationPrefabUtils {
        internal static RectTransform Child(Transform parent, string name) {
            var child = parent.Find(name);
            if (child == null) {
                child = new GameObject(name, typeof(RectTransform)).transform;
                child.SetParent(parent, false);
            }
            child.gameObject.layer = 5;
            return (RectTransform)child;
        }

        internal static void Stretch(RectTransform rect) {
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
        }

        internal static Text Text(Transform parent, string name, int fontSize) {
            var rect = Child(parent, name);
            var text = rect.GetComponent<Text>();
            if (text == null) text = rect.gameObject.AddComponent<Text>();
            text.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            text.fontSize = fontSize;
            text.color = Color.white;
            text.raycastTarget = false;
            return text;
        }
    }
}