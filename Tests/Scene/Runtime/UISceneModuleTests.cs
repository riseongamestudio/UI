using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using RiseOn.Scene;
using RiseOn.Serialization;
using RiseOn.UI.Editor;
using RiseOn.UI.Tests;
using UnityEditor;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace RiseOn.UI.Scene.Tests {
    [PrebuildSetup(typeof(UISceneFixtureSetup)), PostBuildCleanup(typeof(UISceneFixtureSetup)), Category("Gui")]
    public sealed class UISceneModuleTests {
        private const int FirstGroup = 901;
        private const int SecondGroup = 902;
        private UISettings settings;
        private AddressableAssetSettings previous;
        private AddressableAssetGroup fixtureGroup;
        private byte[] previousConfiguration;
        private SceneId a, b, c;
        private UISceneTestTransition transition;
        private string prefabGuid;
        private UISceneTestPopup popup;
        private SceneOptions Options => new() { Transition = transition };

        [OneTimeSetUp]
        public void KeepTheConfiguredAssetDatabaseLocator() {
            if (!UISceneFixtureSetup.IsDisposableHost) Assert.Ignore("Scene generator tests require the disposable host marker in the harness-created project.");
            if (Application.isBatchMode || SystemInfo.graphicsDeviceType is UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("Scene module GUI lane: Scene's render barrier needs an end-of-frame event.");
            previous = UITestLane.RequireAssetDatabase();
            previousConfiguration = File.ReadAllBytes(AssetDatabase.GetAssetPath(previous));
        }

        [OneTimeTearDown]
        public void RestoreTheResourceConfiguration() {
            if (previous == null) return;
            if (fixtureGroup != null) previous.RemoveGroup(fixtureGroup);
            var path = AssetDatabase.GetAssetPath(previous);
            File.WriteAllBytes(path, previousConfiguration);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
        }

        [UnitySetUp]
        public IEnumerator SetUp() => UniTask.ToCoroutine(async () => {
            // Unity's scene-based runner belongs to the source scene unless the fixture preserves it.
            // Use the test framework's documented controller GameObject name, through public APIs.
            var runner = GameObject.Find("Code-based tests runner");
            if (runner != null) Object.DontDestroyOnLoad(runner);
            Application.runInBackground = true;
            UISceneTestTransition.kind = SceneTransitionKind.Cover;
            UISceneTestTransition.exit = null;
            UISceneTestTransition.exitAsync = null;
            UISceneTestTransition.enter = null;
            UISceneTestTransition.gate = null;
            UISceneActivationProbe.activated = null;
            a = Id("A"); b = Id("B"); c = Id("C");
            settings = ScriptableObject.CreateInstance<UISettings>();
            if (fixtureGroup != null) settings.resourceGroupGuid = fixtureGroup.Guid;
            fixtureGroup = UIAddressables.EnsureGroup(settings, separate: true);
            Assert.That(fixtureGroup, Is.Not.Null);
            var template = new GameObject("ScenePopup", typeof(RectTransform), typeof(CanvasGroup));
            template.SetActive(false);
            try {
                template.AddComponent<UISceneTestPopup>().Configure();
                var prefab = UnityEditor.PrefabUtility.SaveAsPrefabAsset(template, UISceneFixtureSetup.Folder + "/ScenePopup.prefab");
                prefabGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(prefab));
            } finally { Object.Destroy(template); }
            UIAddressables.Register(settings, prefabGuid);
            settings.catalog.Add(new UISettings.Element { guid = prefabGuid, typeName = typeof(UISceneTestPopup).FullName, assemblyName = typeof(UISceneTestPopup).Assembly.GetName().Name });
            UISceneLeaseObservation.Register(settings, UISceneFixtureSetup.Folder);
            settings.groups.Add(new UISettings.Group { number = FirstGroup, name = "First", elementGuids = new() { UISceneLeaseObservation.First } });
            settings.groups.Add(new UISettings.Group { number = SecondGroup, name = "Second", elementGuids = new() { UISceneLeaseObservation.Second } });
            settings.scenePreloads.Add(new UISettings.ScenePreload { sceneGuid = a.Guid, groups = new() { (UIGroup)FirstGroup } });
            settings.scenePreloads.Add(new UISettings.ScenePreload { sceneGuid = b.Guid, groups = new() { (UIGroup)SecondGroup } });
            UIRoot.OverrideForTests(settings);
            Assert.That(UISceneLeaseObservation.RetainedAssets(), Is.Zero, "Existing scenes must not cause implicit preloads.");
            transition = new GameObject("Test scene transition").AddComponent<UISceneTestTransition>();
            Object.DontDestroyOnLoad(transition.gameObject);
            var load = await Finish(SceneSdk.Load(a, Options));
            if (load.Outcome is SceneOutcome.AlreadyCurrent) load = await Finish(SceneSdk.Reload(Options));
            Assert.That(load.Outcome, Is.EqualTo(SceneOutcome.Succeeded), load.Exception?.ToString() ?? load.Reason);
            Assert.That(UISceneLeaseObservation.RetainedAssets(), Is.EqualTo(1));

            static SceneId Id(string name) {
                return new SceneId(AssetDatabase.AssetPathToGUID(UISceneFixtureSetup.Folder + "/" + name + ".unity"));
            }

            static async UniTask<SceneResult> Finish(Task<SceneResult> task) {
                while (!task.IsCompleted) {
                    await UniTask.NextFrame();
                }
                return await task;
            }
        });

        [UnityTearDown]
        public IEnumerator TearDown() => UniTask.ToCoroutine(async () => {
            UISceneActivationProbe.activated = null;
            UISceneTestTransition.exit = null;
            UISceneTestTransition.exitAsync = null;
            UISceneTestTransition.enter = null;
            UISceneTestTransition.gate?.TrySetResult(true);
            UISceneTestTransition.gate = null;
            popup?.Dispose(); popup = null;
            if (transition != null) Object.Destroy(transition.gameObject);
            Object.Destroy(UIRoot.Current.gameObject);
            // A deliberately failed Scene presentation retains its safety cover by design.
            // Dispose only hosts created through this fixture's transition, before later UI tests run.
            UISceneTestTransition.ReleaseFixtureHosts();
            await UniTask.NextFrame();
            UISceneLeaseObservation.Remove(settings);
            UIAddressables.Remove(settings, prefabGuid);
            if (settings != null) Object.Destroy(settings);
            AssetDatabase.DeleteAsset(UISceneFixtureSetup.Folder + "/ScenePopup.prefab");
        });

        [UnityTest, Timeout(int.MaxValue), Order(0)]
        public IEnumerator SuccessfulSceneShowsConfiguredHudAtEndedAndNonePreservesIt() => UniTask.ToCoroutine(async () => {
            ConfigureHud();
            var entered = false;
            UISceneTestTransition.enter = _ => {
                entered = true;
                Assert.That(Object.FindObjectsByType<StubHud>(FindObjectsSortMode.None), Is.Empty, "HUD must wait until TransitionEnded.");
            };
            var result = await SceneSdk.Load(b, Options);
            Assert.That(result.Outcome, Is.EqualTo(SceneOutcome.Succeeded), result.Exception?.ToString());
            Assert.That(entered, Is.True);
            await UniTask.WaitUntil(() => Object.FindObjectsByType<StubHud>(FindObjectsSortMode.None).Any());
            var hud = Object.FindObjectsByType<StubHud>(FindObjectsSortMode.None).Single();
            var session = UISdk.ShowHud<StubHud>();
            Assert.That(await session.Shown, Is.True);
            UISceneTestTransition.enter = null;
            result = await SceneSdk.Load(c, Options);
            Assert.That(result.Outcome, Is.EqualTo(SceneOutcome.Succeeded), result.Exception?.ToString());
            Assert.That(UISceneLeaseObservation.RetainedAssets(), Is.Zero, "C has no preload mapping, so B's group, including the HUD prefab, was released.");
            Assert.That(hud != null && hud.gameObject.activeInHierarchy, Is.True);
            Assert.That(Object.FindObjectsByType<StubHud>(FindObjectsSortMode.None).Single(), Is.SameAs(hud));
            Assert.That(UISdk.ShowHud<StubHud>(), Is.SameAs(session), "None leaves the current HUD session alone.");
        });

        [UnityTest, Timeout(int.MaxValue), Order(0)]
        public IEnumerator FailedSceneWithConfiguredHudShowsNothing() => UniTask.ToCoroutine(async () => {
            ConfigureHud();
            UISceneTestTransition.exit = _ => throw new InvalidOperationException("HUD destination rejected");
            var result = await SceneSdk.Load(b, Options);
            Assert.That(result.Outcome, Is.EqualTo(SceneOutcome.Failed));
            Assert.That(result.Exception.ToString(), Does.Contain("HUD destination rejected"));
            await UniTask.NextFrame();
            Assert.That(Object.FindObjectsByType<StubHud>(FindObjectsInactive.Include, FindObjectsSortMode.None), Is.Empty);
        });

        private void ConfigureHud() {
            var path = "Packages/com.riseon.ui/Runtime/Elements/Hud/Hud.prefab";
            var hudGuid = AssetDatabase.AssetPathToGUID(path);
            UICatalogEditor.Add(settings, hudGuid);
            settings.groups.Single(group => group.number is SecondGroup).elementGuids.Add(hudGuid);
            settings.scenePreloads[1].hud = new SerType<Hud>(typeof(StubHud));
            UIRoot.OverrideForTests(settings);
        }

        [UnityTest, Timeout(int.MaxValue), Order(0)]
        public IEnumerator CoverPreloadsBeforeActivationClosesInstantlyAndBlocksBackThroughTheEnd() => UniTask.ToCoroutine(async () => {
            popup = await UISdk.CreateAsync<UISceneTestPopup>();
            var session = popup.Open(instant: true);
            var hiddenPhase = ScenePhase.Idle;
            popup.hidden = () => hiddenPhase = SceneSdk.Snapshot.Phase;
            var activationGroups = -1;
            var activationHidden = false;
            var blockedAtEnter = false;
            var sourceReleased = false;
            UISceneActivationProbe.activated = () => {
                activationGroups = UISceneLeaseObservation.RetainedAssets();
                activationHidden = session.Hidden.Status is UniTaskStatus.Succeeded && session.Hidden.GetAwaiter().GetResult();
            };
            UISceneTestTransition.exit = context => {
                Assert.That(UISceneLeaseObservation.RetainedAssets(), Is.EqualTo(2), "Prepare must precede native activation and Exit.");
                Assert.That(context.ResourceProgress, Is.EqualTo(1));
                Assert.That(context.TargetHandle.IsLoaded, Is.False);
                Assert.That(UISdk.IsInputBlocked, Is.True);
                Assert.That(UIRoot.Current.raycastBlocker.raycastTarget, Is.True);
                UISdk.BackAsync().GetAwaiter().GetResult();
                Assert.That(popup.backCount, Is.Zero);
                Assert.That(session.Result.Status, Is.EqualTo(UniTaskStatus.Pending));
            };
            UISceneTestTransition.enter = context => {
                sourceReleased = !context.SourceHandle.IsLoaded && UISceneLeaseObservation.RetainedAssets() is 1;
                blockedAtEnter = UISdk.IsInputBlocked;
            };
            var result = await SceneSdk.Load(b, Options);
            Assert.That(result.Outcome, Is.EqualTo(SceneOutcome.Succeeded), result.Exception?.ToString());
            Assert.That(activationGroups, Is.EqualTo(2));
            Assert.That(hiddenPhase, Is.EqualTo(ScenePhase.Covered), "Hidden must run inside the real Covered hook, before any asynchronous scene preparation or activation.");
            Assert.That(activationHidden, Is.True, "Covered must finish hiding synchronously.");
            Assert.That(sourceReleased, Is.True);
            Assert.That(blockedAtEnter, Is.True);
            Assert.That(UISdk.IsInputBlocked, Is.False);
            Assert.That(UIRoot.Current.raycastBlocker.raycastTarget, Is.False);
        });

        [UnityTest, Timeout(int.MaxValue), Order(0)]
        public IEnumerator ReloadSeparatesOldAndNewAcquisitionsByExactHandle() => UniTask.ToCoroutine(async () => {
            var old = SceneSdk.Current;
            var prepared = 0;
            SceneContext operation = null;
            UISceneTestTransition.exit = context => { operation = context; prepared = UISceneLeaseObservation.RetainedAssets(); };
            var result = await SceneSdk.Reload(Options);
            Assert.That(result.Outcome, Is.EqualTo(SceneOutcome.Succeeded), result.Exception?.ToString());
            Assert.That(prepared, Is.EqualTo(1), "Reload retains the same first asset while old and new scene instances overlap.");
            Assert.That(result.Handle.Id, Is.EqualTo(old.Id));
            Assert.That(result.Handle.Value, Is.Not.EqualTo(old.Value));
            Assert.That(old.IsLoaded, Is.False);
            Assert.That(UISceneLeaseObservation.RetainedAssets(), Is.EqualTo(1));
            UISceneModule.Unloaded(operation, old);
            Assert.That(UISceneLeaseObservation.RetainedAssets(), Is.EqualTo(1), "A repeated old-source notification cannot release the reloaded instance.");
            result = await SceneSdk.Load(c, Options);
            Assert.That(result.Outcome, Is.EqualTo(SceneOutcome.Succeeded), result.Exception?.ToString());
            Assert.That(UISceneLeaseObservation.RetainedAssets(), Is.Zero, "Leaving the reloaded scene must invalidate its released prefab handle.");
        });

        [UnityTest, Timeout(int.MaxValue), Order(0)]
        public IEnumerator AdditiveLoadAndExplicitUnloadRetainOnlyTheirExactSceneGroups() => UniTask.ToCoroutine(async () => {
            var current = SceneSdk.Current;
            var result = await SceneSdk.LoadAdditive(b, Options);
            Assert.That(result.Outcome, Is.EqualTo(SceneOutcome.Succeeded), result.Exception?.ToString());
            Assert.That(SceneSdk.Current, Is.EqualTo(current));
            Assert.That(UISceneLeaseObservation.RetainedAssets(), Is.EqualTo(2));
            result = await SceneSdk.Unload(result.Handle, Options);
            Assert.That(result.Outcome, Is.EqualTo(SceneOutcome.Succeeded), result.Exception?.ToString());
            Assert.That(UISceneLeaseObservation.RetainedAssets(), Is.EqualTo(1));
            Assert.That(current.IsLoaded, Is.True);
            Assert.That(UISdk.IsInputBlocked, Is.False);
        });

        [UnityTest, Timeout(int.MaxValue), Order(0)]
        public IEnumerator ContinuousNeverInventsCoveredAndUnmappedTargetCompletesAtOne() => UniTask.ToCoroutine(async () => {
            popup = await UISdk.CreateAsync<UISceneTestPopup>();
            var session = popup.Open(instant: true);
            UISceneTestTransition.kind = SceneTransitionKind.Continuous;
            UISceneTestTransition.enter = context => {
                Assert.That(context.ResourceProgress, Is.EqualTo(1));
                Assert.That(float.IsFinite(context.ResourceProgress), Is.True);
                Assert.That(session.Result.Status, Is.EqualTo(UniTaskStatus.Pending));
                Assert.That(context.SourceHandle.IsLoaded, Is.True);
                Assert.That(UISdk.IsInputBlocked, Is.True);
            };
            var result = await SceneSdk.Load(c, Options);
            Assert.That(result.Outcome, Is.EqualTo(SceneOutcome.Succeeded), result.Exception?.ToString());
            Assert.That(session.Result.Status, Is.EqualTo(UniTaskStatus.Pending));
            Assert.That(UISceneLeaseObservation.RetainedAssets(), Is.Zero);
            Assert.That(UISdk.IsInputBlocked, Is.False);
        });

        [UnityTest, Timeout(int.MaxValue), Order(0)]
        public IEnumerator PrepareErrorReleasesEarlierGroupAcquisitionsAndTheInputLease() => UniTask.ToCoroutine(async () => {
            settings.scenePreloads[1].groups.Add((UIGroup)997);
            UIRoot.OverrideForTests(settings);
            var result = await SceneSdk.Load(b, Options);
            Assert.That(result.Outcome, Is.EqualTo(SceneOutcome.Failed));
            Assert.That(result.Exception.ToString(), Does.Contain("997"));
            Assert.That(UISceneLeaseObservation.RetainedAssets(), Is.Zero);
            Assert.That(UISdk.IsInputBlocked, Is.False);
            Assert.That(SceneSdk.Current.Id, Is.EqualTo(a));
            var borrowed = await Borrow(prefabGuid);
            Assert.That(borrowed.IsValid(), Is.False);

            static async UniTask<AsyncOperationHandle<GameObject>> Borrow(string guid) {
                var handle = Addressables.LoadAssetAsync<GameObject>(guid);
                await UniTask.WaitUntil(() => handle.IsDone);
                Assert.That(handle.Status, Is.EqualTo(AsyncOperationStatus.Succeeded));
                Addressables.Release(handle);
                await UniTask.NextFrame();
                return handle;
            }
        });

        [UnityTest, Timeout(int.MaxValue), Order(0)]
        public IEnumerator FailureAfterPrepareReleasesUnacceptedDestinationAndKeepsTheSource() => UniTask.ToCoroutine(async () => {
            UISceneTestTransition.exit = _ => throw new InvalidOperationException("Exit failed after Prepare");
            var result = await SceneSdk.Load(b, Options);
            Assert.That(result.Outcome, Is.EqualTo(SceneOutcome.Failed));
            Assert.That(result.Exception.ToString(), Does.Contain("Exit failed after Prepare"));
            Assert.That(UISceneLeaseObservation.RetainedAssets(), Is.EqualTo(1));
            Assert.That(SceneSdk.Current.Id, Is.EqualTo(a));
            Assert.That(UISdk.IsInputBlocked, Is.False);
        });

        [UnityTest, Timeout(int.MaxValue), Order(0)]
        public IEnumerator CancelAfterPrepareRollsBackDestinationWhilePreservingSourceLease() => UniTask.ToCoroutine(async () => {
            using var cancellation = new CancellationTokenSource();
            UISceneTestTransition.exit = _ => cancellation.Cancel();
            var result = await SceneSdk.Load(b, Options, cancellation.Token);
            Assert.That(result.Outcome, Is.EqualTo(SceneOutcome.Canceled), result.Exception?.ToString());
            Assert.That(UISceneLeaseObservation.RetainedAssets(), Is.EqualTo(1));
            Assert.That(UISdk.IsInputBlocked, Is.False);
        });

        [UnityTest, Timeout(int.MaxValue), Order(0)]
        public IEnumerator CancellationInsidePrepareRollsBackEveryHandleFromThatCall() => UniTask.ToCoroutine(async () => {
            settings.scenePreloads[1].groups.Add((UIGroup)FirstGroup);
            UIRoot.OverrideForTests(settings);
            var checkedRollback = false;
            UISceneTestTransition.exitAsync = async context => {
                using var cancellation = new CancellationTokenSource();
                var before = UISceneLeaseObservation.RetainedAssets();
                var progress = new CancelProgress(cancellation);
                var canceled = false;
                try { await UISceneModule.Prepare(context, cancellation.Token, progress); }
                catch (OperationCanceledException) { canceled = true; }
                Assert.That(canceled, Is.True);
                Assert.That(progress.partial, Is.True);
                Assert.That(UISceneLeaseObservation.RetainedAssets(), Is.EqualTo(before));
                checkedRollback = true;
            };
            var result = await SceneSdk.Load(b, Options);
            Assert.That(result.Outcome, Is.EqualTo(SceneOutcome.Succeeded), result.Exception?.ToString());
            Assert.That(checkedRollback, Is.True);
            Assert.That(UISceneLeaseObservation.RetainedAssets(), Is.EqualTo(2));
            Assert.That(UISdk.IsInputBlocked, Is.False);
            UISceneTestTransition.exitAsync = null;
            result = await SceneSdk.Load(c, Options);
            Assert.That(result.Outcome, Is.EqualTo(SceneOutcome.Succeeded), result.Exception?.ToString());
            Assert.That(UISceneLeaseObservation.RetainedAssets(), Is.Zero, "A canceled Prepare must not leave an extra reference after accepted scene leases release.");
        });

        [UnityTest, Timeout(int.MaxValue), Order(0)]
        public IEnumerator InputReleaseErrorsRemainObservableAfterDestinationRollback() => UniTask.ToCoroutine(async () => {
            void Listener(bool blocked) { if (!blocked) throw new InvalidOperationException("Input observer failed"); }
            UISdk.InputBlockedChanged += Listener;
            UISceneTestTransition.exit = _ => throw new InvalidOperationException("Exit failed");
            try {
                var result = await SceneSdk.Load(b, Options);
                Assert.That(result.Outcome, Is.EqualTo(SceneOutcome.Failed));
                Assert.That(result.Exception, Is.InstanceOf<AggregateException>());
                Assert.That(result.Exception.ToString(), Does.Contain("Input observer failed").And.Contain("Exit failed"));
                Assert.That(UISceneLeaseObservation.RetainedAssets(), Is.EqualTo(1));
                Assert.That(UISdk.IsInputBlocked, Is.False);
            } finally { UISdk.InputBlockedChanged -= Listener; }
        });

        private sealed class CancelProgress : IProgress<float> {
            private readonly CancellationTokenSource cancellation;
            internal bool partial;
            internal CancelProgress(CancellationTokenSource cancellation) { this.cancellation = cancellation; }
            public void Report(float value) {
                Assert.That(float.IsFinite(value) && value >= 0 && value <= 1, Is.True);
                if (value <= 0 || value >= 1) return;
                partial = true;
                cancellation.Cancel();
            }
        }

        [UnityTest, Timeout(int.MaxValue), Order(0)]
        public IEnumerator EmptyConfigurationLeavesInputPanelsAndResourcesAlone() => UniTask.ToCoroutine(async () => {
            settings.scenePreloads.Clear();
            UIRoot.OverrideForTests(settings);
            popup = await UISdk.CreateAsync<UISceneTestPopup>();
            var session = popup.Open(instant: true);
            UISceneTestTransition.exit = _ => Assert.That(UISdk.IsInputBlocked, Is.False);
            var result = await SceneSdk.Load(b, Options);
            Assert.That(result.Outcome, Is.EqualTo(SceneOutcome.Succeeded), result.Exception?.ToString());
            Assert.That(UISceneLeaseObservation.RetainedAssets(), Is.Zero);
            Assert.That(session.Result.Status, Is.EqualTo(UniTaskStatus.Pending));
            Assert.That(UISdk.IsInputBlocked, Is.False);
        });

        [UnityTest, Timeout(int.MaxValue), Order(999)]
        public IEnumerator FailureAfterActivationRetainsTheLoadedDestinationAndStillReleasesInput() => UniTask.ToCoroutine(async () => {
            ConfigureHud();
            UISceneTestTransition.enter = _ => throw new InvalidOperationException("Destination presentation failed");
            var result = await SceneSdk.Load(b, Options);
            Assert.That(result.Outcome, Is.EqualTo(SceneOutcome.Failed));
            Assert.That(result.Exception.ToString(), Does.Contain("Destination presentation failed"));
            Assert.That(result.Handle.IsLoaded, Is.True);
            Assert.That(result.Handle.Id, Is.EqualTo(b));
            Assert.That(Object.FindObjectsByType<StubHud>(FindObjectsInactive.Include, FindObjectsSortMode.None), Is.Empty, "An activated destination with a failed presentation must not show its HUD.");
            Assert.That(UISceneLeaseObservation.RetainedAssets(), Is.EqualTo(1), "A destination that remains loaded still owns its preload handles.");
            Assert.That(UISdk.IsInputBlocked, Is.False);
        });

    }
}