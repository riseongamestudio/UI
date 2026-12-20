using System;
using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using Sirenix.OdinInspector.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace RiseOn.UI.Editor.Tests {
    internal static class FloatTextRowObservation {
        internal static bool active;
        internal static readonly Dictionary<string, (Rect Rect, float Width)> rows = new();
    }
    [DrawerPriority(0, 0, 9000)]
    internal sealed class FloatTextRowObserver<T> : OdinValueDrawer<T> {
        protected override void DrawPropertyLayout(GUIContent label) {
            if (FloatTextRowObservation.active && Property.ValueEntry.TypeOfValue == typeof(FloatTextStyle)) Property.State.Expanded = true;
            var width = EditorGUIUtility.labelWidth;
            CallNextDrawer(label);
            if (FloatTextRowObservation.active && Event.current.type is EventType.Repaint && Property.Parent?.ValueEntry?.TypeOfValue == typeof(FloatTextStyle))
                FloatTextRowObservation.rows[Property.Name] = (GUILayoutUtility.GetLastRect(), width);
        }
    }
    public sealed class FloatTextLayoutTests {
        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator NarrowStyleRowsUseTheSameColumns() => RiseOn.UI.Tests.UITestLane.Gui(() => Columns(340));
        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator WideStyleRowsUseTheSameColumns() => RiseOn.UI.Tests.UITestLane.Gui(() => Columns(700));
        private static IEnumerator Columns(int width) {
            var asset = ScriptableObject.CreateInstance<FloatTextStyleAsset>();
            var editor = UnityEditor.Editor.CreateEditor(asset, typeof(OdinEditor));
            var window = ScriptableObject.CreateInstance<FloatTextStyleDrawProbe>();
            try {
                FloatTextRowObservation.rows.Clear(); FloatTextRowObservation.active = true;
                window.editor = editor;
                window.position = new Rect(60, 60, width, 700);
                window.ShowUtility(); window.Focus();
                yield return UISettingsDrawProbe.RepaintWindow(window, () => window.repaintCount);
                var font = FloatTextRowObservation.rows[nameof(FloatTextStyle.font)];
                foreach (var name in new[] { nameof(FloatTextStyle.fontSize), nameof(FloatTextStyle.color), nameof(FloatTextStyle.group), nameof(FloatTextStyle.showDuration), nameof(FloatTextStyle.holdDuration), nameof(FloatTextStyle.hideDuration) }) {
                    Assert.That(FloatTextRowObservation.rows, Contains.Key(name));
                    var row = FloatTextRowObservation.rows[name];
                    Assert.That(row.Rect.x, Is.EqualTo(font.Rect.x).Within(1f / EditorGUIUtility.pixelsPerPoint), name + " must keep its block's label/row origin.");
                    Assert.That(row.Rect.x + row.Width, Is.EqualTo(font.Rect.x + font.Width).Within(1f / EditorGUIUtility.pixelsPerPoint), name + " must keep its block's value origin.");
                }
            } finally {
                FloatTextRowObservation.active = false; FloatTextRowObservation.rows.Clear();
                window.Close(); UnityEngine.Object.DestroyImmediate(editor); UnityEngine.Object.DestroyImmediate(asset);
            }
        }
        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator IdleDrawingDoesNotNormalizeInvalidNumericValues() {
            RiseOn.UI.Tests.UITestLane.RequireGraphics();
            var asset = ScriptableObject.CreateInstance<FloatTextStyleAsset>();
            asset.style.fontSize = -10; asset.style.showDuration = -1; asset.style.holdDuration = -2; asset.style.hideDuration = -3;
            var editor = UnityEditor.Editor.CreateEditor(asset, typeof(OdinEditor));
            var window = ScriptableObject.CreateInstance<FloatTextStyleDrawProbe>();
            try {
                FloatTextRowObservation.active = true;
                var before = EditorJsonUtility.ToJson(asset);
                window.editor = editor; window.position = new Rect(60, 60, 700, 700); window.ShowUtility(); window.Focus();
                yield return UISettingsDrawProbe.RepaintWindow(window, () => window.repaintCount);
                Assert.That(EditorJsonUtility.ToJson(asset), Is.EqualTo(before));
            } finally {
                FloatTextRowObservation.active = false; FloatTextRowObservation.rows.Clear();
                window.Close(); UnityEngine.Object.DestroyImmediate(editor); UnityEngine.Object.DestroyImmediate(asset);
            }
        }
    }
}