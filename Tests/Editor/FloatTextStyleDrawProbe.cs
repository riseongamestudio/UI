using UnityEditor;
using UnityEngine;

namespace RiseOn.UI.Editor.Tests {
    internal sealed class FloatTextStyleDrawProbe : EditorWindow {
        internal UnityEditor.Editor editor;
        internal int repaintCount;
        private void OnGUI() {
            if (editor == null) return;
            editor.OnInspectorGUI();
            if (Event.current.type is EventType.Repaint) repaintCount++;
        }
    }
}