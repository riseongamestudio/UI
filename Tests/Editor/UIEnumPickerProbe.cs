using UnityEditor;
using UnityEngine;

namespace RiseOn.UI.Editor.Tests {
    public sealed class UIEnumPickerProbe : EditorWindow {
        internal Object target;
        internal Vector2 pickPoint;

        private void OnGUI() {
            if (target == null) return;
            GUI.enabled = true;
            var serialized = new SerializedObject(target);
            serialized.Update();
            EditorGUIUtility.labelWidth = 150;
            pickPoint = GUIUtility.GUIToScreenPoint(new Vector2(220, 20)) - position.position;
            EditorGUI.PropertyField(new Rect(10, 10, 300, 20), serialized.FindProperty("m_UiScaleMode"));
            serialized.ApplyModifiedProperties();
        }
    }
}