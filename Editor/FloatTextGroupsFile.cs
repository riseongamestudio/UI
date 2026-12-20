using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RiseOn.Core.Editor;
using UnityEditor;
using UnityEngine;

namespace RiseOn.UI.Editor {
    /// <summary>FloatText publishes identities in its own additionalfile; applying preload groups never publishes text groups.</summary>
    internal static class FloatTextGroupsFile {
        internal const string Path = "Assets/RiseOn/UI/Generated/FloatTextGroups.RiseOnUIGenerator.additionalfile";
        internal static bool ValidName(string name) => UIGroupNames.Valid(name) && name is not "None" and not "FloatTextGroup";

        internal static IEnumerable<SettingsIssue> Issues(UISettings settings) => Issues(settings, settings.floatTextGroups);

        private static IEnumerable<SettingsIssue> Issues(UISettings settings, IEnumerable<UISettings.FloatTextGroupDefinition> groups, bool runtime = true) {
            var names = new HashSet<string>(StringComparer.Ordinal);
            var numbers = new HashSet<int>();
            foreach (var group in groups) {
                if (!ValidName(group.name)) yield return Issue($"FloatText group '{group.name}' must be a C# identifier and cannot be None, FloatTextGroup, UIGroup, or value__.");
                if (!names.Add(group.name ?? "")) yield return Issue($"FloatText group name '{group.name}' is listed more than once.");
                if (group.number <= 0 || !numbers.Add(group.number)) yield return Issue($"FloatText group '{group.name}' needs a unique positive persistent number. Remove and re-add the invalid group.");
                if (!runtime) continue;
                if (!Enum.IsDefined(typeof(FloatTextOverlap), group.overlap)) yield return Issue($"FloatText group '{group.name}' has an invalid Overlap.");
                if (group.overlap is FloatTextOverlap.Queue && (float.IsNaN(group.gap) || float.IsInfinity(group.gap) || group.gap < 0)) yield return Issue($"FloatText group '{group.name}' needs a finite nonnegative Gap.");
            }

            static SettingsIssue Issue(string message) => new(BuildTarget.NoTarget, true, message, "Edit FloatText", () => SessionState.SetBool(FloatTextSettings.Key, true));
        }

        internal static int NewNumber(UISettings settings) {
            while (true) {
                var number = BitConverter.ToInt32(Guid.NewGuid().ToByteArray(), 0) & int.MaxValue;
                if (number > 0 && settings.floatTextGroups.All(group => group.number != number)) return number;
            }
        }

        internal static string Text(UISettings settings) => string.Concat(settings.floatTextGroups.OrderBy(group => group.number).Select(group => $"{group.number} {group.name}\n"));
        private static string FileText() => File.Exists(Path) ? File.ReadAllText(UIFilePath.ForIO(Path)) : "";
        internal static bool IsCurrent(UISettings settings) => UIGroupPublication.IsCurrent(Path, settings.floatTextGroups.Select(group => (group.number, group.name)), true);
        internal static bool IsCurrent(UISettings settings, int number) => UIGroupPublication.IsCurrent(Path, settings.floatTextGroups.Select(group => (group.number, group.name)), true, number);

        internal static bool CanApply(UISettings settings, int? number = null) {
            if (settings == null || number.HasValue && RevertProblem() != null) return false;
            return !Issues(settings, Output(settings, number), false).Any();
        }

        private static List<UISettings.FloatTextGroupDefinition> Output(UISettings settings, int? number) {
            return UIGroupPublication.Output(Path, settings.floatTextGroups.Select(group => (group.number, group.name)), true, number)
                .Select(group => new UISettings.FloatTextGroupDefinition { number = group.Number, name = group.Name }).ToList();
        }

        internal static void Apply(UISettings settings, int? number = null) {
            if (settings == null) return;
            var groups = Output(settings, number);
            if (Issues(settings, groups, false).Any()) throw new InvalidOperationException("Fix the identity issues in the selected output before applying.");
            var text = string.Concat(groups.OrderBy(group => group.number).Select(group => $"{group.number} {group.name}\n"));
            var plan = new UIEditPlan("Apply FloatText group identities");
            plan.Files(Path);
            plan.Change(() => {
                Directory.CreateDirectory(UIFilePath.ForIO(System.IO.Path.GetDirectoryName(Path)!));
                File.WriteAllText(UIFilePath.ForIO(Path), text, new UTF8Encoding(false));
                AssetDatabase.Refresh();
            });
            plan.Apply();
        }

        internal static string RevertProblem() => UIGroupPublication.RevertProblem(Path, true);

        internal static void Revert(UISettings settings, int? number = null) {
            if (settings == null) return;
            var published = UIGroupPublication.Read(Path, true);
            var restored = new List<UISettings.FloatTextGroupDefinition>();
            foreach (var identity in published) {
                var group = settings.floatTextGroups.SingleOrDefault(item => item.number == identity.Number)
                    ?? new UISettings.FloatTextGroupDefinition { number = identity.Number };
                restored.Add(group);
            }
            UIEditPlan.Settings(settings, "Revert FloatText group identities", () => {
                if (number is { } selected) {
                    var identity = published.SingleOrDefault(item => item.Number == selected);
                    var current = settings.floatTextGroups.SingleOrDefault(item => item.number == selected);
                    if (identity.Name == null) { if (current != null) settings.floatTextGroups.Remove(current); }
                    else {
                        current ??= new UISettings.FloatTextGroupDefinition { number = selected };
                        current.name = identity.Name;
                        if (!settings.floatTextGroups.Contains(current)) settings.floatTextGroups.Add(current);
                    }
                } else {
                    for (var i = 0; i < published.Count; ++i) restored[i].name = published[i].Name;
                    settings.floatTextGroups = restored;
                }
            }).Apply();
        }

        internal static List<(string From, string To)> Renames(UISettings settings) {
            var old = new Dictionary<int, string>();
            foreach (var line in FileText().Split('\n')) {
                var parts = line.Trim().Split(' ');
                if (parts.Length == 2 && int.TryParse(parts[0], out var number)) old[number] = parts[1];
            }
            return settings.floatTextGroups.Where(group => old.TryGetValue(group.number, out var name) && name != group.name)
                .Select(group => (old[group.number], group.name)).ToList();
        }

        // Reuse the assembly/source/reference fingerprint used by the preload group workflow.
        internal static string Revision(UISettings settings) => FileText() + "\0" + UIGroupsFile.Revision(settings);

        internal static void Refactor(UISettings settings, CodeRename.Plan preview, string revision) {
            try {
                EditorUtility.DisplayProgressBar("Refactor FloatText group references", "Checking the preview is current, then applying references", .1f);
                if (settings == null || preview == null || IsCurrent(settings) || !CanApply(settings) || Revision(settings) != revision)
                    throw new InvalidOperationException("FloatText rename preview is stale. Preview again.");
                var plan = new UIEditPlan("Refactor FloatText group references");
                plan.Files(preview.Paths.ToArray());
                plan.Change(() => CodeRename.Apply(preview));
                plan.Apply();
            } finally { EditorUtility.ClearProgressBar(); }
        }
    }
}