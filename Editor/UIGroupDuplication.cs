using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace RiseOn.UI.Editor {
    /// <summary>Row context actions stage settings only; publishing remains an explicit Apply.</summary>
    internal static class UIGroupDuplication {
        internal static void Draw(Rect rect, UISettings settings, UISettings.Group group) {
            if (!ContextClick(rect)) return;
            Show(ForGroup(settings, group));
        }

        internal static void Draw(Rect rect, UISettings settings, UISettings.FloatTextGroupDefinition group) {
            if (!ContextClick(rect)) return;
            Show(ForFloatText(settings, group));
        }

        private static bool ContextClick(Rect rect) => GUI.enabled && !EditorGUIUtility.editingTextField && Event.current.type == EventType.ContextClick
            && rect.Contains(Event.current.mousePosition);

        private static void Show(Action duplicate) {
            var menu = new GenericMenu();
            if (duplicate == null) menu.AddDisabledItem(new GUIContent("Duplicate"));
            else menu.AddItem(new GUIContent("Duplicate"), false, () => duplicate());
            menu.ShowAsContext();
            Event.current.Use();
        }

        internal static Action ForGroup(UISettings settings, UISettings.Group group) => Capture(settings, group,
            group?.number ?? 0, static owner => owner.groups, static source => source.number,
            static (owner, source) => {
                if (source.elementGuids == null || !Published(UIGroupsFile.Path, false, out var published)) return;
                var number = owner.NewGroupNumber();
                while (published.Any(item => item.Number == number)) number = owner.NewGroupNumber();
                var added = new UISettings.Group {
                    number = number,
                    name = NewName(source.name, owner.groups.Select(item => item.name), published),
                    elementGuids = new List<string>(source.elementGuids)
                };
                UIEditPlan.Settings(owner, "Duplicate UI group", () => owner.groups.Insert(owner.groups.IndexOf(source) + 1, added)).Apply();
            });

        internal static Action ForFloatText(UISettings settings, UISettings.FloatTextGroupDefinition group) => Capture(settings, group,
            group?.number ?? 0, static owner => owner.floatTextGroups, static source => source.number,
            static (owner, source) => {
                if (!Published(FloatTextGroupsFile.Path, true, out var published)) return;
                var number = FloatTextGroupsFile.NewNumber(owner);
                while (published.Any(item => item.Number == number)) number = FloatTextGroupsFile.NewNumber(owner);
                var added = new UISettings.FloatTextGroupDefinition {
                    number = number,
                    name = NewName(source.name, owner.floatTextGroups.Select(item => item.name), published),
                    overlap = source.overlap,
                    gap = source.gap
                };
                UIEditPlan.Settings(owner, "Duplicate FloatText group", () => owner.floatTextGroups.Insert(owner.floatTextGroups.IndexOf(source) + 1, added)).Apply();
            });

        // Native menus outlive the drawing event. No retained delegate owns an asset or managed row.
        private static Action Capture<T>(UISettings settings, T source, int number, Func<UISettings, List<T>> rows,
            Func<T, int> numberOf, Action<UISettings, T> duplicate) where T : class {
            if (settings == null || source == null || number <= 0 || !Matches(rows(settings), source, number, numberOf)) return null;
            var owner = new WeakReference<UISettings>(settings);
            var row = new WeakReference<T>(source);
            var id = settings.GetEntityId();
            var epoch = UISettingsProvider.PageEpoch;
            return () => {
                if (!GUI.enabled || EditorGUIUtility.editingTextField || epoch != UISettingsProvider.PageEpoch || !owner.TryGetTarget(out var current) || current == null
                    || !ReferenceEquals(EditorUtility.EntityIdToObject(id), current) || !row.TryGetTarget(out var original)) return;
                var live = rows(current);
                if (numberOf(original) != number || !Matches(live, original, number, numberOf)) return;
                duplicate(current, original);
            };
        }

        private static bool Matches<T>(List<T> rows, T source, int number, Func<T, int> numberOf) where T : class {
            var count = 0;
            var found = false;
            foreach (var item in rows) {
                if (item == null) return false;
                if (numberOf(item) == number) count++;
                found |= ReferenceEquals(item, source);
            }
            return found && count == 1;
        }

        private static bool Published(string path, bool floatText, out List<(int Number, string Name)> published) {
            try { published = UIGroupPublication.Read(path, floatText); return true; }
            catch (InvalidOperationException) { published = null; return false; }
        }

        private static string NewName(string source, IEnumerable<string> current, List<(int Number, string Name)> published) {
            var names = new HashSet<string>(current.Concat(published.Select(item => item.Name)), StringComparer.Ordinal);
            var stem = UIGroupNames.Valid(source) ? source + "Copy" : "GroupCopy";
            var name = stem;
            for (var suffix = 2; names.Contains(name); suffix++) name = stem + suffix;
            return name;
        }
    }
}