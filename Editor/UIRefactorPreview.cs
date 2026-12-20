using System;
using System.Linq;
using System.Runtime.CompilerServices;
using RiseOn.Core.Editor;
using UnityEditor;
using UnityEngine;

namespace RiseOn.UI.Editor {
    internal sealed class UIRefactorPreview {
        private static readonly ConditionalWeakTable<CodeRename.Plan, UIRefactorPreview> cache = new();
        private readonly string summary;
        private readonly string[] rows;
        private float width;
        private bool measured;

        private UIRefactorPreview(CodeRename.Plan plan) {
            rows = plan.Paths.Select(path => $"{path}: {plan.ReferenceCounts[path]} references").ToArray();
            summary = rows.Length is 0 ? "No script references need changes." : $"Refactor will write {rows.Length} files ({plan.TotalReferences} references total):";
        }

        internal static UIRefactorPreview Prepare(CodeRename.Plan plan) => cache.GetValue(plan, value => new UIRefactorPreview(value));

        internal void MeasureWidth() {
            if (measured) return;
            foreach (var row in rows) width = Mathf.Max(width, Mathf.Ceil(EditorStyles.label.CalcSize(new GUIContent(row)).x));
            measured = true;
        }

        internal void Draw(ref Vector2 scroll) {
            HelpBoxUtility.Draw(summary, MessageType.Info);
            UISettingsProvider.Observe(summary, GUILayoutUtility.GetLastRect());
            if (rows.Length is 0) return;
            const float Height = 180;
            var line = Mathf.Ceil(EditorGUIUtility.singleLineHeight);
            var viewport = GUILayoutUtility.GetRect(1, Mathf.Min(Height, rows.Length * line + 18), GUILayout.ExpandWidth(true));
            var content = new Rect(0, 0, Mathf.Max(width, viewport.width - 18), rows.Length * line);
            scroll = GUI.BeginScrollView(viewport, scroll, content);
            try {
                var first = Mathf.Max(0, Mathf.FloorToInt(scroll.y / line));
                var last = Mathf.Min(rows.Length, first + Mathf.CeilToInt(Height / line) + 2);
                for (var i = first; i < last; ++i) {
                    var rect = new Rect(0, i * line, content.width, line);
                    GUI.Label(rect, rows[i], EditorStyles.label);
                    UISettingsProvider.Observe(rows[i], rect);
                }
            } finally { GUI.EndScrollView(); }
        }
    }
}