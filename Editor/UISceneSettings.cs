using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using RiseOn.Core.Editor;
using RiseOn.Core.Editor.SearchWindow;
using Sirenix.OdinInspector;
using UnityEditor;
using UnityEditor.Build.Profile;
using UnityEngine;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;


namespace RiseOn.UI.Editor {
    /// <summary>The Scene-aware editor supplies the optional HUD controls and validation.</summary>
    internal static class UISceneField {
        internal static Action<UISettings, UISettings.ScenePreload, Rect> DrawHud { get; set; }
        internal static Func<UISettings, IEnumerable<SettingsIssue>> HudIssues { get; set; }
    }

    internal static class UISceneSettings {
        internal const string Key = "RiseOn.UI.Scene";
        internal const string Package = "com.riseon.scene";
        internal const string Version = "5.0.0";
        private static SectionRows rows = new();
        private static readonly PackAdapter scene = new("Scene", Package, "../Scene");
        private static readonly PackAdapters adapters = new(typeof(UISettings), scene);
        private static int epoch;

        internal static Func<bool> CapturePick(UISettings settings, UISettings.ScenePreload row = null) {
            var revision = epoch;
            var page = UISettingsProvider.PageEpoch;
            var owner = new WeakReference<UISettings>(settings);
            var list = new WeakReference<List<UISettings.ScenePreload>>(settings.scenePreloads);
            var entry = row == null ? null : new WeakReference<UISettings.ScenePreload>(row);
            var guid = row?.sceneGuid;
            var groups = row?.groups == null ? null : new WeakReference<List<UIGroup>>(row.groups);
            return () => {
                if (revision != epoch || page != UISettingsProvider.PageEpoch || !GUI.enabled || !Available
                    || UISceneField.DrawHud == null || Application.isPlaying || !owner.TryGetTarget(out var current)
                    || current == null || current != UISettingsProvider.Find() || !list.TryGetTarget(out var original)
                    || !ReferenceEquals(current.scenePreloads, original)) return false;
                return entry == null || entry.TryGetTarget(out var target) && original.Contains(target) && target.sceneGuid == guid
                    && (groups == null ? target.groups == null : groups.TryGetTarget(out var values) && ReferenceEquals(target.groups, values));
            };
        }

        internal static bool Available => PackageInfo.FindForPackageName(Package) is { } info && Supports(info.version);
        private static BuildProfile sceneProfile;
        private static Dictionary<string, string> scenes;

        internal static void InvalidateScenes() {
            scenes = null;
        }

        private static Dictionary<string, string> EnabledScenes(bool fresh = false) {
            var profile = BuildProfile.GetActiveBuildProfile();
            if (!fresh && scenes != null && sceneProfile == profile) return scenes;
            var input = profile != null && profile.overrideGlobalScenes ? profile.scenes : EditorBuildSettings.globalScenes;
            var inventory = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var scene in input) {
                if (!scene.enabled) continue;
                var guid = AssetDatabase.AssetPathToGUID(scene.path);
                if (!string.IsNullOrEmpty(guid)) inventory.TryAdd(guid, scene.path);
            }
            if (fresh) return inventory;
            sceneProfile = profile;
            return scenes = inventory;
        }

        internal static bool Supports(string version) {
            var match = Regex.Match(version ?? "", @"^5\.(0|[1-9]\d*)\.(0|[1-9]\d*)(-[0-9A-Za-z.-]+)?(\+[0-9A-Za-z.-]+)?$");
            return match.Success && !(match.Groups[1].Value is "0" && match.Groups[2].Value is "0" && match.Groups[3].Success);
        }

        internal static IEnumerable<SettingsIssue> Issues(UISettings settings, bool includeHudIssues = true, bool fresh = false) {
            var installed = PackageInfo.FindForPackageName(Package);
            if (installed != null && !Available) yield return Issue("UI Scene preloads require com.riseon.scene >=5.0.0 <6.0.0; installed " + installed.version + ".");
            if (!Available || settings == null) yield break;
            if (includeHudIssues && UISceneField.HudIssues != null) foreach (var issue in UISceneField.HudIssues(settings)) yield return issue;
            if (settings.scenePreloads.Count is 0) yield break;
            var enabled = EnabledScenes(fresh);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var settingsId = settings.GetEntityId();
            foreach (var row in settings.scenePreloads) {
                if (row == null) { yield return Issue("A UI Scene preload row is missing."); continue; }
                if (!seen.Add(row.sceneGuid ?? "")) yield return Issue("Duplicate UI Scene preload: " + row.sceneGuid);
                if (!enabled.ContainsKey(row.sceneGuid ?? "")) yield return Issue("UI Scene preload refers to a missing or disabled scene: " + row.sceneGuid);
                if (row.groups == null) { yield return Issue("UI Scene preload has a missing group list: " + row.sceneGuid); continue; }
                foreach (var group in row.groups.Distinct()) {
                    if (settings.groups.Any(item => item.number == (int)group)) continue;
                    var guid = row.sceneGuid;
                    var owner = new WeakReference<UISettings.ScenePreload>(row);
                    yield return new SettingsIssue(BuildTarget.NoTarget, true, $"Scene {guid} refers to missing UI group {(int)group}.", "Remove missing group",
                        () => RemoveMissing(settingsId, owner, group));
                }
            }

            static SettingsIssue Issue(string message) {
                return new SettingsIssue(BuildTarget.NoTarget, true, message, "Edit Scene", () => SessionState.SetBool(Key, true));
            }

            static void RemoveMissing(UnityEngine.EntityId id, WeakReference<UISettings.ScenePreload> owner, UIGroup group) {
                var settings = EditorUtility.EntityIdToObject(id) as UISettings;
                if (settings == null || !owner.TryGetTarget(out var row) || !settings.scenePreloads.Contains(row)
                    || row.groups == null || !row.groups.Contains(group) || settings.groups.Any(item => item.number == (int)group)) return;
                UIEditPlan.Settings(settings, "Remove missing UI scene group", () => {
                    row.groups.RemoveAll(value => value == group);
                }).Apply();
            }
        }

        internal static void Draw(UISettings settings) {
            adapters.Load();
            var settingsId = settings != null ? settings.GetEntityId() : default;
            var currentEpoch = epoch;
            var available = Available && UISceneField.DrawHud != null;
            var enabled = available && settings != null ? EnabledScenes() : null;
            using var section = Section.Foldout(Key, "Scene", "Preload destination groups before activation and optionally switch the HUD after a successful transition. None keeps the current HUD.", buttons: 1, padded: false, showArrow: settings != null && settings.scenePreloads.Count > 0);
            UISettingsProvider.Observe("Scene", GUILayoutUtility.GetLastRect());
            using (new EditorGUI.DisabledScope(!available || settings == null || Application.isPlaying)) {
                var used = settings != null ? settings.scenePreloads.Where(row => row != null).Select(row => row.sceneGuid ?? "").ToHashSet() : null;
                var hasChoices = enabled != null && used.Count(enabled.ContainsKey) < enabled.Count;
                using (new EditorGUI.DisabledScope(!hasChoices)) {
                    if (section.Button(0, SdfIconType.Plus, hasChoices ? "Add a scene preload" : "Every enabled scene is in the list already.") && hasChoices) {
                        var choices = enabled.Where(item => !used.Contains(item.Key))
                            .Select(item => new SearchChoice<string>(System.IO.Path.GetFileNameWithoutExtension(item.Value), item.Key)).ToArray();
                        var canPick = CapturePick(settings);
                        ChoiceSearchWindow.Open(section.Bar, "Add scene preload", choices, (string guid) => {
                            if (canPick()) Add(settingsId, guid);
                        }, search: choices.Length > 12);
                    }
                }
            }
            if (!section.Open) return;
            if (!available) {
                using (new EditorGUI.DisabledScope(true)) {
                    HelpBoxUtility.Draw("Install RiseOn Scene 4.x to configure scene preloads. Saved mappings stay in UI settings.", MessageType.Info);
                }
                if (PackageInfo.FindForPackageName(Package) == null) {
                    var row = adapters.Missing(scene);
                    var versions = row.Versions?.Where(Supports).ToArray();
                    var latest = versions?.FirstOrDefault() ?? Version;
                    PackageRow.Draw(EditorGUILayout.GetControlRect(), new PackageRow("Scene", null, latest, () => Install(latest), null, versions: versions, installVersion: Install));
                }
            }
            if (settings == null) {
                using (new EditorGUI.DisabledScope(true)) EditorGUILayout.LabelField("Create UI settings to configure scene preloads.", EditorStyles.wordWrappedLabel);
                return;
            }
            using (new EditorGUI.DisabledScope(!available || Application.isPlaying)) {
                var snapshot = settings.scenePreloads.ToArray();
                rows.Draw(snapshot.Length, index => {
                    var row = Resolve(settingsId, currentEpoch, index, snapshot);
                    if (row == null) return;
                    var current = EditorUtility.EntityIdToObject(settingsId) as UISettings;
                    var sceneRect = SectionRows.MarkFirstRow(EditorGUILayout.GetControlRect(), out var sceneLabel);
                    GUI.Label(sceneLabel, "Scene");
                    var canPick = CapturePick(current, row);
                    if (available) DrawSceneChoice(enabled, sceneRect, row.sceneGuid, guid => { if (canPick()) ChangeScene(settingsId, currentEpoch, index, snapshot, guid); });
                    else {
                        var asset = AssetDatabase.LoadAssetAtPath<SceneAsset>(AssetDatabase.GUIDToAssetPath(row.sceneGuid));
                        if (asset != null || string.IsNullOrEmpty(row.sceneGuid)) EditorGUI.ObjectField(sceneRect, GUIContent.none, asset, typeof(SceneAsset), false);
                        else EditorGUI.LabelField(sceneRect, "Missing scene: " + row.sceneGuid);
                    }
                    UISettingsProvider.Observe("Preload scene: " + index, sceneRect);
                    var hudRect = EditorGUILayout.GetControlRect();
                    if (available && UISceneField.DrawHud != null) UISceneField.DrawHud(current, row, hudRect);
                    else {
                        var hudField = EditorGUI.PrefixLabel(hudRect, new GUIContent("HUD"));
                        EditorGUI.DropdownButton(hudField, new GUIContent(row.hud.IsMissing ? "Missing HUD" : row.hud.Type?.Name ?? "None"), FocusType.Keyboard);
                    }
                    UISettingsProvider.Observe("HUD: " + index, hudRect);
                    if (row.groups == null) { EditorGUILayout.LabelField("Groups", "Missing group list"); return; }
                    var rect = EditorGUILayout.GetControlRect();
                    var field = EditorGUI.PrefixLabel(rect, new GUIContent("Groups"));
                    var text = row.groups.Count is 0 ? "None" : string.Join(", ", row.groups.Select(value => current.groups.FirstOrDefault(group => group.number == (int)value)?.name ?? $"Missing group: {(int)value}"));
                    if (EditorGUI.DropdownButton(field, new GUIContent(text), FocusType.Keyboard)) {
                        ChoiceSearchWindow.OpenToggles(field, "Preload groups",
                            current.groups.Select(group => new SearchChoice<int>(group.name, group.number)),
                            number => canPick() && Resolve(settingsId, currentEpoch, index, snapshot)?.groups?.Contains((UIGroup)number) is true,
                            (int number) => { if (canPick()) Toggle(settingsId, currentEpoch, index, snapshot, number); });
                    }
                    UISettingsProvider.Observe(text, field);
                }, "Add a scene and choose its preload groups.",
                    move: (from, to) => Move(settingsId, currentEpoch, snapshot, from, to),
                    remove: index => Remove(settingsId, currentEpoch, snapshot, index), marksFirstRow: true);
            }

            static void DrawSceneChoice(Dictionary<string, string> enabled, Rect rect, string current, Action<string> change) {
                current ??= "";
                var found = enabled.TryGetValue(current, out var path);
                var missing = current.Length > 0 && !found;
                var label = found ? System.IO.Path.GetFileNameWithoutExtension(path) : missing ? "Missing / disabled: " + current : "None";
                var color = GUI.color;
                if (missing) GUI.color = new Color(1, .4f, .4f);
                bool open;
                try { open = EditorGUI.DropdownButton(rect, new GUIContent(label, path), FocusType.Keyboard); }
                finally { GUI.color = color; }
                if (open) {
                    var choices = new List<SearchChoice<string>> { new("None", "") };
                    foreach (var item in enabled) choices.Add(new SearchChoice<string>(System.IO.Path.GetFileNameWithoutExtension(item.Value), item.Key));
                    ChoiceSearchWindow.Open(rect, "Scene", choices, change, selected: current);
                }
                var input = Event.current;
                if (!(input.type is EventType.DragUpdated or EventType.DragPerform) || !rect.Contains(input.mousePosition)) return;
                var dragged = DragAndDrop.objectReferences;
                if (dragged.Length is not 1 || dragged[0] is not SceneAsset scene) return;
                var guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(scene));
                var allowed = enabled.ContainsKey(guid);
                DragAndDrop.visualMode = allowed ? DragAndDropVisualMode.Copy : DragAndDropVisualMode.Rejected;
                if (allowed && input.type is EventType.DragPerform) {
                    DragAndDrop.AcceptDrag();
                    change(guid);
                }
                input.Use();
            }

            static void Install(string version) { PackageJobs.Change("Installing Scene", new[] { Package + "@" + version }, null); }

            static void Add(UnityEngine.EntityId id, string guid) {
                var settings = EditorUtility.EntityIdToObject(id) as UISettings;
                if (settings == null || settings.scenePreloads.Any(row => row != null && row.sceneGuid == guid)) return;
                InvalidateScenes();
                if (!EnabledScenes().ContainsKey(guid)) return;
                UIEditPlan.Settings(settings, "Add UI scene preload", () => settings.scenePreloads.Add(new UISettings.ScenePreload { sceneGuid = guid })).Apply();
            }

            static void Move(UnityEngine.EntityId id, int expectedEpoch, UISettings.ScenePreload[] snapshot, int from, int to) {
                if (Resolve(id, expectedEpoch, from, snapshot) == null || Resolve(id, expectedEpoch, to, snapshot) == null) return;
                var settings = EditorUtility.EntityIdToObject(id) as UISettings;
                UIEditPlan.Settings(settings, "Reorder UI scene preloads", () => {
                    var row = settings.scenePreloads[from];
                    settings.scenePreloads.RemoveAt(from);
                    settings.scenePreloads.Insert(to, row);
                }).Apply();
            }

            static void Remove(UnityEngine.EntityId id, int expectedEpoch, UISettings.ScenePreload[] snapshot, int index) {
                var row = Resolve(id, expectedEpoch, index, snapshot);
                var settings = EditorUtility.EntityIdToObject(id) as UISettings;
                if (row != null) UIEditPlan.Settings(settings, "Remove UI scene preload", () => settings.scenePreloads.Remove(row)).Apply();
            }

            static void ChangeScene(UnityEngine.EntityId id, int expectedEpoch, int index, UISettings.ScenePreload[] snapshot, string guid) {
                var row = Resolve(id, expectedEpoch, index, snapshot);
                var settings = EditorUtility.EntityIdToObject(id) as UISettings;
                if (row == null || (row.sceneGuid ?? "") == guid) return;
                if (!string.IsNullOrEmpty(guid)) {
                    InvalidateScenes();
                    if (!EnabledScenes().ContainsKey(guid)) return;
                }
                UIEditPlan.Settings(settings, "Change UI preload scene", () => row.sceneGuid = guid).Apply();
            }

            static void Toggle(UnityEngine.EntityId id, int expectedEpoch, int index, UISettings.ScenePreload[] snapshot, int number) {
                var row = Resolve(id, expectedEpoch, index, snapshot);
                var settings = EditorUtility.EntityIdToObject(id) as UISettings;
                if (row == null || row.groups == null || !settings.groups.Any(group => group.number == number)) return;
                UIEditPlan.Settings(settings, "Change UI scene preload groups", () => {
                    if (!row.groups.Remove((UIGroup)number)) row.groups.Add((UIGroup)number);
                }).Apply();
            }

            static UISettings.ScenePreload Resolve(UnityEngine.EntityId id, int expectedEpoch, int index, UISettings.ScenePreload[] snapshot) {
                var settings = EditorUtility.EntityIdToObject(id) as UISettings;
                return expectedEpoch == epoch && settings != null && index >= 0 && index < settings.scenePreloads.Count && index < snapshot.Length
                    && ReferenceEquals(settings.scenePreloads[index], snapshot[index]) ? settings.scenePreloads[index] : null;
            }
        }

        internal static void Release() { epoch++; rows = new SectionRows(); }
    }
}