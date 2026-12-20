using System.Collections.Generic;
using System.Linq;
using Sirenix.OdinInspector.Editor;
using RiseOn.Core.Editor;
using RiseOn.Core.Editor.SearchWindow;
using UnityEditor;
using UnityEngine;

namespace RiseOn.UI.Editor {
    [InitializeOnLoad]
    internal static class PanelMembers {
        private static readonly string[] names = { nameof(Panel<Unit>.backdrop), nameof(Panel<Unit>.content) };

        static PanelMembers() {
            UnityEditor.Editor.finishedDefaultHeaderGUI += DrawIssues;
        }

        internal static IEnumerable<SettingsIssue> Issues(UIElement element) {
            foreach (var problem in element.Problems()) yield return new SettingsIssue(BuildTarget.NoTarget, true, problem,
                "Open Prefab", () => { if (element != null) AssetDatabase.OpenAsset(element.gameObject); }, element);
            if (element is not IPanel) yield break;
            using var serialized = new SerializedObject(element);
            foreach (var name in names) {
                using var property = serialized.FindProperty(name);
                var member = property.objectReferenceValue as Component;
                if (member == null || member.transform == element.transform || member.transform.IsChildOf(element.transform)) continue;
                var field = name;
                yield return new SettingsIssue(BuildTarget.NoTarget, true,
                    $"{element.name}: {ObjectNames.NicifyVariableName(name)} must be the panel root or one of its children.",
                    "Use panel root", () => Clear(element, field), element, field);
            }
        }

        internal static void Clear(UIElement element, string name) {
            using var serialized = new SerializedObject(element);
            using var property = serialized.FindProperty(name);
            property.objectReferenceValue = null;
            serialized.ApplyModifiedProperties();
            if (AssetDatabase.Contains(element)) UIEditPlan.Request(element);
        }

        private static void DrawIssues(UnityEditor.Editor editor) {
            foreach (var target in editor.targets) {
                if (target is UIElement element) SettingsIssue.Draw(Issues(element));
            }
        }
    }

    [DrawerPriority(0, 0, 2001)]
    internal sealed class PanelMemberDrawer<T> : OdinAttributeDrawer<PanelMemberAttribute, T> where T : Component {
        protected override void DrawPropertyLayout(GUIContent label) {
            var position = EditorGUILayout.GetControlRect(label != null);
            if (label != null) position = EditorGUI.PrefixLabel(position, label);
            var mixed = ValueEntry.ValueState is PropertyValueState.PrimitiveValueConflict or PropertyValueState.ReferenceValueConflict;
            UISettingsProvider.ObjectField(position, mixed ? null : ValueEntry.SmartValue, mixed ? "?" : EmptyLabel(Attribute.RootFallback), Open);

            void Open(Rect anchor) {
                var property = Property;
                var roots = property.Tree.WeakTargets.OfType<Component>().ToArray();
                ChoiceSearchWindow.Open(anchor, label?.text ?? property.NiceName, Choices(roots, Attribute.RootFallback), (T picked) => {
                    // The hierarchy can change while a picker is open.
                    property.Tree.DelayActionUntilRepaint(() => {
                        if (!Valid(roots, picked)) return;
                        property.ValueEntry.WeakSmartValue = picked;
                    });
                }, selected: mixed ? null : ValueEntry.SmartValue);
            }
        }

        internal static IEnumerable<SearchChoice<T>> Choices(Component[] roots, bool rootFallback = true) {
            yield return new SearchChoice<T>(EmptyLabel(rootFallback), null);
            if (roots.Length is 0 || roots[0] == null) yield break;
            foreach (var candidate in roots[0].GetComponentsInChildren<T>(true)) {
                if (!Valid(roots, candidate)) continue;
                var path = candidate.transform == roots[0].transform ? roots[0].name : AnimationUtility.CalculateTransformPath(candidate.transform, roots[0].transform);
                yield return new SearchChoice<T>(path + " (" + candidate.GetType().Name + ")", candidate, icon: () => AssetPreview.GetMiniThumbnail(candidate));
            }
        }

        private static string EmptyLabel(bool rootFallback) {
            return rootFallback ? "Panel root" : "None";
        }

        private static bool Valid(Component[] roots, T candidate) {
            return roots.Length > 0 && roots.All(root => root != null && (ReferenceEquals(candidate, null)
                || candidate != null && (candidate.transform == root.transform || candidate.transform.IsChildOf(root.transform))));
        }
    }

    [DrawerPriority(0, 0, 2001)]
    internal sealed class BusyIndicatorSwapDrawer : OdinValueDrawer<BusyIndicatorLayer.SwapStyle> {
        protected override void DrawPropertyLayout(GUIContent label) {
            var rect = EditorGUILayout.GetControlRect(label != null);
            if (label != null) rect = EditorGUI.PrefixLabel(rect, label);
            var previousMixed = EditorGUI.showMixedValue;
            EditorGUI.showMixedValue = ValueEntry.ValueState is PropertyValueState.PrimitiveValueConflict;
            try { ChoiceFieldUtility.Enum(rect, Property); }
            finally { EditorGUI.showMixedValue = previousMixed; }
        }
    }
}