using System;
using System.Collections;
using System.Threading;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using RiseOn.UI.Editor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace RiseOn.UI.Tests {
    public sealed partial class UIAddressablesTests {
        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator NotificationInstancesOwnIndependentReferencesAfterPreloadRelease() => UniTask.ToCoroutine(async () => {
            var toastGuid = RegisterOwned<TestToast>();
            var indicatorGuid = RegisterOwned<TestBusyIndicator>();
            try {
                settings.groups.Add(new UISettings.Group { number = GroupNumber + 3, name = "Notifications", elementGuids = new() { toastGuid, indicatorGuid } });
                RebuildOwnedCatalog();
                var group = await UISdk.LoadGroupAsync((UIGroup)(GroupNumber + 3));
                var first = await UISdk.CreateToastAsync<TestToast>();
                var second = await UISdk.CreateToastAsync<TestToast>();
                var indicator = await UISdk.CreateBusyIndicatorAsync<TestBusyIndicator>();
                Assert.That(first, Is.Not.SameAs(second));
                Assert.That(first.gameObject.activeSelf, Is.False);
                Assert.That(indicator.gameObject.activeSelf, Is.False);
                var toastReference = await BorrowHandleAsync(toastGuid);
                var indicatorReference = await BorrowHandleAsync(indicatorGuid);
                group.Dispose();
                Assert.That(toastReference.IsValid(), Is.True);
                Assert.That(indicatorReference.IsValid(), Is.True);
                var firstSession = first.Show();
                await firstSession.Shown;
                first.Hide();
                await firstSession.Hidden;
                var session = indicator.Show();
                indicator.Hide();
                await session.Hidden;
                Assert.That(toastReference.IsValid(), Is.True, "Hide retains the caller's instance.");
                Assert.That(indicatorReference.IsValid(), Is.True);
                first.Dispose();
                Assert.That(toastReference.IsValid(), Is.True, "The second instance still owns its reference.");
                second.Dispose();
                indicator.Dispose();
                Assert.That(toastReference.IsValid(), Is.False);
                Assert.That(indicatorReference.IsValid(), Is.False);
            } finally {
                UIAddressables.Remove(settings, toastGuid);
                UIAddressables.Remove(settings, indicatorGuid);
            }
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator NotificationCanceledBeforeLoadCreatesNoInstanceOrReference() => UniTask.ToCoroutine(async () => {
            using var canceled = new CancellationTokenSource();
            canceled.Cancel();
            var toast = await UISdk.CreateToastAsync<TestToast>(canceled.Token).SuppressCancellationThrow();
            var indicator = await UISdk.CreateBusyIndicatorAsync<TestBusyIndicator>(canceled.Token).SuppressCancellationThrow();
            Assert.That(toast.IsCanceled, Is.True);
            Assert.That(indicator.IsCanceled, Is.True);
            Assert.That(UIRoot.Current.GetComponentInChildren<TestToast>(true), Is.Null);
            Assert.That(UIRoot.Current.GetComponentInChildren<TestBusyIndicator>(true), Is.Null);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator NotificationCanceledDuringLoadRollsBackBothPendingReferences() => UniTask.ToCoroutine(async () => {
            var toastGuid = RegisterOwned<TestToast>();
            var indicatorGuid = RegisterOwned<TestBusyIndicator>();
            try {
                RebuildOwnedCatalog();
                using var cancellation = new CancellationTokenSource();
                var toastTask = UISdk.CreateToastAsync<TestToast>(cancellation.Token);
                var indicatorTask = UISdk.CreateBusyIndicatorAsync<TestBusyIndicator>(cancellation.Token);
                cancellation.Cancel();
                Assert.That((await toastTask.SuppressCancellationThrow()).IsCanceled, Is.True);
                Assert.That((await indicatorTask.SuppressCancellationThrow()).IsCanceled, Is.True);
                await UniTask.NextFrame();
                Assert.That((await BorrowHandleAsync(toastGuid)).IsValid(), Is.False);
                Assert.That((await BorrowHandleAsync(indicatorGuid)).IsValid(), Is.False);
            } finally {
                UIAddressables.Remove(settings, toastGuid);
                UIAddressables.Remove(settings, indicatorGuid);
            }
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator NotificationCanceledInAwakeDestroysUnreturnedClonesAndReferences() => UniTask.ToCoroutine(async () => {
            var toastGuid = RegisterOwned<TestToast>();
            var indicatorGuid = RegisterOwned<TestBusyIndicator>();
            try {
                RebuildOwnedCatalog();
                using var cancellation = new CancellationTokenSource();
                TestToast.Creating = cancellation.Cancel;
                Assert.That((await UISdk.CreateToastAsync<TestToast>(cancellation.Token).SuppressCancellationThrow()).IsCanceled, Is.True);
                using var otherCancellation = new CancellationTokenSource();
                TestBusyIndicator.Creating = otherCancellation.Cancel;
                Assert.That((await UISdk.CreateBusyIndicatorAsync<TestBusyIndicator>(otherCancellation.Token).SuppressCancellationThrow()).IsCanceled, Is.True);
                await UniTask.NextFrame();
                Assert.That(UIRoot.Current.GetComponentInChildren<TestToast>(true), Is.Null);
                Assert.That(UIRoot.Current.GetComponentInChildren<TestBusyIndicator>(true), Is.Null);
                Assert.That((await BorrowHandleAsync(toastGuid)).IsValid(), Is.False);
                Assert.That((await BorrowHandleAsync(indicatorGuid)).IsValid(), Is.False);
            } finally {
                TestToast.Creating = null;
                TestBusyIndicator.Creating = null;
                UIAddressables.Remove(settings, toastGuid);
                UIAddressables.Remove(settings, indicatorGuid);
            }
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator NotificationExternalDestroyAndRootShutdownReleaseInstances() => UniTask.ToCoroutine(async () => {
            var toastGuid = RegisterOwned<TestToast>();
            var indicatorGuid = RegisterOwned<TestBusyIndicator>();
            try {
                RebuildOwnedCatalog();
                var toast = await UISdk.CreateToastAsync<TestToast>();
                var indicator = await UISdk.CreateBusyIndicatorAsync<TestBusyIndicator>();
                var toastReference = await BorrowHandleAsync(toastGuid);
                var indicatorReference = await BorrowHandleAsync(indicatorGuid);
                Object.Destroy(toast.gameObject);
                await UniTask.NextFrame();
                Assert.That(toastReference.IsValid(), Is.False);
                UIRoot.OverrideForTests(settings);
                Assert.That(indicatorReference.IsValid(), Is.False);
                await UniTask.NextFrame();
                Assert.That(indicator == null, Is.True);
            } finally {
                UIAddressables.Remove(settings, toastGuid);
                UIAddressables.Remove(settings, indicatorGuid);
            }
        });
    }
}