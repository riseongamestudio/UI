using System;

using System.Collections.Generic;

using System.Linq;

using RiseOn.Core.Editor;

using RiseOn.Core.Editor.SearchWindow;

using UnityEditor;

using UnityEditor.Compilation;

using UnityEngine;



namespace RiseOn.UI.Editor {

    [InitializeOnLoad]

    internal static class UICatalogEditor {

        internal static Func<string, string, string, string, bool> confirmRemoval;

        internal static int PlayerAssemblyReads { get; private set; }

        private static readonly HashSet<string> playerAssemblies = new(StringComparer.Ordinal);



        static UICatalogEditor() {

            RefreshPlayerAssemblies();

            CompilationPipeline.compilationFinished += _ => RefreshPlayerAssemblies();

            EditorApplication.projectChanged += QueuePlayerAssemblies;

        }



        private static void QueuePlayerAssemblies() {

            EditorApplication.delayCall -= RefreshPlayerAssemblies;

            EditorApplication.delayCall += RefreshPlayerAssemblies;

        }



        private static void RefreshPlayerAssemblies() {

            PlayerAssemblyReads++;

            UISettingsValidation.Invalidate();

            playerAssemblies.Clear();

            foreach (var assembly in CompilationPipeline.GetAssemblies(AssembliesType.PlayerWithoutTestAssemblies)) playerAssemblies.Add(assembly.name);

        }



        internal static UIElement Panel(string guid) {

            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid ?? ""));

            if (prefab == null || !UnityEditor.PrefabUtility.IsPartOfPrefabAsset(prefab)) return null;

            if (prefab.GetComponentsInChildren<Transform>(true).Any(child => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(child.gameObject) > 0)) return null;

            var panels = prefab.GetComponentsInChildren<UIElement>(true);

            return panels.Length is 1 && panels[0].gameObject == prefab && panels[0] is IPanel or Hud or Widget or Toast or BusyIndicator ? panels[0] : null;

        }



        internal static IEnumerable<SearchChoice<string>> Unregistered(UISettings settings) {

            var types = settings.catalog.Select(entry => Panel(entry.guid)?.GetType()).Where(type => type != null).ToHashSet();

            var registered = settings.catalog.Select(entry => entry.guid).ToHashSet(StringComparer.Ordinal);

            foreach (var path in AssetFindUtility.Paths("t:Prefab")) {

                var guid = AssetDatabase.AssetPathToGUID(path);

                if (registered.Contains(guid)) continue;

                var panel = Panel(guid);

                if (panel == null || types.Contains(panel.GetType()) || !InPlayer(panel.GetType())) continue;

                yield return new SearchChoice<string>(path, guid, icon: () => AssetPreview.GetMiniThumbnail(AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid))));

            }

        }



        internal static void Add(UISettings settings, string guid) {

            var plan = PlanAdd(settings, guid);
            if (plan?.Problem == null) plan?.Apply();

        }

        // The UI and typed CLI share the same registration transaction.
        internal static UIEditPlan PlanAdd(UISettings settings, string guid) {

            var panel = Panel(guid);

            if (panel == null) throw new InvalidOperationException("Choose a prefab with exactly one root panel, Hud, Widget, Toast, or BusyIndicator.");

            var type = panel.GetType();

            if (!InPlayer(type)) throw new InvalidOperationException($"Panel {type.FullName} must belong to a Player assembly.");

            if (settings.catalog.Any(entry => entry.guid == guid || Panel(entry.guid)?.GetType() == type)) throw new InvalidOperationException($"{type.FullName} is already registered.");

            if (UIAddressables.Settings == null) throw new InvalidOperationException("Create the resource configuration at the top of the UI settings page first.");

            var plan = new UIEditPlan("Add UI element");

            if (!UIAddressables.PlanRegister(settings, guid, plan)) return plan;

            plan.Touch(settings);

            plan.Change(() => {

                settings.catalog.Add(new UISettings.Element { guid = guid, typeName = type.FullName, assemblyName = type.Assembly.GetName().Name });

                EditorUtility.SetDirty(settings);

                UIEditPlan.Request(settings);

            });

            return plan;

        }



        internal static void Remove(UISettings settings, int index) {

            if (settings == null || index < 0 || index >= settings.catalog.Count) return;

            var element = settings.catalog[index];

            var affected = settings.groups.Where(group => group.elementGuids.Contains(element.guid)).ToArray();

            var usages = UIGroupUsage.FindElement(settings, element);

            if (usages.Count > 0 && !(confirmRemoval ?? EditorUtility.DisplayDialog)("Remove UI element", $"Remove {element.typeName}? This also removes its preload memberships. Other consumers must be updated manually.\n\n{string.Join("\n", usages)}", "Remove", "Keep")) return;

            // Confirmation can pump Editor events. Resolve the original identity again, never a replacement row.

            if (settings == null || index >= settings.catalog.Count || settings.catalog[index] != element

                || !settings.groups.Where(group => group.elementGuids.Contains(element.guid)).SequenceEqual(affected)

                || !UIGroupUsage.FindElement(settings, element).SetEquals(usages)) return;

            RemoveConfirmed(settings, index);

        }



        internal static void RemoveConfirmed(UISettings settings, int index) {

            if (settings == null || index < 0 || index >= settings.catalog.Count) return;

            var element = settings.catalog[index];

            if (settings.catalog.Count(entry => entry.guid == element.guid) is not 1) return;

            var affected = settings.groups.Where(group => group.elementGuids.Contains(element.guid)).ToArray();

            var plan = new UIEditPlan("Remove UI element");

            if (!UIAddressables.PlanRemove(settings, element.guid, plan)) return;

            plan.Touch(settings);

            plan.Change(() => {

                settings.catalog.RemoveAt(index);

                foreach (var group in affected) group.elementGuids.RemoveAll(guid => guid == element.guid);

                EditorUtility.SetDirty(settings);

                UIEditPlan.Request(settings);

            });

            plan.Apply();

        }



        internal static IEnumerable<SettingsIssue> Issues(UISettings settings, bool fresh = false) {

            var assemblies = fresh ? CompilationPipeline.GetAssemblies(AssembliesType.PlayerWithoutTestAssemblies).Select(assembly => assembly.name).ToHashSet(StringComparer.Ordinal) : playerAssemblies;

            var types = new HashSet<Type>();

            var guids = new HashSet<string>();

            foreach (var entry in settings.catalog) {

                var panel = Panel(entry.guid);

                if (panel == null) {

                    yield return new SettingsIssue(BuildTarget.NoTarget, true, $"Element {entry.typeName} has no valid prefab ({entry.guid}). Remove it and register a prefab with one root panel, Hud, Widget, Toast, or BusyIndicator.", "Edit Elements", () => SessionState.SetBool(UISettingsProvider.ElementsKey, true));

                    continue;

                }

                foreach (var issue in PanelMembers.Issues(panel)) yield return issue;

                foreach (var issue in UIWidgetValidation.Issues(settings, panel)) yield return issue;

                var type = panel.GetType();

                if (!guids.Add(entry.guid) || !types.Add(type))

                    yield return new SettingsIssue(BuildTarget.NoTarget, true, $"Panel type {type.FullName} is registered more than once.", "Edit Elements", () => SessionState.SetBool(UISettingsProvider.ElementsKey, true));

                if (entry.typeName != type.FullName || entry.assemblyName != type.Assembly.GetName().Name)

                    yield return new SettingsIssue(BuildTarget.NoTarget, true, $"Panel type changed: {entry.typeName} ({entry.assemblyName}) now resolves from its prefab as {type.FullName} ({type.Assembly.GetName().Name}).", "Update types", () => UpdateTypes(settings));

                if (!InPlayer(type, assemblies)) yield return new SettingsIssue(BuildTarget.NoTarget, true, $"Panel {type.FullName} belongs to an Editor-only or test assembly. Move it to a runtime assembly before building.", "Open Prefab", () => { if (panel == null) return; AssetDatabase.OpenAsset(panel.gameObject); });

                var path = AssetDatabase.GetAssetPath(panel);

                if (path.Contains("/Resources/", StringComparison.OrdinalIgnoreCase))

                    yield return new SettingsIssue(BuildTarget.NoTarget, true, $"Element prefab {path} is in Resources. Move it outside Resources so the UI resource catalog owns its loading.", "Select Prefab", () => { if (panel == null) return; Selection.activeObject = panel.gameObject; EditorGUIUtility.PingObject(panel.gameObject); });

            }



            static void UpdateTypes(UISettings settings) {

                if (settings == null || settings.catalog.Any(entry => Panel(entry.guid) == null)) return;

                if (settings.catalog.GroupBy(entry => entry.guid).Any(entries => entries.Count() > 1)) return;

                var updates = settings.catalog.Select(entry => (Entry: entry, Type: Panel(entry.guid).GetType()))

                    .Where(update => update.Entry.typeName != update.Type.FullName || update.Entry.assemblyName != update.Type.Assembly.GetName().Name).ToArray();

                if (updates.Length is 0) return;

                UIEditPlan.Settings(settings, "Update UI panel types", () => {

                    foreach (var update in updates) {

                        update.Entry.typeName = update.Type.FullName;

                        update.Entry.assemblyName = update.Type.Assembly.GetName().Name;

                    }

                }).Apply();

            }

        }



        internal static bool InPlayer(Type type, ISet<string> assemblies = null) {

            return (assemblies ?? playerAssemblies).Contains(type.Assembly.GetName().Name);

        }

    }

}