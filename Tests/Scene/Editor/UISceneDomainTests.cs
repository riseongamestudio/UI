using System;
using System.Collections;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using RiseOn.Scene;
using RiseOn.UI.Editor;
using RiseOn.UI.Scene.Tests;
using RiseOn.UI.Tests;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace RiseOn.UI.Scene.Editor.Tests {
    [PrebuildSetup(typeof(UISceneFixtureSetup)), PostBuildCleanup(typeof(UISceneFixtureSetup))]
    public sealed class UISceneDomainTests {
        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator TwoPlaySessionsWithoutDomainReloadKeepOneFreshSceneGroupOwner() {
            if (!UISceneFixtureSetup.IsDisposableHost) Assert.Ignore("Scene generator tests require the disposable host marker in the harness-created project.");
            if (SystemInfo.graphicsDeviceType is UnityEngine.Rendering.GraphicsDeviceType.Null)
                Assert.Ignore("Scene GUI lane: entering Play requires a rendered frame for Scene's render barrier.");
            // This test deliberately stays in the same domain. No source changes or compilation are needed.
            if (EditorApplication.isCompiling)
                Assert.Ignore("Scene GUI domain lane: start with a settled Editor; an active compilation can reload this test's domain.");
            var previousEnabled = EditorSettings.enterPlayModeOptionsEnabled;
            var previousOptions = EditorSettings.enterPlayModeOptions;
            const string ReceiptKey = "SceneDomain";
            var settings = UISettingsProvider.Find();
            PersistedSettingsFixture.Begin(ReceiptKey, settings != null ? AssetDatabase.GetAssetPath(settings) : UISettingsProvider.AssetPath);
            var target = new SceneId(AssetDatabase.AssetPathToGUID(UISceneFixtureSetup.Folder + "/A.unity"));
            try {
                if (settings == null) { UISettingsProvider.PlanCreateSettings().Apply(); settings = UISettingsProvider.Find(); }
                UISceneLeaseObservation.Register(settings, UISceneFixtureSetup.Folder);
                if (!settings.groups.Exists(group => group.number is 741)) settings.groups.Add(new UISettings.Group { number = 741, name = "Acceptance", elementGuids = new() { UISceneLeaseObservation.First } });
                EditorSettings.enterPlayModeOptionsEnabled = true;
                EditorSettings.enterPlayModeOptions = EnterPlayModeOptions.DisableDomainReload;
                settings.scenePreloads.Clear();
                settings.scenePreloads.Add(new UISettings.ScenePreload { sceneGuid = target.Guid, groups = new() { (UIGroup)741 } });
                PersistedSettingsFixture.Save(settings);
                var process = System.Diagnostics.Process.GetCurrentProcess().Id;
                var domain = AppDomain.CurrentDomain;
                UISceneOwnershipObservation previous = null;
                for (var run = 0; run < 2; run++) {
                    new RiseOn.Bootstrap.Testing.BootTestSetup().Setup();
                    yield return new EnterPlayMode(false);
                    Application.runInBackground = true;
                    Assert.That(System.Diagnostics.Process.GetCurrentProcess().Id, Is.EqualTo(process));
                    Assert.That(AppDomain.CurrentDomain, Is.SameAs(domain));
                    Assert.That(settings.scenePreloads.Count, Is.EqualTo(1));
                    Assert.That(settings.scenePreloads[0].sceneGuid, Is.EqualTo(target.Guid));
                    Assert.That(settings.scenePreloads[0].groups, Is.EqualTo(new[] { (UIGroup)741 }));
                    var startup = UISceneOwnershipObservation.Capture().AssertOwners(0, 0, 0);
                    Assert.That(startup.Pending, Is.Empty);
                    Assert.That(startup.Scenes, Is.Empty, "SubsystemRegistration must reset actual module maps.");
                    Assert.That(startup.Registration, Is.Not.Null);
                    if (previous != null) {
                        Assert.That(startup.Root, Is.Not.SameAs(previous.Root));
                        Assert.That(startup.Catalog, Is.Not.SameAs(previous.Catalog));
                        Assert.That(startup.Registration, Is.Not.SameAs(previous.Registration));
                        previous.AssertReleased();
                    }
                    var effect = new GameObject("Domain reload transition").AddComponent<UISceneTestTransition>();
                    UnityEngine.Object.DontDestroyOnLoad(effect.gameObject);
                    var options = new SceneOptions { Transition = effect };
                    var task = SceneSdk.LoadAsync(target, options).AsTask();
                    if (task.IsCompleted && task.Result.Code is SceneCode.AlreadyCurrent) task = SceneSdk.ReloadAsync(options).AsTask();
                    while (!task.IsCompleted) yield return null;
                    Assert.That(task.IsCompleted, Is.True, "Scene did not settle: " + SceneSdk.Snapshot.Phase);
                    Assert.That(task.Result.Code, Is.EqualTo(SceneCode.Succeeded), task.Result.ToString());
                    var accepted = UISceneOwnershipObservation.Capture().AssertOwners(1, 1, 0).AssertSettled(task.Result.Value, 1);
                    Assert.That(accepted.Root, Is.SameAs(startup.Root));
                    Assert.That(accepted.Catalog, Is.SameAs(startup.Catalog));
                    Assert.That(accepted.Registration, Is.SameAs(startup.Registration));
                    Assert.That(UISdk.IsInputBlocked, Is.False);
                    UISceneOwnershipObservation.Capture().AssertOwners(1, 1, 0).AssertSameOwners(accepted);
                    // Negative control: two acquisitions of one GUID must never look like one owner.
                    var duplicateLoad = accepted.Catalog.LoadGroupAsync((UIGroup)741, System.Threading.CancellationToken.None);
                    while (duplicateLoad.Status is Cysharp.Threading.Tasks.UniTaskStatus.Pending) yield return null;
                    var duplicate = duplicateLoad.GetAwaiter().GetResult();
                    try {
                        var control = UISceneOwnershipObservation.Capture();
                        Assert.That(control.Groups.Length, Is.EqualTo(2));
                        var owners = System.Linq.Enumerable.ToArray(control.Leases);
                        Assert.That(owners.Length, Is.EqualTo(2));
                        Assert.That(owners[0], Is.Not.SameAs(owners[1]));
                        Assert.That(owners[0].Prefab, Is.SameAs(owners[1].Prefab));
                        Assert.Throws<AssertionException>(() => control.AssertOwners(1, 1, 0));
                    } finally { duplicate.Dispose(); }
                    UISceneOwnershipObservation.Capture().AssertOwners(1, 1, 0).AssertSameOwners(accepted);
                    yield return new ExitPlayMode();
                    LogAssert.NoUnexpectedReceived();
                    Assert.That(UIRoot.Available, Is.Null);
                    Assert.That(accepted.Catalog.IsDisposed, Is.True);
                    accepted.AssertReleased();
                    var exited = UISceneOwnershipObservation.Capture();
                    TestContext.WriteLine($"UIOWN exit session={run + 1} closedAssociationRows={exited.Scenes.Length} pendingRows={exited.Pending.Length}");
                    previous = accepted;
                }
            } finally {
                if (EditorApplication.isPlaying) EditorApplication.isPlaying = false;
                EditorSettings.enterPlayModeOptionsEnabled = previousEnabled;
                EditorSettings.enterPlayModeOptions = previousOptions;
                UISceneLeaseObservation.Remove(settings);
                PersistedSettingsFixture.Restore(ReceiptKey);
                new RiseOn.Bootstrap.Testing.BootTestSetup().Cleanup();
            }
        }
    }
}