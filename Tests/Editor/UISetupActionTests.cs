using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using RiseOn.Core.Editor;
using RiseOn.UI.Tests;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RiseOn.UI.Editor.Tests {
    public sealed class UISetupActionTests {
        const string Key = "HeadlessActions";
        string folder;
        bool active;
        AddressableAssetSettings config;
        UISettings owner;
        readonly List<string> cleanup = new();

        [SetUp] public void SetUp() {
            if (UISettingsProvider.Find(fresh: true) != null) Assert.Ignore("The headless authoring fixture requires a disposable host without consumer UI settings.");
            PersistedSettingsFixture.Begin(Key, UISettingsProvider.AssetPath, UIGroupsFile.Path, FloatTextGroupsFile.Path);
            active = true;
            folder = "Assets/UIHeadlessActions-" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(folder); AssetDatabase.Refresh();
            config = AddressableAssetSettings.Create(folder + "/Addressables", "HeadlessAddressables", true, true);
            PersistedSettingsFixture.SelectAddressables(config); AssetDatabase.SaveAssets();
            UIEditPlan.ResetCounts();
        }
        [TearDown] public void TearDown() {
            if (!active) return;
            if (owner != null) owner.backAction.Dispose();
            foreach (var path in cleanup) if (AssetDatabase.LoadMainAssetAtPath(path) != null) AssetDatabase.DeleteAsset(path);
            cleanup.Clear();
            if (AssetDatabase.IsValidFolder(folder)) AssetDatabase.DeleteAsset(folder);
            PersistedSettingsFixture.Restore(Key); active = false;
            Undo.ClearAll(); AssetDatabase.Refresh();
        }
        static ICoreAction Action(string id) { Assert.IsTrue(ProviderRegistry.TryGetAction(id, out var action), id); return action; }
        static ActionPlan Wire(ActionPlan plan) => JsonUtility.FromJson<ActionPlan>(JsonUtility.ToJson(plan));
        static ActionResult Execute(string id, string input = "{}") {
            var action = Action(id); var plan = Wire(action.Preview(input)); return action.Apply(plan, plan.revision);
        }
        void Settings(bool resources = false) {
            Assert.That(Execute(UISetupAction.Create).status, Is.EqualTo("applied")); owner = UISettingsProvider.Find(fresh: true);
            if (resources) Assert.That(Execute(UISetupAction.Resources).status, Is.EqualTo("applied"));
        }
        static string Input(string path = "Runtime/Elements/Panels/Popup/Popup.prefab") => ActionInput.Serialize(new UICatalogInput {
            prefab = AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.riseon.ui/" + path)
        });
        static Dictionary<string, string> Files() => new[] { "Assets", "ProjectSettings" }.SelectMany(path => Directory.GetFiles(path, "*", SearchOption.AllDirectories))
            .ToDictionary(path => path.Replace('\\', '/'), path => UIEditPlan.Hash(File.ReadAllBytes(path)), StringComparer.OrdinalIgnoreCase);
        static void AssertCovered(Dictionary<string, string> before, List<FileChange> allowed) {
            var after = Files();
            foreach (var path in before.Keys.Union(after.Keys).Where(path => before.GetValueOrDefault(path, "") != after.GetValueOrDefault(path, "")))
                Assert.That(allowed.Any(file => file.path == path || file.operation == "writeTree" && path.StartsWith(file.path.TrimEnd('/') + "/", StringComparison.OrdinalIgnoreCase)), Is.True, path + " was outside preview");
        }
        [TestCase(UISetupAction.Create)] [TestCase(UISetupAction.Save)] [TestCase(UISetupAction.Resources)]
        [TestCase(UISetupAction.PreviewCatalog)] [TestCase(UISetupAction.ApplyCatalog)]
        [Timeout(int.MaxValue)]
        public void ActionsAdvertiseTypedHeadlessContracts(string id) {
            var action = Action(id); Assert.IsInstanceOf<ITypedCoreAction>(action); Assert.IsTrue(action.Descriptor.headless);
            Assert.AreEqual(id != UISetupAction.PreviewCatalog, action.Descriptor.requiresRequestId);
            if (id == UISetupAction.ApplyCatalog || id == UISetupAction.PreviewCatalog) {
                StringAssert.Contains("prefab", action.Descriptor.inputSchema); StringAssert.Contains("assetPath", action.Descriptor.inputSchema);
                StringAssert.Contains("publishFloatTextGroups", action.Descriptor.inputSchema);
            }
        }
        [TestCase("{\"unknown\":true}")] [TestCase("{\"publishGroups\":\"true\"}")]
        [TestCase("{\"publishGroups\":true,\"publishGroups\":false}")] [TestCase("[]")] [TestCase("null")]
        [Timeout(int.MaxValue)]
        public void StrictCatalogInputRefusesUnknownDuplicateAndCoercedValues(string input) {
            Assert.Throws<ArgumentException>(() => Action(UISetupAction.ApplyCatalog).Preview(input));
        }
        [Test, Timeout(int.MaxValue)] public void CreatePreviewDoesNotWriteAndSerializedPlanCreatesOnePersistentOwner() {
            var action = Action(UISetupAction.Create); var files = Files(); var plan = Wire(action.Preview("{}"));
            CollectionAssert.AreEquivalent(files, Files()); Assert.AreEqual(0, UIEditPlan.RecordCount); Assert.AreEqual(0, UIEditPlan.RequestCount);
            Assert.IsTrue(plan.changes.Any(change => change.path == UISettingsProvider.AssetPath));
            var result = action.Apply(plan, plan.revision); Assert.AreEqual("applied", result.status); Assert.IsFalse(result.requiresRecompile);
            owner = UISettingsProvider.Find(fresh: true); Assert.IsNotNull(owner); Assert.IsFalse(EditorUtility.IsDirty(owner));
            AssertCovered(files, plan.changes);
            Assert.AreEqual("noOp", Execute(UISetupAction.Create).status);
        }
        [Test, Timeout(int.MaxValue)] public void ResourceCreationUsesOfficialPlanAndEveryWrittenPathIsReviewed() {
            Settings(); var action = Action(UISetupAction.Resources); var before = Files(); var json = EditorJsonUtility.ToJson(owner);
            var plan = Wire(action.Preview("{}"));
            CollectionAssert.AreEquivalent(before, Files()); Assert.AreEqual(json, EditorJsonUtility.ToJson(owner));
            Assert.That(plan.changes.Any(change => change.operation == "writeTree"), Is.True);
            Assert.AreEqual("applied", action.Apply(plan, plan.revision).status);
            Assert.IsNotNull(UIAddressables.OwnedGroup(owner)); Assert.IsFalse(EditorUtility.IsDirty(owner));
            AssertCovered(before, plan.changes); Assert.AreEqual("noOp", Execute(UISetupAction.Resources).status);
        }
        [Test, Timeout(int.MaxValue)] public void CatalogPreviewIsReadOnlyAndApplyPersistsCatalogAndPublishedIdentities() {
            Settings(true); owner.groups.Add(new UISettings.Group { number = 913, name = "Headless" });
            owner.floatTextGroups.Add(new UISettings.FloatTextGroupDefinition { number = 914, name = "HeadlessText" }); EditorUtility.SetDirty(owner);
            var before = Files(); var json = EditorJsonUtility.ToJson(owner);
            var preview = Action(UISetupAction.PreviewCatalog); var inspected = Wire(preview.Preview(Input()));
            Assert.AreEqual("previewed", preview.Apply(inspected, inspected.revision).status);
            CollectionAssert.AreEquivalent(before, Files()); Assert.AreEqual(json, EditorJsonUtility.ToJson(owner));
            var action = Action(UISetupAction.ApplyCatalog); var plan = Wire(action.Preview(Input())); var result = action.Apply(plan, plan.revision);
            Assert.AreEqual("applied", result.status); Assert.IsTrue(result.requiresRecompile); Assert.AreEqual(1, owner.catalog.Count);
            Assert.IsFalse(EditorUtility.IsDirty(owner)); Assert.IsFalse(EditorUtility.IsDirty(config));
            StringAssert.Contains(owner.catalog[0].guid, File.ReadAllText(UISettingsProvider.AssetPath));
            Assert.AreEqual(UIGroupsFile.Text(owner), File.ReadAllText(UIGroupsFile.Path));
            Assert.AreEqual(FloatTextGroupsFile.Text(owner), File.ReadAllText(FloatTextGroupsFile.Path));
            foreach (var file in result.changes) Assert.AreEqual(UIEditPlan.Hash(File.ReadAllBytes(file.path)), file.afterHash, file.path);
            AssertCovered(before, plan.changes);
            var paths = result.changes.Select(change => change.path).ToDictionary(path => path, File.GetLastWriteTimeUtc);
            Assert.AreEqual("noOp", Execute(UISetupAction.ApplyCatalog, Input()).status);
            foreach (var pair in paths) Assert.AreEqual(pair.Value, File.GetLastWriteTimeUtc(pair.Key), pair.Key);
        }
        [Test, Timeout(int.MaxValue)] public void SavingUnsavedJsonPersistsOnlyTheReviewedSettingsAndLeavesUnrelatedDirtyAssetAlone() {
            Settings(); var unrelated = ScriptableObject.CreateInstance<UISettings>();
            var path = folder + "/Unrelated.asset"; AssetDatabase.CreateAsset(unrelated, path); cleanup.Add(path);
            var bytes = File.ReadAllBytes(path); unrelated.groups.Add(new UISettings.Group { number = 31, name = "Unrelated" }); EditorUtility.SetDirty(unrelated);
            var json = JsonUtility.ToJson(owner).Replace("\"groups\":[]", "\"groups\":[{\"number\":921,\"name\":\"FromJson\",\"elementGuids\":[]}]");
            JsonUtility.FromJsonOverwrite(json, owner); EditorUtility.SetDirty(owner);
            var action = Action(UISetupAction.Save); var plan = Wire(action.Preview("{}")); var result = action.Apply(plan, plan.revision);
            Assert.AreEqual("applied", result.status); StringAssert.Contains("FromJson", File.ReadAllText(UISettingsProvider.AssetPath));
            Assert.IsFalse(EditorUtility.IsDirty(owner)); Assert.IsTrue(EditorUtility.IsDirty(unrelated)); CollectionAssert.AreEqual(bytes, File.ReadAllBytes(path));
            Assert.AreEqual("noOp", Execute(UISetupAction.Save).status);
            unrelated.backAction.Dispose(); EditorUtility.ClearDirty(unrelated);
        }
        [TestCase("authoring")] [TestCase("input")] [TestCase("paths")] [TestCase("output")] [TestCase("action")] [TestCase("revision")]
        [Timeout(int.MaxValue)]
        public void JsonPlansRejectStaleOrTamperedStateWithoutWriting(string change) {
            Settings(true); owner.groups.Add(new UISettings.Group { number = 933, name = "Original" }); EditorUtility.SetDirty(owner);
            var action = Action(UISetupAction.ApplyCatalog); var plan = Wire(action.Preview(Input()));
            if (change == "authoring") owner.groups[0].name = "UnsavedJsonEdit";
            if (change == "input") plan.inputJson = Input("Runtime/Elements/Hud/Hud.prefab");
            if (change == "paths") plan.changes.RemoveAt(0);
            if (change == "output") { Directory.CreateDirectory(Path.GetDirectoryName(UIGroupsFile.Path)); File.WriteAllText(UIGroupsFile.Path, "934 Other\n"); }
            if (change == "action") plan.actionId = UISetupAction.Save;
            var before = Files();
            Assert.AreEqual("stalePlan", action.Apply(plan, change == "revision" ? "wrong" : plan.revision).status);
            CollectionAssert.AreEquivalent(before, Files()); Assert.IsEmpty(owner.catalog);
        }
        [Test, Timeout(int.MaxValue)] public void SdkSavesCannotPersistAnUnrelatedDirtyAssetDuringFirstCatalogRegistration() {
            Settings(); var unrelated = ScriptableObject.CreateInstance<UISettings>();
            var path = folder + "/Unrelated.asset"; AssetDatabase.CreateAsset(unrelated, path); cleanup.Add(path); var before = File.ReadAllBytes(path);
            unrelated.groups.Add(new UISettings.Group { number = 99, name = "Unrelated" }); EditorUtility.SetDirty(unrelated);
            Assert.AreEqual("applied", Execute(UISetupAction.ApplyCatalog, Input()).status);
            CollectionAssert.AreEqual(before, File.ReadAllBytes(path)); Assert.IsTrue(EditorUtility.IsDirty(unrelated));
            unrelated.backAction.Dispose(); EditorUtility.ClearDirty(unrelated);
        }
    }
}