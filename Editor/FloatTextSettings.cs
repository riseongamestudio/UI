using System;
using System.Linq;
using System.Collections.Generic;
using RiseOn.Core.Editor;
using Sirenix.OdinInspector;
using UnityEditor;
using UnityEngine;


namespace RiseOn.UI.Editor {
    internal static class FloatTextSettings {
        internal const string Key = "RiseOn.UI.FloatText";
        private static CodeRename.Plan preview;
        private static Vector2 previewScroll;
        private static string revision;
        private static string previewStamp;
        private static SectionRows rows = new();
        // Fold state follows the persistent group number across redraws, Undo and managed reloads.
        // While invalid duplicate numbers are being edited, keep each row independently foldable.
        // Invalid duplicate numbers have no persistent identity. Give each live object a
        // weakly held token so an edit or reorder cannot move its fold to a sibling.
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<UISettings.FloatTextGroupDefinition, string> duplicateIds = new();
        internal static string[] FoldKeys(UISettings settings, UnityEngine.EntityId id) {
            var groups = settings.floatTextGroups;
            var keys = new string[groups.Count];
            var first = new Dictionary<int, int>(groups.Count);
            Dictionary<string, int> duplicates = null;
            for (var i = 0; i < groups.Count; i++) {
                var number = groups[i].number;
                if (first.TryGetValue(number, out var original)) {
                    duplicates ??= new Dictionary<string, int>();
                    if (original >= 0) {
                        keys[original] = DuplicateKey(original);
                        first[number] = -1;
                    }
                    keys[i] = DuplicateKey(i);
                } else {
                    first.Add(number, i);
                    keys[i] = $"{Key}.{id}.{number}";
                }
            }
            return keys;

            string DuplicateKey(int index) {
                var group = groups[index];
                var token = duplicateIds.GetValue(group, _ => Guid.NewGuid().ToString("N"));
                var prefix = $"{Key}.{id}.{group.number}.{token}";
                duplicates.TryGetValue(prefix, out var ordinal);
                duplicates[prefix] = ordinal + 1;
                return $"{prefix}.{ordinal}";
            }
        }

        internal static void Release() { preview = null; revision = null; rows = new SectionRows(); }

        internal static void Draw(UISettings settings) {
            var settingsId = settings.GetEntityId();
            var epoch = UISettingsProvider.PageEpoch;
            using var section = Section.Foldout(Key, "FloatText", "Explicit overlap groups; owner separates Replace and Queue. None always overlaps freely.", buttons: 1, padded: false, onFold: (open, recursive) => {
                var current = EditorUtility.EntityIdToObject(settingsId) as UISettings;
                if (!recursive || epoch != UISettingsProvider.PageEpoch || current == null) return;
                foreach (var key in FoldKeys(current, settingsId)) SessionState.SetBool(key, open);
            }, showArrow: settings.floatTextGroups.Count > 0);
            UISettingsProvider.Observe("FloatText", GUILayoutUtility.GetLastRect());
            if (section.Button(0, SdfIconType.Plus, "Add a FloatText group")) {
                AddGroup(settingsId);
                SessionState.SetBool(Key, true);
                preview = null;
            }
            if (!section.Open) return;
            if (!FloatTextGroupsFile.IsCurrent(settings)) {
                var actions = new List<(GUIContent, bool)>();
                if (FloatTextGroupsFile.CanApply(settings)) actions.Add((new GUIContent("Apply"), true));
                if (FloatTextGroupsFile.RevertProblem() == null) actions.Add((new GUIContent("Revert", "Restore the published group identities"), true));
                const string PendingMessage = "FloatText groups have unapplied changes. Apply updates FloatTextGroup. Revert restores published names and IDs. Use Preview renames to update scripts.";
                var picked = HelpBoxUtility.Draw(PendingMessage, MessageType.Warning, actions.ToArray());
                if (picked >= 0) {
                    if (actions[picked].Item1.text is "Revert") FloatTextGroupsFile.Revert(settings);
                    else FloatTextGroupsFile.Apply(settings);
                    preview = null;
                    GUIUtility.ExitGUI();
                }
                DrawRenames(settings);
            }
            // SectionRows keeps delegates between draws. Keep identities weak, including plain managed group data.
            var foldKeys = FoldKeys(settings, settingsId);
            var snapshot = settings.floatTextGroups.Select(static group => new WeakReference<UISettings.FloatTextGroupDefinition>(group)).ToArray();
            rows.Draw(settings.floatTextGroups.Count, index => {
                var current = EditorUtility.EntityIdToObject(settingsId) as UISettings;
                if (epoch != UISettingsProvider.PageEpoch || current == null || index >= current.floatTextGroups.Count || index >= foldKeys.Length) return;
                var group = current.floatTextGroups[index];
                var line = SectionRows.MarkFirstRow(EditorGUILayout.GetControlRect());
                UIGroupDuplication.Draw(line, current, group);
                var key = foldKeys[index];
                var open = Section.EditableTitle(line, SessionState.GetBool(key, false), group.name,
                    $"Persistent number: {group.number}", out var name, out var arrow, out var nameRect);
                SessionState.SetBool(key, open);
                UISettingsProvider.Observe("FloatText fold", arrow);
                UISettingsProvider.Observe("FloatText name", nameRect);
                if (name != null && name.Trim() != group.name) Change(current, group, () => group.name = name.Trim());
                try {
                    if (Section.BeginFade(key, open)) {
                        var overlapRect = EditorGUILayout.GetControlRect();
                        UISettingsProvider.Observe("Overlap", overlapRect);
                        var overlapField = EditorGUI.PrefixLabel(overlapRect, new GUIContent("Overlap"));
                        UISettingsProvider.Observe("Overlap value", overlapField);
                        ChoiceFieldUtility.Enum(overlapField, group.overlap,
                            picked => {
                                var target = EditorUtility.EntityIdToObject(settingsId) as UISettings;
                                if (epoch != UISettingsProvider.PageEpoch || !Matches(target, index, snapshot)) return;
                                if (target.floatTextGroups[index].overlap != (FloatTextOverlap)picked)
                                    Change(target, target.floatTextGroups[index], () => target.floatTextGroups[index].overlap = (FloatTextOverlap)picked);
                            });
                        if (group.overlap is FloatTextOverlap.Queue) {
                            var gapRect = EditorGUILayout.GetControlRect();
                            UISettingsProvider.Observe("Gap", gapRect);
                            EditorGUI.BeginChangeCheck();
                            var gap = EditorGUI.FloatField(gapRect, "Gap (seconds)", group.gap);
                            if (EditorGUI.EndChangeCheck() && !group.gap.Equals(Mathf.Max(0f, gap)))
                                Change(current, group, () => group.gap = Mathf.Max(0f, gap));
                        }
                        UISettingsProvider.DrawItemActions(current, group.number, true);
                    }
                } finally { Section.EndFade(); }
            }, "Add a group to configure Replace or Queue.", move: (from, to) => {
                var current = EditorUtility.EntityIdToObject(settingsId) as UISettings;
                if (from == to || epoch != UISettingsProvider.PageEpoch || !Matches(current, from, snapshot) || !Matches(current, to, snapshot)) return;
                UIEditPlan.Settings(current, "Move FloatText group", () => {
                    var group = current.floatTextGroups[from];
                    current.floatTextGroups.RemoveAt(from);
                    current.floatTextGroups.Insert(to, group);
                }).Apply();
            }, remove: index => {
                var current = EditorUtility.EntityIdToObject(settingsId) as UISettings;
                if (epoch != UISettingsProvider.PageEpoch || !Matches(current, index, snapshot)) return;
                var group = current.floatTextGroups[index];
                var message = RemovalMessage(group);
                if (EditorUtility.DisplayDialog("Remove FloatText group", message, "Remove", "Keep")
                    && epoch == UISettingsProvider.PageEpoch && Matches(current, index, snapshot) && message == RemovalMessage(group)) Change(current, group, () => current.floatTextGroups.Remove(group));
            }, marksFirstRow: true);

            // A separate closure scope prevents the retained row delegates from capturing the settings parameter.
            static void AddGroup(UnityEngine.EntityId settingsId) {
                var current = EditorUtility.EntityIdToObject(settingsId) as UISettings;
                if (current == null) return;
                var added = new UISettings.FloatTextGroupDefinition {
                    number = FloatTextGroupsFile.NewNumber(current),
                    name = NewName(current)
                };
                UIEditPlan.Settings(current, "Add FloatText group", () => current.floatTextGroups.Add(added)).Apply();
                SessionState.SetBool($"{Key}.{settingsId}.{added.number}", true);
            }

            static bool Matches(UISettings settings, int index, WeakReference<UISettings.FloatTextGroupDefinition>[] snapshot) {
                return settings != null && index >= 0 && index < snapshot.Length
                && index < settings.floatTextGroups.Count && snapshot[index].TryGetTarget(out var original) && ReferenceEquals(settings.floatTextGroups[index], original);
            }

            static void Change(UISettings settings, UISettings.FloatTextGroupDefinition group, Action change) {
                if (settings == null || !settings.floatTextGroups.Contains(group)) return;
                UIEditPlan.Settings(settings, "Edit FloatText group", change).Apply();
                preview = null;
            }

            static void DrawRenames(UISettings settings) {
                if (!FloatTextGroupsFile.CanApply(settings) || FloatTextGroupsFile.Renames(settings).Count == 0) { preview = null; return; }
                if (GUILayout.Button("Preview renames")) {
                    previewStamp = UIGroupsFile.PreviewStamp(settings);
                    try {
                        EditorUtility.DisplayProgressBar("Preview FloatText renames", "Fingerprinting project inputs", .05f);
                        revision = FloatTextGroupsFile.Revision(settings);
                        EditorUtility.DisplayProgressBar("Preview FloatText renames", "Validating every script and resolving references", .25f);
                        preview = CodeRename.Preview(typeof(FloatTextGroup), FloatTextGroupsFile.Renames(settings));
                        EditorUtility.DisplayProgressBar("Preview FloatText renames", "Checking inputs and preparing preview", .9f);
                        if (revision != FloatTextGroupsFile.Revision(settings)) { preview = null; throw new InvalidOperationException("FloatText inputs changed during Preview."); }
                        UIRefactorPreview.Prepare(preview).MeasureWidth();
                    } finally { EditorUtility.ClearProgressBar(); }
                }
                if (preview == null) return;
                if (previewStamp != UIGroupsFile.PreviewStamp(settings)) { preview = null; return; }
                UISettingsProvider.DrawRefactorPreview(preview, ref previewScroll);
                if (preview.Paths.Count > 0 && GUILayout.Button("Refactor") && EditorUtility.DisplayDialog("Refactor FloatText group references",
                    $"Write {preview.Paths.Count} files ({preview.TotalReferences} references)?", "Refactor", "Cancel")) {
                    try { FloatTextGroupsFile.Refactor(settings, preview, revision); } finally { preview = null; }
                    GUIUtility.ExitGUI();
                }
            }

            static string NewName(UISettings settings) {
                var name = "Group";
                for (var i = 1; settings.floatTextGroups.Any(group => group.name == name); i++) name = "Group" + i;
                return name;
            }
        }

        internal static string RemovalMessage(UISettings.FloatTextGroupDefinition group) {
            var usages = UIGroupUsage.FindFloatText(group.number, group.name);
            return $"Remove {group.name} ({group.number})? Update these references before Apply.\n\n{(usages.Count is 0 ? "No source or serialized usages found." : string.Join("\n", usages))}";
        }
    }
}