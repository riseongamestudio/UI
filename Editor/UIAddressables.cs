using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RiseOn.Core.Editor;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;

namespace RiseOn.UI.Editor {
    /// <summary>Only explicit actions modify the group identified by the catalog's persistent group GUID.</summary>
    internal static class UIAddressables {
        internal const string GroupName = "RiseOn UI";
        internal static Func<string, string, string, string, bool> confirmMove;
        // Reading missing settings makes Addressables log an error.
        internal static AddressableAssetSettings Settings => AddressableAssetSettingsDefaultObject.SettingsExists ? AddressableAssetSettingsDefaultObject.Settings : null;

        private static string GroupGuid(AddressableAssetGroup group) {
            if (group == null) return null;
            // The SDK Guid getter assigns a GUID when empty. A read-only plan must not call it on malformed data.
            using var serialized = new SerializedObject(group);
            using var property = serialized.FindProperty("m_GUID");
            return property.stringValue;
        }

        private static string GroupNameOf(AddressableAssetGroup group) {
            if (group == null) return null;
            // Name also writes a serialized field when empty; FindGroup(string) calls that getter too.
            using var serialized = new SerializedObject(group);
            using var property = serialized.FindProperty("m_GroupName");
            return property.stringValue;
        }

        private static AddressableAssetGroup FindGroup(AddressableAssetSettings config, string name) {
            return config.groups.FirstOrDefault(group => group != null && GroupNameOf(group) == name);
        }

        private static bool TryConfiguration(out AddressableAssetSettings config) {
            config = Settings;
            if (config == null) return false;
            var identities = new HashSet<string>();
            foreach (var group in config.groups) {
                var identity = GroupGuid(group);
                if (string.IsNullOrEmpty(identity) || string.IsNullOrEmpty(GroupNameOf(group)) || !identities.Add(identity)) return false;
            }
            return true;
        }

        internal static AddressableAssetGroup OwnedGroup(UISettings settings) {
            var config = Settings;
            if (settings == null || string.IsNullOrEmpty(settings.resourceGroupGuid) || config == null) return null;
            AddressableAssetGroup found = null;
            foreach (var group in config.groups) {
                if (group == null || GroupGuid(group) != settings.resourceGroupGuid) continue;
                if (found != null) return null;
                found = group;
            }
            return found;
        }

        // Lookup caches call currentHash, which writes serialized m_currentHash in SDK 2.9.1.
        // Resolve explicit entries and the nearest enclosing folder without any SDK lookup or hash getter.
        internal sealed class EntryPlan {
            internal AddressableAssetEntry Entry { get; }
            internal bool IsSubAsset { get; }
            internal AddressableAssetGroup Group => Entry.parentGroup;
            internal string Address { get; }
            internal string Path { get; }

            internal EntryPlan(AddressableAssetEntry entry, string path, bool implicitEntry) {
                Entry = entry;
                IsSubAsset = implicitEntry;
                Path = path;
                Address = implicitEntry ? entry.address + "/" + path.Substring(AssetDatabase.GUIDToAssetPath(entry.guid).Length + 1) : entry.address;
            }
        }

        internal static bool TryEntry(string guid, out EntryPlan resolved) {
            return new EntryInventory(Settings).TryEntry(guid, out resolved);
        }

        private sealed class EntryInventory {
            private readonly HashSet<AddressableAssetGroup> owners = new();
            private readonly Dictionary<string, AddressableAssetEntry> exact = new(StringComparer.Ordinal);
            private readonly HashSet<string> ambiguous = new(StringComparer.Ordinal);
            private readonly Dictionary<string, AddressableAssetEntry> folders = new(StringComparer.Ordinal);
            private readonly HashSet<string> ambiguousFolders = new(StringComparer.Ordinal);
            internal bool Valid { get; }

            internal EntryInventory(AddressableAssetSettings config) {
                if (config == null) return;
                var identities = new HashSet<string>(StringComparer.Ordinal);
                foreach (var group in config.groups) {
                    var guid = GroupGuid(group);
                    if (string.IsNullOrEmpty(guid) || string.IsNullOrEmpty(GroupNameOf(group)) || !identities.Add(guid)) return;
                    owners.Add(group);
                }
                foreach (var group in owners) foreach (var entry in group.entries) {
                    if (!exact.TryAdd(entry.guid, entry)) ambiguous.Add(entry.guid);
                    var path = AssetDatabase.GUIDToAssetPath(entry.guid);
                    if (AssetDatabase.IsValidFolder(path) && !folders.TryAdd(path, entry)) ambiguousFolders.Add(path);
                }
                Valid = true;
            }

            internal bool TryEntry(string guid, out EntryPlan resolved) {
                resolved = null;
                if (!Valid || string.IsNullOrEmpty(guid) || ambiguous.Contains(guid)) return false;
                var path = AssetDatabase.GUIDToAssetPath(guid);
                var implicitEntry = !exact.TryGetValue(guid, out var candidate);
                if (implicitEntry) {
                    for (var slash = path.LastIndexOf('/'); slash >= 0; slash = path.LastIndexOf('/', slash - 1)) {
                        var parent = path.Substring(0, slash);
                        if (ambiguousFolders.Contains(parent)) return false;
                        if (folders.TryGetValue(parent, out var folder)) {
                            if (folder.parentGroup == null || !owners.Contains(folder.parentGroup)) return false;
                            candidate ??= folder;
                        }
                        if (slash is 0) break;
                    }
                }
                if (candidate == null) return true;
                if (candidate.parentGroup == null || !owners.Contains(candidate.parentGroup)) return false;
                resolved = new EntryPlan(candidate, path, implicitEntry);
                return true;
            }
        }

        internal static T Schema<T>(AddressableAssetGroup group) where T : AddressableAssetGroupSchema {
            if (group == null) return null;
            T found = null;
            foreach (var schema in group.Schemas) {
                if (schema == null || schema.GetType() != typeof(T)) continue;
                if (found != null) return null;
                found = (T)schema;
            }
            return found;
        }

        internal static bool AmbiguousSchemas(AddressableAssetGroup group) {
            return group != null && group.Schemas.Where(schema => schema != null)
                .GroupBy(schema => schema.GetType()).Any(schemas => schemas.Count() > 1);
        }

        // The group plan also resolves detached schema files before any SDK creation or Undo.
        internal sealed class GroupPlan {
            internal AddressableAssetGroup group;
            internal AddressableAssetSettings config;
            internal UISettings owner;
            internal string name;
            internal BundledAssetGroupSchema bundled;
            internal ContentUpdateGroupSchema content;
            internal BundledAssetGroupSchema detachedBundled;
            internal ContentUpdateGroupSchema detachedContent;

            internal AddressableAssetGroup Apply() {
                var created = group == null;
                if (created) {
                    group = config.CreateGroup(name, false, false, false, null);
                    config.groups.Remove(group);
                }
                bundled ??= AddSchema(group, detachedBundled);
                content ??= AddSchema(group, detachedContent);
                if (created) {
                    UIEditPlan.Created(group, "Create UI resource group");
                    RecordComplete("Attach UI resource group", config);
                    if (!config.groups.Contains(group)) config.groups.Add(group);
                    Record(owner, "Own UI resource group");
                    owner.resourceGroupGuid = group.Guid;
                    EditorUtility.SetDirty(owner);
                    UIEditPlan.Request(owner);
                }
                Record(bundled, "Configure UI resources");
                bundled.BundleMode = BundledAssetGroupSchema.BundlePackingMode.PackTogether;
                if (!group.IncludeInBuild) {
                    Record(group, "Include UI resources in build");
                    group.IncludeInBuild = true;
                }
                bundled.IncludeAddressInCatalog = true;
                bundled.IncludeGUIDInCatalog = true;
                EditorUtility.SetDirty(bundled);
                UIEditPlan.Request(bundled);
                Save(config, group);
                return group;

                static T AddSchema<T>(AddressableAssetGroup group, T existing) where T : AddressableAssetGroupSchema {
                    // The detached object was resolved by PlanGroup before the Undo boundary.
                    if (existing != null) Record(existing, "Relink UI resource schema");
                    Record(group, "Add UI resource schema");
                    group.Schemas.RemoveAll(schema => schema == null);
                    var schema = group.AddSchema<T>();
                    group.Schemas.Remove(schema);
                    if (schema != existing) UIEditPlan.Created(schema, "Create UI resource schema");
                    Record(group, "Add UI resource schema");
                    group.Schemas.Add(schema);
                    return schema;
                }
            }
        }

        internal static GroupPlan PlanGroup(UISettings settings, UIEditPlan plan, bool separate = false) {
            if (settings == null || !TryConfiguration(out var config)) { plan.Reject("UI settings or resource configuration is missing or ambiguous."); return null; }
            if (!string.IsNullOrEmpty(settings.resourceGroupGuid)
                && config.groups.Count(group => group != null && GroupGuid(group) == settings.resourceGroupGuid) > 1) return null;
            var group = OwnedGroup(settings);
            if (AmbiguousSchemas(group)) { plan.Reject("UI resource schemas are ambiguous."); return null; }
            var name = group != null ? GroupNameOf(group) : GroupName;
            if (group == null) {
                if (!separate && FindGroup(config, GroupName) != null) { plan.Reject("The UI group name belongs to another owner."); return null; }
                for (var suffix = 1; FindGroup(config, name) != null || config.IsPersisted && (
                    File.Exists($"{config.GroupFolder}/{name}.asset") || File.Exists($"{config.GroupSchemaFolder}/{name}_{nameof(BundledAssetGroupSchema)}.asset")
                    || File.Exists($"{config.GroupSchemaFolder}/{name}_{nameof(ContentUpdateGroupSchema)}.asset")); suffix++) name = GroupName + " " + suffix;
            }
            var bundled = Schema<BundledAssetGroupSchema>(group);
            var content = Schema<ContentUpdateGroupSchema>(group);
            BundledAssetGroupSchema detachedBundled = null;
            ContentUpdateGroupSchema detachedContent = null;
            var linked = group != null ? group.Schemas : new List<AddressableAssetGroupSchema>();
            foreach (var type in new[] { typeof(BundledAssetGroupSchema), typeof(ContentUpdateGroupSchema) }) {
                if (linked.Any(schema => schema != null && schema.GetType() == type)) continue;
                var path = config.IsPersisted ? $"{config.GroupSchemaFolder}/{name}_{type.Name}.asset" : null;
                if (string.IsNullOrEmpty(path) || !File.Exists(path)) continue;
                var schema = AssetDatabase.LoadAssetAtPath<AddressableAssetGroupSchema>(path);
                if (schema == null || schema.GetType() != type || schema.Group != null && schema.Group != group) { plan.Reject("A detached schema no longer resolves to its expected type and owner."); return null; }
                if (schema is BundledAssetGroupSchema bundledSchema) detachedBundled = bundledSchema;
                if (schema is ContentUpdateGroupSchema contentSchema) detachedContent = contentSchema;
                plan.Touch(schema);
            }
            if (group == null || bundled == null || content == null) {
                plan.GuardGlobalSaves();
                if (config.IsPersisted) plan.Tree(config.GroupFolder);
            }
            plan.Touch(settings, config, group, bundled, content);
            return new GroupPlan { group = group, config = config, owner = settings, name = name, bundled = bundled, content = content, detachedBundled = detachedBundled, detachedContent = detachedContent };
        }

        internal static AddressableAssetGroup EnsureGroup(UISettings settings, bool separate = false) {
            var plan = new UIEditPlan("Ensure UI resource group");
            var group = PlanGroup(settings, plan, separate);
            if (group == null) return null;
            plan.Change(() => group.Apply());
            plan.Apply();
            return group.group;
        }

        internal static bool PlanRegister(UISettings settings, string guid, UIEditPlan plan) {
            if (settings == null || Settings == null || UICatalogEditor.Panel(guid) == null || !TryEntry(guid, out var entry)) return plan.Reject("The panel, resource entry, or configuration no longer resolves uniquely.");
            var owned = OwnedGroup(settings);
            if (!string.IsNullOrEmpty(settings.resourceGroupGuid) && Settings.groups.Count(group => group != null && GroupGuid(group) == settings.resourceGroupGuid) > 1
                || AmbiguousSchemas(owned)) return plan.Reject("UI ownership or resource schemas are ambiguous.");
            // A valid foreign entry or unowned same-named group stays unchanged by Add.
            if (entry != null && (entry.IsSubAsset || entry.Group != owned)
                || owned == null && FindGroup(Settings, GroupName) != null) return true;
            var destination = PlanGroup(settings, plan);
            if (destination == null) return false;
            plan.Change(() => {
                var group = destination.Apply();
                Record(destination.config, group);
                var current = entry?.Entry ?? destination.config.CreateOrMoveEntry(guid, group);
                current.address = guid;
                destination.config.SetDirty(AddressableAssetSettings.ModificationEvent.EntryModified, current, true);
                Save(destination.config, group);
            });
            return true;
        }

        internal static void Register(UISettings settings, string guid) {
            var plan = new UIEditPlan("Register UI resource");
            if (PlanRegister(settings, guid, plan)) plan.Apply();
        }

        internal static bool PlanRemove(UISettings settings, string guid, UIEditPlan plan) {
            if (settings == null || !TryEntry(guid, out var entry)) return plan.Reject("The resource entry or configuration no longer resolves uniquely.");
            var group = OwnedGroup(settings);
            if (AmbiguousSchemas(group)) return plan.Reject("UI resource schemas are ambiguous.");
            if (!string.IsNullOrEmpty(settings.resourceGroupGuid) && Settings.groups.Count(candidate => candidate != null && GroupGuid(candidate) == settings.resourceGroupGuid) > 1) return false;
            if (group == null || entry == null || entry.IsSubAsset || entry.Group != group) return true;
            var config = Settings;
            plan.Touch(config, group);
            plan.Change(() => { config.RemoveAssetEntry(guid); Save(config, group); });
            return true;
        }

        internal static void Remove(UISettings settings, string guid) {
            var plan = new UIEditPlan("Remove UI resource");
            if (PlanRemove(settings, guid, plan)) plan.Apply();
        }

        internal static void RepairAll(UISettings settings) {
            if (settings == null || settings.catalog.GroupBy(element => element.guid).Any(entries => entries.Count() > 1)) return;
            var plan = new UIEditPlan("Repair UI resources");
            var destination = PlanGroup(settings, plan);
            if (destination == null) return;
            // Resolve every catalog entry AND every surplus entry before configuring schemas.
            var entries = new EntryInventory(destination.config);
            var registered = new List<string>();
            foreach (var element in settings.catalog) {
                if (UICatalogEditor.Panel(element.guid) == null || !entries.TryEntry(element.guid, out var entry)) return;
                if (entry == null || !entry.IsSubAsset && entry.Group == destination.group) registered.Add(element.guid);
            }
            var surplus = destination.group == null ? Array.Empty<AddressableAssetEntry>() : destination.group.entries
                .Where(entry => !settings.catalog.Any(element => element.guid == entry.guid)).ToArray();
            foreach (var entry in surplus) if (!entries.TryEntry(entry.guid, out var resolved) || resolved?.Entry != entry) return;
            plan.Change(() => {
                var group = destination.Apply();
                Record(destination.config, group);
                foreach (var guid in registered) {
                    var entry = destination.config.CreateOrMoveEntry(guid, group);
                    entry.address = guid;
                    destination.config.SetDirty(AddressableAssetSettings.ModificationEvent.EntryModified, entry, true);
                }
                foreach (var entry in surplus) destination.config.RemoveAssetEntry(entry.guid);
                Save(destination.config, group);
            });
            plan.Apply();
        }

        internal static IEnumerable<SettingsIssue> Issues(UISettings settings) {
            var config = Settings;
            if (config == null) {
                yield return new SettingsIssue(BuildTarget.NoTarget, true, "The UI resource configuration is missing. Create it before registering elements or building.", "Create configuration", () => CreateSettings(settings));
                yield break;
            }
            var entries = new EntryInventory(config);
            if (!entries.Valid) {
                yield return ShowConfiguration(config, "The resource configuration has missing, unnamed, or ambiguous groups. Resolve the conflicting group data before editing UI resources.");
                yield break;
            }
            var group = OwnedGroup(settings);
            if (group == null && FindGroup(config, GroupName) != null) {
                yield return new SettingsIssue(BuildTarget.NoTarget, true, "A group named RiseOn UI already exists and is not owned by this catalog. It will remain unchanged; create a separate pack group with a unique name.", "Create separate UI group", () => EnsureGroup(settings, true));
            } else if (group == null) {
                yield return Issue(settings, "The owned UI resource group is missing or was deleted.");
            }
            var schema = group != null ? Schema<BundledAssetGroupSchema>(group) : null;
            if (AmbiguousSchemas(group))
                yield return new SettingsIssue(BuildTarget.NoTarget, true, "The owned UI resource group has ambiguous schemas. Remove the conflicting schema rows before repairing.",
                    "Show resource group", () => { if (group != null) { Selection.activeObject = group; EditorGUIUtility.PingObject(group); } });
            else if (group != null && (schema == null || Schema<ContentUpdateGroupSchema>(group) == null || !group.IncludeInBuild || !schema.IncludeAddressInCatalog || !schema.IncludeGUIDInCatalog || schema.BundleMode is not BundledAssetGroupSchema.BundlePackingMode.PackTogether))
                yield return Issue(settings, "The owned UI resource group requires PackTogether, bundled/content-update schemas, IncludeInBuild, and address/GUID catalog entries.");
            foreach (var element in settings.catalog) {
                if (!entries.TryEntry(element.guid, out var entry)) {
                    yield return ShowConfiguration(config, $"Resource entry for {element.typeName} is ambiguous. Remove the conflicting resource entries before repairing.");
                    continue;
                }
                if (entry != null && (entry.IsSubAsset || entry.Group != group)) {
                    var guid = element.guid;
                    yield return new SettingsIssue(BuildTarget.NoTarget, true, $"Resource for {element.typeName} belongs to game group '{GroupNameOf(entry.Group)}'. Moving it changes the game's address, inherited folder/label membership, and bundle layout; Add has left it unchanged.", "Move entry to UI group", () => TakeEntry(settings, guid));
                } else if (entry == null || entry.Address != element.guid) yield return Issue(settings, $"Resource entry for {element.typeName} is missing or changed outside this page (address or group).");
            }
            if (group != null && group.entries.Any(entry => !settings.catalog.Any(element => element.guid == entry.guid))) yield return Issue(settings, "The owned UI resource group contains elements outside the UI catalog.");

            static SettingsIssue ShowConfiguration(AddressableAssetSettings config, string message) {
                return new SettingsIssue(BuildTarget.NoTarget, true, message, "Show resource configuration", () => {
                    if (config == null) return;
                    Selection.activeObject = config;
                    EditorGUIUtility.PingObject(config);
                });
            }

            static void CreateSettings(UISettings settings) {
                if (settings == null) return;
                if (Settings != null) { RepairAll(settings); return; }
                PlanConfiguration(settings)?.Apply();
            }

            static void TakeEntry(UISettings settings, string guid) {
                if (settings == null || Settings == null || UICatalogEditor.Panel(guid) == null) return;
                if (!TryEntry(guid, out var entry) || entry == null) return;
                if (!entry.IsSubAsset && entry.Group == OwnedGroup(settings)) { Register(settings, guid); return; }
                var owner = GroupGuid(entry.Group);
                var address = entry.Address;
                var implicitEntry = entry.IsSubAsset;
                if (!(confirmMove ?? EditorUtility.DisplayDialog)("Move UI resource entry", $"Move {entry.Path} from '{GroupNameOf(entry.Group)}' to the UI pack group and change its address from '{entry.Address}' to '{guid}'? This overrides folder membership and can change inherited labels and bundle placement. Existing game loads using its old address or bundle layout may break.", "Move entry", "Keep")) return;
                if (!TryEntry(guid, out var current) || current == null || GroupGuid(current.Group) != owner || current.Address != address || current.IsSubAsset != implicitEntry) return;
                MoveEntry(settings, guid);
            }

            static SettingsIssue Issue(UISettings settings, string message) {
                return new SettingsIssue(BuildTarget.NoTarget, true, message, "Repair owned resources", () => RepairAll(settings));
            }
        }

        internal static UIEditPlan PlanConfiguration(UISettings settings) {
            if (settings == null) return null;
            // A new SDK configuration has no preexisting entries. Resolve the complete catalog first.
            var guids = settings.catalog.Select(element => element.guid).ToArray();
            if (guids.Any(guid => UICatalogEditor.Panel(guid) == null) || guids.Distinct().Count() != guids.Length) return null;
            var folder = AddressableAssetSettingsDefaultObject.kDefaultConfigFolder;
            if (File.Exists(AddressableAssetSettingsDefaultObject.DefaultAssetPath)
                || File.Exists($"{folder}/AssetGroups/{GroupName}.asset")
                || File.Exists($"{folder}/AssetGroups/Schemas/{GroupName}_{nameof(BundledAssetGroupSchema)}.asset")
                || File.Exists($"{folder}/AssetGroups/Schemas/{GroupName}_{nameof(ContentUpdateGroupSchema)}.asset")) return null;
            EditorBuildSettings.TryGetConfigObject<AddressableAssetSettingsDefaultObject>(AddressableAssetSettingsDefaultObject.kDefaultConfigObjectName, out var defaults);
            var before = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.asset", SearchOption.AllDirectories).ToHashSet() : new HashSet<string>();
            var defaultsPath = defaults != null ? AssetDatabase.GetAssetPath(defaults).Replace('\\', '/') : null;
            if (before.Any(path => path.Replace('\\', '/') != defaultsPath)) return null;
            var plan = new UIEditPlan("Create UI resource configuration");
            plan.GuardGlobalSaves();
            plan.Tree(folder);
            plan.Files("ProjectSettings/EditorBuildSettings.asset");
            plan.Touch(settings, defaults);
            var owned = new GroupPlan { owner = settings, name = GroupName };
            plan.Change(() => {
                var config = AddressableAssetSettingsDefaultObject.GetSettings(true);
                // These objects were declared as creations, not resolved existing objects.
                var created = Directory.GetFiles(folder, "*.asset", SearchOption.AllDirectories).Where(path => !before.Contains(path))
                    .Select(path => AssetDatabase.LoadMainAssetAtPath(path.Replace('\\', '/'))).Where(asset => asset != null).ToArray();
                foreach (var asset in created.OrderBy(asset => asset is AddressableAssetGroupSchema ? 0 : asset is AddressableAssetGroup ? 1 : 2))
                    UIEditPlan.Created(asset, "Create UI resource configuration");
                owned.config = config;
                var group = owned.Apply();
                Record(config, group);
                foreach (var guid in guids) {
                    var entry = config.CreateOrMoveEntry(guid, group);
                    entry.address = guid;
                    config.SetDirty(AddressableAssetSettings.ModificationEvent.EntryModified, entry, true);
                }
                Save(config, group);
            });
            return plan;
        }

        internal static void MoveEntry(UISettings settings, string guid) {
            if (settings == null || Settings == null || UICatalogEditor.Panel(guid) == null) return;
            if (!TryEntry(guid, out var existing) || existing == null || existing.Group == null) return;
            var source = existing.Group;
            if (AmbiguousSchemas(source)) return;
            var plan = new UIEditPlan("Move UI resource entry");
            var destination = PlanGroup(settings, plan);
            if (destination == null) return;
            plan.Touch(source);
            plan.Change(() => {
                var group = destination.Apply();
                Record(destination.config, source, group);
                var entry = destination.config.CreateOrMoveEntry(guid, group);
                entry.address = guid;
                destination.config.SetDirty(AddressableAssetSettings.ModificationEvent.EntryModified, entry, true);
                Save(destination.config, source, group);
            });
            plan.Apply();
        }

        internal static void Record(UnityEngine.Object asset, string name) {
            UIEditPlan.Record(asset, name);
        }

        private static void Record(params UnityEngine.Object[] assets) {
            RecordComplete("Change UI resources", assets);
        }

        private static void RecordComplete(string name, params UnityEngine.Object[] assets) {
            var recorded = assets.Where(asset => asset != null).Distinct().ToArray();
            UIEditPlan.RecordComplete(recorded, name);
        }

        private static void Save(AddressableAssetSettings config, params AddressableAssetGroup[] groups) {
            foreach (var group in groups.Where(group => group != null).Distinct()) {
                EditorUtility.SetDirty(group);
                foreach (var schema in group.Schemas) UIEditPlan.Request(schema);
                UIEditPlan.Request(group);
            }
            EditorUtility.SetDirty(config);
            UIEditPlan.Request(config);
        }
    }
}