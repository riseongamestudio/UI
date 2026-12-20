using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Sirenix.Utilities.Editor;
using UnityEngine;
using RiseOn.UI.Editor;
using RiseOn.Core.Editor;
using UnityEditor;
using UnityEditor.UIElements;
using UnityEngine.UIElements;

namespace RiseOn.UI.Editor.Tests {
    public sealed class UISettingsDrawProbe : EditorWindow {
        internal UISettings settings;
        internal Exception failure;
        internal int drawCount;
        internal int repaintCount;
        internal string tooltip;
        internal SettingsProvider provider;
        internal bool empty;
        internal bool sceneOnly;
        internal bool paused;
        internal bool captureActionButtons;
        internal Vector2 contentOffset;
        internal readonly Dictionary<string, (Rect Rect, bool Enabled)> controls = new();

        internal static IEnumerator EditorUpdate() {
            // A test-runner coroutine step is not an EditorApplication.update boundary.
            var updated = false;
            void AfterUpdate() { updated = true; }
            EditorApplication.update += AfterUpdate;
            try {
                while (!updated) {
                    // The process watchdog bounds liveness; correctness requires this actual Editor update.
                    yield return null;
                }
            } finally { EditorApplication.update -= AfterUpdate; }
        }

        internal static IEnumerator RepaintWindow(EditorWindow window, Func<int> observedRepaints) {
            var previous = observedRepaints();
            do {
                window.Repaint();
                yield return EditorUpdate();
            } while (observedRepaints() == previous);
        }

        internal void Draw() {
            // A changed fold alters GUILayout's topology; rebuild it before using repaint rectangles.
            // Convergence is measured in layout passes, independently of editor update frequency.
            Dictionary<string, (Rect Rect, bool Enabled)> previous = null;
            for (var pass = 0; pass < 16; pass++) {
                SendEvent(new Event { type = EventType.Layout });
                SendEvent(new Event { type = EventType.Repaint });
                Assert.That(failure, Is.Null);
                if (previous != null && controls.Count == previous.Count && controls.All(pair => previous.TryGetValue(pair.Key, out var value) && value == pair.Value)) return;
                previous = new(controls);
            }
            Assert.Fail("Settings layout did not converge in 16 passes.");
        }

        internal void Click(string label, Func<Rect, Vector2> point = null, int clickCount = 1) {
            Focus();
            Draw();
            Assert.That(controls.ContainsKey(label), Is.True, label);
            var control = controls[label];
            Assert.That(control.Enabled, Is.True, label);
            ClickWindow(this, (point?.Invoke(control.Rect) ?? control.Rect.center) + contentOffset, clickCount);
        }

        internal static void ClickWindow(EditorWindow target, Vector2 point, int clickCount = 1) {
            // Keep one gesture synchronous: a native drop-down may take focus on MouseDown.
            target.SendEvent(new Event { type = EventType.MouseDown, button = 0, clickCount = clickCount, mousePosition = point });
            target.SendEvent(new Event { type = EventType.MouseUp, button = 0, clickCount = clickCount, mousePosition = point });
        }

        internal EditorWindow OpenPopup(string typeName, string label, Func<Rect, Vector2> point, int clickCount = 1) {
            var before = Resources.FindObjectsOfTypeAll<EditorWindow>().Select(item => item.GetEntityId()).ToHashSet();
            Click(label, point, clickCount);
            // Both drawers create their window inside the mouse handler. Never adopt another test's window.
            var opened = Resources.FindObjectsOfTypeAll<EditorWindow>()
                .Where(item => item.GetType().Name == typeName && !before.Contains(item.GetEntityId())).ToArray();
            Assert.That(opened.Length, Is.EqualTo(1), "The gesture must create one " + typeName);
            return opened[0];
        }

        private void OnGUI() {
            if (paused || settings == null && !empty) return;
            if (Event.current.type is EventType.Repaint) controls.Clear();
            var origin = GUIUtility.GUIToScreenPoint(Vector2.zero);
            contentOffset = origin - position.position;
            Action<string, Rect, bool> capture = (label, rect, enabled) => {
                controls[label] = (new Rect(rect.position - origin, rect.size), enabled);
            };
            UISettingsProvider.Drawn += capture;
            if (captureActionButtons) UISettingsProvider.GroupActionDrawn += capture;
            // Behavior tests control the fold state, not Odin's wall-clock animation.
            GUIHelper.PushFadeGroupDuration(0);
            try {
                if (provider != null) provider.OnGUI("");
                else {
                    using var page = SettingsPage.Begin();
                    if (sceneOnly) UISceneSettings.Draw(settings);
                    else UISettingsProvider.Draw(settings);
                }
                tooltip = GUI.tooltip;
                drawCount++;
                if (Event.current.type is EventType.Repaint) repaintCount++;
            } catch (ExitGUIException) { throw; }
            catch (Exception ex) { failure = ex; }
            finally { GUIHelper.PopFadeGroupDuration(); UISettingsProvider.Drawn -= capture; UISettingsProvider.GroupActionDrawn -= capture; }
        }
    }

    public sealed class UISettingsTextProbe : EditorWindow {
        private SerializedObject settings;
        private SerializedProperty boundProperty;
        internal TextField Field { get; private set; }

        internal void Bind(UISettings target) {
            settings = new SerializedObject(target);
            Field = new TextField("Group name") { isDelayed = true };
            rootVisualElement.Add(Field);
            using var groups = settings.FindProperty(nameof(UISettings.groups));
            using var group = groups.GetArrayElementAtIndex(0);
            boundProperty = group.FindPropertyRelative(nameof(UISettings.Group.name));
            Field.BindProperty(boundProperty);
        }

        private void OnDestroy() {
            rootVisualElement.Unbind();
            boundProperty?.Dispose();
            boundProperty = null;
            settings?.Dispose();
            settings = null;
        }
    }

    public sealed class UINativePickerProbe : EditorWindow {
        internal string picker;
        internal Vector2 pickPoint;
        private Color color = Color.white;
        private Gradient gradient = new();
        private AnimationCurve curve = AnimationCurve.Linear(0, 0, 1, 1);

        private void OnGUI() {
            GUI.enabled = true;
            EditorGUI.indentLevel = 0;
            EditorGUIUtility.labelWidth = 100;
            var rect = new Rect(10, 10, 300, 20);
            pickPoint = GUIUtility.GUIToScreenPoint(new Vector2(220, 20)) - position.position;
            if (picker is "Color") color = EditorGUI.ColorField(rect, color);
            else if (picker is "Gradient Editor") gradient = EditorGUI.GradientField(rect, gradient);
            else curve = EditorGUI.CurveField(rect, curve);
        }
    }

    internal sealed class UIRootSaveProbe : AssetModificationProcessor {
        internal static readonly Dictionary<string, int> assetWrites = new();

        private static string[] OnWillSaveAssets(string[] paths) {
            foreach (var path in paths) {
                if (assetWrites.TryGetValue(path, out var count)) assetWrites[path] = count + 1;
            }
            return paths;
        }
    }
}