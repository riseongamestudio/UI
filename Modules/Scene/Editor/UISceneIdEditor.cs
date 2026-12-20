using System;
using System.Collections.Generic;
using System.Linq;
using RiseOn.Serialization;
using RiseOn.Core.Editor;
using RiseOn.Core.Editor.SearchWindow;
using RiseOn.UI.Editor;
using UnityEditor;
using UnityEngine;

namespace RiseOn.UI.Scene.Editor {
    /// <summary>Provides the Scene module HUD settings bridge.</summary>
    [InitializeOnLoad]
    internal static class UISceneIdEditor {
        static UISceneIdEditor() {
            UISceneField.DrawHud = DrawHud;
            UISceneField.HudIssues = HudIssues;
        }

        internal static SearchChoice<Type>[] HudChoices(UISettings settings) {
            return new[] { new SearchChoice<Type>("None", null) }.Concat(settings.catalog
                .Select(entry => UICatalogEditor.Panel(entry.guid)).OfType<Hud>().Select(hud => hud.GetType()).Distinct()
                .OrderBy(type => type.Name).Select(type => new SearchChoice<Type>(type.Name, type))).ToArray();
        }

        private static IEnumerable<SettingsIssue> HudIssues(UISettings settings) {
            var registered = settings.catalog.Select(entry => UICatalogEditor.Panel(entry.guid)).OfType<Hud>().Select(hud => hud.GetType()).ToHashSet();
            foreach (var row in settings.scenePreloads) {
                if (row == null || (row.hud.IsNull && !row.hud.IsMissing)) continue;
                if (row.hud.Type is { } type && registered.Contains(type)) continue;
                yield return new SettingsIssue(BuildTarget.NoTarget, true, $"Scene {row.sceneGuid} uses an unregistered HUD. Register its prefab or choose None.",
                    "Edit Scene", () => SessionState.SetBool(UISceneSettings.Key, true));
            }
        }

        private static void DrawHud(UISettings settings, UISettings.ScenePreload row, Rect rect) {
            var field = EditorGUI.PrefixLabel(rect, new GUIContent("HUD"));
            var type = row.hud.Type;
            var label = (row.hud.IsNull && !row.hud.IsMissing) ? "None" : type?.Name ?? "Missing HUD";
            if (!EditorGUI.DropdownButton(field, new GUIContent(label), FocusType.Keyboard)) return;
            var settingsId = settings.GetEntityId();
            var owner = new WeakReference<UISettings.ScenePreload>(row);
            var canPick = UISceneSettings.CapturePick(settings, row);
            ChoiceSearchWindow.Open(field, "HUD", HudChoices(settings), selected => {
                var current = EditorUtility.EntityIdToObject(settingsId) as UISettings;
                if (!canPick() || current == null || !owner.TryGetTarget(out var target) || target.hud.Type != type || !current.scenePreloads.Contains(target)
                    || !HudChoices(current).Any(choice => choice.Value == selected)) return;
                UIEditPlan.Settings(current, "Change scene HUD", () => target.hud = new SerType<Hud>(selected)).Apply();
            }, selected: type);
        }

    }
}