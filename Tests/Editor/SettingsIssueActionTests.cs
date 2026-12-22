using System;
using System.Collections;
using System.Linq;
using NUnit.Framework;
using RiseOn.UI.Editor;
using RiseOn.UI.Tests;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.AddressableAssets.Settings.GroupSchemas;

namespace RiseOn.UI.Editor.Tests {
    public sealed partial class UISettingsTests {
        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void CreateSettingsIssuePersistsItsAdvertisedAsset() {
            var saved = folder + "/PreviousSettings.asset";
            var hadSettings = System.IO.File.Exists(UISettingsProvider.AssetPath);
            UISettings created = null;
            if (hadSettings) Assert.That(AssetDatabase.MoveAsset(UISettingsProvider.AssetPath, saved), Is.Empty);
            try {
                UISettingsProvider.Issues(null).Single(issue => issue.FixLabel is "Create UI settings").Fix();
                created = AssetDatabase.LoadAssetAtPath<UISettings>(UISettingsProvider.AssetPath);
                Assert.That(created, Is.Not.Null);
                Assert.That(UISettingsProvider.Find(), Is.SameAs(created));
                Assert.That(AssetDatabase.Contains(created), Is.True);
            } finally {
                if (created != null) {
                    created.backAction.Dispose();
                    Assert.That(AssetDatabase.DeleteAsset(UISettingsProvider.AssetPath), Is.True);
                }
                if (hadSettings) Assert.That(AssetDatabase.MoveAsset(saved, UISettingsProvider.AssetPath), Is.Empty);
            }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void IdleIssuesReuseTheirResultUntilExplicitSettingsOrAddressablesChanges() {
            settings.catalog.Add(new UISettings.Element { guid = "missing" });
            var initial = UISettingsValidation.ForDraw(settings);
            Assert.That(initial.Any(issue => issue.FixLabel is "Edit Elements"), Is.True);
            Assert.That(UISettingsValidation.ForDraw(settings), Is.SameAs(initial), "Idle draws must not revisit project inventories.");
            var config = UIAddressables.Settings;
            config.SetDirty(AddressableAssetSettings.ModificationEvent.BatchModification, null, true, false);
            var updated = UISettingsValidation.ForDraw(settings);
            Assert.That(updated, Is.Not.SameAs(initial));
            Assert.That(UISettingsValidation.ForDraw(settings), Is.SameAs(updated));
            UIEditPlan.Settings(settings, "Test validation invalidation", () => settings.catalog.Clear()).Apply();
            var changed = UISettingsValidation.ForDraw(settings);
            Assert.That(changed, Is.Not.SameAs(updated));
            Assert.That(changed.Any(issue => issue.FixLabel is "Edit Elements"), Is.False);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void CreateConfigurationIssuePersistsItsAdvertisedAsset() {
            PersistSettings();
            var config = UIAddressables.Settings;
            var previousGroup = settings.resourceGroupGuid;
            const string DefaultFolder = UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject.kDefaultConfigFolder;
            const string DefaultKey = UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject.kDefaultConfigObjectName;
            Assert.That(EditorBuildSettings.TryGetConfigObject<UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject>(DefaultKey, out var registration), Is.True);
            var saved = folder + "/PreviousDefaults";
            UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject.Settings = null;
            EditorBuildSettings.RemoveConfigObject(DefaultKey);
            Assert.That(AssetDatabase.MoveAsset(DefaultFolder, saved), Is.Empty);
            try {
                UIAddressables.Issues(settings).Single(issue => issue.FixLabel is "Create configuration").Fix();
                var created = UIAddressables.Settings;
                Assert.That(created, Is.Not.Null);
                Assert.That(created, Is.Not.SameAs(config));
                Assert.That(AssetDatabase.Contains(created), Is.True);
                Assert.That(AssetDatabase.GetAssetPath(created), Does.StartWith(DefaultFolder + "/"));
                Assert.That(UIAddressables.OwnedGroup(settings), Is.Not.Null);
                Assert.That(UIAddressables.Issues(settings), Is.Empty);
            } finally {
                UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject.Settings = null;
                EditorBuildSettings.RemoveConfigObject(DefaultKey);
                Assert.That(AssetDatabase.DeleteAsset(DefaultFolder), Is.True);
                Assert.That(AssetDatabase.MoveAsset(saved, DefaultFolder), Is.Empty);
                EditorBuildSettings.AddConfigObject(DefaultKey, registration, true);
                UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject.Settings = config;
                settings.resourceGroupGuid = previousGroup;
            }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void ProjectAssetsAreNotReportedAsForbiddenPackageResources() {
            var asset = ScriptableObject.CreateInstance<OdinUsageAsset>();
            var path = folder + "/ReportedAsset.asset";
            AssetDatabase.CreateAsset(asset, path);
            UIResourceRules.Rebuild();
            Assert.That(UIResourceRules.Issues().Any(issue => issue.FixLabel is "Show asset" && issue.Message.Contains(path)), Is.False);
            Assert.That(AssetDatabase.LoadAssetAtPath<OdinUsageAsset>(path), Is.SameAs(asset));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void ShowRootsIssueSelectsEveryActualRootAtTheRuntimeKey() {
            AssetDatabase.CreateFolder(folder, "Resources");
            var path = folder + "/Resources/" + UIRoot.PrefabResourceName + ".prefab";
            var instance = new GameObject("Duplicate root");
            try { UnityEditor.PrefabUtility.SaveAsPrefabAsset(instance, path); }
            finally { UnityEngine.Object.DestroyImmediate(instance); }
            var before = Selection.objects;
            try {
                UIResourceRules.Invalidate(); UIResourceRules.Rebuild();
                UIResourceRules.Issues().Single(issue => issue.FixLabel is "Show roots").Fix();
                Assert.That(Selection.objects, Does.Contain(AssetDatabase.LoadAssetAtPath<GameObject>(path)));
                Assert.That(Selection.objects, Does.Contain(UIRootRules.PackPrefab));
            } finally { Selection.objects = before; UIResourceRules.Invalidate(); }
        }

        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator UsageIssueOpensTheActualUISettingsProvider() => RiseOn.UI.Tests.UITestLane.Gui(() => OpenSettingsIssue(false));
        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator PlatformIssueOpensTheActualPlayerSettingsProvider() => RiseOn.UI.Tests.UITestLane.Gui(() => OpenSettingsIssue(true));

        private IEnumerator OpenSettingsIssue(bool player) {
            var outside = PlayerSettings.Android.renderOutsideSafeArea;
            var before = Resources.FindObjectsOfTypeAll<EditorWindow>();
            EditorWindow window = null;
            try {
                RiseOn.Core.Editor.SettingsIssue issue;
                if (player) {
                    PlayerSettings.Android.renderOutsideSafeArea = false;
                    issue = UIPlatformRules.Issues().Single();
                } else {
                    var asset = ScriptableObject.CreateInstance<OdinUsageAsset>();
                    asset.Data["missing"] = new() { Group = (FloatTextGroup)999471 };
                    AssetDatabase.CreateAsset(asset, folder + "/MissingGroup.asset");
                    UIGroupUsage.Invalidate(); UIGroupUsage.Rebuild();
                    issue = UIGroupUsage.Issues(settings).First(value => value.FixLabel is "Open UI settings" && value.Message.Contains("999471"));
                }
                issue.Fix();
                while (window == null) {
                    window = Resources.FindObjectsOfTypeAll<EditorWindow>().FirstOrDefault(value => value.GetType().FullName is "UnityEditor.ProjectSettingsWindow");
                    if (window == null) yield return UISettingsDrawProbe.EditorUpdate();
                }
                var query = window.GetType().BaseType.GetMethod("GetCurrentProvider", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic);
                Assert.That(query, Is.Not.Null, "Observe the pinned Editor's actual selected provider.");
                SettingsProvider selected;
                while ((selected = query.Invoke(window, null) as SettingsProvider) == null) yield return UISettingsDrawProbe.EditorUpdate();
                Assert.That(selected.settingsPath, Is.EqualTo(player ? "Project/Player" : UISettingsProvider.PagePath));
            } finally {
                PlayerSettings.Android.renderOutsideSafeArea = outside;
                if (window != null && !before.Contains(window)) window.Close();
            }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void SelectPrefabIssueSelectsItsActualPrefab() {
            AssetDatabase.CreateFolder(folder, "Resources");
            var path = folder + "/Resources/Panel.prefab";
            Assert.That(AssetDatabase.MoveAsset(AssetDatabase.GUIDToAssetPath(guid), path), Is.Empty);
            AddCatalogRow();
            var before = Selection.objects;
            try {
                Selection.objects = Array.Empty<UnityEngine.Object>();
                UICatalogEditor.Issues(settings).Single(issue => issue.FixLabel is "Select Prefab").Fix();
                Assert.That(Selection.activeObject, Is.SameAs(AssetDatabase.LoadAssetAtPath<GameObject>(path)));
            } finally { Selection.objects = before; }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void RemoveMissingGroupIssueChangesOnlyTheDisplayedSceneRow() {
            if (!UISceneSettings.Available) Assert.Ignore("The Scene module is absent.");
            var first = new UISettings.ScenePreload { sceneGuid = "first", groups = new() { (UIGroup)8301 } };
            var second = new UISettings.ScenePreload { sceneGuid = "second", groups = new() { (UIGroup)8301 } };
            settings.scenePreloads.Add(first); settings.scenePreloads.Add(second);
            UISceneSettings.Issues(settings).First(issue => issue.FixLabel is "Remove missing group").Fix();
            Assert.That(first.groups, Is.Empty);
            Assert.That(second.groups, Is.EqualTo(new[] { (UIGroup)8301 }));
        }

        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator CatalogPrefabIssueOpensItsActualPrefabStage() => RiseOn.UI.Tests.UITestLane.Gui(() => OpenIssue("catalog"));
        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator MemberPrefabIssueOpensItsActualPrefabStage() => RiseOn.UI.Tests.UITestLane.Gui(() => OpenIssue("member"));
        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator WidgetPrefabIssueOpensItsActualPrefabStage() => RiseOn.UI.Tests.UITestLane.Gui(() => OpenIssue("widget"));
        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator RootPrefabIssueOpensItsActualPrefabStage() => RiseOn.UI.Tests.UITestLane.Gui(() => OpenIssue("root"));

        private IEnumerator OpenIssue(string kind) {
            var path = AssetDatabase.GUIDToAssetPath(guid);
            RiseOn.Core.Editor.SettingsIssue issue;
            if (kind is "root") {
                path = folder + "/Root.prefab";
                settings.customRootView = UIRootRules.CreateVariant(path);
                settings.customRootView.GetComponent<Canvas>().renderMode = RenderMode.WorldSpace;
                issue = UIRootRules.Issues(settings).First(value => value.FixLabel is "Open Prefab");
            } else {
                if (kind is "catalog") {
                    var instance = new GameObject("Editor-only panel", typeof(RectTransform), typeof(CanvasGroup));
                    instance.SetActive(false);
                    try {
                        instance.AddComponent<RiseOn.UI.Tests.UnregisteredPopup>().SetupEditor();
                        UnityEditor.PrefabUtility.SaveAsPrefabAsset(instance, path);
                    } finally { UnityEngine.Object.DestroyImmediate(instance); }
                }
                var panel = UICatalogEditor.Panel(guid);
                if (kind is "member") { panel.transition = null; issue = PanelMembers.Issues(panel).First(value => value.FixLabel is "Open Prefab"); }
                else if (kind is "widget") { panel.widgets.Add(default); issue = UIWidgetValidation.Issues(settings, panel).Single(); }
                else { AddCatalogRow(); issue = UICatalogEditor.Issues(settings).First(value => value.FixLabel is "Open Prefab"); }
            }
            try {
                issue.Fix();
                while (PrefabStageUtility.GetCurrentPrefabStage()?.assetPath != path) yield return UISettingsDrawProbe.EditorUpdate();
                Assert.That(PrefabStageUtility.GetCurrentPrefabStage().prefabContentsRoot, Is.Not.Null);
                Assert.That(PrefabStageUtility.GetCurrentPrefabStage().assetPath, Is.EqualTo(path));
            } finally { StageUtility.GoToMainStage(); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase(false), TestCase(true)]
        public void MoveEntryIssueExecutesTheConfirmedChangeOnTheDisplayedResource(bool accept) {
            var config = UIAddressables.Settings;
            var foreign = config.CreateGroup("Game resources", false, false, false, null);
            var entry = config.CreateOrMoveEntry(guid, foreign);
            entry.address = "game-address";
            AddCatalogRow();
            var issue = UIAddressables.Issues(settings).Single(value => value.FixLabel is "Move entry to UI group");
            var confirmations = 0;
            UIAddressables.confirmMove = (_, message, _, _) => {
                confirmations++;
                Assert.That(message, Does.Contain(AssetDatabase.GUIDToAssetPath(guid)).And.Contain("game-address").And.Contain("Game resources"));
                return accept;
            };
            try {
                issue.Fix();
                Assert.That(confirmations, Is.EqualTo(1));
                Assert.That(entry.parentGroup, Is.SameAs(accept ? UIAddressables.OwnedGroup(settings) : foreign));
                Assert.That(entry.address, Is.EqualTo(accept ? guid : "game-address"));
            } finally { UIAddressables.confirmMove = null; }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void RepairResourceIssueRepairsItsOwnedSchema() {
            var group = UIAddressables.OwnedGroup(settings);
            var schema = UIAddressables.Schema<BundledAssetGroupSchema>(group);
            schema.IncludeInBuild = false;
            var issue = UIAddressables.Issues(settings).Single(value => value.FixLabel is "Repair owned resources");
            issue.Fix();
            Assert.That(schema.IncludeInBuild, Is.True);
            Assert.That(UIAddressables.Issues(settings), Is.Empty);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void SeparateGroupIssueCreatesAUniqueOwnedGroupAndPreservesTheForeignGroup() {
            var config = UIAddressables.Settings;
            config.RemoveGroup(UIAddressables.OwnedGroup(settings));
            settings.resourceGroupGuid = "";
            var foreign = config.CreateGroup(UIAddressables.GroupName, false, false, false, null);
            var guidBefore = foreign.Guid;
            var issue = UIAddressables.Issues(settings).Single(value => value.FixLabel is "Create separate UI group");
            issue.Fix();
            var owned = UIAddressables.OwnedGroup(settings);
            Assert.That(owned, Is.Not.Null.And.Not.SameAs(foreign));
            Assert.That(owned.Name, Is.Not.EqualTo(foreign.Name));
            Assert.That(foreign.Guid, Is.EqualTo(guidBefore));
            Assert.That(foreign.entries, Is.Empty);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase("Elements"), TestCase("Groups"), TestCase("FloatText"), TestCase("Scene")]
        public void EditIssueOpensTheBlockContainingItsInvalidValue(string block) {
            RiseOn.Core.Editor.SettingsIssue issue;
            var key = block switch { "Elements" => UISettingsProvider.ElementsKey, "Groups" => UISettingsProvider.GroupsKey, "FloatText" => FloatTextSettings.Key, _ => UISceneSettings.Key };
            if (block is "Elements") { settings.catalog.Add(new UISettings.Element { guid = "missing" }); issue = UICatalogEditor.Issues(settings).First(); }
            else if (block is "Groups") { settings.groups.Add(new UISettings.Group { number = 1, name = "class" }); issue = UIGroupsFile.Issues(settings).First(); }
            else if (block is "FloatText") { settings.floatTextGroups.Add(new UISettings.FloatTextGroupDefinition { number = 1, name = "Example", overlap = FloatTextOverlap.Queue, gap = -1 }); issue = FloatTextGroupsFile.Issues(settings).First(); }
            else {
                if (!UISceneSettings.Available) Assert.Ignore("The Scene module is absent.");
                settings.scenePreloads.Add(new UISettings.ScenePreload { sceneGuid = "missing" });
                issue = UISceneSettings.Issues(settings).First();
            }
            var previous = SessionState.GetBool(key, false);
            try { SessionState.SetBool(key, false); issue.Fix(); Assert.That(SessionState.GetBool(key, false), Is.True); }
            finally { SessionState.SetBool(key, previous); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase("configuration"), TestCase("schemas"), TestCase("entries")]
        public void AmbiguousResourcesIssueSelectsTheActualOwnerInsteadOfOfferingANoopRepair(string kind) {
            UICatalogEditor.Add(settings, guid);
            var config = UIAddressables.Settings;
            var owned = UIAddressables.OwnedGroup(settings);
            var schema = owned.Schemas[0];
            var selection = Selection.objects;
            try {
                if (kind is "configuration") config.groups.Add(owned);
                if (kind is "schemas") owned.Schemas.Add(schema);
                if (kind is "entries") {
                    var foreign = config.CreateGroup("Conflicting resource entry", false, false, false, null);
                    AssetDatabase.CreateFolder(folder, "Other");
                    DuplicateEntry(foreign, AssetDatabase.AssetPathToGUID(folder + "/Other"), guid);
                }
                var issue = UIAddressables.Issues(settings).First(value => kind is "schemas"
                    ? value.Message.Contains("schema", StringComparison.OrdinalIgnoreCase)
                    : value.Message.Contains("ambiguous", StringComparison.OrdinalIgnoreCase));
                Selection.objects = Array.Empty<UnityEngine.Object>();
                issue.Fix();
                Assert.That(Selection.activeObject, Is.SameAs(kind is "schemas" ? (UnityEngine.Object)owned : config), "An ambiguity needs the real object whose conflicting rows the user can edit.");
            } finally {
                if (kind is "configuration") config.groups.RemoveAt(config.groups.Count - 1);
                if (kind is "schemas") owned.Schemas.RemoveAt(owned.Schemas.Count - 1);
                Selection.objects = selection;
            }
        }
    }
}