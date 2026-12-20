using UnityEditor;
using UnityEngine;

namespace RiseOn.UI.Editor.Tests {
    public sealed class UIEnumPickerProbe : EditorWindow {
        internal Object target;
        internal Vector2 pickPoint;
        private SerializedObject serialized;
        private SerializedProperty property;

        private void OnDisable() { Release(); }
        private void Release() {
            property?.Dispose(); serialized?.Dispose();
            property = null; serialized = null;
        }
        private void OnGUI() {
            if (target == null) return;
            GUI.enabled = true;
            if (serialized == null || serialized.targetObject != target) {
                Release();
                serialized = new SerializedObject(target);
                property = serialized.FindProperty("m_UiScaleMode");
            }
            serialized.Update();
            EditorGUIUtility.labelWidth = 150;
            pickPoint = GUIUtility.GUIToScreenPoint(new Vector2(220, 20)) - position.position;
            EditorGUI.PropertyField(new Rect(10, 10, 300, 20), property);
            serialized.ApplyModifiedProperties();
        }
    }
}