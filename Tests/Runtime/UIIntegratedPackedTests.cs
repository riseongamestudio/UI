using System;
using System.Collections;
using System.Linq;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace RiseOn.UI.Tests {
    [Category("Packed"), Category("PackedOnly")]
    public sealed class UIIntegratedPackedTests {
        private UISettings settings;
        [UnitySetUp]
        public IEnumerator SetUp() {
            UITestLane.RequirePacked();
            settings = UISettings.Load();
            Assert.That(settings.catalog.Count, Is.EqualTo(5), "The packed profile must build the integrated catalog first.");
            UIRoot.OverrideForTests(settings);
            UISdk.InstantTransitions = true;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown() {
            if (settings == null) yield break;
            Object.Destroy(UIRoot.Current.gameObject);
            settings = null;
            yield return null;
        }

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator PackedCatalogCreatesPanelsHudAndDeclaredWidgetFromBundles() => UniTask.ToCoroutine(async () => {
            var popup = await UISdk.CreateAsync<StubPopup>();
            try {
                var session = popup.Open();
                Assert.That(await session.Shown, Is.True);
                Assert.That(UIRoot.Current.GetComponentInChildren<StubWidget>(true), Is.Not.Null);
                Assert.That(await UISdk.ShowHud<StubHud>().Shown, Is.True);
                var entry = settings.catalog.Find(element => element.typeName == typeof(StubPopup).FullName);
                var locations = Addressables.LoadResourceLocationsAsync(entry.guid, typeof(GameObject));
                try {
                    await locations.ToUniTask();
                    Debug.Log("PACKED_LOCATORS " + string.Join(" | ", Addressables.ResourceLocators.Select(locator => locator.LocatorId)));
                    var descriptions = string.Join("\n", locations.Result.Select(location => $"{location.ProviderId} {location.InternalId} {location.PrimaryKey} {location.ResourceType.FullName}"));
                    // The managed address equals its GUID. Addressables emits both keys, so count physical identities.
                    Assert.That(locations.Result.Select(location => (location.InternalId, location.ProviderId, location.ResourceType)).Distinct().Count(), Is.EqualTo(1), descriptions);
                    foreach (var location in locations.Result) {
                        Assert.That(location.ProviderId, Does.Contain("BundledAssetProvider"));
                        Assert.That(location.Dependencies, Is.Not.Empty);
                    }
                } finally { Addressables.Release(locations); }
                var style = new FloatTextStyle { showDuration = .02f, holdDuration = .02f, hideDuration = .02f };
                var low = UISdk.ShowFloatText("Packed +1", FloatTextPosition.Anchor(popup.RectTF, Vector2.one), style);
                var high = UISdk.ShowFloatText("Packed +1", FloatTextPosition.Screen(new Vector2(100f, 100f)), style, FloatTextLayer.High);
                Assert.That(UIRoot.Current.floatTextLow.GetComponentsInChildren<TMPro.TextMeshProUGUI>().Length, Is.EqualTo(1));
                Assert.That(UIRoot.Current.floatTextHigh.GetComponentsInChildren<TMPro.TextMeshProUGUI>().Length, Is.EqualTo(1));
                foreach (var text in UIRoot.Current.floatTextLow.GetComponentsInChildren<TMPro.TextMeshProUGUI>()) Assert.That(text.raycastTarget, Is.False);
                foreach (var text in UIRoot.Current.floatTextHigh.GetComponentsInChildren<TMPro.TextMeshProUGUI>()) Assert.That(text.raycastTarget, Is.False);
                await UniTask.WhenAll(low.Completion, high.Completion);
                Assert.That(low.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
                Assert.That(high.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
                popup.Close();
                Assert.That(await session.Hidden, Is.True);
            } finally { popup.Dispose(); }
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator PackedNotificationsRetainIndependentReferencesAfterGroupRelease() => UniTask.ToCoroutine(async () => {
            var group = await UISdk.LoadGroupAsync((UIGroup)8801);
            var first = await UISdk.CreateToastAsync<SimpleToast>();
            var second = await UISdk.CreateToastAsync<SimpleToast>();
            var indicator = await UISdk.CreateBusyIndicatorAsync<SimpleBusyIndicator>();
            var toastReference = await Borrow<SimpleToast>();
            var indicatorReference = await Borrow<SimpleBusyIndicator>();
            try {
                group.Dispose();
                Assert.That(toastReference.IsValid(), Is.True);
                Assert.That(indicatorReference.IsValid(), Is.True);
                var toastSession = first.Show();
                await toastSession.Shown;
                first.Hide();
                await toastSession.Hidden;
                var indicatorSession = indicator.Show();
                indicator.Hide();
                await indicatorSession.Hidden;
                Assert.That(toastReference.IsValid(), Is.True);
                Assert.That(indicatorReference.IsValid(), Is.True);
                first.Dispose();
                Assert.That(toastReference.IsValid(), Is.True);
                second.Dispose();
                indicator.Dispose();
                Assert.That(toastReference.IsValid(), Is.False);
                Assert.That(indicatorReference.IsValid(), Is.False);
            } finally {
                group.Dispose();
                if (first != null) first.Dispose();
                if (second != null) second.Dispose();
                if (indicator != null) indicator.Dispose();
            }
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator PackedNotificationCancellationBeforeCreateLeavesNoClone() => UniTask.ToCoroutine(async () => {
            using var cancellation = new CancellationTokenSource();
            cancellation.Cancel();
            Assert.That((await UISdk.CreateToastAsync<SimpleToast>(cancellation.Token).SuppressCancellationThrow()).IsCanceled, Is.True);
            Assert.That((await UISdk.CreateBusyIndicatorAsync<SimpleBusyIndicator>(cancellation.Token).SuppressCancellationThrow()).IsCanceled, Is.True);
            Assert.That(UIRoot.Current.GetComponentInChildren<SimpleToast>(true), Is.Null);
            Assert.That(UIRoot.Current.GetComponentInChildren<SimpleBusyIndicator>(true), Is.Null);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator PackedNotificationRootReplacementReleasesBothInstanceReferences() => UniTask.ToCoroutine(async () => {
            var toast = await UISdk.CreateToastAsync<SimpleToast>();
            var indicator = await UISdk.CreateBusyIndicatorAsync<SimpleBusyIndicator>();
            var toastReference = await Borrow<SimpleToast>();
            var indicatorReference = await Borrow<SimpleBusyIndicator>();
            UIRoot.OverrideForTests(settings);
            Assert.That(toastReference.IsValid(), Is.False);
            Assert.That(indicatorReference.IsValid(), Is.False);
            await UniTask.NextFrame();
            Assert.That(toast == null, Is.True);
            Assert.That(indicator == null, Is.True);
        });

        private async UniTask<AsyncOperationHandle<GameObject>> Borrow<T>() {
            var entry = settings.catalog.Find(element => element.typeName == typeof(T).FullName);
            var handle = Addressables.LoadAssetAsync<GameObject>(entry.guid);
            await UniTask.WaitUntil(() => handle.IsDone);
            Assert.That(handle.Status, Is.EqualTo(AsyncOperationStatus.Succeeded));
            Addressables.Release(handle);
            // ResourceManager keeps completed operations alive until deferred callbacks drain.
            await UniTask.NextFrame();
            return handle;
        }
    }
}