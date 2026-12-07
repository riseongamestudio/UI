using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using RiseOn.UI.Editor;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Build;
using UnityEditor.AddressableAssets.Build.DataBuilders;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace RiseOn.UI.Tests {
    public sealed class UIAddressablesTests {
        private const int GroupNumber = 79313851;
        private UISettings settings;
        private string folder;
        private string guid;
        private string fixtureGroupGuid;
        private int previousBuilder;
        private string addressablesFolder;
        private AddressableAssetSettings previousSettings;
        private Dictionary<AddressableAssetSettings, AddressableAssetGroup[]> previousGroups;
        private Dictionary<string, byte[]> previousConfigurationBytes;

        [OneTimeSetUp]
        public void CreateResourceConfiguration() {
            addressablesFolder = "Assets/UIAddressablesFixture_" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(addressablesFolder));
            previousSettings = AddressableAssetSettingsDefaultObject.Settings;
            previousGroups = Resources.FindObjectsOfTypeAll<AddressableAssetSettings>().ToDictionary(asset => asset, asset => asset.groups.ToArray());
            previousConfigurationBytes = previousGroups.Keys.Select(AssetDatabase.GetAssetPath).Where(File.Exists).Distinct().ToDictionary(path => path, File.ReadAllBytes);
            AddressableAssetSettingsDefaultObject.Settings = AddressableAssetSettings.Create(addressablesFolder, "UIPlayModeAddressables", true, true);
        }

        [OneTimeTearDown]
        public void RestoreResourceConfiguration() {
            AddressableAssetSettingsDefaultObject.Settings = previousSettings;
            AssetDatabase.DeleteAsset(addressablesFolder);
            foreach (var pair in previousGroups) {
                if (pair.Key == null) continue;
                pair.Key.groups.Clear();
                pair.Key.groups.AddRange(pair.Value);
            }
            // Temporary group imports must not leave deleted fixture GUIDs serialized in an earlier configuration.
            foreach (var pair in previousConfigurationBytes) {
                if (File.ReadAllBytes(pair.Key).SequenceEqual(pair.Value) && !EditorUtility.IsDirty(AssetDatabase.LoadAssetAtPath<AddressableAssetSettings>(pair.Key))) continue;
                File.WriteAllBytes(pair.Key, pair.Value);
                AssetDatabase.ImportAsset(pair.Key, ImportAssetOptions.ForceUpdate);
                Assert.That(File.ReadAllBytes(pair.Key), Is.EqualTo(pair.Value));
            }
        }

        [UnitySetUp]
        public IEnumerator SetUp() => UniTask.ToCoroutine(async () => {
            folder = "Assets/UIAddressablesTests_" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(folder));
            settings = ScriptableObject.CreateInstance<UISettings>();
            settings.resourceGroupGuid = fixtureGroupGuid;
            UIAddressables.RepairAll(settings);
            fixtureGroupGuid = settings.resourceGroupGuid;
            var addressables = UIAddressables.Settings;
            Assert.That(addressables.groups.Count(group => group != null && group.Guid == fixtureGroupGuid), Is.EqualTo(1));
            Assert.That(addressables.groups.Select(group => group.Guid).Distinct().Count(), Is.EqualTo(addressables.groups.Count));
            previousBuilder = addressables.ActivePlayModeDataBuilderIndex;
            addressables.ActivePlayModeDataBuilderIndex = addressables.DataBuilders.FindIndex(builder => builder is BuildScriptFastMode);
            Assert.That(addressables.ActivePlayModeDataBuilderIndex, Is.GreaterThanOrEqualTo(0));
            var instance = new GameObject("AddressablePopup", typeof(RectTransform), typeof(CanvasGroup));
            instance.SetActive(false);
            try {
                var popup = instance.AddComponent<TestPopup>();
                popup.Configure(0);
                popup.PrefabMarker = 317;
                var prefab = PrefabUtility.SaveAsPrefabAsset(instance, folder + "/Popup.prefab");
                guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(prefab));
            } finally { Object.Destroy(instance); }
            UIAddressables.Register(settings, guid);
            settings.catalog.Add(new UISettings.Element { guid = guid, typeName = typeof(TestPopup).FullName, assemblyName = typeof(TestPopup).Assembly.GetName().Name });
            settings.groups.Add(new UISettings.Group { number = GroupNumber, name = "TestGroup", elementGuids = new() { guid } });
            var built = addressables.ActivePlayModeDataBuilder.BuildData<AddressablesPlayModeBuildResult>(new AddressablesDataBuilderInput(addressables));
            Assert.That(built.Error, Is.Null.Or.Empty);
            UIRoot.OverrideForTests(settings);
            UISdk.InstantTransitions = true;
            await UniTask.NextFrame();
        });

        [UnityTearDown]
        public IEnumerator TearDown() => UniTask.ToCoroutine(async () => {
            TestPopup.Creating = null;
            try { Object.Destroy(UIRoot.Current.gameObject); }
            catch (InvalidOperationException) { }
            await UniTask.NextFrame();
            UIAddressables.Remove(settings, guid);
            UIAddressables.Settings.ActivePlayModeDataBuilderIndex = previousBuilder;
            AssetDatabase.DeleteAsset(folder);
            settings.backAction.Dispose();
            Object.Destroy(settings);
            await UniTask.NextFrame();
        });

        [UnityTest]
        public IEnumerator CreateWithoutPreloadOwnsOneReferenceUntilDispose() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<TestPopup>();
            Assert.That(panel.PrefabMarker, Is.EqualTo(317));
            Assert.That(panel.gameObject.activeSelf, Is.False);
            var borrowed = await BorrowHandleAsync(guid);
            Assert.That(borrowed.IsValid(), Is.True);
            panel.Open();
            panel.Close();
            Assert.That(borrowed.IsValid(), Is.True, "Closing a reusable panel must retain its prefab.");
            panel.Dispose();
            panel.Dispose();
            Assert.That(borrowed.IsValid(), Is.False, "The instance's only load reference must be released.");
        });

        [UnityTest]
        public IEnumerator CopiedGroupHandlesAndMultipleLoadsCountIndependently() => UniTask.ToCoroutine(async () => {
            var resources = UIRoot.Current.Catalog;
            var first = await UISdk.LoadGroupAsync((UIGroup)GroupNumber);
            var copy = first;
            var second = await UISdk.LoadGroupAsync((UIGroup)GroupNumber);
            var borrowed = await BorrowHandleAsync(guid);
            Assert.That(resources.GroupHandleCount, Is.EqualTo(2));
            first.Dispose();
            copy.Dispose();
            Assert.That(resources.GroupHandleCount, Is.EqualTo(1));
            Assert.That(borrowed.IsValid(), Is.True);
            second.Dispose();
            Assert.That(resources.GroupHandleCount, Is.Zero);
            Assert.That(borrowed.IsValid(), Is.False);
            Assert.DoesNotThrow(default(UIGroupHandle).Dispose);
        });

        [UnityTest]
        public IEnumerator ReleasingGroupsKeepsInstancesAndTheirOwnReferencesAlive() => UniTask.ToCoroutine(async () => {
            var group = await UISdk.LoadGroupAsync((UIGroup)GroupNumber);
            var first = await UISdk.CreateAsync<TestPopup>();
            var second = await UISdk.CreateAsync<TestPopup>();
            var borrowed = await BorrowHandleAsync(guid);
            group.Dispose();
            Assert.That(borrowed.IsValid(), Is.True);
            first.Open();
            second.Open();
            first.Dispose();
            Assert.That(borrowed.IsValid(), Is.True);
            second.Dispose();
            Assert.That(borrowed.IsValid(), Is.False);
        });


        [UnityTest]
        public IEnumerator InactivePanelAndAncestorsRejectCreateWithoutLeakingReferences() => UniTask.ToCoroutine(async () => {
            var root = UIRoot.Current;
            var panel = root.panel.gameObject;
            foreach (var inactive in new[] { panel, panel.transform.parent.gameObject, root.gameObject }.Distinct()) {
                var group = await UISdk.LoadGroupAsync((UIGroup)GroupNumber);
                var borrowed = await BorrowHandleAsync(guid);
                inactive.SetActive(false);
                try {
                    var rejected = false;
                    try { await UISdk.CreateAsync<TestPopup>(); }
                    catch (InvalidOperationException ex) { rejected = ex.Message.Contains("inactive"); }
                    Assert.That(rejected, Is.True);
                    Assert.That(root.LivePanelCount, Is.Zero);
                    group.Dispose();
                    Assert.That(borrowed.IsValid(), Is.False, "A rejected Create must not retain a prefab reference.");
                } finally { inactive.SetActive(true); group.Dispose(); }
            }
        });


        [UnityTest]
        public IEnumerator PanelDeactivatedWhileCreateIsPendingRollsBackWithoutActivation() => UniTask.ToCoroutine(async () => {
            var root = UIRoot.Current;
            var panel = root.panel.gameObject;
            var group = await UISdk.LoadGroupAsync((UIGroup)GroupNumber);
            var borrowed = await BorrowHandleAsync(guid);
            var pending = UISdk.CreateAsync<TestPopup>();
            panel.SetActive(false);
            try {
                var rejected = false;
                try { await pending; }
                catch (InvalidOperationException ex) { rejected = ex.Message.Contains("inactive"); }
                Assert.That(rejected, Is.True);
                group.Dispose();
                Assert.That(borrowed.IsValid(), Is.False);
                Assert.That(root.LivePanelCount, Is.Zero);
                await UniTask.NextFrame();
                Assert.That(root.GetComponentsInChildren<TestPopup>(true), Is.Empty);
            } finally { panel.SetActive(true); group.Dispose(); }
        });

        [UnityTest]
        public IEnumerator PanelDeactivatedByCloneAwakeRollsBackTheCloneAndLease() => UniTask.ToCoroutine(async () => {
            var root = UIRoot.Current;
            var panel = root.panel.gameObject;
            var group = await UISdk.LoadGroupAsync((UIGroup)GroupNumber);
            var borrowed = await BorrowHandleAsync(guid);
            TestPopup.Creating = () => panel.SetActive(false);
            try {
                var rejected = false;
                try { await UISdk.CreateAsync<TestPopup>(); }
                catch (InvalidOperationException ex) { rejected = ex.Message.Contains("activation failed"); }
                Assert.That(rejected, Is.True);
                group.Dispose();
                Assert.That(borrowed.IsValid(), Is.False);
                Assert.That(root.LivePanelCount, Is.Zero);
                await UniTask.NextFrame();
                Assert.That(root.GetComponentsInChildren<TestPopup>(true), Is.Empty);
            } finally { TestPopup.Creating = null; panel.SetActive(true); group.Dispose(); }
        });

        [UnityTest]
        public IEnumerator ExternalDestroyReleasesTheInstanceReference() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<TestPopup>();
            var borrowed = await BorrowHandleAsync(guid);
            Object.Destroy(panel.gameObject);
            await UniTask.NextFrame();
            Assert.That(borrowed.IsValid(), Is.False);
        });

        [UnityTest]
        public IEnumerator RootShutdownReleasesGroupsAndInstancesAndOldHandlesStaySafe() => UniTask.ToCoroutine(async () => {
            var group = await UISdk.LoadGroupAsync((UIGroup)GroupNumber);
            var panel = await UISdk.CreateAsync<TestPopup>();
            var borrowed = await BorrowHandleAsync(guid);
            Object.Destroy(UIRoot.Current.gameObject);
            await UniTask.NextFrame();
            Assert.That(borrowed.IsValid(), Is.False);
            Assert.DoesNotThrow(group.Dispose);
            Assert.DoesNotThrow(panel.Dispose);
        });

        [UnityTest]
        public IEnumerator CanceledCreateAndGroupLeaveNoRetainedLoads() => UniTask.ToCoroutine(async () => {
            using var cts = new CancellationTokenSource();
            var create = UISdk.CreateAsync<TestPopup>(cts.Token);
            cts.Cancel();
            var canceled = false;
            try { await create; }
            catch (OperationCanceledException) { canceled = true; }
            Assert.That(canceled, Is.True);
            var canceledGroup = false;
            try { await UISdk.LoadGroupAsync((UIGroup)GroupNumber, cts.Token); }
            catch (OperationCanceledException) { canceledGroup = true; }
            Assert.That(canceledGroup, Is.True);
            Assert.That(UIRoot.Current.Catalog.GroupHandleCount, Is.Zero);
            await UniTask.NextFrame();
            var handle = Addressables.LoadAssetAsync<GameObject>(guid);
            await UniTask.WaitUntil(() => handle.IsDone);
            Addressables.Release(handle);
            Assert.That(handle.IsValid(), Is.False);
        });

        [UnityTest]
        public IEnumerator PendingGroupCancellationReleasesItsLoads() => UniTask.ToCoroutine(async () => {
            using var cts = new CancellationTokenSource();
            var pending = UISdk.LoadGroupAsync((UIGroup)GroupNumber, cts.Token);
            cts.Cancel();
            var canceled = false;
            try { await pending; }
            catch (OperationCanceledException) { canceled = true; }
            Assert.That(canceled, Is.True);
            Assert.That(UIRoot.Current.Catalog.GroupHandleCount, Is.Zero);
            var borrowed = await BorrowHandleAsync(guid);
            Assert.That(borrowed.IsValid(), Is.False);
        });

        [UnityTest]
        public IEnumerator FailingOnCloseStillReleasesTheInstanceReference() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<TestPopup>();
            var borrowed = await BorrowHandleAsync(guid);
            panel.Open();
            var error = new InvalidOperationException("addressable close failure");
            panel.Closed = () => { Assert.That(borrowed.IsValid(), Is.True, "Teardown still owns the template."); throw error; };
            Assert.That(Assert.Throws<InvalidOperationException>(panel.Dispose), Is.SameAs(error));
            Assert.That(borrowed.IsValid(), Is.False);
            Assert.DoesNotThrow(panel.Dispose);
        });

        [UnityTest]
        public IEnumerator OverlappingAndEmptyGroupsHaveSeparateIdempotentHandles() => UniTask.ToCoroutine(async () => {
            settings.groups.Add(new UISettings.Group { number = GroupNumber + 1, name = "OtherUseCase", elementGuids = new() { guid } });
            settings.groups.Add(new UISettings.Group { number = GroupNumber + 2, name = "Empty" });
            UIRoot.OverrideForTests(settings);
            var first = await UISdk.LoadGroupAsync((UIGroup)GroupNumber);
            var other = await UISdk.LoadGroupAsync((UIGroup)(GroupNumber + 1));
            var empty = await UISdk.LoadGroupAsync((UIGroup)(GroupNumber + 2));
            var borrowed = await BorrowHandleAsync(guid);
            Assert.That(UIRoot.Current.Catalog.GroupHandleCount, Is.EqualTo(3));
            first.Dispose();
            empty.Dispose();
            empty.Dispose();
            Assert.That(UIRoot.Current.Catalog.GroupHandleCount, Is.EqualTo(1));
            Assert.That(borrowed.IsValid(), Is.True);
            other.Dispose();
            Assert.That(borrowed.IsValid(), Is.False);
        });

        [UnityTest]
        public IEnumerator MissingPanelAndGroupExplainHowToRegisterThem() => UniTask.ToCoroutine(async () => {
            Exception missing = null;
            try { await UISdk.CreateAsync<UnregisteredPopup>(); }
            catch (InvalidOperationException ex) { missing = ex; }
            Assert.That(missing, Is.Not.Null);
            Assert.That(missing.Message, Does.Contain(typeof(UnregisteredPopup).FullName).And.Contain("Project Settings > RiseOn > UI"));
            Exception group = null;
            try { await UISdk.LoadGroupAsync((UIGroup)123); }
            catch (InvalidOperationException ex) { group = ex; }
            Assert.That(group, Is.Not.Null);
            Assert.That(group.Message, Does.Contain("123").And.Contain("Project Settings > RiseOn > UI"));
        });

        [UnityTest]
        public IEnumerator CreateCanceledBeforeLoadAndDuringCloneInitializationRollsBack() => UniTask.ToCoroutine(async () => {
            using var before = new CancellationTokenSource();
            before.Cancel();
            Assert.That(await UISdk.CreateAsync<TestPopup>(before.Token).SuppressCancellationThrow(), Is.EqualTo((true, (TestPopup)null)));
            using var during = new CancellationTokenSource();
            TestPopup.Creating = during.Cancel;
            var result = await UISdk.CreateAsync<TestPopup>(during.Token).SuppressCancellationThrow();
            TestPopup.Creating = null;
            Assert.That(result.IsCanceled, Is.True);
            await UniTask.NextFrame();
            var borrowed = await BorrowHandleAsync(guid);
            Assert.That(borrowed.IsValid(), Is.False);
            Assert.That(UIRoot.Current.GetComponentsInChildren<TestPopup>(true), Is.Empty);
        });

        [UnityTest]
        public IEnumerator ConcurrentGroupWaitersCancelOnlyTheirOwnLoads() => UniTask.ToCoroutine(async () => {
            using var cts = new CancellationTokenSource();
            var canceled = UISdk.LoadGroupAsync((UIGroup)GroupNumber, cts.Token);
            var survivor = UISdk.LoadGroupAsync((UIGroup)GroupNumber);
            cts.Cancel();
            var result = await canceled.SuppressCancellationThrow();
            Assert.That(result.IsCanceled, Is.True);
            var handle = await survivor;
            var borrowed = await BorrowHandleAsync(guid);
            Assert.That(UIRoot.Current.Catalog.GroupHandleCount, Is.EqualTo(1));
            Assert.That(borrowed.IsValid(), Is.True);
            handle.Dispose();
            Assert.That(borrowed.IsValid(), Is.False);
        });

        [UnityTest]
        public IEnumerator PendingCreateAndGroupRollbackOnRootReplacementAndOldHandlesDoNotTouchNewRoot() => UniTask.ToCoroutine(async () => {
            var pending = UISdk.CreateAsync<TestPopup>();
            var pendingGroup = UISdk.LoadGroupAsync((UIGroup)GroupNumber);
            UIRoot.OverrideForTests(settings);
            Assert.That((await pending.SuppressCancellationThrow()).IsCanceled, Is.True);
            Assert.That((await pendingGroup.SuppressCancellationThrow()).IsCanceled, Is.True);
            var old = await UISdk.LoadGroupAsync((UIGroup)GroupNumber);
            UIRoot.OverrideForTests(settings);
            var current = await UISdk.LoadGroupAsync((UIGroup)GroupNumber);
            old.Dispose();
            Assert.That(UIRoot.Current.Catalog.GroupHandleCount, Is.EqualTo(1));
            var borrowed = await BorrowHandleAsync(guid);
            current.Dispose();
            Assert.That(borrowed.IsValid(), Is.False);
        });

        [UnityTest]
        public IEnumerator RuntimeMetadataMismatchReleasesLoadedPrefab() => UniTask.ToCoroutine(async () => {
            settings.catalog[0].typeName = typeof(UnregisteredPopup).FullName;
            UIRoot.OverrideForTests(settings);
            Exception failure = null;
            try { await UISdk.CreateAsync<UnregisteredPopup>(); }
            catch (InvalidOperationException ex) { failure = ex; }
            Assert.That(failure, Is.Not.Null);
            Assert.That(failure.Message, Does.Contain("Invalid UI prefab").And.Contain("Project Settings > RiseOn > UI"));
            var borrowed = await BorrowHandleAsync(guid);
            Assert.That(borrowed.IsValid(), Is.False);
        });

        [UnityTest]
        public IEnumerator PartialGroupFailureRollsBackOnlyItsOwnLeases() => UniTask.ToCoroutine(async () => {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));
            var second = PrefabUtility.SaveAsPrefabAsset(prefab, folder + "/WrongType.prefab");
            var secondGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(second));
            UIAddressables.Register(settings, secondGuid);
            try {
                settings.catalog.Add(new UISettings.Element { guid = secondGuid, typeName = typeof(UnregisteredPopup).FullName, assemblyName = typeof(UnregisteredPopup).Assembly.GetName().Name });
                settings.groups.Add(new UISettings.Group { number = GroupNumber + 1, name = "Partial", elementGuids = new() { guid, secondGuid } });
                var addressables = UIAddressables.Settings;
                addressables.ActivePlayModeDataBuilder.BuildData<AddressablesPlayModeBuildResult>(new AddressablesDataBuilderInput(addressables));
                UIRoot.OverrideForTests(settings);
                var retained = await UISdk.LoadGroupAsync((UIGroup)GroupNumber);
                Exception failure = null;
                try { await UISdk.LoadGroupAsync((UIGroup)(GroupNumber + 1)); }
                catch (InvalidOperationException ex) { failure = ex; }
                Assert.That(failure, Is.Not.Null);
                Assert.That(failure.Message, Does.Contain("Invalid UI prefab"));
                Assert.That(UIRoot.Current.Catalog.GroupHandleCount, Is.EqualTo(1));
                var firstBorrowed = await BorrowHandleAsync(guid);
                var secondBorrowed = await BorrowHandleAsync(secondGuid);
                Assert.That(firstBorrowed.IsValid(), Is.True);
                Assert.That(secondBorrowed.IsValid(), Is.False);
                retained.Dispose();
                Assert.That(firstBorrowed.IsValid(), Is.False);
            } finally { UIAddressables.Remove(settings, secondGuid); }
        });

        [UnityTest]
        public IEnumerator RootShutdownDuringCloneActivationRollsBackBeforeLeaseHandoff() => UniTask.ToCoroutine(async () => {
            TestPopup.Creating = () => UIRoot.OverrideForTests(settings);
            var result = await UISdk.CreateAsync<TestPopup>().SuppressCancellationThrow();
            TestPopup.Creating = null;
            Assert.That(result.IsCanceled, Is.True);
            await UniTask.NextFrame();
            var borrowed = await BorrowHandleAsync(guid);
            Assert.That(borrowed.IsValid(), Is.False);
            Assert.That(UIRoot.Current.GetComponentsInChildren<TestPopup>(true), Is.Empty);
        });

        private static async UniTask<AsyncOperationHandle<GameObject>> BorrowHandleAsync(string guid) {
            // A copied handle observes the shared operation without retaining another load reference.
            var handle = Addressables.LoadAssetAsync<GameObject>(guid);
            await UniTask.WaitUntil(() => handle.IsDone);
            Assert.That(handle.Status, Is.EqualTo(AsyncOperationStatus.Succeeded));
            Addressables.Release(handle);
            // Addressables retains a completed operation until its deferred completion callbacks run.
            await UniTask.NextFrame();
            return handle;
        }
    }
}