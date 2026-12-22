using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using RiseOn.UI.Editor;
using RiseOn.Core.Editor;
using UnityEditor;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;
using UnityEditor.Build;
using UnityEditor.SceneManagement;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine.TestTools;
using UnityEngine;
using UnityEngine.InputSystem;
using Object = UnityEngine.Object;

namespace RiseOn.UI.Editor.Tests {
    public sealed partial class UISettingsTests {
        private UISettings settings;
        private string folder;
        private string guid;
        private AddressableAssetSettings previousSettings;
        private AddressableAssetSettingsDefaultObject previousDefault;
        private bool temporaryDefault;
        private const string DefaultConfigKey = AddressableAssetSettingsDefaultObject.kDefaultConfigObjectName;
        private Dictionary<AddressableAssetSettings, AddressableAssetGroup[]> previousGroups;
        private Dictionary<string, byte[]> previousConfigurationBytes;
        private Dictionary<string, byte[]> previousPublicationBytes;
        private readonly List<(string Path, bool HadMeta)> createdResourceFolders = new();

        [SetUp]
        public void SetUp() {
            previousPublicationBytes = new[] { UIGroupsFile.Path, FloatTextGroupsFile.Path }
                .SelectMany(path => new[] { path, path + ".meta" })
                .ToDictionary(path => path, path => File.Exists(path) ? File.ReadAllBytes(path) : null);
            createdResourceFolders.Clear();
            foreach (var file in new[] { UISettingsProvider.AssetPath, UIGroupsFile.Path }) {
                for (var path = Path.GetDirectoryName(file); !Directory.Exists(path); path = Path.GetDirectoryName(path)) {
                    if (!createdResourceFolders.Any(item => item.Path == path))
                        createdResourceFolders.Add((path, File.Exists(path + ".meta")));
                }
            }
            folder = "Assets/UIEditorTests_" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(folder));
            settings = ScriptableObject.CreateInstance<UISettings>();
            EditorBuildSettings.TryGetConfigObject(DefaultConfigKey, out previousDefault);
            previousSettings = AddressableAssetSettingsDefaultObject.SettingsExists ? AddressableAssetSettingsDefaultObject.Settings : null;
            // Addressables keeps import callbacks for earlier defaults; temporary group imports also reach those assets.
            previousGroups = Resources.FindObjectsOfTypeAll<AddressableAssetSettings>()
                .Where(EditorUtility.IsPersistent).ToDictionary(asset => asset, asset => asset.groups.ToArray());
            previousConfigurationBytes = previousGroups.Keys.Select(AssetDatabase.GetAssetPath).Where(File.Exists).Distinct().ToDictionary(path => path, File.ReadAllBytes);
            Undo.undoRedoEvent += RestorePreviousGroups;
            // The Addressables setter creates a persistent DefaultObject even for null.
            // Keep the temporary registration inside the fixture and restore the original object.
            // Group creation can read the default. Register the wrapper only after
            // the settings asset is ready, so this lookup cannot observe an empty GUID.
            var configuration = AddressableAssetSettings.Create(folder + "/Addressables", "UIEditorAddressables", true, true);
            var temporary = ScriptableObject.CreateInstance<AddressableAssetSettingsDefaultObject>();
            AssetDatabase.CreateAsset(temporary, folder + "/DefaultObject.asset");
            EditorBuildSettings.AddConfigObject(DefaultConfigKey, temporary, true);
            temporaryDefault = true;
            AddressableAssetSettingsDefaultObject.Settings = configuration;
            UIAddressables.RepairAll(settings);
            Assert.That(UIAddressables.Settings.groups.Count(group => group == UIAddressables.OwnedGroup(settings)), Is.EqualTo(1), "The fixture must not hide duplicate group references.");
            var instance = new GameObject("Panel", typeof(RectTransform), typeof(CanvasGroup));
            instance.SetActive(false);
            try {
                instance.AddComponent<StubPopup>().SetupEditor();
                var prefab = UnityEditor.PrefabUtility.SaveAsPrefabAsset(instance, folder + "/Panel.prefab");
                guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(prefab));
            } finally { Object.DestroyImmediate(instance); }
        }

        [TearDown]
        public void TearDown() {
            UISettingsProvider.ReleasePreview();
            UIRootSaveProbe.assetWrites.Clear();
            if (settings != null && guid != null) UIAddressables.Remove(settings, guid);
            if (temporaryDefault) {
                AddressableAssetSettingsDefaultObject.Settings = previousSettings;
                EditorBuildSettings.RemoveConfigObject(DefaultConfigKey);
                if (previousDefault != null) EditorBuildSettings.AddConfigObject(DefaultConfigKey, previousDefault, true);
                temporaryDefault = false;
            }
            if (folder != null) AssetDatabase.DeleteAsset(folder);
            RestorePreviousGroups(default);
            Undo.undoRedoEvent -= RestorePreviousGroups;
            // Import callbacks can dirty and save an earlier default configuration while fixture groups are imported.
            foreach (var pair in previousConfigurationBytes ?? new()) {
                var asset = AssetDatabase.LoadAssetAtPath<AddressableAssetSettings>(pair.Key);
                if (File.Exists(pair.Key) && File.ReadAllBytes(pair.Key).SequenceEqual(pair.Value) && (asset == null || !EditorUtility.IsDirty(asset))) continue;
                File.WriteAllBytes(pair.Key, pair.Value);
                AssetDatabase.ImportAsset(pair.Key, ImportAssetOptions.ForceUpdate);
                Assert.That(File.ReadAllBytes(pair.Key), Is.EqualTo(pair.Value), "Restore the original configuration bytes, including group references.");
            }
            if (settings != null) settings.backAction.Dispose();
            Object.DestroyImmediate(settings);
            // Restore the complete imported publication before testing whether its parents are empty.
            // Refresh removes an orphan meta later, which otherwise strands the skipped directories.
            RestorePublicationFiles(previousPublicationBytes);
            // Page actions may create the settings directory; remove only empty directories absent at setup.
            foreach (var item in createdResourceFolders.OrderByDescending(item => item.Path.Length)) {
                if (!Directory.Exists(item.Path) || Directory.EnumerateFileSystemEntries(item.Path).Any()) continue;
                Directory.Delete(item.Path);
                if (!item.HadMeta) File.Delete(item.Path + ".meta");
            }
            AssetDatabase.Refresh();
            foreach (var item in createdResourceFolders)
                Assert.That(Directory.Exists(item.Path), Is.False, "Fixture left a publication parent after AssetDatabase.Refresh: " + item.Path);
            createdResourceFolders.Clear();
        }

        private void RestorePreviousGroups(in UndoRedoInfo info) {
            // Preserve other configurations while testing Undo on this fixture's configuration, including null-reference detection there.
            foreach (var pair in previousGroups ?? new()) {
                if (pair.Key == null) continue;
                pair.Key.groups.Clear();
                pair.Key.groups.AddRange(pair.Value);
            }
        }

        private static void RestorePublicationFiles(IEnumerable<KeyValuePair<string, byte[]>> files) {
            foreach (var pair in files ?? Enumerable.Empty<KeyValuePair<string, byte[]>>()) {
                if (pair.Value == null) {
                    if (File.Exists(pair.Key)) File.Delete(pair.Key);
                } else {
                    var parent = Path.GetDirectoryName(pair.Key);
                    if (!string.IsNullOrEmpty(parent)) Directory.CreateDirectory(parent);
                    File.WriteAllBytes(pair.Key, pair.Value);
                }
            }
        }

        [Test, Timeout(int.MaxValue)]
        public void RestorePublicationHandlesMissingGeneratedDirectory() {
            var path = Path.Combine(folder, "missing-generated", "Groups.additionalfile");
            Assert.That(Directory.Exists(Path.GetDirectoryName(path)), Is.False);
            Assert.DoesNotThrow(() => RestorePublicationFiles(new[] { new KeyValuePair<string, byte[]>(path, null) }));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void CreatedVariantInheritsRootTransformWithoutOverridesOrSceneChanges() {
            var scene = EditorSceneManager.GetActiveScene();
            var dirty = scene.isDirty;
            var roots = scene.GetRootGameObjects();
            var source = UIRootRules.PackPrefab;
            var sourcePath = AssetDatabase.GetAssetPath(source);
            var before = File.ReadAllBytes(sourcePath);
            var path = folder + "/CleanRoot.prefab";
            var variant = UIRootRules.CreateVariant(path);
            Assert.That(UIRootRules.IsRoot(variant), Is.True);
            Assert.That(variant, Is.SameAs(AssetDatabase.LoadAssetAtPath<GameObject>(path)));
            Assert.That(scene.isDirty, Is.EqualTo(dirty));
            Assert.That(scene.GetRootGameObjects(), Is.EqualTo(roots));
            Assert.That(File.ReadAllBytes(sourcePath), Is.EqualTo(before));
            Assert.That(UnityEditor.PrefabUtility.GetObjectOverrides(variant, false), Is.Empty);
            var modifications = UnityEditor.PrefabUtility.GetPropertyModifications(variant);
            Assert.That(modifications.Where(modification => !UnityEditor.PrefabUtility.IsDefaultOverride(modification)), Is.Empty);
            // Inspect the saved YAML too: root defaults are optional, so retain none of them.
            Assert.That(AssetDatabase.TryGetGUIDAndLocalFileIdentifier(source.transform, out var sourceGuid, out long sourceId), Is.True);
            var yaml = File.ReadAllText(path);
            Assert.That(yaml, Does.Not.Contain("target: {fileID: " + sourceId + ", guid: " + sourceGuid + ", type: 3}"));
            using var original = new SerializedObject(source.transform);
            using var saved = new SerializedObject(variant.transform);
            foreach (var propertyPath in new[] { "m_LocalPosition", "m_LocalRotation", "m_LocalScale", "m_LocalEulerAnglesHint", "m_AnchorMin", "m_AnchorMax", "m_AnchoredPosition", "m_SizeDelta", "m_Pivot" }) {
                using var property = saved.FindProperty(propertyPath);
                using var propertyHandle1 = original.FindProperty(propertyPath);
                Assert.That(SerializedProperty.DataEquals(property, propertyHandle1), Is.True, propertyPath);
                Assert.That(property.prefabOverride, Is.False, propertyPath);
            }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void CanvasModeOfTheAssignedRootIsBlocking() {
            var root = Object.Instantiate(UIRootRules.PackPrefab);
            try {
                settings.customRootView = root;
                Assert.That(UIRootRules.Issues(settings), Is.Empty);
                using var canvas = new SerializedObject(root.GetComponent<Canvas>());
                using var propertyHandle2 = canvas.FindProperty("m_RenderMode");
                propertyHandle2.intValue = (int)RenderMode.WorldSpace;
                canvas.ApplyModifiedPropertiesWithoutUndo();
                Assert.That(UIRootRules.Issues(settings).Any(issue => issue.Blocking && issue.Message.Contains("Overlay")), Is.True);
            } finally { Object.DestroyImmediate(root); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase(RenderMode.ScreenSpaceCamera)]
        [TestCase(RenderMode.WorldSpace)]
        public void NonOverlaySerializedCanvasModesBlockBuild(RenderMode mode) {
            var root = Object.Instantiate(UIRootRules.PackPrefab);
            try {
                settings.customRootView = root;
                using var canvas = new SerializedObject(root.GetComponent<Canvas>());
                using var propertyHandle3 = canvas.FindProperty("m_RenderMode");
                propertyHandle3.intValue = (int)mode;
                canvas.ApplyModifiedPropertiesWithoutUndo();
                Assert.That(UIRootRules.Issues(settings).Any(issue => issue.Blocking && issue.Message.Contains("Overlay")), Is.True);
            } finally { Object.DestroyImmediate(root); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void AddRemoveAndUndoKeepCatalogAndResourcesTogether() {
            Undo.IncrementCurrentGroup();
            UICatalogEditor.Add(settings, guid);
            Assert.That(settings.catalog.Count, Is.EqualTo(1));
            Assert.That(UIAddressables.Settings.FindAssetEntry(guid).address, Is.EqualTo(guid));
            Undo.FlushUndoRecordObjects();
            Undo.PerformUndo();
            Assert.That(settings.catalog, Is.Empty);
            Assert.That(UIAddressables.Settings.FindAssetEntry(guid), Is.Null);
            Undo.PerformRedo();
            Assert.That(settings.catalog.Count, Is.EqualTo(1));
            Assert.That(UIAddressables.Settings.FindAssetEntry(guid).address, Is.EqualTo(guid));
            UICatalogEditor.Remove(settings, 0);
            Assert.That(settings.catalog, Is.Empty);
            Assert.That(UIAddressables.Settings.FindAssetEntry(guid), Is.Null);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void RemoveUndoRedoRestoresCatalogEntryAndAllMembershipsTogether() {
            UICatalogEditor.Add(settings, guid);
            settings.groups.Add(new UISettings.Group { number = 81, name = "First", elementGuids = new() { guid } });
            settings.groups.Add(new UISettings.Group { number = 82, name = "Second", elementGuids = new() { guid } });
            Undo.FlushUndoRecordObjects();
            UICatalogEditor.RemoveConfirmed(settings, 0);
            Assert.That(settings.catalog, Is.Empty);
            Assert.That(settings.groups.All(group => group.elementGuids.Count is 0), Is.True);
            Assert.That(UIAddressables.Settings.FindAssetEntry(guid), Is.Null);
            Undo.FlushUndoRecordObjects();
            Undo.PerformUndo();
            Assert.That(settings.catalog.Single().guid, Is.EqualTo(guid));
            Assert.That(settings.groups.All(group => group.elementGuids.SequenceEqual(new[] { guid })), Is.True);
            Assert.That(UIAddressables.Settings.FindAssetEntry(guid).parentGroup, Is.SameAs(UIAddressables.OwnedGroup(settings)));
            Undo.PerformRedo();
            Assert.That(settings.catalog, Is.Empty);
            Assert.That(settings.groups.All(group => group.elementGuids.Count is 0), Is.True);
            Assert.That(UIAddressables.Settings.FindAssetEntry(guid), Is.Null);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void AddAndRemoveLeaveGameEntriesAndSameNamedGroupsUntouched() {
            var addressables = UIAddressables.Settings;
            var owned = UIAddressables.OwnedGroup(settings);
            var foreign = addressables.DefaultGroup;
            var entry = addressables.CreateOrMoveEntry(guid, foreign);
            entry.address = "game-address";
            UICatalogEditor.Add(settings, guid);
            Assert.That(addressables.FindAssetEntry(guid), Is.SameAs(entry));
            Assert.That(entry.parentGroup, Is.SameAs(foreign));
            Assert.That(entry.address, Is.EqualTo("game-address"));
            UIAddressables.RepairAll(settings);
            Assert.That(entry.parentGroup, Is.SameAs(foreign));
            Assert.That(UIAddressables.Issues(settings).Any(issue => issue.Blocking && issue.Message.Contains("game group")), Is.True);
            UICatalogEditor.RemoveConfirmed(settings, 0);
            Assert.That(addressables.FindAssetEntry(guid), Is.SameAs(entry));
            settings.resourceGroupGuid = "";
            UICatalogEditor.Add(settings, guid);
            Assert.That(settings.resourceGroupGuid, Is.Empty);
            Assert.That(UIAddressables.Issues(settings).Any(issue => issue.Message.Contains("already exists")), Is.True);
            var separate = UIAddressables.EnsureGroup(settings, true);
            Assert.That(separate, Is.Not.SameAs(owned));
            Assert.That(owned.Name, Is.EqualTo(UIAddressables.GroupName));
            Assert.That(entry.parentGroup, Is.SameAs(foreign));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void GroupIdentitySurvivesRenameAndValidationDetectsDeletedGroupAndSchemas() {
            UICatalogEditor.Add(settings, guid);
            var owned = UIAddressables.OwnedGroup(settings);
            var identity = settings.resourceGroupGuid;
            var config = UIAddressables.Settings;
            var customName = "Custom pack group " + Guid.NewGuid().ToString("N");
            // Addressables can import a group into any loaded configuration, including the former default.
            // Record only the exact paths of this unique fixture name and leave pre-existing group files alone.
            var ownedPaths = previousGroups.Keys.Append(config).SelectMany(configuration => new[] {
                $"{configuration.GroupFolder}/{customName}.asset",
                $"{configuration.GroupSchemaFolder}/{customName}_{nameof(BundledAssetGroupSchema)}.asset",
                $"{configuration.GroupSchemaFolder}/{customName}_{nameof(ContentUpdateGroupSchema)}.asset"
            }).Where(path => !File.Exists(path) && !File.Exists(path + ".meta")).ToHashSet();
            try {
                owned.Name = customName;
                Assert.That(UIAddressables.Issues(settings), Is.Empty);
                Assert.That(settings.resourceGroupGuid, Is.EqualTo(identity));
                var schema = owned.GetSchema<BundledAssetGroupSchema>();
                schema.BundleMode = BundledAssetGroupSchema.BundlePackingMode.PackSeparately;
                Assert.That(UIAddressables.Issues(settings).Any(issue => issue.Blocking), Is.True);
                Assert.That(schema.BundleMode, Is.EqualTo(BundledAssetGroupSchema.BundlePackingMode.PackSeparately));
                UIAddressables.RepairAll(settings);
                Assert.That(schema.BundleMode, Is.EqualTo(BundledAssetGroupSchema.BundlePackingMode.PackTogether));
                owned.RemoveSchema<ContentUpdateGroupSchema>();
                Assert.That(UIAddressables.Issues(settings).Any(issue => issue.Blocking), Is.True);
                UIAddressables.RepairAll(settings);
                RememberAssetPaths();
                config.RemoveGroup(owned);
                Assert.That(UIAddressables.Issues(settings).Any(issue => issue.Blocking && issue.Message.Contains("deleted")), Is.True);
                Assert.That(settings.resourceGroupGuid, Is.EqualTo(identity));
            } finally {
                if (owned != null) {
                    RememberAssetPaths();
                    if (config.groups.Contains(owned)) config.RemoveGroup(owned);
                }
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                foreach (var path in ownedPaths) {
                    if (File.Exists(path)) Assert.That(AssetDatabase.DeleteAsset(path), Is.True, path);
                    Assert.That(File.Exists(path), Is.False, path + " is fixture residue.");
                }
            }

            void RememberAssetPaths() {
                foreach (var path in owned.Schemas.Select(AssetDatabase.GetAssetPath).Append(AssetDatabase.GetAssetPath(owned)))
                    if (!string.IsNullOrEmpty(path)) ownedPaths.Add(path);
            }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void AddRejectsDeletedMissingChildMultipleAndEditorOnlyPanels() {
            Assert.Throws<InvalidOperationException>(() => UICatalogEditor.Add(settings, Guid.NewGuid().ToString("N")));
            var path = AssetDatabase.GUIDToAssetPath(guid);
            var original = File.ReadAllBytes(path);
            var contents = UnityEditor.PrefabUtility.LoadPrefabContents(path);
            try {
                var child = new GameObject("Child", typeof(RectTransform));
                child.transform.SetParent(contents.transform);
                child.AddComponent<StubPopup>().SetupEditor();
                UnityEditor.PrefabUtility.SaveAsPrefabAsset(contents, path);
            } finally { UnityEditor.PrefabUtility.UnloadPrefabContents(contents); }
            Assert.That(UICatalogEditor.Panel(guid), Is.Null);
            Assert.Throws<InvalidOperationException>(() => UICatalogEditor.Add(settings, guid));
            contents = UnityEditor.PrefabUtility.LoadPrefabContents(path);
            try {
                Object.DestroyImmediate(contents.GetComponent<StubPopup>());
                UnityEditor.PrefabUtility.SaveAsPrefabAsset(contents, path);
            } finally { UnityEditor.PrefabUtility.UnloadPrefabContents(contents); }
            Assert.That(UICatalogEditor.Panel(guid), Is.Null, "A single child panel is invalid.");
            File.WriteAllBytes(path, original);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var panel = UICatalogEditor.Panel(guid);
            var script = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(MonoScript.FromMonoBehaviour(panel)));
            File.WriteAllText(path, File.ReadAllText(path).Replace(script, Guid.NewGuid().ToString("N")));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            Assert.That(UICatalogEditor.Panel(guid), Is.Null);
            Assert.Throws<InvalidOperationException>(() => UICatalogEditor.Add(settings, guid));
            File.WriteAllBytes(path, original);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            Assert.That(UICatalogEditor.InPlayer(typeof(EditorOnlyPopup)), Is.False);
            Assert.That(settings.catalog, Is.Empty);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void ValidationAndApplyNeverUpdateTypeMetadataOrRenumberMergeConflicts() {
            UICatalogEditor.Add(settings, guid);
            settings.catalog[0].typeName = "Old.Type";
            settings.groups.Add(new UISettings.Group { number = 77, name = "First" });
            settings.groups.Add(new UISettings.Group { number = 77, name = "Second" });
            var before = JsonUtility.ToJson(settings);
            Assert.That(UISettingsProvider.Issues(settings).Any(issue => issue.Blocking), Is.True);
            Assert.Throws<BuildFailedException>(() => UIBuildCheck.Validate(settings, BuildTarget.StandaloneWindows64));
            Assert.That(JsonUtility.ToJson(settings), Is.EqualTo(before));
            Assert.Throws<InvalidOperationException>(() => UIGroupsFile.Apply(settings));
            Assert.That(JsonUtility.ToJson(settings), Is.EqualTo(before));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void RefactorIsSeparateFromApplyAndRejectsStaleAuthoring() {
            var old = File.Exists(UIGroupsFile.Path) ? File.ReadAllBytes(UIGroupsFile.Path) : null;
            Directory.CreateDirectory(Path.GetDirectoryName(UIGroupsFile.Path)!);
            try {
                File.WriteAllText(UIGroupsFile.Path, "77 Previous\n");
                settings.groups.Add(new UISettings.Group { number = 77, name = "Next" });
                var plan = RiseOn.Core.Editor.CodeRename.Preview(typeof(UIGroup), Array.Empty<(string, string)>());
                var revision = UIGroupsFile.Revision(settings);
                UIGroupsFile.Refactor(settings, plan, revision);
                Assert.That(File.ReadAllText(UIGroupsFile.Path), Is.EqualTo("77 Previous\n"));
                settings.groups[0].name = "Changed";
                Assert.Throws<InvalidOperationException>(() => UIGroupsFile.Refactor(settings, plan, revision));
            } finally {
                RestorePublicationFiles(new[] { new KeyValuePair<string, byte[]>(UIGroupsFile.Path, old) });
            }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void ChangedTypeAndDuplicateTypesAreIssuesUntilExplicitUpdate() {
            UICatalogEditor.Add(settings, guid);
            var entry = settings.catalog[0];
            entry.typeName = "Old.Namespace.RenamedPanel";
            entry.assemblyName = "Old.Assembly";
            var json = JsonUtility.ToJson(settings);
            Assert.That(UICatalogEditor.Issues(settings).Any(issue => issue.Blocking && issue.Message.Contains("Panel type changed")), Is.True);
            Assert.That(JsonUtility.ToJson(settings), Is.EqualTo(json));
            UICatalogEditor.Issues(settings).First(issue => issue.FixLabel is "Update types").Fix();
            Assert.That(entry.typeName, Is.EqualTo(typeof(StubPopup).FullName));
            Assert.That(entry.assemblyName, Is.EqualTo(typeof(StubPopup).Assembly.GetName().Name));
            settings.catalog.Add(new UISettings.Element { guid = guid, typeName = entry.typeName, assemblyName = entry.assemblyName });
            Assert.That(UICatalogEditor.Issues(settings).Any(issue => issue.Blocking && issue.Message.Contains("more than once")), Is.True);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void AddressChangedMovedAndDeletedEntriesAreNeverSilentlyRepaired() {
            UICatalogEditor.Add(settings, guid);
            var entry = UIAddressables.Settings.FindAssetEntry(guid);
            entry.address = "external-edit";
            Assert.That(UIAddressables.Issues(settings).Any(issue => issue.Blocking), Is.True);
            Assert.That(entry.address, Is.EqualTo("external-edit"));
            UIAddressables.RepairAll(settings);
            var other = UIAddressables.Settings.DefaultGroup;
            UIAddressables.Settings.CreateOrMoveEntry(guid, other);
            Assert.That(UIAddressables.Issues(settings).Any(issue => issue.Blocking), Is.True);
            Assert.That(UIAddressables.Settings.FindAssetEntry(guid).parentGroup, Is.SameAs(other));
            UIAddressables.RepairAll(settings);
            Assert.That(UIAddressables.Settings.FindAssetEntry(guid).parentGroup, Is.SameAs(other), "Repair must not steal an entry moved to the game.");
            UIAddressables.Settings.RemoveAssetEntry(guid);
            Assert.That(UIAddressables.Issues(settings).Any(issue => issue.Blocking), Is.True);
            Assert.That(UIAddressables.Settings.FindAssetEntry(guid), Is.Null);
            UIAddressables.RepairAll(settings);
            Assert.That(UIAddressables.Issues(settings), Is.Empty);
            var schema = UIAddressables.Settings.FindGroup(UIAddressables.GroupName).GetSchema<BundledAssetGroupSchema>();
            schema.IncludeInBuild = false;
            Assert.That(UIAddressables.Issues(settings).Any(issue => issue.Blocking), Is.True);
            UIAddressables.RepairAll(settings);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void AdditionalfileUsesStableNumbersAndSortedLinesIncludingEmptyCatalog() {
            Assert.That(UIGroupsFile.Path, Is.EqualTo("Assets/RiseOn/UI/Generated/Groups.RiseOnUIGenerator.additionalfile"));
            Assert.That(UIGroupNames.Valid("CửaHàng"), Is.True);
            Assert.That(UIGroupsFile.Text(settings), Is.Empty);
            settings.groups.Add(new UISettings.Group { number = 92, name = "Gameplay" });
            settings.groups.Add(new UISettings.Group { number = 17, name = "Menu" });
            Assert.That(UIGroupsFile.Text(settings), Is.EqualTo("17 Menu\n92 Gameplay\n"));
            settings.groups[0].name = "Play";
            Assert.That(UIGroupsFile.Text(settings), Is.EqualTo("17 Menu\n92 Play\n"));
            for (var i = 0; i < 100; i++) {
                var number = settings.NewGroupNumber();
                Assert.That(number, Is.GreaterThan(0));
                Assert.That(settings.groups.All(group => group.number != number), Is.True);
                settings.groups.Add(new UISettings.Group { number = number, name = "Group" + i });
            }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void RevertReadsPublishedIdentitiesAndPreservesRuntimeMembers() {
            var oldFile = File.Exists(UIGroupsFile.Path) ? File.ReadAllBytes(UIGroupsFile.Path) : null;
            Directory.CreateDirectory(Path.GetDirectoryName(UIGroupsFile.Path)!);
            try {
                UICatalogEditor.Add(settings, guid);
                settings.groups.Add(new UISettings.Group { number = 92, name = "Gameplay", elementGuids = new List<string> { guid } });
                File.WriteAllText(UIGroupsFile.Path, UIGroupsFile.Text(settings));
                UIGroupsFile.Apply(settings);
                settings.groups[0].name = "Play";
                settings.groups[0].elementGuids.Clear();
                Assert.That(UIGroupsFile.Renames(settings), Is.EqualTo(new[] { ("Gameplay", "Play") }));
                Assert.That(UIGroupsFile.RevertProblem(), Is.Null);
                UIGroupsFile.Revert(settings);
                Assert.That(settings.groups[0].number, Is.EqualTo(92));
                Assert.That(settings.groups[0].name, Is.EqualTo("Gameplay"));
                Assert.That(settings.groups[0].elementGuids, Is.Empty);
                File.WriteAllText(UIGroupsFile.Path, "92 ChangedElsewhere\n");
                Assert.That(UIGroupsFile.RevertProblem(), Is.Null);
                UIGroupsFile.Revert(settings);
                Assert.That(settings.groups[0].name, Is.EqualTo("ChangedElsewhere"));
                Assert.That(File.ReadAllText(UIGroupsFile.Path), Is.EqualTo("92 ChangedElsewhere\n"));
            } finally {
                RestorePublicationFiles(new[] { new KeyValuePair<string, byte[]>(UIGroupsFile.Path, oldFile) });
            }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase("")]
        [TestCase("class")]
        [TestCase("@Foo")]
        [TestCase("@class")]
        [TestCase("\\u0046oo")]
        [TestCase("__arglist")]
        [TestCase("Bad Name")]
        [TestCase("2Bad")]
        [TestCase("UIGroup")]
        [TestCase("value__")]
        public void InvalidGroupNamesBlockBuild(string name) {
            settings.groups.Add(new UISettings.Group { number = 19, name = name });
            Assert.That(UIGroupsFile.Issues(settings).Any(issue => issue.Blocking), Is.True);
            Assert.Throws<InvalidOperationException>(() => UIGroupsFile.Apply(settings));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void DuplicateNamesNumbersAndUnregisteredMembersAreBlocking() {
            settings.groups.Add(new UISettings.Group { number = 19, name = "Menu" });
            settings.groups.Add(new UISettings.Group { number = 19, name = "Menu", elementGuids = new List<string> { guid } });
            var issues = UIGroupsFile.Issues(settings).ToList();
            Assert.That(issues.Any(issue => issue.Message.Contains("name")), Is.True);
            Assert.That(issues.Any(issue => issue.Message.Contains("number")), Is.True);
            Assert.That(issues.Any(issue => issue.Message.Contains("unregistered")), Is.True);
            Assert.That(issues.All(issue => issue.Blocking), Is.True);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void GroupRemovalPreviewListsSerializedEnumUsagesWithoutWritingAssets() {
            var asset = ScriptableObject.CreateInstance<GroupUsageAsset>();
            asset.Group = (UIGroup)81;
            var path = folder + "/Usage.asset";
            AssetDatabase.CreateAsset(asset, path);
            var before = File.ReadAllBytes(path);
            var usages = UIGroupUsage.Find(81);
            Assert.That(usages.Any(usage => usage.Contains(path) && usage.Contains(nameof(GroupUsageAsset.Group))), Is.True);
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
            Assert.That(UIGroupUsage.Find(82).Any(usage => usage.Contains(path)), Is.False);
        }

        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator RootSectionDrawsOnlyThePrefabFieldOrTheMissingError() {
            RiseOn.UI.Tests.UITestLane.RequireGraphics();
            var window = ScriptableObject.CreateInstance<UISettingsDrawProbe>();
            var settingsPath = folder + "/Settings.asset";
            AssetDatabase.CreateAsset(settings, settingsPath);
            try {
                window.settings = settings;
                window.position = new Rect(10000, 10000, 700, 1200);
                SessionState.SetBool(UISettingsProvider.RootKey, true);
                window.Show();
                yield return UISettingsDrawProbe.EditorUpdate();
                Draw(window);
                Assert.That(window.controls.ContainsKey("Built-in view"), Is.True);
                AssertNoRootEditor(window);
                Assert.That(UIRootRules.Issues(settings).Any(issue => issue.Message.Contains("missing")), Is.False);

                settings.customRootView = UIRootRules.CreateVariant(folder + "/Root.prefab");
                EditorUtility.SetDirty(settings);
                AssetDatabase.SaveAssets();
                yield return UISettingsDrawProbe.EditorUpdate();
                Draw(window);
                Assert.That(window.controls.ContainsKey("Built-in view"), Is.False);
                AssertNoRootEditor(window);

                AssetDatabase.DeleteAsset(folder + "/Root.prefab");
                AssetDatabase.ImportAsset(settingsPath, ImportAssetOptions.ForceUpdate);
                yield return UISettingsDrawProbe.EditorUpdate();
                Draw(window);
                Assert.That(UIRootRules.Missing(settings), Is.True);
                Assert.That(window.controls.ContainsKey("Missing (GameObject)"), Is.True);
                Assert.That(window.controls.ContainsKey("Built-in view"), Is.False);
                AssertNoRootEditor(window);
                Assert.That(UIRootRules.Issues(settings).Any(issue => issue.Blocking && issue.Message.Contains("assigned root prefab is missing")), Is.True);
            } finally { window.Close(); }

            static void Draw(UISettingsDrawProbe window) {
                window.Draw();
                Assert.That(window.failure, Is.Null);
            }

            // The root is edited in Prefab Mode: the page has no tree, no embedded inspector and no Open Prefab button.
            static void AssertNoRootEditor(UISettingsDrawProbe window) {
                Assert.That(window.controls.Keys.Any(label => label.StartsWith("Root tree: ") || label.StartsWith("Root inspector: ") || label is "Open Prefab"), Is.False);
            }
        }

        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator InputDrawerAndSectionRepeatedlyOpenAndCloseByMouse() {
            RiseOn.UI.Tests.UITestLane.RequireGraphics();
            var window = ScriptableObject.CreateInstance<UISettingsDrawProbe>();
            try {
                window.settings = settings;
                window.position = new Rect(10000, 10000, 340, 1000);
                SessionState.SetBool(UISettingsProvider.RootKey, false);
                SessionState.SetBool(UISettingsProvider.ElementsKey, false);
                SessionState.SetBool(UISettingsProvider.GroupsKey, false);
                SessionState.SetBool("RiseOn.UI.Input", true);
                window.Show();
                for (var i = 0; i < 4; i++) {
                    var timer = System.Diagnostics.Stopwatch.StartNew();
                    var before = window.drawCount;
                    var open = i % 2 is 0;
                    Draw(window);
                    Assert.That(window.controls.ContainsKey("Back"), Is.EqualTo(open), "Back must follow the Input section, including after reopening.");
                    if (open) Assert.That(window.controls["Back"].Rect.height, Is.GreaterThan(EditorGUIUtility.singleLineHeight), "The native InputAction drawer must reserve its binding tree, not an empty field.");
                    window.Click("Input", static rect => new Vector2(rect.x + 35, rect.center.y));
                    Assert.That(SessionState.GetBool("RiseOn.UI.Input", false), Is.EqualTo(!open));
                    TestContext.WriteLine($"Input drawer cycle {i}: draws={window.drawCount - before}; wall={timer.Elapsed.TotalSeconds:F3} s (information only)");
                }
            } finally { window.Close(); SessionState.SetBool(UISettingsProvider.RootKey, true); }

            yield break;

            static void Draw(UISettingsDrawProbe window) {
                window.Draw();
                Assert.That(window.failure, Is.Null);
            }
        }

        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator InvalidAuthoringKeepsRevertAndHidesApplyAndRefactor() {
            RiseOn.UI.Tests.UITestLane.RequireGraphics();
            var oldFile = File.Exists(UIGroupsFile.Path) ? File.ReadAllBytes(UIGroupsFile.Path) : null;
            var window = ScriptableObject.CreateInstance<UISettingsDrawProbe>();
            var shown = false;
            try {
                settings.groups.Add(new UISettings.Group { number = 91, name = "Menu" });
                UIGroupsFile.Apply(settings);
                settings.groups[0].name = "Bad Name";
                Assert.That(UIGroupsFile.IsPending(settings), Is.True);
                Assert.That(UIGroupsFile.RevertProblem(), Is.Null);
                Assert.Throws<InvalidOperationException>(() => UIGroupsFile.Apply(settings));
                Assert.Throws<InvalidOperationException>(() => UIGroupsFile.Refactor(settings, null, UIGroupsFile.Revision(settings)));
                window.settings = settings;
                window.position = new Rect(10000, 10000, 700, 1200);
                window.Show();
                shown = true;
                yield return UISettingsDrawProbe.EditorUpdate();
                window.Draw();
                Assert.That(window.failure, Is.Null);
                Assert.That(window.controls.ContainsKey("Revert"), Is.True);
                Assert.That(window.controls.ContainsKey("Apply"), Is.False);
                Assert.That(window.controls.ContainsKey("Preview renames"), Is.False);
                Assert.That(window.controls.ContainsKey("Refactor"), Is.False);
                UIGroupsFile.Revert(settings);
                Assert.That(settings.groups.Single().name, Is.EqualTo("Menu"));
                Assert.That(UIGroupsFile.IsCurrent(settings), Is.True);
            } finally {
                try { if (shown) window.Close(); else Object.DestroyImmediate(window); } finally {
                    RestorePublicationFiles(new[] { new KeyValuePair<string, byte[]>(UIGroupsFile.Path, oldFile) });
                }
            }
        }

        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator GroupCountsUseSingularAndPluralOnTheDrawnPage() {
            RiseOn.UI.Tests.UITestLane.RequireGraphics();
            var window = ScriptableObject.CreateInstance<UISettingsDrawProbe>();
            try {
                settings.catalog.Add(new UISettings.Element { guid = guid, typeName = typeof(StubPopup).FullName, assemblyName = typeof(StubPopup).Assembly.GetName().Name });
                for (var count = 0; count <= 2; count++) settings.groups.Add(new UISettings.Group { number = count + 1, name = "Count" + count, elementGuids = Enumerable.Repeat(guid, count).ToList() });
                SessionState.SetBool(UISettingsProvider.RootKey, false);
                SessionState.SetBool(UISettingsProvider.GroupsKey, true);
                window.settings = settings;
                window.position = new Rect(10000, 10000, 700, 1200);
                window.Show();
                window.Draw();
                Assert.That(window.failure, Is.Null);
                foreach (var label in new[] { "0 elements", "1 element", "2 elements" }) Assert.That(window.controls.ContainsKey(label), Is.True, label);
                Assert.That(window.controls.ContainsKey("1 elements"), Is.False);
            } finally { window.Close(); SessionState.SetBool(UISettingsProvider.RootKey, true); }
            yield break;
        }

        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator EmptyPageDoesNotCreateCatalogOrResourceAssets() {
            RiseOn.UI.Tests.UITestLane.RequireGraphics();
            var before = AssetDatabase.FindAssets("t:UISettings t:AddressableAssetSettings").OrderBy(value => value).ToArray();
            var window = ScriptableObject.CreateInstance<UISettingsDrawProbe>();
            try {
                window.empty = true;
                window.position = new Rect(10000, 10000, 320, 700);
                window.Show();
                yield return UISettingsDrawProbe.EditorUpdate();
                window.Draw();
                Assert.That(window.failure, Is.Null);
                Assert.That(window.drawCount, Is.GreaterThan(0));
                Assert.That(AssetDatabase.FindAssets("t:UISettings t:AddressableAssetSettings").OrderBy(value => value), Is.EqualTo(before));
            } finally { window.Close(); }
        }

        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator SettingsProviderDrawsThroughAnEditorWindow() {
            RiseOn.UI.Tests.UITestLane.RequireGraphics();
            var window = ScriptableObject.CreateInstance<UISettingsDrawProbe>();
            try {
                window.settings = settings;
                window.position = new Rect(10000, 10000, 700, 900);
                window.Show();
                yield return UISettingsDrawProbe.EditorUpdate();
                window.Repaint();
                yield return UISettingsDrawProbe.EditorUpdate();
                window.Draw();
                Assert.That(window.failure, Is.Null);
                Assert.That(window.drawCount, Is.GreaterThan(0), "Batchmode did not dispatch the IMGUI draw.");
                UICatalogEditor.Add(settings, guid);
                settings.groups.Add(new UISettings.Group { number = 92, name = "Gameplay", elementGuids = new List<string> { guid } });
                window.position = new Rect(10000, 10000, 340, 900);
                window.Repaint();
                yield return UISettingsDrawProbe.EditorUpdate();
                window.Draw();
                Assert.That(window.failure, Is.Null, "The populated narrow page must draw without exceptions.");
            } finally { window.Close(); }
        }

        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator OpeningAndDrawingNamedOrLegacyInputNeverChangesAssetBytes() {
            RiseOn.UI.Tests.UITestLane.RequireGraphics();
            Assert.That(settings.backAction.name, Is.EqualTo("Back"));
            UICatalogEditor.Add(settings, guid);
            settings.catalog[0].typeName = "Stale.Type";
            settings.groups.Add(new UISettings.Group { number = 71, name = "Bad Name" });
            UIAddressables.Settings.FindAssetEntry(guid, true).address = "external-address";
            var group = UIAddressables.OwnedGroup(settings);
            var schema = group.GetSchema<BundledAssetGroupSchema>();
            schema.IncludeInBuild = false;
            var path = folder + "/UISettings.asset";
            AssetDatabase.CreateAsset(settings, path);
            EditorUtility.SetDirty(group);
            EditorUtility.SetDirty(schema);
            var inputOpen = SessionState.GetBool("RiseOn.UI.Input", true);
            SessionState.SetBool("RiseOn.UI.Input", true);
            try {
                foreach (var legacy in new[] { false, true }) {
                    if (legacy) {
                        settings.backAction.Dispose();
                        settings.backAction = new InputAction(type: InputActionType.Button, binding: "*/{Back}");
                        EditorUtility.SetDirty(settings);
                    }
                    AssetDatabase.SaveAssets();
                    var before = JsonUtility.ToJson(settings);
                    var paths = new[] { path, AssetDatabase.GetAssetPath(group), AssetDatabase.GetAssetPath(schema), AssetDatabase.GetAssetPath(UIAddressables.Settings) };
                    var bytes = paths.ToDictionary(value => value, File.ReadAllBytes);
                    var provider = UISettingsProvider.Create();
                    var window = ScriptableObject.CreateInstance<UISettingsDrawProbe>();
                    try {
                        provider.OnActivate("", null);
                        window.settings = settings;
                        window.Show();
                        for (var i = 0; i < 3; i++) {
                            yield return UISettingsDrawProbe.EditorUpdate();
                            window.Draw();
                        }
                        Assert.That(window.failure, Is.Null);
                        Assert.That(window.drawCount, Is.GreaterThan(0));
                        provider.OnDeactivate();
                        Assert.That(JsonUtility.ToJson(settings), Is.EqualTo(before));
                        Assert.That(EditorUtility.IsDirty(settings), Is.False);
                        AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                        UISettingsValidation.Refresh();
                        Assert.Throws<BuildFailedException>(() => UIBuildCheck.Validate(settings, BuildTarget.StandaloneWindows64));
                        Assert.That(JsonUtility.ToJson(settings), Is.EqualTo(before));
                        foreach (var pair in bytes) Assert.That(File.ReadAllBytes(pair.Key), Is.EqualTo(pair.Value), pair.Key);
                        Assert.That(UISettingsProvider.Issues(settings).Any(issue => issue.FixLabel is "Name Back action"), Is.EqualTo(legacy));
                    } finally { window.Close(); }
                }
                Undo.ClearAll();
                UISettingsProvider.Issues(settings).Single(issue => issue.FixLabel is "Name Back action").Fix();
                Assert.That(settings.backAction.name, Is.EqualTo("Back"));
                Assert.That(settings.backAction.bindings.Single().action, Is.EqualTo("Back"));
                Assert.That(settings.backAction.bindings.Single().path, Is.EqualTo("*/{Back}"));
                Undo.FlushUndoRecordObjects();
                Undo.PerformUndo();
                Assert.That(settings.backAction.name, Is.Null.Or.Empty);
                Undo.PerformRedo();
                Assert.That(settings.backAction.name, Is.EqualTo("Back"));
            } finally { SessionState.SetBool("RiseOn.UI.Input", inputOpen); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase("CửaHàng")]
        [TestCase("商店")]
        [TestCase("A\u0301")]
        [TestCase("_Menu2")]
        [TestCase("record")]
        public void UnicodeAndContextualGroupNamesAreAccepted(string name) {
            settings.groups.Add(new UISettings.Group { number = 91, name = name });
            Assert.That(UIGroupNames.Valid(name), Is.True);
            Assert.That(UIGroupsFile.Issues(settings), Is.Empty);
        }

        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator FirstGroupUndoRedoNeedsSaveProjectAfterPageCloses([ValueSource(nameof(schemaKinds))] bool persistent, [ValueSource(nameof(schemaKinds))] bool registerCatalog) {
            RiseOn.UI.Tests.UITestLane.RequireGraphics();
            UIAddressables.Settings.RemoveGroup(UIAddressables.OwnedGroup(settings));
            settings.resourceGroupGuid = null;
            var settingsPath = folder + "/UISettings.asset";
            if (persistent) AssetDatabase.CreateAsset(settings, settingsPath);
            var configurationPath = AssetDatabase.GetAssetPath(UIAddressables.Settings);
            // Establish the fixture before the action. Undo/Redo writes only through Save Project.
            AssetDatabase.SaveAssetIfDirty(UIAddressables.Settings);
            var before = persistent ? File.ReadAllBytes(settingsPath) : null;
            Undo.FlushUndoRecordObjects();
            Undo.ClearAll();
            var provider = UISettingsProvider.Create();
            var window = ScriptableObject.CreateInstance<UISettingsDrawProbe>();
            window.settings = settings;
            window.position = new Rect(10000, 10000, 700, 900);
            window.Show();
            try {
                yield return UISettingsDrawProbe.EditorUpdate();
                window.Draw();
                Assert.That(window.failure, Is.Null);
                Assert.That(window.drawCount, Is.GreaterThan(0));
                Undo.FlushUndoRecordObjects();
                Undo.ClearAll();
                if (registerCatalog) UICatalogEditor.Add(settings, guid);
                else UIAddressables.EnsureGroup(settings);
                Undo.FlushUndoRecordObjects();
            } finally {
                provider.OnDeactivate();
                window.Close();
            }
            yield return UISettingsDrawProbe.EditorUpdate();
            yield return UISettingsDrawProbe.EditorUpdate();
            var owner = settings.resourceGroupGuid;
            Assert.That(owner, Is.Not.Null.And.Not.Empty);
            Assert.That(UIAddressables.Settings.groups.Count(group => group != null && group.Guid == owner), Is.EqualTo(1));
            var created = UIAddressables.OwnedGroup(settings);
            var groupPath = AssetDatabase.GetAssetPath(created);
            var groupBytes = File.ReadAllBytes(groupPath);
            var schemaBytes = created.Schemas.ToDictionary(schema => AssetDatabase.GetAssetPath(schema), schema => File.ReadAllBytes(AssetDatabase.GetAssetPath(schema)));
            var schemaGuids = schemaBytes.Keys.ToDictionary(path => path, path => AssetDatabase.AssetPathToGUID(path));
            var edited = persistent ? File.ReadAllBytes(settingsPath) : null;
            if (persistent) Assert.That(edited, Is.Not.EqualTo(before));
            Undo.PerformUndo();
            yield return UISettingsDrawProbe.EditorUpdate();
            yield return UISettingsDrawProbe.EditorUpdate();
            Assert.That(settings.catalog, Is.Empty);
            Assert.That(settings.resourceGroupGuid, Is.Null.Or.Empty);
            Assert.That(UIAddressables.OwnedGroup(settings), Is.Null);
            Assert.That(UIAddressables.Settings.groups.Any(group => group != null && group.Guid == owner), Is.False);
            Assert.That(UIAddressables.Settings.FindAssetEntry(guid, true), Is.Null);
            Assert.That(EditorUtility.IsDirty(UIAddressables.Settings), Is.True);
            if (persistent) {
                Assert.That(EditorUtility.IsDirty(settings), Is.True);
                Assert.That(File.ReadAllBytes(settingsPath), Is.EqualTo(edited), "Undo is in memory until Save Project.");
            }
            // Native Undo destroys the in-memory creation. Unity removes/recreates serialized objects on Save Project.
            Assert.That(created == null, Is.True);
            Assert.That(File.ReadAllBytes(groupPath), Is.EqualTo(groupBytes));
            AssetDatabase.SaveAssets();
            if (persistent) {
                Assert.That(File.ReadAllBytes(settingsPath), Is.EqualTo(before));
                AssetDatabase.ImportAsset(settingsPath, ImportAssetOptions.ForceUpdate);
                Assert.That(AssetDatabase.LoadAssetAtPath<UISettings>(settingsPath).resourceGroupGuid, Is.Null.Or.Empty);
                Assert.That(File.ReadAllBytes(settingsPath), Is.EqualTo(before));
            }
            AssetDatabase.ImportAsset(configurationPath, ImportAssetOptions.ForceUpdate);
            Assert.That(UIAddressables.Settings.groups.Any(group => group != null && group.Guid == owner), Is.False);
            Undo.PerformRedo();
            yield return UISettingsDrawProbe.EditorUpdate();
            yield return UISettingsDrawProbe.EditorUpdate();
            Assert.That(settings.catalog.Count, Is.EqualTo(registerCatalog ? 1 : 0));
            if (registerCatalog) Assert.That(settings.catalog.Single().guid, Is.EqualTo(guid));
            Assert.That(settings.resourceGroupGuid, Is.EqualTo(owner));
            var restored = UIAddressables.OwnedGroup(settings);
            Assert.That(restored, Is.Not.Null);
            Assert.That(UIAddressables.Settings.groups.Count(group => group == restored), Is.EqualTo(1));
            Assert.That(restored.GetSchema<BundledAssetGroupSchema>(), Is.Not.Null);
            Assert.That(restored.GetSchema<ContentUpdateGroupSchema>(), Is.Not.Null);
            if (registerCatalog) Assert.That(UIAddressables.Settings.FindAssetEntry(guid, true).parentGroup, Is.SameAs(restored));
            Assert.That(UIAddressables.Issues(settings), Is.Empty);
            Assert.That(EditorUtility.IsDirty(UIAddressables.Settings), Is.True);
            Assert.That(EditorUtility.IsDirty(restored), Is.True, "Resurrected group must be dirty for Save Project.");
            foreach (var schema in restored.Schemas) Assert.That(EditorUtility.IsDirty(schema), Is.True, "Resurrected schema must be dirty for Save Project.");
            if (persistent) Assert.That(EditorUtility.IsDirty(settings), Is.True);
            UIRootSaveProbe.assetWrites.Clear();
            foreach (var path in schemaBytes.Keys.Append(groupPath)) UIRootSaveProbe.assetWrites.Add(path, 0);
            AssetDatabase.SaveAssets();
            foreach (var path in schemaBytes.Keys.Append(groupPath)) {
                Assert.That(UIRootSaveProbe.assetWrites[path], Is.GreaterThan(0), "Save Project must write the resurrected asset itself: " + path);
                TestContext.WriteLine($"Save Project wrote {path}: {UIRootSaveProbe.assetWrites[path]} native save callback(s).");
            }
            Assert.That(File.ReadAllBytes(groupPath), Is.EqualTo(groupBytes));
            foreach (var pair in schemaBytes) {
                Assert.That(File.Exists(pair.Key), Is.True, "Save Project must recreate every schema file after Redo.");
                Assert.That(File.ReadAllBytes(pair.Key), Is.EqualTo(pair.Value));
                Assert.That(AssetDatabase.AssetPathToGUID(pair.Key), Is.EqualTo(schemaGuids[pair.Key]));
                AssetDatabase.ImportAsset(pair.Key, ImportAssetOptions.ForceUpdate);
                Assert.That(AssetDatabase.LoadAssetAtPath<AddressableAssetGroupSchema>(pair.Key).Group.Guid, Is.EqualTo(owner));
            }
            AssetDatabase.ImportAsset(groupPath, ImportAssetOptions.ForceUpdate);
            var importedGroup = AssetDatabase.LoadAssetAtPath<AddressableAssetGroup>(groupPath);
            Assert.That(importedGroup.Guid, Is.EqualTo(owner));
            Assert.That(importedGroup.Schemas.Count, Is.EqualTo(2));
            if (registerCatalog) Assert.That(importedGroup.entries.Single().address, Is.EqualTo(guid));
            if (persistent) {
                Assert.That(File.ReadAllBytes(settingsPath), Is.EqualTo(edited));
                AssetDatabase.ImportAsset(settingsPath, ImportAssetOptions.ForceUpdate);
                var reloaded = AssetDatabase.LoadAssetAtPath<UISettings>(settingsPath);
                Assert.That(reloaded.resourceGroupGuid, Is.EqualTo(owner));
                Assert.That(reloaded.catalog.Count, Is.EqualTo(registerCatalog ? 1 : 0));
                Assert.That(File.ReadAllBytes(settingsPath), Is.EqualTo(edited));
            }
            AssetDatabase.ImportAsset(configurationPath, ImportAssetOptions.ForceUpdate);
            var reimported = AssetDatabase.LoadAssetAtPath<AddressableAssetSettings>(configurationPath);
            Assert.That(reimported.groups.Count(group => group != null && group.Guid == owner), Is.EqualTo(1));
            Assert.That(reimported.groups.Select(group => group.Guid).Distinct().Count(), Is.EqualTo(reimported.groups.Count));
        }

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator ClosedPageSettingsIssueUndoRedoNeedsSaveProject([ValueSource(nameof(schemaKinds))] bool assignNumbers) {
            return SettingsIssueUndoRedoUsesPageLifetimeOnFreshSettings(assignNumbers, false);
        }

        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator OpenPageSettingsIssueUndoRedoSavesOnNextDraw([ValueSource(nameof(schemaKinds))] bool assignNumbers) {
            RiseOn.UI.Tests.UITestLane.RequireGraphics();
            return SettingsIssueUndoRedoUsesPageLifetimeOnFreshSettings(assignNumbers, true);
        }

        private IEnumerator SettingsIssueUndoRedoUsesPageLifetimeOnFreshSettings(bool assignNumbers, bool pageOpen) {
            // This asset has never passed through RepairAll, the page, or another pack edit.
            settings.backAction.Dispose();
            Object.DestroyImmediate(settings);
            settings = ScriptableObject.CreateInstance<UISettings>();
            if (assignNumbers) settings.groups.Add(new UISettings.Group { name = "NeedsNumber" });
            else {
                settings.backAction.Dispose();
                settings.backAction = new InputAction(type: InputActionType.Button, binding: "*/{Back}");
            }
            var path = folder + "/IssueSettings.asset";
            AssetDatabase.CreateAsset(settings, path);
            var before = File.ReadAllBytes(path);
            Undo.FlushUndoRecordObjects();
            Undo.ClearAll();
            if (assignNumbers) UIGroupsFile.Issues(settings).Single(issue => issue.FixLabel is "Assign numbers").Fix();
            else UISettingsProvider.Issues(settings).Single(issue => issue.FixLabel is "Name Back action").Fix();
            Undo.FlushUndoRecordObjects();
            yield return UISettingsDrawProbe.EditorUpdate();
            yield return UISettingsDrawProbe.EditorUpdate();
            var edited = File.ReadAllBytes(path);
            Assert.That(edited, Is.Not.EqualTo(before));
            Undo.PerformUndo();
            yield return UISettingsDrawProbe.EditorUpdate();
            yield return UISettingsDrawProbe.EditorUpdate();
            if (assignNumbers) Assert.That(settings.groups.Single().number, Is.Zero);
            else Assert.That(settings.backAction.name, Is.Null.Or.Empty);
            Assert.That(EditorUtility.IsDirty(settings), Is.True);
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(edited));
            if (pageOpen) yield return SaveByDrawing(settings);
            else AssetDatabase.SaveAssets();
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var undone = AssetDatabase.LoadAssetAtPath<UISettings>(path);
            if (assignNumbers) Assert.That(undone.groups.Single().number, Is.Zero);
            else Assert.That(undone.backAction.name, Is.Null.Or.Empty);
            Undo.PerformRedo();
            yield return UISettingsDrawProbe.EditorUpdate();
            yield return UISettingsDrawProbe.EditorUpdate();
            if (assignNumbers) Assert.That(settings.groups.Single().number, Is.GreaterThan(0));
            else Assert.That(settings.backAction.name, Is.EqualTo("Back"));
            Assert.That(EditorUtility.IsDirty(settings), Is.True);
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
            if (pageOpen) yield return SaveByDrawing(settings);
            else AssetDatabase.SaveAssets();
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(edited));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var redone = AssetDatabase.LoadAssetAtPath<UISettings>(path);
            if (assignNumbers) Assert.That(redone.groups.Single().number, Is.GreaterThan(0));
            else Assert.That(redone.backAction.name, Is.EqualTo("Back"));

            static IEnumerator SaveByDrawing(UISettings settings) {
                var page = ScriptableObject.CreateInstance<UISettingsDrawProbe>();
                page.settings = settings;
                page.position = new Rect(10000, 10000, 1000, 1800);
                page.Show();
                try {
                    page.Draw();
                    Assert.That(page.failure, Is.Null);
                    yield return UISettingsDrawProbe.EditorUpdate();
                    yield return UISettingsDrawProbe.EditorUpdate();
                    Assert.That(EditorUtility.IsDirty(settings), Is.False);
                } finally { page.Close(); UISettingsProvider.ReleasePreview(); }
            }
        }

        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator OpenPageUndoRedoSavesCurrentDisplayedAssetsThroughDeferredSave() {
            RiseOn.UI.Tests.UITestLane.RequireGraphics();
            AssetDatabase.CreateAsset(settings, folder + "/OpenPage.asset");
            UICatalogEditor.Add(settings, guid);
            var config = UIAddressables.Settings;
            var remoteBefore = config.BuildRemoteCatalog;
            var group = UIAddressables.OwnedGroup(settings);
            var bundle = group.GetSchema<BundledAssetGroupSchema>();
            var update = group.GetSchema<ContentUpdateGroupSchema>();
            var watched = group.Schemas.Cast<Object>().Append(group).Append(config).Append(settings).ToArray();
            foreach (var asset in watched) AssetDatabase.SaveAssetIfDirty(asset);
            yield return UISettingsDrawProbe.EditorUpdate();
            foreach (var asset in watched) AssetDatabase.SaveAssetIfDirty(asset);
            var paths = watched.Select(AssetDatabase.GetAssetPath).ToArray();
            var before = paths.ToDictionary(path => path, File.ReadAllBytes);
            Undo.ClearAll();
            Undo.RecordObjects(watched, "Edit current page assets");
            settings.groups.Add(new UISettings.Group { number = 8261, name = "OpenPage" });
            config.BuildRemoteCatalog = !config.BuildRemoteCatalog;
            group.entries.Single().address = "changed-address";
            group.IncludeInBuild = !group.IncludeInBuild;
            bundle.IncludeAddressInCatalog = !bundle.IncludeAddressInCatalog;
            update.StaticContent = !update.StaticContent;
            foreach (var asset in watched) EditorUtility.SetDirty(asset);
            Undo.FlushUndoRecordObjects();
            foreach (var asset in watched) RiseOn.Core.Editor.DeferredSave.Request(asset);
            yield return UISettingsDrawProbe.EditorUpdate();
            var edited = paths.ToDictionary(path => path, File.ReadAllBytes);
            foreach (var path in paths) Assert.That(edited[path], Is.Not.EqualTo(before[path]), path);
            var window = ScriptableObject.CreateInstance<UISettingsDrawProbe>();
            window.settings = settings;
            window.position = new Rect(10000, 10000, 1000, 1600);
            window.Show();
            try {
                yield return UISettingsDrawProbe.EditorUpdate();
                for (var redo = 0; redo < 2; redo++) {
                    EditorGUIUtility.editingTextField = true;
                    if (redo is 0) Undo.PerformUndo();
                    else Undo.PerformRedo();
                    foreach (var asset in watched) {
                        var path = AssetDatabase.GetAssetPath(asset);
                        var persisted = path == AssetDatabase.GetAssetPath(config)
                            ? File.ReadAllText(path).Contains("m_BuildRemoteCatalog: " + ((redo is 0 ? remoteBefore : !remoteBefore) ? "1" : "0"))
                            : File.ReadAllBytes(path).SequenceEqual(redo is 0 ? before[path] : edited[path]);
                        Assert.That(EditorUtility.IsDirty(asset) || persisted, Is.True, path + ": pending save or already persisted");
                    }
                    window.Draw();
                    Assert.That(window.failure, Is.Null);
                    // Addressables may normalize its hash/references while serializing; compare persisted values after the deferred write below.
                    EditorGUIUtility.editingTextField = false;
                    yield return UISettingsDrawProbe.EditorUpdate();
                    yield return UISettingsDrawProbe.EditorUpdate();
                    foreach (var asset in watched) Assert.That(EditorUtility.IsDirty(asset), Is.False, AssetDatabase.GetAssetPath(asset));
                    foreach (var path in paths) {
                        if (path == AssetDatabase.GetAssetPath(config)) {
                            Assert.That(File.ReadAllText(path), Does.Contain("m_BuildRemoteCatalog: " + ((redo is 0 ? remoteBefore : !remoteBefore) ? "1" : "0")));
                        } else Assert.That(File.ReadAllBytes(path), Is.EqualTo(redo is 0 ? before[path] : edited[path]), path);
                    }
                }
            } finally {
                EditorGUIUtility.editingTextField = false;
                window.Close();
                UISettingsProvider.ReleasePreview();
            }
        }

        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator OpenPageUnrelatedUndoKeepsAllDisplayedAssetBytes() {
            RiseOn.UI.Tests.UITestLane.RequireGraphics();
            AssetDatabase.CreateAsset(settings, folder + "/OpenUnrelated.asset");
            UICatalogEditor.Add(settings, guid);
            var group = UIAddressables.OwnedGroup(settings);
            var watched = group.Schemas.Cast<Object>().Append(group).Append(UIAddressables.Settings).Append(settings).ToArray();
            foreach (var asset in watched) AssetDatabase.SaveAssetIfDirty(asset);
            var bytes = watched.Select(AssetDatabase.GetAssetPath).ToDictionary(path => path, File.ReadAllBytes);
            var other = ScriptableObject.CreateInstance<UISettings>();
            var otherPath = folder + "/Unrelated.asset";
            AssetDatabase.CreateAsset(other, otherPath);
            bytes.Add(otherPath, File.ReadAllBytes(otherPath));
            other.backAction.Rename("PendingExternal");
            EditorUtility.SetDirty(other);
            var window = ScriptableObject.CreateInstance<UISettingsDrawProbe>();
            window.settings = settings;
            window.position = new Rect(10000, 10000, 1000, 1600);
            window.Show();
            try {
                yield return UISettingsDrawProbe.EditorUpdate();
                Undo.ClearAll();
                Undo.RecordObject(other, "Unrelated object");
                other.resourceGroupGuid = "other";
                Undo.FlushUndoRecordObjects();
                for (var redo = 0; redo < 2; redo++) {
                    if (redo is 0) Undo.PerformUndo();
                    else Undo.PerformRedo();
                    window.Draw();
                    yield return UISettingsDrawProbe.EditorUpdate();
                    yield return UISettingsDrawProbe.EditorUpdate();
                    Assert.That(window.failure, Is.Null);
                    foreach (var pair in bytes) Assert.That(File.ReadAllBytes(pair.Key), Is.EqualTo(pair.Value), pair.Key);
                }
                TestContext.WriteLine("Addressables.ResetHashes may dirty/save config on unrelated Undo; its serialized bytes stay identical.");
            } finally {
                window.Close();
                UISettingsProvider.ReleasePreview();
                other.backAction.Dispose();
                AssetDatabase.DeleteAsset(otherPath);
            }
        }

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator UnrelatedUndoNeverSavesPreviouslyEditedPackAssets() {
            AssetDatabase.CreateAsset(settings, folder + "/PreviouslyEdited.asset");
            UICatalogEditor.Add(settings, guid);
            Undo.FlushUndoRecordObjects();
            AssetDatabase.SaveAssets();
            Undo.ClearAll();
            UISettingsProvider.ReleasePreview();
            var owned = UIAddressables.OwnedGroup(settings);
            var watched = owned.Schemas.Cast<Object>().Append(owned).Append(UIAddressables.Settings).Append(settings).ToArray();
            var files = watched.ToDictionary(asset => AssetDatabase.GetAssetPath(asset), asset => File.ReadAllBytes(AssetDatabase.GetAssetPath(asset)));
            Assert.That(watched.All(asset => !EditorUtility.IsDirty(asset)), Is.True);
            // Another editor owns this unsaved edit. Undoing a separate object must leave it pending.
            settings.groups.Add(new UISettings.Group { name = "PendingExternalEdit", number = 8123 });
            EditorUtility.SetDirty(settings);
            var other = ScriptableObject.CreateInstance<UISettings>();
            try {
                Undo.IncrementCurrentGroup();
                Undo.RecordObject(other, "Unrelated edit");
                other.resourceGroupGuid = "other";
                Undo.FlushUndoRecordObjects();
                Undo.PerformUndo();
                yield return UISettingsDrawProbe.EditorUpdate();
                yield return UISettingsDrawProbe.EditorUpdate();
                Assert.That(other.resourceGroupGuid, Is.Null.Or.Empty);
                foreach (var pair in files) Assert.That(File.ReadAllBytes(pair.Key), Is.EqualTo(pair.Value), pair.Key);
                Assert.That(EditorUtility.IsDirty(settings), Is.True, "The other editor's pending edit must remain unsaved.");
                // Addressables.ResetHashes itself dirties its configuration on every native Undo.
                Assert.That(EditorUtility.IsDirty(UIAddressables.Settings), Is.True);
                foreach (var asset in watched.Where(asset => asset != settings && asset != UIAddressables.Settings)) Assert.That(EditorUtility.IsDirty(asset), Is.False);
                Undo.PerformRedo();
                yield return UISettingsDrawProbe.EditorUpdate();
                yield return UISettingsDrawProbe.EditorUpdate();
                foreach (var pair in files) Assert.That(File.ReadAllBytes(pair.Key), Is.EqualTo(pair.Value), pair.Key);
                Assert.That(EditorUtility.IsDirty(settings), Is.True);
            } finally { Object.DestroyImmediate(other); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void CreatingAGroupNeverOverwritesUnreferencedGroupOrSchemaFiles() {
            var orphan = UIAddressables.OwnedGroup(settings);
            var identity = orphan.GetEntityId();
            var files = orphan.Schemas.Select(AssetDatabase.GetAssetPath).Append(AssetDatabase.GetAssetPath(orphan)).ToDictionary(path => path, File.ReadAllBytes);
            var meta = files.Keys.ToDictionary(path => path + ".meta", path => File.ReadAllBytes(path + ".meta"));
            UIAddressables.Settings.groups.Remove(orphan);
            EditorUtility.SetDirty(UIAddressables.Settings);
            AssetDatabase.SaveAssets();
            Undo.ClearAll();
            Undo.IncrementCurrentGroup();
            var undo = Undo.GetCurrentGroup();
            UIAddressables.RepairAll(settings);
            Undo.FlushUndoRecordObjects();
            Undo.CollapseUndoOperations(undo);
            var created = UIAddressables.OwnedGroup(settings);
            Assert.That(created, Is.Not.SameAs(orphan));
            Assert.That(created.Name, Is.Not.EqualTo(orphan.Name));
            foreach (var action in new Action[] { Undo.PerformUndo, Undo.PerformRedo }) {
                action();
                AssetDatabase.SaveAssets();
                Assert.That(orphan != null && orphan.GetEntityId() == identity, Is.True);
                foreach (var pair in files) Assert.That(File.ReadAllBytes(pair.Key), Is.EqualTo(pair.Value), pair.Key);
                foreach (var pair in meta) Assert.That(File.ReadAllBytes(pair.Key), Is.EqualTo(pair.Value), pair.Key);
            }
        }

        private static readonly bool[] schemaKinds = { true, false };

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator RepairRelinkedSchemaUndoRedoPreservesIdentityAndBytes([ValueSource(nameof(schemaKinds))] bool bundled) {
            var group = UIAddressables.OwnedGroup(settings);
            var schema = bundled ? (AddressableAssetGroupSchema)group.GetSchema<BundledAssetGroupSchema>() : group.GetSchema<ContentUpdateGroupSchema>();
            if (bundled) group.IncludeInBuild = false;
            // Relinking must restore the schema's serialized owner, including content-update schemas.
            using var owner = new SerializedObject(schema);
            using var propertyHandle4 = owner.FindProperty("m_Group");
            propertyHandle4.objectReferenceValue = null;
            owner.ApplyModifiedPropertiesWithoutUndo();
            EditorUtility.SetDirty(schema);
            AssetDatabase.SaveAssets();
            var path = AssetDatabase.GetAssetPath(schema);
            var id = schema.GetEntityId();
            var assetGuid = AssetDatabase.AssetPathToGUID(path);
            var before = File.ReadAllBytes(path);
            var meta = File.ReadAllBytes(path + ".meta");
            group.Schemas.Remove(schema);
            EditorUtility.SetDirty(group);
            AssetDatabase.SaveAssets();
            var groupPath = AssetDatabase.GetAssetPath(group);
            var detached = File.ReadAllBytes(groupPath);
            Undo.ClearAll();
            LogAssert.Expect(LogType.Warning, new System.Text.RegularExpressions.Regex("Schema asset already exists at path .*" + System.Text.RegularExpressions.Regex.Escape(Path.GetFileName(path)) + ", relinking."));
            UIAddressables.RepairAll(settings);
            Undo.FlushUndoRecordObjects();
            yield return UISettingsDrawProbe.EditorUpdate();
            var repaired = File.ReadAllBytes(path);
            Assert.That(group.Schemas.Contains(schema), Is.True);
            Assert.That(schema.GetEntityId(), Is.EqualTo(id));
            var attached = File.ReadAllBytes(groupPath);
            Undo.PerformUndo();
            yield return UISettingsDrawProbe.EditorUpdate();
            yield return UISettingsDrawProbe.EditorUpdate();
            Assert.That(schema != null, Is.True, "Undo must not destroy a preexisting schema.");
            Assert.That(group.Schemas.Contains(schema), Is.False);
            Assert.That(schema.Group, Is.Null);
            Assert.That(AssetDatabase.LoadAssetAtPath<AddressableAssetGroupSchema>(path), Is.SameAs(schema));
            if (bundled) Assert.That(group.IncludeInBuild, Is.False);
            Assert.That(EditorUtility.IsDirty(schema), Is.True);
            Assert.That(EditorUtility.IsDirty(group), Is.True);
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(repaired));
            Assert.That(File.ReadAllBytes(groupPath), Is.EqualTo(attached));
            AssetDatabase.SaveAssets();
            Assert.That(File.ReadAllBytes(groupPath), Is.EqualTo(detached));
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
            Assert.That(File.ReadAllBytes(path + ".meta"), Is.EqualTo(meta));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
            if (bundled) Assert.That(group.IncludeInBuild, Is.False);
            Undo.PerformRedo();
            yield return UISettingsDrawProbe.EditorUpdate();
            yield return UISettingsDrawProbe.EditorUpdate();
            Assert.That(group.Schemas.Contains(schema), Is.True);
            Assert.That(schema.GetEntityId(), Is.EqualTo(id));
            Assert.That(EditorUtility.IsDirty(schema), Is.True);
            Assert.That(EditorUtility.IsDirty(group), Is.True);
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(before));
            AssetDatabase.SaveAssets();
            Assert.That(File.ReadAllBytes(groupPath), Is.EqualTo(attached));
            AssetDatabase.ImportAsset(groupPath, ImportAssetOptions.ForceUpdate);
            Assert.That(AssetDatabase.LoadAssetAtPath<AddressableAssetGroup>(groupPath).Schemas.Contains(schema), Is.True);
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(repaired));
            Assert.That(AssetDatabase.AssetPathToGUID(path), Is.EqualTo(assetGuid));
            Assert.That(File.ReadAllBytes(path + ".meta"), Is.EqualTo(meta));
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            Assert.That(File.ReadAllBytes(path), Is.EqualTo(repaired));
            Assert.That(UIAddressables.Issues(settings), Is.Empty);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void InactiveLayersAndAncestorsBlockBuild() {
            var root = Object.Instantiate(UIRootRules.PackPrefab);
            try {
                settings.customRootView = root;
                var panel = root.GetComponent<UIRoot>().panel;
                foreach (var inactive in new[] { panel.gameObject, panel.transform.parent.gameObject, root }.Distinct()) {
                    inactive.SetActive(false);
                    Assert.That(UIRootRules.Issues(settings).Any(issue => issue.Blocking && issue.Message.Contains("inactive")), Is.True);
                    Assert.Throws<BuildFailedException>(() => UIBuildCheck.Validate(settings, BuildTarget.StandaloneWindows64));
                    inactive.SetActive(true);
                }
            } finally { Object.DestroyImmediate(root); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase(true)]
        [TestCase(false)]
        public void RepairMissingSchemaUndoRedoRestoresTheListAndObjectTogether(bool bundled) {
            var group = UIAddressables.OwnedGroup(settings);
            if (bundled) group.RemoveSchema<BundledAssetGroupSchema>();
            else group.RemoveSchema<ContentUpdateGroupSchema>();
            AssetDatabase.SaveAssets();
            Undo.FlushUndoRecordObjects();
            Undo.ClearAll();
            Undo.IncrementCurrentGroup();
            var undo = Undo.GetCurrentGroup();
            UIAddressables.RepairAll(settings);
            Undo.FlushUndoRecordObjects();
            Undo.CollapseUndoOperations(undo);
            Assert.That(group.Schemas.All(schema => schema != null), Is.True);
            Undo.PerformUndo();
            Assert.That(group.Schemas.All(schema => schema != null), Is.True, "Undo must remove the reference to the destroyed schema.");
            Assert.That(group.GetSchema<BundledAssetGroupSchema>() == null, Is.EqualTo(bundled));
            Assert.That(group.GetSchema<ContentUpdateGroupSchema>() == null, Is.EqualTo(!bundled));
            Assert.That(UIAddressables.Issues(settings).Any(issue => issue.Blocking), Is.True);
            Undo.PerformRedo();
            Assert.That(group.Schemas.All(schema => schema != null), Is.True);
            Assert.That(group.GetSchema<BundledAssetGroupSchema>(), Is.Not.Null);
            Assert.That(group.GetSchema<ContentUpdateGroupSchema>(), Is.Not.Null);
            Assert.That(UIAddressables.Issues(settings), Is.Empty);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void ImplicitGameFolderEntryIsNeverTakenByAddRepairOrRemove() {
            var game = UIAddressables.Settings.DefaultGroup;
            var entry = UIAddressables.Settings.CreateOrMoveEntry(AssetDatabase.AssetPathToGUID(folder), game);
            entry.address = "game-ui";
            entry.SetLabel("GameLabel", true, true);
            var implicitEntry = UIAddressables.Settings.FindAssetEntry(guid, includeImplicit: true);
            Assert.That(implicitEntry, Is.Not.Null);
            Assert.That(implicitEntry.IsSubAsset, Is.True);
            var address = implicitEntry.address;
            var labels = implicitEntry.labels.ToArray();
            UICatalogEditor.Add(settings, guid);
            UIAddressables.RepairAll(settings);
            Assert.That(game.entries, Does.Contain(entry));
            Assert.That(UIAddressables.OwnedGroup(settings).entries.Any(resource => resource.guid == guid), Is.False);
            Assert.That(UIAddressables.Issues(settings).Any(issue => issue.Blocking && issue.Message.Contains("game group") && issue.Message.Contains("folder/label")), Is.True);
            var after = UIAddressables.Settings.FindAssetEntry(guid, true);
            Assert.That(after.parentGroup, Is.SameAs(game));
            Assert.That(after.IsSubAsset, Is.True);
            Assert.That(after.address, Is.EqualTo(address));
            Assert.That(after.labels, Is.EquivalentTo(labels));
            UICatalogEditor.RemoveConfirmed(settings, 0);
            Assert.That(UIAddressables.Settings.FindAssetEntry(guid, true).IsSubAsset, Is.True);
            Assert.That(entry.address, Is.EqualTo("game-ui"));
            Assert.That(entry.labels, Does.Contain("GameLabel"));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void ColdImplicitGameFolderEntryIsNeverTakenByAdd() {
            var game = UIAddressables.Settings.DefaultGroup;
            var entry = UIAddressables.Settings.CreateOrMoveEntry(AssetDatabase.AssetPathToGUID(folder), game);
            entry.address = "game-cold-folder";
            entry.SetLabel("ColdGameLabel", true, true);
            // Any implicit lookup before Add would warm the shared cache and hide includeImplicit regressions.
            UICatalogEditor.Add(settings, guid);
            Assert.That(UIAddressables.OwnedGroup(settings).entries.Any(resource => resource.guid == guid), Is.False);
            var after = UIAddressables.Settings.FindAssetEntry(guid, includeImplicit: true);
            Assert.That(after.IsSubAsset, Is.True);
            Assert.That(after.parentGroup, Is.SameAs(game));
            Assert.That(after.address, Is.EqualTo("game-cold-folder/Panel.prefab"));
            Assert.That(after.labels, Does.Contain("ColdGameLabel"));
            Assert.That(entry.address, Is.EqualTo("game-cold-folder"));
            Assert.That(entry.labels, Does.Contain("ColdGameLabel"));
            Assert.That(game.entries.Single(), Is.SameAs(entry));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void RevertDoesNotRestoreRuntimeMembersRemovedWithAnElement() {
            var oldFile = File.Exists(UIGroupsFile.Path) ? File.ReadAllBytes(UIGroupsFile.Path) : null;
            Directory.CreateDirectory(Path.GetDirectoryName(UIGroupsFile.Path)!);
            try {
                UICatalogEditor.Add(settings, guid);
                settings.groups.Add(new UISettings.Group { number = 92, name = "Gameplay", elementGuids = new List<string> { guid } });
                File.WriteAllText(UIGroupsFile.Path, UIGroupsFile.Text(settings));
                UIGroupsFile.Apply(settings);
                UICatalogEditor.RemoveConfirmed(settings, 0);
                settings.groups[0].name = "Play";
                UIGroupsFile.Revert(settings);
                Assert.That(settings.groups[0].name, Is.EqualTo("Gameplay"));
                Assert.That(settings.groups[0].elementGuids, Is.Empty);
                Assert.That(settings.catalog, Is.Empty);
                Assert.That(UIAddressables.Settings.FindAssetEntry(guid, true), Is.Null);
                Assert.That(UIGroupsFile.Issues(settings).Any(issue => issue.Blocking && issue.Message.Contains(guid)), Is.False);
            } finally {
                RestorePublicationFiles(new[] { new KeyValuePair<string, byte[]>(UIGroupsFile.Path, oldFile) });
            }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase(false)]
        [TestCase(true)]
        public void RefactorRejectsNewCallerOutsideTheReviewedPlan(bool addedFile) {
            const string Member = nameof(GroupPreviewFixture.Original);
            var old = File.Exists(UIGroupsFile.Path) ? File.ReadAllBytes(UIGroupsFile.Path) : null;
            const int Number = (int)GroupPreviewFixture.Original;
            var first = folder + "/CallerA.cs";
            var second = folder + "/CallerB.cs";
            var caller = "internal static class CallerA { internal static RiseOn.UI.Editor.Tests.GroupPreviewFixture Value => RiseOn.UI.Editor.Tests.GroupPreviewFixture." + Member + "; }";
            Directory.CreateDirectory(Path.GetDirectoryName(UIGroupsFile.Path)!);
            try {
                File.WriteAllText(UIGroupsFile.Path, $"{Number} {Member}\n");
                settings.groups.Add(new UISettings.Group { number = Number, name = "ProbeRenamed" });
                File.WriteAllText(folder + "/RenameFixture.asmdef", "{\"name\":\"UIRenameFixture\",\"references\":[\"RiseOn.UI.Editor.Tests\"],\"includePlatforms\":[\"Editor\"],\"optionalUnityReferences\":[\"TestAssemblies\"]}");
                File.WriteAllText(first, caller);
                if (!addedFile) File.WriteAllText(second, "internal static class CallerB { }");
                AssetDatabase.Refresh();
                var revision = UIGroupsFile.Revision(settings);
                var plan = RiseOn.Core.Editor.CodeRename.Preview(typeof(GroupPreviewFixture), UIGroupsFile.Renames(settings));
                Assert.That(plan.Paths.Any(path => path.Replace('\\', '/').EndsWith(first)), Is.True, "The preview must contain an actual symbol-bound caller.");
                File.WriteAllText(second, caller.Replace("CallerA", "CallerB"));
                Assert.Throws<InvalidOperationException>(() => UIGroupsFile.Refactor(settings, plan, revision));
                Assert.That(File.ReadAllText(first), Is.EqualTo(caller), "Reject before writing any file in the old plan.");
            } finally {
                File.Delete(first);
                if (File.Exists(second)) File.Delete(second);
                RestorePublicationFiles(new[] { new KeyValuePair<string, byte[]>(UIGroupsFile.Path, old) });
            }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void RefactorRejectsAsmrefMovingCallerToGameEnumAssembly() {
            const string Member = nameof(GroupPreviewFixture.Original);
            const int Number = (int)GroupPreviewFixture.Original;
            var old = File.Exists(UIGroupsFile.Path) ? File.ReadAllBytes(UIGroupsFile.Path) : null;
            var first = folder + "/AssemblyA";
            var second = folder + "/AssemblyB";
            var callers = folder + "/Callers";
            Directory.CreateDirectory(first);
            Directory.CreateDirectory(second);
            Directory.CreateDirectory(callers);
            File.WriteAllText(first + "/AssemblyA.asmdef", "{\"name\":\"UIRenameAssemblyA\",\"references\":[\"RiseOn.UI.Editor.Tests\"],\"includePlatforms\":[\"Editor\"],\"optionalUnityReferences\":[\"TestAssemblies\"]}");
            File.WriteAllText(second + "/AssemblyB.asmdef", "{\"name\":\"UIRenameAssemblyB\",\"references\":[\"RiseOn.UI.Editor.Tests\"],\"includePlatforms\":[\"Editor\"],\"optionalUnityReferences\":[\"TestAssemblies\"]}");
            File.WriteAllText(first + "/Seed.cs", "namespace RenameGame { internal class Seed {} }");
            File.WriteAllText(second + "/Shadow.cs", "namespace RenameGame { internal enum GroupPreviewFixture { Original } }");
            var callerPath = callers + "/Caller.cs";
            var reference = callers + "/Caller.asmref";
            var caller = "using RiseOn.UI.Editor.Tests; namespace RenameGame { internal class Caller { internal GroupPreviewFixture Value => GroupPreviewFixture.Original; } }";
            File.WriteAllText(callerPath, caller);
            File.WriteAllText(reference, "{\"reference\":\"UIRenameAssemblyA\"}");
            Directory.CreateDirectory(Path.GetDirectoryName(UIGroupsFile.Path)!);
            try {
                File.WriteAllText(UIGroupsFile.Path, $"{Number} {Member}\n");
                settings.groups.Add(new UISettings.Group { number = Number, name = "ProbeRenamed" });
                AssetDatabase.Refresh();
                var before = UnityEditor.Compilation.CompilationPipeline.GetAssemblies(UnityEditor.Compilation.AssembliesType.Editor);
                Assert.That(before.Single(assembly => assembly.name is "UIRenameAssemblyA").sourceFiles.Any(path => path.Replace('\\', '/').EndsWith(callerPath)), Is.True);
                var revision = UIGroupsFile.Revision(settings);
                var plan = RiseOn.Core.Editor.CodeRename.Preview(typeof(GroupPreviewFixture), UIGroupsFile.Renames(settings));
                Assert.That(plan.Paths.Any(path => path.Replace('\\', '/').EndsWith(callerPath)), Is.True);
                File.WriteAllText(reference, "{\"reference\":\"UIRenameAssemblyB\"}");
                // Also reject before Unity has recomputed assembly membership.
                Assert.That(UIGroupsFile.Revision(settings), Is.Not.EqualTo(revision));
                AssetDatabase.ImportAsset(reference, ImportAssetOptions.ForceUpdate);
                var after = UnityEditor.Compilation.CompilationPipeline.GetAssemblies(UnityEditor.Compilation.AssembliesType.Editor);
                Assert.That(after.Single(assembly => assembly.name is "UIRenameAssemblyB").sourceFiles.Any(path => path.Replace('\\', '/').EndsWith(callerPath)), Is.True);
                var newPlan = RiseOn.Core.Editor.CodeRename.Preview(typeof(GroupPreviewFixture), UIGroupsFile.Renames(settings));
                Assert.That(newPlan.Paths.Any(path => path.Replace('\\', '/').EndsWith(callerPath)), Is.False);
                Assert.That(UIGroupsFile.Revision(settings), Is.Not.EqualTo(revision));
                Assert.Throws<InvalidOperationException>(() => UIGroupsFile.Refactor(settings, plan, revision));
                Assert.That(File.ReadAllText(callerPath), Is.EqualTo(caller));
            } finally {
                RestorePublicationFiles(new[] { new KeyValuePair<string, byte[]>(UIGroupsFile.Path, old) });
                AssetDatabase.DeleteAsset(first);
                AssetDatabase.DeleteAsset(second);
                AssetDatabase.DeleteAsset(callers);
            }
        }

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator MovingExplicitEntrySavesSourceAndDestinationThroughUndoRedo() {
            var addressables = UIAddressables.Settings;
            var source = addressables.CreateGroup("Game", false, false, false, null, typeof(BundledAssetGroupSchema));
            var entry = addressables.CreateOrMoveEntry(guid, source);
            entry.address = "game-panel";
            UICatalogEditor.Add(settings, guid);
            var destination = UIAddressables.OwnedGroup(settings);
            AssetDatabase.SaveAssets();
            var sourcePath = AssetDatabase.GetAssetPath(source);
            var destinationPath = AssetDatabase.GetAssetPath(destination);
            var beforeSource = File.ReadAllBytes(sourcePath);
            var beforeDestination = File.ReadAllBytes(destinationPath);
            Assert.That(File.ReadAllText(sourcePath), Does.Contain(guid));
            Assert.That(File.ReadAllText(destinationPath), Does.Not.Contain(guid));
            Undo.ClearAll();
            UIAddressables.MoveEntry(settings, guid);
            Undo.FlushUndoRecordObjects();
            yield return UISettingsDrawProbe.EditorUpdate();
            var afterSource = File.ReadAllBytes(sourcePath);
            var afterDestination = File.ReadAllBytes(destinationPath);
            Assert.That(afterSource, Is.Not.EqualTo(beforeSource));
            Assert.That(afterDestination, Is.Not.EqualTo(beforeDestination));
            Assert.That(File.ReadAllText(sourcePath), Does.Not.Contain(guid));
            Assert.That(File.ReadAllText(destinationPath), Does.Contain(guid));
            Assert.That(addressables.FindAssetEntry(guid).parentGroup, Is.SameAs(destination));
            Undo.PerformUndo();
            Assert.That(EditorUtility.IsDirty(source), Is.True);
            Assert.That(EditorUtility.IsDirty(destination), Is.True);
            Assert.That(File.ReadAllBytes(sourcePath), Is.EqualTo(afterSource));
            AssetDatabase.SaveAssets();
            Assert.That(File.ReadAllBytes(sourcePath), Is.EqualTo(beforeSource));
            Assert.That(File.ReadAllBytes(destinationPath), Is.EqualTo(beforeDestination));
            Assert.That(addressables.FindAssetEntry(guid).parentGroup, Is.SameAs(source));
            Undo.PerformRedo();
            Assert.That(EditorUtility.IsDirty(source), Is.True);
            Assert.That(EditorUtility.IsDirty(destination), Is.True);
            AssetDatabase.SaveAssets();
            Assert.That(File.ReadAllBytes(sourcePath), Is.EqualTo(afterSource));
            Assert.That(File.ReadAllBytes(destinationPath), Is.EqualTo(afterDestination));
            Assert.That(addressables.FindAssetEntry(guid).parentGroup, Is.SameAs(destination));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void OwnedResourceGroupMustResolveUniquely() {
            var config = UIAddressables.Settings;
            var group = UIAddressables.OwnedGroup(settings);
            Assert.That(group, Is.Not.Null);
            config.groups.Add(group);
            try {
                Assert.That(UIAddressables.OwnedGroup(settings), Is.Null);
                Assert.That(UIAddressables.EnsureGroup(settings), Is.Null);
                UICatalogEditor.Add(settings, guid);
                Assert.That(settings.catalog, Is.Empty);
            } finally { config.groups.RemoveAt(config.groups.Count - 1); }
            Assert.That(UIAddressables.OwnedGroup(settings), Is.SameAs(group));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void MoveResourceEntryCancelsWhenPrefabDisappears() {
            var config = UIAddressables.Settings;
            var source = config.CreateGroup("LostEntry", false, false, false, null, typeof(BundledAssetGroupSchema));
            config.CreateOrMoveEntry(guid, source);
            AssetDatabase.DeleteAsset(AssetDatabase.GUIDToAssetPath(guid));
            AssetDatabase.SaveAssets();
            var entry = config.FindAssetEntry(guid);
            UIAddressables.MoveEntry(settings, guid);
            Assert.That(config.FindAssetEntry(guid), Is.SameAs(entry));
            if (entry != null) Assert.That(entry.parentGroup, Is.SameAs(source));
            Assert.That(EditorUtility.IsDirty(source), Is.False);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void ResourceEntryMustResolveUniquely() {
            var config = UIAddressables.Settings;
            var first = config.CreateGroup("FirstEntry", false, false, false, null, typeof(BundledAssetGroupSchema));
            var second = config.CreateGroup("SecondEntry", false, false, false, null, typeof(BundledAssetGroupSchema));
            config.CreateOrMoveEntry(guid, first);
            // The same serialized group listed twice makes its entry's owner ambiguous.
            config.groups.Add(first);
            try {
                Assert.That(UIAddressables.TryEntry(guid, out var entry), Is.False);
                Assert.That(entry, Is.Null);
                UIAddressables.MoveEntry(settings, guid);
                Assert.That(config.FindAssetEntry(guid).parentGroup, Is.SameAs(first));
                Assert.That(second.entries, Is.Empty);
            } finally { config.groups.RemoveAt(config.groups.Count - 1); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase("catalog")]
        [TestCase("prefab")]
        public void MemberPickerCancelsLostElement(string missing) {
            UICatalogEditor.Add(settings, guid);
            settings.groups.Add(new UISettings.Group { number = 8176, name = "Picker" });
            AssetDatabase.CreateAsset(settings, folder + "/MemberSettings.asset");
            if (missing is "catalog") settings.catalog.Clear();
            else AssetDatabase.DeleteAsset(AssetDatabase.GUIDToAssetPath(guid));
            AssetDatabase.SaveAssets();
            Undo.ClearAll();
            UISettingsProvider.ToggleMember(settings.GetEntityId(), 8176, guid);
            Assert.That(settings.groups[0].elementGuids, Is.Empty);
            Assert.That(EditorUtility.IsDirty(settings), Is.False);
            // TearDown owns this transient settings instance.
            AssetDatabase.RemoveObjectFromAsset(settings);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase(false)]
        [TestCase(true)]
        public void RetainedTypeRepairCancelsDeletedPrefab(bool resources) {
            settings.catalog.Add(new UISettings.Element { guid = guid, typeName = "Old", assemblyName = "Old" });
            AssetDatabase.CreateAsset(settings, folder + "/Types.asset");
            var issue = resources ? UIAddressables.Issues(settings).First(item => item.FixLabel is "Repair owned resources")
                : UICatalogEditor.Issues(settings).First(item => item.FixLabel is "Update types");
            var group = UIAddressables.OwnedGroup(settings);
            var watched = group.Schemas.Cast<Object>().Append(group).Append(UIAddressables.Settings).Append(settings).ToArray();
            AssetDatabase.DeleteAsset(AssetDatabase.GUIDToAssetPath(guid));
            AssetDatabase.SaveAssets();
            Undo.ClearAll();
            EditorGUIUtility.editingTextField = true;
            try {
                Assert.DoesNotThrow(() => issue.Fix());
                Assert.That(EditorUtility.IsDirty(settings), Is.False);
                Assert.That(settings.catalog[0].typeName, Is.EqualTo("Old"));
                foreach (var asset in watched) Assert.That(EditorUtility.IsDirty(asset), Is.False, AssetDatabase.GetAssetPath(asset));
            } finally {
                EditorGUIUtility.editingTextField = false;
                AssetDatabase.RemoveObjectFromAsset(settings);
            }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase("name")]
        [TestCase("numbers")]
        [TestCase("types")]
        [TestCase("move")]
        public void RetainedIssueCancelsDeletedSettings(string kind) {
            var target = ScriptableObject.CreateInstance<UISettings>();
            target.backAction.Dispose();
            target.backAction = null;
            target.groups.Add(new UISettings.Group { number = 0, name = "Legacy" });
            target.catalog.Add(new UISettings.Element { guid = guid, typeName = "Old", assemblyName = "Old" });
            if (kind is "move") AssetDatabase.CreateAsset(target, folder + "/MoveTarget.asset");
            var issue = kind is "name" ? UISettingsProvider.Issues(target).First(item => item.FixLabel is "Name Back action")
                : kind is "numbers" ? UIGroupsFile.Issues(target).First(item => item.FixLabel is "Assign numbers")
                : kind is "types" ? UICatalogEditor.Issues(target).First(item => item.FixLabel is "Update types")
                : UISettingsProvider.Issues(target).First(item => item.FixLabel is "Move it");
            if (kind is "move") AssetDatabase.DeleteAsset(folder + "/MoveTarget.asset");
            else Object.DestroyImmediate(target);
            Assert.DoesNotThrow(() => issue.Fix());
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase(false)]
        [TestCase(true)]
        public void RetainedPrefabIssueCancelsDeletedPrefab(bool open) {
            if (open) {
                var instance = new GameObject("EditorOnlyPanel", typeof(RectTransform), typeof(CanvasGroup));
                try {
                    instance.SetActive(false);
                    instance.AddComponent<RiseOn.UI.Tests.UnregisteredPopup>().SetupEditor();
                    UnityEditor.PrefabUtility.SaveAsPrefabAsset(instance, AssetDatabase.GUIDToAssetPath(guid));
                } finally { Object.DestroyImmediate(instance); }
            }
            AssetDatabase.CreateFolder(folder, "Resources");
            var path = folder + "/Resources/Panel.prefab";
            Assert.That(AssetDatabase.MoveAsset(AssetDatabase.GUIDToAssetPath(guid), path), Is.Empty);
            settings.catalog.Add(new UISettings.Element { guid = guid, typeName = "Old", assemblyName = "Old" });
            var issue = UICatalogEditor.Issues(settings).First(item => item.FixLabel == (open ? "Open Prefab" : "Select Prefab"));
            AssetDatabase.DeleteAsset(path);
            var before = Selection.activeObject;
            Assert.DoesNotThrow(() => issue.Fix());
            Assert.That(Selection.activeObject, Is.SameAs(before));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase(false)]
        [TestCase(true)]
        public void ResourceSchemaResolutionCancelsMissingOrAmbiguousSchema(bool ambiguous) {
            var group = UIAddressables.OwnedGroup(settings);
            var schema = UIAddressables.Schema<BundledAssetGroupSchema>(group);
            Assert.That(schema, Is.Not.Null);
            if (ambiguous) {
                group.Schemas.Add(schema);
                try {
                    Assert.That(UIAddressables.Schema<BundledAssetGroupSchema>(group), Is.Null);
                    Assert.That(UIAddressables.EnsureGroup(settings), Is.Null);
                    UICatalogEditor.Add(settings, guid);
                    Assert.That(settings.catalog, Is.Empty);
                } finally { group.Schemas.RemoveAt(group.Schemas.Count - 1); }
            } else {
                try {
                    Object.DestroyImmediate(schema, true);
                    Assert.DoesNotThrow(() => UIAddressables.Schema<BundledAssetGroupSchema>(group));
                    Assert.That(UIAddressables.Schema<BundledAssetGroupSchema>(group), Is.Null);
                } finally { group.Schemas.RemoveAll(item => item == null); }
            }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void OutsideResourceFixUsesItsDisplayedSettings() {
            var previous = UISettingsProvider.Find();
            var previousPath = previous != null ? AssetDatabase.GetAssetPath(previous) : null;
            var original = folder + "/Displayed.asset";
            if (AssetDatabase.LoadAssetAtPath<UISettings>(UISettingsProvider.AssetPath) != null) Assert.Ignore("Run in a project without UI settings.");
            AssetDatabase.CreateAsset(settings, original);
            var sentinel = new GameObject("Before move sentinel");
            Undo.ClearAll();
            Undo.RegisterCompleteObjectUndo(sentinel, "Before file move");
            sentinel.name = "After move sentinel";
            Undo.FlushUndoRecordObjects();
            try {
                var issue = UISettingsProvider.Issues(settings).First(item => item.FixLabel is "Move it");
                Assert.That(issue.Message, Does.Contain(original));
                issue.Fix();
                Undo.PerformUndo();
                Assert.That(sentinel.name, Is.EqualTo("Before move sentinel"), "Moving a file must not add a no-op settings Undo record.");
                Assert.That(AssetDatabase.LoadAssetAtPath<UISettings>(UISettingsProvider.AssetPath), Is.SameAs(settings));
                if (previous != null) Assert.That(AssetDatabase.GetAssetPath(previous), Is.EqualTo(previousPath));
            } finally {
                Object.DestroyImmediate(sentinel);
                Undo.ClearAll();
                if (previous != null && AssetDatabase.GetAssetPath(previous) != previousPath)
                    Assert.That(AssetDatabase.MoveAsset(AssetDatabase.GetAssetPath(previous), previousPath), Is.Empty);
                if (AssetDatabase.GetAssetPath(settings) != original)
                    Assert.That(AssetDatabase.MoveAsset(AssetDatabase.GetAssetPath(settings), original), Is.Empty);
                AssetDatabase.RemoveObjectFromAsset(settings);
            }
        }

    }
}