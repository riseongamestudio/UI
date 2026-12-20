using System;
using System.Collections.Generic;
using System.Linq;
using RiseOn.Core.Editor.SearchWindow;
using RiseOn.Core.Editor;
using Sirenix.OdinInspector.Editor;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;


namespace RiseOn.UI.Editor {
    /// <summary>Both Unity and Odin fields use the same picker and serialized assignment path.</summary>
    [CustomPropertyDrawer(typeof(FloatTextGroup))]
    internal sealed class FloatTextGroupDrawer : PropertyDrawer {
        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label) => FloatTextGroupPicker.Draw(position, property, label);
    }

    internal sealed class FloatTextGroupOdinDrawer : OdinValueDrawer<FloatTextGroup> {
        protected override void DrawPropertyLayout(GUIContent label) {
            var serialized = Property.Tree.UnitySerializedObject;
            using var property = serialized?.FindProperty(Property.UnityPropertyPath);
            if (property == null) { CallNextDrawer(label); return; }
            FloatTextGroupPicker.Draw(EditorGUILayout.GetControlRect(), property, label ?? new GUIContent(Property.NiceName));
        }
    }

    [InitializeOnLoad]
    internal static class FloatTextGroupPicker {
        internal const string PendingKey = "RiseOn.UI.FloatText.PendingSelection";
        [Serializable]
        internal sealed class Target {
            public string Id;
            public UnityEngine.EntityId Instance;
            public string Path;
            public int Previous;
            public string ParentHash;
        }
        [Serializable]
        internal sealed class Pending {
            public int Number;
            public List<Target> Targets = new();
        }

        static FloatTextGroupPicker() => EditorApplication.delayCall += () => RestorePending();

        internal static void Draw(Rect rect, SerializedProperty property, GUIContent label) {
            var field = EditorGUI.PrefixLabel(rect, label);
            var settings = UISettingsProvider.Find();
            var number = property.intValue;
            var name = number == 0 ? "None" : settings?.floatTextGroups.FirstOrDefault(group => group.number == number)?.name ?? $"Missing ({number})";
            var previousMixed = EditorGUI.showMixedValue;
            EditorGUI.showMixedValue = property.hasMultipleDifferentValues;
            var clicked = EditorGUI.DropdownButton(field, new GUIContent(name), FocusType.Keyboard);
            EditorGUI.showMixedValue = previousMixed;
            if (!clicked) return;
            var targets = Capture(property);
            var choices = new List<SearchChoice<int>> { new("None", 0) };
            if (settings != null) choices.AddRange(settings.floatTextGroups.Select(group => new SearchChoice<int>(group.name, group.number)));
            choices.Add(new SearchChoice<int>("Add Group", -1));
            ChoiceSearchWindow.Open(field, "FloatText group", choices, (int picked) => {
                if (picked == -1) FloatTextAddGroupWindow.Open(targets);
                else Assign(targets, picked);
            }, selected: number);
        }

        private static string ParentPath(string path) {
            var separator = path.LastIndexOf('.');
            return separator < 0 ? null : path.Substring(0, separator);
        }

        internal static List<Target> Capture(SerializedProperty property) {
            var result = new List<Target>();
            foreach (var target in property.serializedObject.targetObjects) {
                using var serialized = new SerializedObject(target);
                using var value = serialized.FindProperty(property.propertyPath);
                using var parent = ParentPath(property.propertyPath) is { } parentPath ? serialized.FindProperty(parentPath) : null;
                result.Add(new Target {
                    Id = GlobalObjectId.GetGlobalObjectIdSlow(target).ToString(),
                    Instance = target.GetEntityId(),
                    Path = property.propertyPath,
                    Previous = value.intValue,
                    ParentHash = parent?.contentHash.ToString()
                });
            }
            return result;
        }

        internal static void AddAndApply(string name, List<Target> targets) {
            if (!FloatTextGroupsFile.ValidName(name)) throw new ArgumentException("Use a valid FloatText group name.", nameof(name));
            var settings = UISettingsProvider.Find();
            if (settings == null) {
                var create = UISettingsProvider.PlanCreateSettings();
                if (create == null) throw new InvalidOperationException("The UI settings path is occupied or ambiguous.");
                create.Apply();
                settings = UISettingsProvider.Find();
                if (settings == null) throw new InvalidOperationException("Could not create UI settings.");
            }
            if (!FloatTextGroupsFile.ValidName(name) || settings.floatTextGroups.Any(group => group.name == name))
                throw new ArgumentException("Use a unique valid FloatText group name.", nameof(name));
            if (!FloatTextGroupsFile.CanApply(settings)) throw new InvalidOperationException("Fix FloatText group identities before adding a group.");
            if (!FloatTextGroupsFile.IsCurrent(settings))
                throw new InvalidOperationException("Apply or Revert pending FloatText changes in Project Settings > RiseOn > UI before adding a group here. Add Group publishes the generated enum and recompiles scripts.");
            var number = FloatTextGroupsFile.NewNumber(settings);
            var previous = SessionState.GetString(PendingKey, "");
            var edit = new UIEditPlan("Add FloatText group and select");
            edit.Touch(settings);
            edit.Files(FloatTextGroupsFile.Path);
            edit.Change(() => {
                settings.floatTextGroups.Add(new UISettings.FloatTextGroupDefinition { name = name, number = number });
                // Persist the intent before Refresh can schedule a compilation/domain reload.
                SessionState.SetString(PendingKey, JsonUtility.ToJson(new Pending { Number = number, Targets = targets }));
                FloatTextGroupsFile.Apply(settings);
            });
            try { edit.Apply(); } catch { SessionState.SetString(PendingKey, previous); throw; }
        }

        internal static bool RestorePending(bool requireCompiled = true) {
            var json = SessionState.GetString(PendingKey, "");
            if (string.IsNullOrEmpty(json)) return false;
            var pending = JsonUtility.FromJson<Pending>(json);
            if (pending == null || pending.Number <= 0) { SessionState.EraseString(PendingKey); return false; }
            if (requireCompiled && !Enum.IsDefined(typeof(FloatTextGroup), pending.Number)) return false;
            var settings = UISettingsProvider.Find();
            if (settings == null || !settings.floatTextGroups.Any(group => group.number == pending.Number)) {
                SessionState.EraseString(PendingKey);
                return false;
            }
            Assign(pending.Targets, pending.Number);
            SessionState.EraseString(PendingKey);
            return true;
        }

        internal static void Assign(List<Target> targets, int number) {
            if (targets == null) return;
            foreach (var entry in targets) {
                Object target = null;
                if (GlobalObjectId.TryParse(entry.Id, out var id)) target = GlobalObjectId.GlobalObjectIdentifierToObjectSlow(id);
                if (target == null) target = EditorUtility.EntityIdToObject(entry.Instance);
                if (target == null) continue;
                using var serialized = new SerializedObject(target);
                using var property = serialized.FindProperty(entry.Path);
                if (property == null || property.intValue != entry.Previous) continue;
                using var parent = ParentPath(entry.Path) is { } parentPath ? serialized.FindProperty(parentPath) : null;
                if (parent != null && parent.contentHash.ToString() != entry.ParentHash) continue;
                var plan = new UIEditPlan("Select FloatText group");
                plan.Touch(target);
                plan.Change(() => {
                    property.intValue = number;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                    EditorUtility.SetDirty(target);
                    UIEditPlan.Request(target);
                    if (EditorUtility.IsPersistent(target)) AssetDatabase.SaveAssetIfDirty(target);
                });
                plan.Apply();
            }
        }
    }

    internal sealed class FloatTextAddGroupWindow : EditorWindow {
        private string groupName = "";
        private string error;
        private List<FloatTextGroupPicker.Target> targets;
        internal static void Open(List<FloatTextGroupPicker.Target> targets) {
            var window = CreateInstance<FloatTextAddGroupWindow>();
            window.targets = targets;
            window.titleContent = new GUIContent("Add Group");
            window.minSize = new Vector2(340, 220);
            window.ShowUtility();
        }
        private void OnGUI() {
            using var page = SettingsPage.Begin();
            if (error != null) HelpBoxUtility.Draw(error, MessageType.Error);
            HelpBoxUtility.Draw("Adds and publishes one FloatText group, then recompiles scripts. Resolve pending FloatText edits in Settings first.", MessageType.Info);
            groupName = EditorGUILayout.TextField("Name", groupName);
            if (!GUILayout.Button("Add Group")) return;
            try { FloatTextGroupPicker.AddAndApply(groupName.Trim(), targets); Close(); } catch (Exception ex) { error = ex.Message; }
        }
    }
}