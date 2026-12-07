using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using RiseOn.UI.Editor;
using UnityEditor;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace RiseOn.UI.Editor.Tests {
    public sealed partial class UISettingsTests {
        [Test]
        public void FirstMovePlansCreationInsideOneUndoAndRedo() {
            var config = UIAddressables.Settings;
            config.RemoveGroup(UIAddressables.OwnedGroup(settings));
            settings.resourceGroupGuid = "";
            AssetDatabase.CreateAsset(settings, folder + "/Settings.asset");
            var source = config.DefaultGroup;
            config.CreateOrMoveEntry(guid, source).address = "game-original";
            config.OnAfterDeserialize();
            config.FindAssetEntry(guid, true);
            AssetDatabase.SaveAssets();
            var before = AssetBytes();
            var groupCount = config.groups.Count;
            Undo.ClearAll();
            UIAddressables.MoveEntry(settings, guid);
            var identity = settings.resourceGroupGuid;
            var created = UIAddressables.OwnedGroup(settings);
            var createdPaths = created.Schemas.Select(AssetDatabase.GetAssetPath).Append(AssetDatabase.GetAssetPath(created)).ToArray();
            Assert.That(identity, Is.Not.Empty);
            Assert.That(config.FindAssetEntry(guid).parentGroup, Is.SameAs(UIAddressables.OwnedGroup(settings)));
            AssetDatabase.SaveAssets();
            Undo.PerformUndo();
            Assert.That(settings.resourceGroupGuid, Is.Null.Or.Empty);
            Assert.That(config.groups.Count, Is.EqualTo(groupCount));
            Assert.That(UIAddressables.OwnedGroup(settings), Is.Null);
            Assert.That(config.FindAssetEntry(guid).parentGroup, Is.SameAs(source));
            Assert.That(config.FindAssetEntry(guid).address, Is.EqualTo("game-original"));
            Assert.That(Resources.FindObjectsOfTypeAll<AddressableAssetGroup>().Any(group => group.Guid == identity), Is.False);
            AssetDatabase.SaveAssets();
            foreach (var pair in before) Assert.That(File.ReadAllBytes(pair.Key), Is.EqualTo(pair.Value), pair.Key);
            foreach (var path in createdPaths) {
                Assert.That(AssetDatabase.LoadMainAssetAtPath(path), Is.Null, "Undo must leave no new group or schema object.");
                TestContext.WriteLine("R12_CREATION_UNDO " + path + " fileExists=" + File.Exists(path));
            }
            Undo.PerformRedo();
            var restored = UIAddressables.OwnedGroup(settings);
            Assert.That(restored, Is.Not.Null);
            Assert.That(restored.Guid, Is.EqualTo(identity));
            Assert.That(restored.Schemas.Count, Is.EqualTo(2));
            Assert.That(restored.GetSchema<BundledAssetGroupSchema>(), Is.Not.Null);
            Assert.That(restored.GetSchema<ContentUpdateGroupSchema>(), Is.Not.Null);
            Assert.That(config.FindAssetEntry(guid).parentGroup, Is.SameAs(restored));
            Assert.That(config.FindAssetEntry(guid).address, Is.EqualTo(guid));
            AssetDatabase.SaveAssets();
            AssetDatabase.RemoveObjectFromAsset(settings);
        }

        [Test]
        public void AmbiguityCancelsWholeEdit(
            [Values("owner", "entry", "folder", "missing-group", "empty-group-guid")] string reason,
            [Values("add", "remove", "register", "resource-remove", "move", "repair")] string operation) {
            PersistSettings();
            var config = UIAddressables.Settings;
            var owned = UIAddressables.OwnedGroup(settings);
            var foreign = config.CreateGroup("Conflict", false, false, false, null);
            var otherPath = folder + "/Other";
            AssetDatabase.CreateFolder(folder, "Other");
            var otherGuid = AssetDatabase.AssetPathToGUID(otherPath);
            if (operation is not "add") AddCatalogRow();
            if (reason is "folder") {
                var folderGuid = AssetDatabase.AssetPathToGUID(folder);
                config.CreateOrMoveEntry(folderGuid, owned);
                DuplicateEntry(foreign, otherGuid, folderGuid);
            } else {
                config.CreateOrMoveEntry(guid, owned);
                if (reason is "entry") DuplicateEntry(foreign, otherGuid, guid);
            }
            var ownedGuid = owned.Guid;
            if (reason is "owner") config.groups.Add(owned);
            if (reason is "missing-group") config.groups.Add(null);
            if (reason is "empty-group-guid") {
                using var serialized = new SerializedObject(owned);
                serialized.FindProperty("m_GUID").stringValue = "";
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
            try {
                AssertCancelled(() => Edit(operation), () => {
                    if (reason is "missing-group") config.groups.RemoveAll(group => group == null);
                    if (reason is "empty-group-guid") {
                        using var serialized = new SerializedObject(owned);
                        serialized.FindProperty("m_GUID").stringValue = ownedGuid;
                        serialized.ApplyModifiedPropertiesWithoutUndo();
                    }
                });
            } finally {
                if (reason is "owner") config.groups.RemoveAt(config.groups.Count - 1);
                if (reason is "missing-group") config.groups.RemoveAll(group => group == null);
                if (reason is "empty-group-guid") {
                    using var serialized = new SerializedObject(owned);
                    serialized.FindProperty("m_GUID").stringValue = ownedGuid;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                }
                config.RemoveGroup(foreign);
            }
        }

        [Test]
        public void SurplusAmbiguityCancelsBeforeSchemaRepair() {
            AddCatalogRow();
            var config = UIAddressables.Settings;
            var owned = UIAddressables.OwnedGroup(settings);
            var schema = owned.GetSchema<BundledAssetGroupSchema>();
            schema.IncludeInBuild = false;
            AssetDatabase.CreateFolder(folder, "Surplus");
            var surplus = AssetDatabase.AssetPathToGUID(folder + "/Surplus");
            config.CreateOrMoveEntry(surplus, owned);
            AssetDatabase.CreateFolder(folder, "Other");
            var foreign = config.CreateGroup("SurplusConflict", false, false, false, null);
            DuplicateEntry(foreign, AssetDatabase.AssetPathToGUID(folder + "/Other"), surplus);
            try {
                AssertCancelled(() => UIAddressables.RepairAll(settings));
                Assert.That(schema.IncludeInBuild, Is.False);
            } finally { config.RemoveGroup(foreign); }
        }

        [Test]
        public void AmbiguousSchemasCancelEverySchemaEdit([Values("add", "register", "move", "repair", "ensure", "remove", "resource-remove", "move-source")] string operation) {
            PersistSettings();
            var group = operation is "move-source"
                ? UIAddressables.Settings.CreateGroup("SourceSchemaConflict", false, false, false, null, typeof(BundledAssetGroupSchema))
                : UIAddressables.OwnedGroup(settings);
            UIAddressables.Settings.CreateOrMoveEntry(guid, group);
            if (operation is not "add") AddCatalogRow();
            group.Schemas.Add(group.Schemas[0]);
            try { AssertCancelled(() => Edit(operation)); }
            finally { group.Schemas.RemoveAt(group.Schemas.Count - 1); }
        }

        [Test]
        public void PlanningReadsEveryTargetWithoutAnEdit([Values("valid", "cold", "empty-name", "empty-guid", "entry", "folder", "missing-panel")] string state) {
            var package = UnityEditor.PackageManager.PackageInfo.FindForAssetPath("Packages/com.riseon.ui").resolvedPath;
            foreach (var file in Directory.GetFiles(System.IO.Path.Combine(package, "Editor"), "*.cs", SearchOption.AllDirectories)) {
                var source = File.ReadAllText(file);
                var boundary = System.IO.Path.GetFileName(file) is "UIEditPlan.cs";
                Assert.That(System.Text.RegularExpressions.Regex.Matches(source, @"\bUndo\.(RecordObject|RegisterCompleteObjectUndo|RegisterCreatedObjectUndo)\s*\(").Count,
                    Is.EqualTo(boundary ? 3 : 0), "Record APIs must pass the counted seam: " + file);
                Assert.That(System.Text.RegularExpressions.Regex.Matches(source, @"\bDeferredSave\.Request\s*\(").Count,
                    Is.EqualTo(boundary ? 1 : 0), "Request APIs must pass the counted seam: " + file);
            }
            PrepareGuardConsumer();
            PersistSettings();
            var config = UIAddressables.Settings;
            var owned = UIAddressables.OwnedGroup(settings);
            config.CreateOrMoveEntry(guid, owned);
            AddCatalogRow();
            settings.groups.Add(new UISettings.Group { number = 8176, name = "Original", elementGuids = new() { guid } });
            settings.groups.Add(new UISettings.Group { number = 8178, name = "Other" });
            var originalGuid = owned.Guid;
            var originalName = owned.Name;
            var foreign = config.CreateGroup("Plan conflict", false, false, false, null);
            if (state is "entry" or "folder") {
                AssetDatabase.CreateFolder(folder, "Other");
                var duplicate = state is "folder" ? AssetDatabase.AssetPathToGUID(folder) : guid;
                if (state is "folder") { config.RemoveAssetEntry(guid); config.CreateOrMoveEntry(duplicate, owned); }
                DuplicateEntry(foreign, AssetDatabase.AssetPathToGUID(folder + "/Other"), duplicate);
            }
            if (state is "empty-name" or "empty-guid") {
                using var serialized = new SerializedObject(owned);
                serialized.FindProperty(state is "empty-name" ? "m_GroupName" : "m_GUID").stringValue = "";
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
            if (state is "missing-panel") AssetDatabase.DeleteAsset(AssetDatabase.GUIDToAssetPath(guid));
            // This fixture's unique panel GUID has never had a successful SDK lookup.
            // Keep the serialized hash invalid too, as it is immediately after native Undo.
            if (state is "cold") {
                using var serialized = new SerializedObject(config);
                serialized.FindProperty("m_currentHash").hash128Value = default;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
            var targets = new List<Object> { settings, config, owned, foreign };
            targets.AddRange(config.groups.Where(group => group != null).SelectMany(group => group.Schemas));
            var prefab = UICatalogEditor.Panel(guid);
            if (prefab != null) { targets.Add(prefab.gameObject); targets.AddRange(prefab.GetComponents<Component>()); }
            var id = settings.GetInstanceID();
            UIEditPlan.BeforeApply = _ => false;
            try {
                var operations = new Dictionary<string, Action> {
                    ["add"] = () => UICatalogEditor.Add(settings, guid),
                    ["register"] = () => UIAddressables.Register(settings, guid),
                    ["resource-remove"] = () => UIAddressables.Remove(settings, guid),
                    ["repair"] = () => UIAddressables.RepairAll(settings),
                    ["ensure"] = () => UIAddressables.EnsureGroup(settings),
                    ["create-settings"] = () => UISettingsProvider.PlanCreateSettings()?.Apply(),
                    ["create-configuration"] = () => UIAddressables.PlanConfiguration(settings)?.Apply(),
                    ["move-settings"] = () => UISettingsProvider.Issues(settings).FirstOrDefault(issue => issue.FixLabel is "Move it")?.Fix(),
                    ["add-group"] = () => UISettingsProvider.AddGroup(id),
                    ["rename"] = () => UISettingsProvider.RenameGroup(id, 0, "Renamed"),
                    ["reorder"] = () => UISettingsProvider.MoveGroup(id, 0, 1),
                    ["delete"] = () => UISettingsProvider.RemoveGroup(id, 0),
                    ["number"] = () => UISettingsProvider.ChangeGroupNumber(id, 0, 8179),
                    ["member-toggle"] = () => UISettingsProvider.ToggleMember(id, 8176, guid),
                    ["member-remove"] = () => UISettingsProvider.RemoveMember(id, 8176, 0),
                    ["select-root"] = () => UISettingsProvider.SelectRoot(id, ""),
                    ["variant"] = () => UISettingsProvider.CreateRootVariant(id, folder + "/Planned.prefab"),
                    ["standalone-variant"] = () => UIRootRules.CreateVariant(folder + "/Planned.prefab"),
                    ["apply-groups"] = () => UIGroupsFile.Apply(settings)
                };
                foreach (var operation in operations) AssertPure(operation.Key, operation.Value, targets);
                foreach (var operation in new[] { "remove", "move" }) AssertPure(operation, () => Edit(operation), targets);
                settings.catalog[0].typeName = "Old.Type";
                AssertPure("update-types", () => UICatalogEditor.Issues(settings).FirstOrDefault(issue => issue.FixLabel is "Update types")?.Fix(), targets);
                settings.groups[1].number = 0;
                AssertPure("assign-numbers", () => UIGroupsFile.Issues(settings).First(issue => issue.FixLabel is "Assign numbers").Fix(), targets);
                settings.groups[1].number = 8178;
                settings.backAction.Dispose();
                settings.backAction = new UnityEngine.InputSystem.InputAction();
                AssertPure("name-back", () => UISettingsProvider.Issues(settings).First(issue => issue.FixLabel is "Name Back action").Fix(), targets);
                using (var input = new SerializedObject(settings)) {
                    input.FindProperty(nameof(UISettings.resourceGroupGuid)).stringValue = "pending-input-probe";
                    AssertPure("input", () => UISettingsProvider.ChangeInput(settings, input), targets);
                }
                var oldFile = File.Exists(UIGroupsFile.Path) ? File.ReadAllBytes(UIGroupsFile.Path) : null;
                const string Snapshot = "Library/RiseOn/UIGroupsApplied.json";
                var oldSnapshot = File.Exists(Snapshot) ? File.ReadAllBytes(Snapshot) : null;
                try {
                    Directory.CreateDirectory(Path.GetDirectoryName(UIGroupsFile.Path));
                    File.WriteAllText(UIGroupsFile.Path, "8176 Previous\n8178 Other\n");
                    File.WriteAllText(Snapshot, "{\"File\":\"8176 Previous\\n8178 Other\\n\",\"Groups\":[{\"name\":\"Previous\",\"number\":8176,\"elementGuids\":[]}]}");
                    AssertPure("revert", () => UIGroupsFile.Revert(settings), targets);
                    var preview = GuardPreview();
                    var revision = UIGroupsFile.Revision(settings);
                    AssertPure("refactor", () => UIGroupsFile.Refactor(settings, preview, revision), targets);
                    AssertPure("null-preview", () => UIGroupsFile.Refactor(settings, null, revision), targets);
                    AssertPure("stale-preview", () => UIGroupsFile.Refactor(settings, preview, "stale"), targets);
                } finally {
                    if (oldFile == null) File.Delete(UIGroupsFile.Path); else File.WriteAllBytes(UIGroupsFile.Path, oldFile);
                    if (oldSnapshot == null) File.Delete(Snapshot); else File.WriteAllBytes(Snapshot, oldSnapshot);
                }
                // Getter checks include malformed data; the canceled plan must carry a useful reason.
                AssertPure("group-getters", () => {
                    var plan = new UIEditPlan("Read group");
                    var group = UIAddressables.PlanGroup(settings, plan);
                    if (state is "empty-name" or "empty-guid") { Assert.That(group, Is.Null); Assert.That(plan.Problem, Is.Not.Empty); }
                }, targets);
                if (state is "valid") {
                    const string DefaultFolder = "Assets/AddressableAssetsData";
                    var movedDefaults = folder + "/SavedDefaults";
                    UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject.Settings = null;
                    Assert.That(AssetDatabase.MoveAsset(DefaultFolder, movedDefaults), Is.Empty);
                    try {
                        AssertPure("create-configuration-absent", () => {
                            var plan = UIAddressables.PlanConfiguration(settings);
                            Assert.That(plan, Is.Not.Null);
                            plan.Apply();
                        }, targets);
                    } finally {
                        Assert.That(AssetDatabase.MoveAsset(movedDefaults, DefaultFolder), Is.Empty);
                        UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject.Settings = config;
                    }
                }
            } finally {
                UIEditPlan.BeforeApply = null;
                using var serialized = new SerializedObject(owned);
                serialized.FindProperty("m_GUID").stringValue = originalGuid;
                serialized.FindProperty("m_GroupName").stringValue = originalName;
                serialized.ApplyModifiedPropertiesWithoutUndo();
                config.RemoveGroup(foreign);
            }
        }

        // Every operation gets a fresh valid fixture and its own exact boundary assertion.
        [Test]
        public void ValidOperationReachesItsOwnPurePlan([Values("add", "remove", "register", "resource-remove", "repair", "ensure", "move", "create-settings", "create-configuration", "move-settings", "add-group", "rename", "reorder", "delete", "number", "member-toggle", "member-remove", "select-root", "variant", "standalone-variant", "apply-groups", "revert", "refactor", "preview", "update-types", "assign-numbers", "name-back", "input")] string operation) {
            PrepareGuardConsumer();
            PersistSettings();
            var config = UIAddressables.Settings;
            var owned = UIAddressables.OwnedGroup(settings);
            AddCatalogRow();
            config.CreateOrMoveEntry(guid, owned);
            settings.groups.Add(new UISettings.Group { number = 8176, name = "Original", elementGuids = new() { guid } });
            settings.groups.Add(new UISettings.Group { number = 8178, name = "Other" });
            var targets = new List<Object> { settings, config, owned };
            targets.AddRange(config.groups.Where(group => group != null).SelectMany(group => group.Schemas));
            var panel = UICatalogEditor.Panel(guid);
            targets.Add(panel.gameObject); targets.AddRange(panel.GetComponents<Component>());
            var id = settings.GetInstanceID();
            var oldFile = File.Exists(UIGroupsFile.Path) ? File.ReadAllBytes(UIGroupsFile.Path) : null;
            const string Snapshot = "Library/RiseOn/UIGroupsApplied.json";
            var oldSnapshot = File.Exists(Snapshot) ? File.ReadAllBytes(Snapshot) : null;
            var movedDefaults = folder + "/SavedDefaults";
            var movedSettings = folder + "/PreviousSettings.asset";
            var relocatedDefaults = false;
            var relocatedSettings = false;
            SerializedObject input = null;
            EditorApplication.LockReloadAssemblies();
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(UIGroupsFile.Path));
                File.WriteAllText(UIGroupsFile.Path, "8176 Previous\n8178 Other\n");
                File.WriteAllText(Snapshot, "{\"File\":\"8176 Previous\\n8178 Other\\n\",\"Groups\":[{\"name\":\"Previous\",\"number\":8176,\"elementGuids\":[]}]}");
                Action action;
                switch (operation) {
                    case "add": settings.catalog.Clear(); settings.groups[0].elementGuids.Clear(); action = () => UICatalogEditor.Add(settings, guid); break;
                    case "remove": action = () => UICatalogEditor.RemoveConfirmed(settings, 0); break;
                    case "register": action = () => UIAddressables.Register(settings, guid); break;
                    case "resource-remove": action = () => UIAddressables.Remove(settings, guid); break;
                    case "repair": action = () => UIAddressables.RepairAll(settings); break;
                    case "ensure": action = () => UIAddressables.EnsureGroup(settings); break;
                    case "move": config.CreateOrMoveEntry(guid, config.DefaultGroup); action = () => UIAddressables.MoveEntry(settings, guid); break;
                    case "create-settings":
                        if (File.Exists(UISettingsProvider.AssetPath)) { Assert.That(AssetDatabase.MoveAsset(UISettingsProvider.AssetPath, movedSettings), Is.Empty); relocatedSettings = true; }
                        action = () => { var plan = UISettingsProvider.PlanCreateSettings(); Assert.That(plan, Is.Not.Null); plan.Apply(); }; break;
                    case "create-configuration":
                        UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject.Settings = null;
                        Assert.That(AssetDatabase.MoveAsset("Assets/AddressableAssetsData", movedDefaults), Is.Empty); relocatedDefaults = true;
                        action = () => { var plan = UIAddressables.PlanConfiguration(settings); Assert.That(plan, Is.Not.Null); plan.Apply(); }; break;
                    case "move-settings":
                        if (File.Exists(UISettingsProvider.AssetPath)) { Assert.That(AssetDatabase.MoveAsset(UISettingsProvider.AssetPath, movedSettings), Is.Empty); relocatedSettings = true; }
                        action = () => UISettingsProvider.Issues(settings).First(issue => issue.FixLabel is "Move it").Fix(); break;
                    case "add-group": action = () => UISettingsProvider.AddGroup(id); break;
                    case "rename": action = () => UISettingsProvider.RenameGroup(id, 0, "Renamed"); break;
                    case "reorder": action = () => UISettingsProvider.MoveGroup(id, 0, 1); break;
                    case "delete": action = () => UISettingsProvider.RemoveGroup(id, 0); break;
                    case "number": action = () => UISettingsProvider.ChangeGroupNumber(id, 0, 8179); break;
                    case "member-toggle": action = () => UISettingsProvider.ToggleMember(id, 8176, guid); break;
                    case "member-remove": action = () => UISettingsProvider.RemoveMember(id, 8176, 0); break;
                    case "select-root": action = () => UISettingsProvider.SelectRoot(id, ""); break;
                    case "variant": action = () => UISettingsProvider.CreateRootVariant(id, folder + "/Planned.prefab"); break;
                    case "standalone-variant": action = () => UIRootRules.CreateVariant(folder + "/Planned.prefab"); break;
                    case "apply-groups": Assert.That(UIGroupsFile.Issues(settings), Is.Empty); action = () => UIGroupsFile.Apply(settings); break;
                    case "revert": action = () => UIGroupsFile.Revert(settings); break;
                    case "refactor":
                        var preview = GuardPreview(); var revision = UIGroupsFile.Revision(settings);
                        action = () => UIGroupsFile.Refactor(settings, preview, revision); break;
                    case "preview": action = () => GuardPreview(); break;
                    case "update-types": settings.catalog[0].typeName = "Old.Type"; action = () => UICatalogEditor.Issues(settings).First(issue => issue.FixLabel is "Update types").Fix(); break;
                    case "assign-numbers": settings.groups[1].number = 0; action = () => UIGroupsFile.Issues(settings).First(issue => issue.FixLabel is "Assign numbers").Fix(); break;
                    case "name-back": settings.backAction.Dispose(); settings.backAction = new UnityEngine.InputSystem.InputAction(); action = () => UISettingsProvider.Issues(settings).First(issue => issue.FixLabel is "Name Back action").Fix(); break;
                    case "input": input = new SerializedObject(settings); input.FindProperty(nameof(UISettings.resourceGroupGuid)).stringValue = "pending-input-probe"; action = () => UISettingsProvider.ChangeInput(settings, input); break;
                    default: throw new ArgumentOutOfRangeException(nameof(operation));
                }
                var previewCompleted = false;
                if (operation is "preview") action = () => { GuardPreview(); previewCompleted = true; };
                var reached = 0;
                UIEditPlan.BeforeApply = _ => { reached++; return false; };
                // Preview has no Apply boundary: its result must prove real scripts and real sites were visited.
                AssertPure(operation, action, targets);
                if (operation is "preview") Assert.That(previewCompleted, Is.True, "The real Preview must finish, not merely cancel without effects.");
                Assert.That(reached, Is.EqualTo(operation is "preview" ? 0 : 1), operation + " must reach its own Plan boundary exactly once.");
            } finally {
                UIEditPlan.BeforeApply = null;
                input?.Dispose();
                if (relocatedDefaults) { Assert.That(AssetDatabase.MoveAsset(movedDefaults, "Assets/AddressableAssetsData"), Is.Empty); UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject.Settings = config; }
                if (relocatedSettings) Assert.That(AssetDatabase.MoveAsset(movedSettings, UISettingsProvider.AssetPath), Is.Empty);
                if (oldFile == null) File.Delete(UIGroupsFile.Path); else File.WriteAllBytes(UIGroupsFile.Path, oldFile);
                if (oldSnapshot == null) File.Delete(Snapshot); else File.WriteAllBytes(Snapshot, oldSnapshot);
                EditorApplication.UnlockReloadAssemblies();
            }
        }

        private void PrepareGuardConsumer() {
            File.WriteAllText(folder + "/PlanConsumer.asmdef", "{\"name\":\"PlanConsumer\",\"references\":[\"RiseOn.UI.Editor.Tests\"],\"includePlatforms\":[\"Editor\"],\"optionalUnityReferences\":[\"TestAssemblies\"]}");
            File.WriteAllText(folder + "/PlanConsumer.cs", "using RiseOn.UI.Editor.Tests;\n/// <summary><see cref=\"GroupPreviewFixture.Original\"/></summary>\ninternal static class PlanConsumer { const GroupPreviewFixture A = GroupPreviewFixture.Original; const GroupPreviewFixture B = GroupPreviewFixture.Original; }");
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
        }

        private RiseOn.Utils.Editor.CodeRename.Plan GuardPreview() {
            var source = folder + "/PlanConsumer.cs";
            // Preparation belongs outside the purity snapshot on the valid Preview path.
            var plan = RiseOn.Utils.Editor.CodeRename.Preview(typeof(GroupPreviewFixture), new[] { ("Original", "Renamed") });
            Assert.That(plan.Paths, Does.Contain(Path.GetFullPath(source)));
            Assert.That(plan.ReferenceCounts[Path.GetFullPath(source)], Is.EqualTo(3));
            return plan;
        }

        private static void AssertPure(string operation, Action action, IEnumerable<Object> assets) {
            var targets = assets.Where(asset => asset != null).Distinct().ToArray();
            var serialized = targets.ToDictionary(target => target, RawSnapshot);
            var dirty = targets.ToDictionary(target => target, EditorUtility.IsDirty);
            var bytes = ProjectBytes();
            var sentinel = new GameObject("Before Plan sentinel");
            Undo.ClearAll();
            Undo.RegisterCompleteObjectUndo(sentinel, "Plan sentinel");
            sentinel.name = "After Plan sentinel";
            Undo.FlushUndoRecordObjects();
            var group = Undo.GetCurrentGroup();
            UIEditPlan.ResetCounts();
            try {
                // Invalid input may be reported, but must have exactly the same zero-effect boundary.
                try { action(); } catch (InvalidOperationException error) { TestContext.WriteLine(operation + ": " + error.Message); }
                Assert.That(UIEditPlan.RecordCount, Is.Zero, operation + " recorded Undo while planning.");
                Assert.That(UIEditPlan.RequestCount, Is.Zero, operation + " requested a save while planning.");
                Assert.That(Undo.GetCurrentGroup(), Is.EqualTo(group), operation);
                Assert.That(ProjectBytes(), Is.EquivalentTo(bytes), operation);
                foreach (var target in targets) {
                    Assert.That(RawSnapshot(target), Is.EqualTo(serialized[target]), operation + ": " + target.name);
                    Assert.That(EditorUtility.IsDirty(target), Is.EqualTo(dirty[target]), operation + ": " + target.name);
                }
                Undo.PerformUndo();
                Assert.That(sentinel.name, Is.EqualTo("Before Plan sentinel"), operation);
            } finally { Object.DestroyImmediate(sentinel); Undo.ClearAll(); }
        }

        [Test]
        public void RetainedCallbacksReplanLifetimeAndIdentity([Values("member-close", "element-close", "number-rebound", "row-replaced")] string boundary) {
            AddCatalogRow();
            settings.groups.Add(new UISettings.Group { number = 8176, name = "Original", elementGuids = new() { guid } });
            settings.groups.Add(new UISettings.Group { number = 8178, name = "Replacement", elementGuids = new() { guid } });
            var callback = boundary is "element-close" ? UISettingsProvider.ElementRemoval(settings.GetInstanceID()) : UISettingsProvider.MemberRemoval(settings.GetInstanceID(), 8176);
            if (boundary.EndsWith("close", StringComparison.Ordinal)) UISettingsProvider.ReleasePreview();
            else if (boundary is "number-rebound") {
                settings.groups[0].number = 8179;
                settings.groups[1].number = 8176;
            } else settings.groups[0].elementGuids[0] = "replacement-guid";
            AssertCancelled(() => callback(0));
        }

        [Test]
        public void ExplicitFilesStayOutsideUndoAndSettingsUndoShowsPending([Values("write", "move", "create")] string operation, [Values(false, true)] bool clearHistory) {
            PersistSettings();
            var source = folder + "/Before.txt";
            var destination = folder + "/After.txt";
            if (operation is not "create") File.WriteAllText(source, "Original bytes: α");
            AssetDatabase.Refresh();
            var paths = new[] { source, source + ".meta", destination, destination + ".meta" };
            var plan = UIEditPlan.Settings(settings, "Explicit file edit", () => {
                settings.groups.Add(new UISettings.Group { number = 91, name = "Menu" });
                if (operation is "move") Assert.That(AssetDatabase.MoveAsset(source, destination), Is.Empty);
                else File.WriteAllText(operation is "create" ? destination : source, "Changed bytes: β");
                AssetDatabase.Refresh();
            });
            plan.Files(source, destination);
            Undo.ClearAll();
            plan.Apply();
            var edited = paths.ToDictionary(path => path, path => File.Exists(path) ? File.ReadAllBytes(path) : null);
            Undo.PerformUndo();
            Assert.That(settings.groups, Is.Empty);
            foreach (var pair in edited) Assert.That(File.Exists(pair.Key) ? File.ReadAllBytes(pair.Key) : null, Is.EqualTo(pair.Value), pair.Key);
            Undo.PerformRedo();
            Assert.That(settings.groups.Single().name, Is.EqualTo("Menu"));
            if (clearHistory) Undo.ClearAll();
            // Apply captures the current settings. Undoing a later settings edit leaves the explicit file intact.
            var oldFile = File.Exists(UIGroupsFile.Path) ? File.ReadAllBytes(UIGroupsFile.Path) : null;
            const string Snapshot = "Library/RiseOn/UIGroupsApplied.json";
            var oldSnapshot = File.Exists(Snapshot) ? File.ReadAllBytes(Snapshot) : null;
            EditorApplication.LockReloadAssemblies();
            try {
                UISettingsProvider.RenameGroup(settings.GetInstanceID(), 0, "Renamed");
                UIGroupsFile.Apply(settings);
                var applied = File.ReadAllBytes(UIGroupsFile.Path);
                Undo.PerformUndo();
                Assert.That(settings.groups.Single().name, Is.EqualTo("Menu"));
                Assert.That(UIGroupsFile.IsPending(settings), Is.True);
                Assert.That(UIGroupsFile.RevertProblem(), Is.Null);
                Assert.That(File.ReadAllBytes(UIGroupsFile.Path), Is.EqualTo(applied));
                UIGroupsFile.Revert(settings);
                Assert.That(settings.groups.Single().name, Is.EqualTo("Renamed"));
                Assert.That(UIGroupsFile.IsCurrent(settings), Is.True);
            } finally {
                if (oldFile == null) File.Delete(UIGroupsFile.Path); else File.WriteAllBytes(UIGroupsFile.Path, oldFile);
                if (oldSnapshot == null) File.Delete(Snapshot); else File.WriteAllBytes(Snapshot, oldSnapshot);
                EditorApplication.UnlockReloadAssemblies();
                Undo.ClearAll();
            }
        }

        [Test]
        public void FailedApplyRestoresObjectsFilesDirtyAndUndo([Values("files", "groups", "creation", "resources", "exception")] string operation, [Values(false, true)] bool dirty) {
            PersistSettings();
            settings.groups.Add(new UISettings.Group { number = 91, name = "Original" });
            EditorUtility.SetDirty(settings);
            AssetDatabase.SaveAssets();
            if (dirty) { settings.groups[0].name = "Unsaved"; EditorUtility.SetDirty(settings); }
            var first = folder + "/First.txt";
            var second = folder + "/Second.txt";
            var created = folder + "/Created.prefab";
            File.WriteAllText(first, "First original");
            File.WriteAllText(second, "Second original");
            AssetDatabase.Refresh();
            var oldFile = File.Exists(UIGroupsFile.Path) ? File.ReadAllBytes(UIGroupsFile.Path) : null;
            const string Snapshot = "Library/RiseOn/UIGroupsApplied.json";
            var oldSnapshot = File.Exists(Snapshot) ? File.ReadAllBytes(Snapshot) : null;
            Directory.CreateDirectory(Path.GetDirectoryName(Snapshot));
            File.WriteAllText(Snapshot, "Previous snapshot");
            var config = UIAddressables.Settings;
            // SDK Create returns provider types unset until its first deserialize. Start with a fully initialized fixture.
            config.OnAfterDeserialize();
            if (operation is "resources") {
                config.RemoveGroup(UIAddressables.OwnedGroup(settings));
                settings.resourceGroupGuid = "";
                AssetDatabase.SaveAssets();
                if (dirty) EditorUtility.SetDirty(settings);
            }
            var targets = new List<Object> { settings, config };
            foreach (var group in config.groups.Where(group => group != null)) { targets.Add(group); targets.AddRange(group.Schemas); }
            GameObject flushedPrefab = null;
            if (operation is "resources") {
                flushedPrefab = UIRootRules.CreateVariant(folder + "/Unrelated.prefab");
                var canvas = flushedPrefab.GetComponent<Canvas>();
                using var edit = new SerializedObject(canvas);
                edit.FindProperty("m_SortingOrder").intValue = 777;
                edit.ApplyModifiedPropertiesWithoutUndo();
                targets.Add(canvas);
                Assert.That(EditorUtility.IsDirty(canvas), Is.True, "SDK SaveAssets may flush this unrelated unsaved prefab too.");
                // SDK import callbacks reach prior defaults too; removing the fixture's old group must not
                // leave those unrelated configurations with destroyed references before this operation starts.
                RestorePreviousGroups(default);
            }
            var states = targets.ToDictionary(target => target, RawSnapshot);
            var dirties = targets.ToDictionary(target => target, EditorUtility.IsDirty);
            var bytes = ProjectBytes();
            var sentinel = new GameObject("Before rollback sentinel");
            Undo.ClearAll();
            Undo.RegisterCompleteObjectUndo(sentinel, "Rollback sentinel");
            sentinel.name = "After rollback sentinel";
            Undo.FlushUndoRecordObjects();
            EditorApplication.LockReloadAssemblies();
            try {
                using (new FileStream(operation is "groups" ? Snapshot : second, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                    if (operation is "groups") Assert.Throws<IOException>(() => UIGroupsFile.Apply(settings));
                    else {
                        var plan = new UIEditPlan("Fail midway");
                        plan.Touch(settings);
                        plan.Files(first, second);
                        if (operation is "creation") { var variant = UIRootRules.PlanVariant(created); plan.Files(created); plan.Create(variant.Apply); }
                        if (operation is "resources") {
                            var group = UIAddressables.PlanGroup(settings, plan);
                            plan.Change(() => { PrefabUtility.SavePrefabAsset(flushedPrefab); group.Apply(); });
                        }
                        plan.Change(() => {
                            settings.groups[0].name = "Changed";
                            EditorUtility.SetDirty(settings);
                            File.WriteAllText(first, "Written before failure");
                            if (operation is "exception") throw new InvalidOperationException("Injected failure after effects");
                            File.WriteAllText(second, "Locked write must fail");
                        });
                        if (operation is "exception") Assert.That(Assert.Throws<InvalidOperationException>(plan.Apply).Message, Is.EqualTo("Injected failure after effects"));
                        else Assert.Throws<IOException>(plan.Apply);
                    }
                }
                var actual = ProjectBytes();
                Assert.That(actual, Is.EquivalentTo(bytes), "Changed paths: " + string.Join(", ", actual.Keys.Union(bytes.Keys).Where(path => !actual.TryGetValue(path, out var now) || !bytes.TryGetValue(path, out var before) || now != before)));
                Assert.That(File.ReadAllText(Snapshot), Is.EqualTo("Previous snapshot"));
                foreach (var target in targets) {
                    Assert.That(RawSnapshot(target), Is.EqualTo(states[target]), target.name);
                    Assert.That(EditorUtility.IsDirty(target), Is.EqualTo(dirties[target]), target.name);
                }
                Assert.That(AssetDatabase.LoadMainAssetAtPath(created), Is.Null);
                Assert.That(File.Exists(created), Is.False);
                Assert.That(File.Exists(created + ".meta"), Is.False);
                Undo.PerformUndo();
                Assert.That(sentinel.name, Is.EqualTo("Before rollback sentinel"), "A failed Apply must leave the prior item on top.");
                Undo.PerformRedo();
                Assert.That(sentinel.name, Is.EqualTo("After rollback sentinel"));
                Undo.PerformRedo();
                Assert.That(settings.groups[0].name, Is.EqualTo(dirty ? "Unsaved" : "Original"));
            } finally {
                if (oldFile == null) File.Delete(UIGroupsFile.Path); else File.WriteAllBytes(UIGroupsFile.Path, oldFile);
                if (oldSnapshot == null) File.Delete(Snapshot); else File.WriteAllBytes(Snapshot, oldSnapshot);
                EditorApplication.UnlockReloadAssemblies();
                Object.DestroyImmediate(sentinel);
                Undo.ClearAll();
            }
        }

        [Test]
        public void RefactorLockedSecondScriptRollsBackEveryReviewedFile() {
            var oldFile = File.Exists(UIGroupsFile.Path) ? File.ReadAllBytes(UIGroupsFile.Path) : null;
            var first = folder + "/CallerA.cs";
            var second = folder + "/CallerB.cs";
            var caller = "internal static class CallerA { internal static RiseOn.UI.Editor.Tests.GroupPreviewFixture Value => RiseOn.UI.Editor.Tests.GroupPreviewFixture.Original; }";
            Dictionary<string, byte[]> bytes = null;
            EditorApplication.LockReloadAssemblies();
            try {
                settings.groups.Add(new UISettings.Group { number = (int)GroupPreviewFixture.Original, name = "Renamed" });
                File.WriteAllText(UIGroupsFile.Path, $"{(int)GroupPreviewFixture.Original} Original\n");
                File.WriteAllText(folder + "/RenameFixture.asmdef", "{\"name\":\"UIRollbackRenameFixture\",\"references\":[\"RiseOn.UI.Editor.Tests\"],\"includePlatforms\":[\"Editor\"],\"optionalUnityReferences\":[\"TestAssemblies\"]}");
                File.WriteAllText(first, caller);
                File.WriteAllText(second, caller.Replace("CallerA", "CallerB"));
                AssetDatabase.Refresh();
                var preview = RiseOn.Utils.Editor.CodeRename.Preview(typeof(GroupPreviewFixture), UIGroupsFile.Renames(settings));
                Assert.That(preview.Paths.Count, Is.GreaterThanOrEqualTo(2));
                bytes = preview.Paths.ToDictionary(path => path, File.ReadAllBytes);
                var revision = UIGroupsFile.Revision(settings);
                var objectBefore = RawSnapshot(settings);
                var dirtyBefore = EditorUtility.IsDirty(settings);
                var sentinel = new GameObject("Before refactor sentinel");
                Undo.ClearAll();
                try {
                    Undo.RegisterCompleteObjectUndo(sentinel, "Refactor sentinel");
                    sentinel.name = "After refactor sentinel";
                    Undo.FlushUndoRecordObjects();
                    using (new FileStream(preview.Paths[1], FileMode.Open, FileAccess.Read, FileShare.Read))
                        Assert.Throws<IOException>(() => UIGroupsFile.Refactor(settings, preview, revision));
                    foreach (var pair in bytes) Assert.That(File.ReadAllBytes(pair.Key), Is.EqualTo(pair.Value), pair.Key);
                    Assert.That(RawSnapshot(settings), Is.EqualTo(objectBefore));
                    Assert.That(EditorUtility.IsDirty(settings), Is.EqualTo(dirtyBefore));
                    Undo.PerformUndo();
                    Assert.That(sentinel.name, Is.EqualTo("Before refactor sentinel"));
                } finally { Object.DestroyImmediate(sentinel); Undo.ClearAll(); }
            } finally {
                // A deliberately broken rollback mutant must not leave partially renamed test/package sources behind.
                if (bytes != null) foreach (var pair in bytes) {
                    if (!File.ReadAllBytes(pair.Key).SequenceEqual(pair.Value)) File.WriteAllBytes(pair.Key, pair.Value);
                }
                File.Delete(first);
                File.Delete(second);
                if (oldFile == null) File.Delete(UIGroupsFile.Path); else File.WriteAllBytes(UIGroupsFile.Path, oldFile);
                EditorApplication.UnlockReloadAssemblies();
            }
        }

        [Test]
        public void CreatedVariantRedoRestoresReferenceAndRejectsPhysicalUndoShell() {
            PersistSettings();
            var path = folder + "/Assigned.prefab";
            Undo.ClearAll();
            UISettingsProvider.CreateRootVariant(settings.GetInstanceID(), path);
            var assigned = settings.rootPrefab;
            Assert.That(assigned, Is.Not.Null);
            Undo.PerformUndo();
            Assert.That(settings.rootPrefab, Is.Null);
            Assert.That(File.Exists(path), Is.True, "Native Undo retains a physical file even though its object is gone.");
            var shell = File.ReadAllBytes(path);
            var meta = File.ReadAllBytes(path + ".meta");
            Assert.That(AssetDatabase.LoadMainAssetAtPath(path), Is.Null);
            Assert.That(Assert.Throws<InvalidOperationException>(() => UISettingsProvider.CreateRootVariant(settings.GetInstanceID(), path)).Message, Does.Contain("occupied"));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(shell));
            Assert.That(File.ReadAllBytes(path + ".meta"), Is.EqualTo(meta));
            Undo.PerformRedo();
            Assert.That(settings.rootPrefab, Is.Not.Null);
            Assert.That(settings.rootPrefab, Is.SameAs(AssetDatabase.LoadAssetAtPath<GameObject>(path)));
            Assert.That(UIRootRules.IsRoot(settings.rootPrefab), Is.True);
            AssetDatabase.SaveAssets();
            AssetDatabase.ImportAsset(AssetDatabase.GetAssetPath(settings), ImportAssetOptions.ForceUpdate);
            Assert.That(settings.rootPrefab, Is.Not.Null);
        }

        [Test]
        public void LegacySdkMigrationIsIdempotentOnSecondPlan() {
            const string Default = "Assets/AddressableAssetsData/DefaultObject.asset";
            const string BuildSettings = "ProjectSettings/EditorBuildSettings.asset";
            var config = UIAddressables.Settings;
            var original = File.ReadAllBytes(Default);
            var build = File.ReadAllBytes(BuildSettings);
            var saved = folder + "/SavedDefault.asset";
            UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject.Settings = null;
            EditorBuildSettings.RemoveConfigObject(UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject.kDefaultConfigObjectName);
            Assert.That(AssetDatabase.MoveAsset(Default, saved), Is.Empty);
            try {
                EditorBuildSettings.AddConfigObject(UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject.kDefaultConfigAssetName, config, true);
                Assert.That(UIAddressables.Settings, Is.SameAs(config), "The real SDK legacy branch must run.");
                Assert.That(File.Exists(Default), Is.True);
                Assert.That(EditorBuildSettings.TryGetConfigObject<AddressableAssetSettings>(UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject.kDefaultConfigAssetName, out _), Is.False);
                var first = ProjectBytes();
                AssertPure("second SDK migration access", () => {
                    Assert.That(UIAddressables.Settings, Is.SameAs(config));
                    UIAddressables.PlanGroup(settings, new UIEditPlan("Second migration plan"));
                }, new Object[] { settings, config });
                Assert.That(ProjectBytes(), Is.EquivalentTo(first));
            } finally {
                EditorBuildSettings.RemoveConfigObject(UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject.kDefaultConfigObjectName);
                EditorBuildSettings.RemoveConfigObject(UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject.kDefaultConfigAssetName);
                AssetDatabase.DeleteAsset(Default);
                Assert.That(AssetDatabase.MoveAsset(saved, Default), Is.Empty);
                var defaults = AssetDatabase.LoadMainAssetAtPath(Default);
                EditorBuildSettings.AddConfigObject(UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject.kDefaultConfigObjectName, defaults, true);
                UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject.Settings = config;
                File.WriteAllBytes(Default, original);
                File.WriteAllBytes(BuildSettings, build);
                AssetDatabase.ImportAsset(Default, ImportAssetOptions.ForceSynchronousImport);
                Undo.ClearAll();
            }
        }

        private static void DrawPlanPage(UISettingsDrawProbe page) {
            page.Draw();
            Assert.That(page.failure, Is.Null);
        }

        private static void ClickPlanPage(UISettingsDrawProbe page, string label, string error = null) {
            page.Click(label);
            if (error == null) Assert.That(page.failure, Is.Null);
            else {
                Assert.That(page.failure, Is.TypeOf<InvalidOperationException>());
                Assert.That(page.failure.Message, Does.Contain(error));
            }
        }

        [UnityTest, Category("Gui")]
        public IEnumerator NextDrawAfterUndoShowsMismatchAndRecovery([Values("Revert", "Apply")] string recovery) {
            PersistSettings();
            settings.groups.Add(new UISettings.Group { number = 17, name = "Menu" });
            EditorUtility.SetDirty(settings); AssetDatabase.SaveAssetIfDirty(settings);
            var path = AssetDatabase.GetAssetPath(settings);
            var baseline = File.ReadAllBytes(path);
            var expectedRenamed = System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(baseline).Replace("name: Menu", "name: Renamed"));
            var meta = File.ReadAllBytes(path + ".meta");
            var oldFile = File.Exists(UIGroupsFile.Path) ? File.ReadAllBytes(UIGroupsFile.Path) : null;
            const string Snapshot = "Library/RiseOn/UIGroupsApplied.json";
            var oldSnapshot = File.Exists(Snapshot) ? File.ReadAllBytes(Snapshot) : null;
            var page = ScriptableObject.CreateInstance<UISettingsDrawProbe>();
            page.settings = settings; page.captureActionButtons = true; page.position = new Rect(10000, 10000, 1200, 1600);
            EditorApplication.LockReloadAssemblies();
            try {
                UIGroupsFile.Apply(settings); Undo.ClearAll(); page.Show();
                yield return UISettingsDrawProbe.EditorUpdate(); DrawPlanPage(page);
                Assert.That(page.controls.ContainsKey("Apply") || page.controls.ContainsKey("Revert"), Is.False);
                UISettingsProvider.RenameGroup(settings.GetInstanceID(), 0, "Renamed");
                AssetDatabase.SaveAssetIfDirty(settings);
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(expectedRenamed));
                DrawPlanPage(page); ClickPlanPage(page, "Apply"); DrawPlanPage(page);
                Assert.That(File.ReadAllText(UIGroupsFile.Path), Is.EqualTo("17 Renamed\n"));
                var applied = File.ReadAllBytes(UIGroupsFile.Path);
                var appliedMeta = File.ReadAllBytes(UIGroupsFile.Path + ".meta");
                Assert.That(page.controls.ContainsKey("Apply") || page.controls.ContainsKey("Revert"), Is.False);
                page.Focus(); Assert.That(EditorApplication.ExecuteMenuItem("Edit/Undo"), Is.True);
                // No yield or helper repair before the next page draw.
                DrawPlanPage(page);
                Assert.That(settings.groups.Single().name, Is.EqualTo("Menu"));
                Assert.That(UIGroupsFile.IsPending(settings), Is.True);
                Assert.That(page.controls.Keys.Any(label => label.Contains("unapplied changes")), Is.True);
                Assert.That(page.controls["Apply"].Enabled && page.controls["Revert"].Enabled, Is.True);
                Assert.That(File.ReadAllBytes(UIGroupsFile.Path), Is.EqualTo(applied));
                Assert.That(File.ReadAllBytes(UIGroupsFile.Path + ".meta"), Is.EqualTo(appliedMeta));
                ClickPlanPage(page, recovery); DrawPlanPage(page);
                Assert.That(page.controls.ContainsKey("Apply") || page.controls.ContainsKey("Revert"), Is.False);
                Assert.That(UIGroupsFile.IsCurrent(settings), Is.True);
                Assert.That(File.ReadAllText(UIGroupsFile.Path), Is.EqualTo(recovery is "Revert" ? "17 Renamed\n" : "17 Menu\n"));
                AssetDatabase.SaveAssetIfDirty(settings);
                Assert.That(File.ReadAllBytes(path), Is.EqualTo(recovery is "Revert" ? expectedRenamed : baseline));
                Assert.That(File.ReadAllBytes(path + ".meta"), Is.EqualTo(meta));
                Assert.That(EditorUtility.IsDirty(settings), Is.False);
            } finally {
                if (page != null) page.Close(); UISettingsProvider.ReleasePreview(); Undo.ClearAll();
                if (oldFile == null) File.Delete(UIGroupsFile.Path); else File.WriteAllBytes(UIGroupsFile.Path, oldFile);
                if (oldSnapshot == null) File.Delete(Snapshot); else File.WriteAllBytes(Snapshot, oldSnapshot);
                EditorApplication.UnlockReloadAssemblies();
            }
        }

        [UnityTest, Category("Gui")]
        public IEnumerator RealPagePreviewCountsConfirmAndCancelMatchWrittenSites() {
            PersistSettings();
            var member = Enum.GetNames(typeof(UIGroup)).FirstOrDefault(name => Convert.ToInt32(Enum.Parse(typeof(UIGroup), name)) > 0);
            var from = member ?? "Original";
            var typeName = member == null ? "GroupPreviewFixture" : "UIGroup";
            var scope = member == null ? "RiseOn.UI.Editor.Tests" : "RiseOn.UI";
            var number = member == null ? 8176 : Convert.ToInt32(Enum.Parse(typeof(UIGroup), member));
            settings.groups.Add(new UISettings.Group { number = number, name = "Renamed" });
            var oldFile = File.Exists(UIGroupsFile.Path) ? File.ReadAllBytes(UIGroupsFile.Path) : null;
            var page = ScriptableObject.CreateInstance<UISettingsDrawProbe>();
            page.settings = settings; page.captureActionButtons = true; page.position = new Rect(10000, 10000, 1200, 1600);
            EditorApplication.LockReloadAssemblies();
            try {
                File.WriteAllText(UIGroupsFile.Path, number + " " + from + "\n");
                PrepareGuardConsumer();
                var first = folder + "/PlanConsumer.cs";
                var second = folder + "/SecondConsumer.cs";
                if (member != null) {
                    File.WriteAllText(folder + "/PlanConsumer.asmdef", "{\"name\":\"PlanConsumer\",\"references\":[\"RiseOn.UI\"],\"includePlatforms\":[\"Editor\"]}");
                    File.WriteAllText(first, $"using RiseOn.UI;\n/// <summary><see cref=\"UIGroup.{from}\"/></summary>\ninternal static class PlanConsumer {{ const UIGroup A = UIGroup.{from}; const UIGroup B = UIGroup.{from}; }}");
                }
                File.WriteAllText(second, $"using {scope}; internal static class SecondConsumer {{ const {typeName} A = {typeName}.{from}; const {typeName} B = {typeName}.{from}; }}");
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                var before = new[] { first, second }.ToDictionary(Path.GetFullPath, File.ReadAllBytes);
                page.Show(); yield return UISettingsDrawProbe.EditorUpdate(); DrawPlanPage(page);
                // Both configurations click the real production Preview button. Only the symbol
                // type changes for an empty UIGroup; tests cannot inject a plan or revision.
                UISettingsProvider.RenameTarget = member == null ? typeof(GroupPreviewFixture) : null;
                ClickPlanPage(page, "Preview renames");
                DrawPlanPage(page);
                var plan = UISettingsProvider.RenamePreview;
                Assert.That(plan, Is.Not.Null);
                Assert.That(plan.Paths, Is.EquivalentTo(before.Keys)); Assert.That(plan.TotalReferences, Is.EqualTo(5));
                foreach (var pair in before) Assert.That(File.ReadAllBytes(pair.Key), Is.EqualTo(pair.Value), "Preview must not write scripts.");
                var bytes = ProjectBytes();
                var metas = plan.Paths.ToDictionary(path => path, path => File.ReadAllBytes(path + ".meta"));
                TestContext.WriteLine(member == null ? "Empty UIGroup: clicked Preview renames with real stable-symbol fixture" : "Clicked Preview renames for UIGroup." + from);
                var message = page.controls.Keys.Single(label => label.StartsWith("Refactor will write", StringComparison.Ordinal));
                Assert.That(message, Does.Contain("2 files (5 references total)"));
                foreach (var path in plan.Paths) Assert.That(message, Does.Contain(path + ": " + plan.ReferenceCounts[path] + " references"));
                var confirmations = 0;
                UISettingsProvider.RefactorConfirmation = (title, text, ok, cancel) => {
                    confirmations++;
                    Assert.That(title, Is.EqualTo("Refactor UI group references"));
                    Assert.That(text, Is.EqualTo("Refactor 2 files with 5 references?"));
                    Assert.That(ok, Is.EqualTo("Refactor")); Assert.That(cancel, Is.EqualTo("Cancel"));
                    Assert.That(ProjectBytes(), Is.EquivalentTo(bytes), "Confirmation precedes all writes.");
                    return false;
                };
                ClickPlanPage(page, "Refactor"); DrawPlanPage(page);
                Assert.That(confirmations, Is.EqualTo(1));
                Assert.That(ProjectBytes(), Is.EquivalentTo(bytes), "Cancel must write nothing.");
                Assert.That(page.controls["Refactor"].Enabled, Is.True);
                UISettingsProvider.RefactorConfirmation = (title, text, ok, cancel) => { confirmations++; return true; };
                var outside = folder + "/UnreviewedConsumer.cs";
                var caller = new System.Text.UTF8Encoding(false).GetBytes($"using {scope}; internal static class UnreviewedConsumer {{ const {typeName} A = {typeName}.{from}; }}");
                File.WriteAllBytes(outside, caller);
                Assert.That(plan.Paths, Does.Not.Contain(Path.GetFullPath(outside)));
                var staleBytes = ProjectBytes();
                ClickPlanPage(page, "Refactor", "UI group preview is stale");
                Assert.That(confirmations, Is.EqualTo(2), "Stale Refactor must reach the real confirmation.");
                Assert.That(ProjectBytes(), Is.EquivalentTo(staleBytes), "A caller outside the reviewed Plan must invalidate Refactor before any write.");
                Assert.That(UISettingsProvider.RenamePreview, Is.SameAs(plan));
                File.Delete(outside); page.failure = null; DrawPlanPage(page);

                // CodeRename writes build.rsp after the page captures its revision and the
                // compiler inputs. Add an outside caller at that boundary using file IO only.
                // This also locks the immediate post-Preview guard, independently of Refactor.
                var compilerFolder = Path.GetFullPath("Library/RiseOn/CodeRename");
                File.Delete(Path.Combine(compilerFolder, "build.rsp"));
                using (var changed = new System.Threading.ManualResetEventSlim())
                using (var watcher = new FileSystemWatcher(compilerFolder, "build.rsp")) {
                    var gate = new object();
                    var closed = false;
                    Exception writerFailure = null;
                    watcher.NotifyFilter = NotifyFilters.FileName;
                    watcher.Created += (_, _) => {
                        lock (gate) {
                            if (closed) return;
                            try { File.WriteAllBytes(outside, caller); }
                            catch (Exception exception) { writerFailure = exception; }
                            finally { changed.Set(); }
                        }
                    };
                    staleBytes = ProjectBytes();
                    using (var hash = System.Security.Cryptography.SHA256.Create())
                        staleBytes.Add(Path.GetRelativePath(".", outside), Convert.ToBase64String(hash.ComputeHash(caller)));
                    try {
                        watcher.EnableRaisingEvents = true;
                        ClickPlanPage(page, "Preview renames", "UI group inputs changed during Preview");
                        Assert.That(changed.Wait(10000), Is.True, "The outside caller must be written during the real Preview.");
                    } finally {
                        watcher.EnableRaisingEvents = false;
                        // Close before disposing the signal or deleting the caller, even on assertion failure.
                        lock (gate) closed = true;
                    }
                    Assert.That(writerFailure, Is.Null);
                    Assert.That(UISettingsProvider.RenamePreview, Is.Null, "A Preview with changed inputs must be discarded.");
                    Assert.That(ProjectBytes(), Is.EquivalentTo(staleBytes), "Preview must write nothing beyond the test's deliberate new caller.");
                }
                File.Delete(outside); page.failure = null; DrawPlanPage(page);
                ClickPlanPage(page, "Preview renames"); DrawPlanPage(page);
                plan = UISettingsProvider.RenamePreview;
                Assert.That(plan.Paths, Is.EquivalentTo(before.Keys)); Assert.That(plan.TotalReferences, Is.EqualTo(5));
                Assert.That(ProjectBytes(), Is.EquivalentTo(bytes), "A fresh Preview after stale rejection must still write nothing.");
                ClickPlanPage(page, "Refactor"); DrawPlanPage(page);
                Assert.That(confirmations, Is.EqualTo(3));
                Assert.That(page.controls.ContainsKey("Refactor"), Is.False);
                var total = 0;
                foreach (var path in plan.Paths) {
                    var after = File.ReadAllText(path);
                    var count = after.Split(new[] { typeName + ".Renamed" }, StringSplitOptions.None).Length - 1;
                    Assert.That(count, Is.EqualTo(plan.ReferenceCounts[path])); total += count;
                    Assert.That(after, Does.Not.Contain(typeName + "." + from));
                    Assert.That(File.ReadAllBytes(path + ".meta"), Is.EqualTo(metas[path]));
                    TestContext.WriteLine(Path.GetFileName(path) + ": preview=" + plan.ReferenceCounts[path] + ", written=" + count);
                }
                Assert.That(total, Is.EqualTo(plan.TotalReferences));
            } finally {
                UISettingsProvider.RefactorConfirmation = null;
                UISettingsProvider.RenameTarget = null;
                if (page != null) page.Close(); UISettingsProvider.ReleasePreview(); Undo.ClearAll();
                File.Delete(folder + "/UnreviewedConsumer.cs");
                AssetDatabase.DeleteAsset(folder + "/PlanConsumer.cs"); AssetDatabase.DeleteAsset(folder + "/SecondConsumer.cs");
                if (oldFile == null) File.Delete(UIGroupsFile.Path); else File.WriteAllBytes(UIGroupsFile.Path, oldFile);
                EditorApplication.UnlockReloadAssemblies();
            }
        }

        private static Dictionary<string, string> ProjectBytes() {
            using var hash = System.Security.Cryptography.SHA256.Create();
            return new[] { "Assets", "ProjectSettings" }.SelectMany(root => Directory.GetFiles(root, "*", SearchOption.AllDirectories))
                .ToDictionary(path => path, path => Convert.ToBase64String(hash.ComputeHash(File.ReadAllBytes(path))));
        }

        private static string RawSnapshot(Object target) {
            if (target is AddressableAssetSettings config) {
                foreach (var group in config.groups.Where(group => group != null)) {
                    using var data = new SerializedObject(group);
                    if (!string.IsNullOrEmpty(data.FindProperty("m_GUID").stringValue)) continue;
                    // Serializing config sorts by SDK Guid and would heal this malformed fixture before Plan.
                    // Compare its references here; the malformed group's own fields are checked independently.
                    // Valid/cold configurations below still compare every serialized field, including m_currentHash.
                    return string.Join("|", config.groups.Select(group => group != null ? group.GetInstanceID().ToString() : "null"));
                }
            }
            // Group/schema field streams are safe; their serializers never synthesize Name or Guid.
            using var serialized = new SerializedObject(target);
            var property = serialized.GetIterator();
            var text = new System.Text.StringBuilder();
            while (property.Next(true)) text.Append(property.propertyPath).Append(':').Append(property.contentHash).Append('\n');
            return text.ToString();
        }

        private void PersistSettings() {
            if (!AssetDatabase.Contains(settings)) AssetDatabase.CreateAsset(settings, folder + "/Settings.asset");
        }

        private void AddCatalogRow() {
            PersistSettings();
            var type = UICatalogEditor.Panel(guid)?.GetType() ?? typeof(StubPopup);
            settings.catalog.Add(new UISettings.Element { guid = guid, typeName = type.FullName, assemblyName = type.Assembly.GetName().Name });
        }

        private void Edit(string operation) {
            switch (operation) {
                case "add": UICatalogEditor.Add(settings, guid); break;
                case "remove": UICatalogEditor.RemoveConfirmed(settings, 0); break;
                case "register": UIAddressables.Register(settings, guid); break;
                case "resource-remove": UIAddressables.Remove(settings, guid); break;
                case "move-source":
                case "move": UIAddressables.MoveEntry(settings, guid); break;
                case "repair": UIAddressables.RepairAll(settings); break;
                case "ensure": UIAddressables.EnsureGroup(settings); break;
            }
        }

        private static void DuplicateEntry(AddressableAssetGroup group, string placeholder, string duplicate) {
            UIAddressables.Settings.CreateOrMoveEntry(placeholder, group);
            group.OnBeforeSerialize();
            var json = EditorJsonUtility.ToJson(group).Replace(placeholder, duplicate);
            EditorJsonUtility.FromJsonOverwrite(json, group);
            group.OnAfterDeserialize();
            Assert.That(group.entries.Single().guid, Is.EqualTo(duplicate), "The conflict fixture must contain the duplicated GUID.");
            UIAddressables.Settings.OnAfterDeserialize();
        }

        private Dictionary<string, byte[]> AssetBytes() => Directory.GetFiles(folder, "*", SearchOption.AllDirectories)
            .Where(path => path.EndsWith(".asset", StringComparison.Ordinal) || path.EndsWith(".prefab", StringComparison.Ordinal) || path.EndsWith(".meta", StringComparison.Ordinal))
            .ToDictionary(path => path, File.ReadAllBytes);

        private void AssertCancelled(Action action, Action beforeUndo = null) {
            var config = UIAddressables.Settings;
            // Saving malformed groups invokes SDK import-time deduplication and would erase this merge fixture.
            // Snapshot disk bytes and the conflicting in-memory data independently; the canceled action may change neither.
            var targets = new List<Object> { settings, config };
            foreach (var group in config.groups.Where(group => group != null).Distinct()) {
                targets.Add(group);
                targets.AddRange(group.Schemas.Where(schema => schema != null));
            }
            targets = targets.Distinct().ToList();
            foreach (var target in targets) EditorUtility.ClearDirty(target);
            var data = targets.ToDictionary(target => target, Snapshot);
            var bytes = AssetBytes();
            Undo.ClearAll();
            var sentinel = new GameObject("Before sentinel");
            try {
                Undo.RegisterCompleteObjectUndo(sentinel, "Sentinel before canceled operation");
                sentinel.name = "After sentinel";
                Undo.FlushUndoRecordObjects();
                var undo = Undo.GetCurrentGroup();
                UIEditPlan.ResetCounts();
                action();
                Assert.That(UIEditPlan.RecordCount, Is.Zero, "Even a Record with no diff violates Plan.");
                Assert.That(UIEditPlan.RequestCount, Is.Zero);
                Assert.That(Undo.GetCurrentGroup(), Is.EqualTo(undo), "Cancellation must not open an Undo group.");
                foreach (var target in targets) {
                    Assert.That(Snapshot(target), Is.EqualTo(data[target]), target.name);
                    Assert.That(EditorUtility.IsDirty(target), Is.False, target.name);
                }
                foreach (var pair in bytes) Assert.That(File.ReadAllBytes(pair.Key), Is.EqualTo(pair.Value), pair.Key);
                beforeUndo?.Invoke();
                Undo.PerformUndo();
                Assert.That(sentinel.name, Is.EqualTo("Before sentinel"), "Cancellation must leave the previous Undo item on top.");
            } finally {
                Object.DestroyImmediate(sentinel);
                Undo.ClearAll();
                if (settings != null && AssetDatabase.Contains(settings)) AssetDatabase.RemoveObjectFromAsset(settings);
            }

            static string Snapshot(Object target) {
                if (target is AddressableAssetSettings config) {
                    // Serializing the SDK config calls its lazy Guid getters and sorts malformed groups.
                    // Compare its actual references directly; group/schema serialization is checked separately.
                    return string.Join("|", config.groups.Select(group => group != null ? group.GetInstanceID().ToString() : "null"));
                }
                return JsonUtility.ToJson(target);
            }
        }
    }
}