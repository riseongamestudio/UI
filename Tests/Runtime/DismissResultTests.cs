using System;
using System.Collections;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using RiseOn.Core.UI;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace RiseOn.UI.Tests {
    public sealed class DismissResultTests {
        private UISettings settings;
        private GameObject popupPrefab;
        private GameObject pagePrefab;

        [UnitySetUp]
        public IEnumerator SetUp() {
            settings = ScriptableObject.CreateInstance<UISettings>();
            popupPrefab = new GameObject("DismissFailureTemplate", typeof(RectTransform), typeof(CanvasGroup));
            popupPrefab.SetActive(false);
            var popup = popupPrefab.AddComponent<DismissFailurePopup>();
            popup.Configure();
            pagePrefab = new GameObject("PageTemplate", typeof(RectTransform), typeof(CanvasGroup));
            pagePrefab.SetActive(false);
            var page = pagePrefab.AddComponent<TestPage>();
            page.Configure(.08f);
            settings.testPrefabs.Add(popup);
            settings.testPrefabs.Add(page);
            UIRoot.OverrideForTests(settings);
            UISdk.InstantTransitions = true;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown() {
            Object.Destroy(UIRoot.Current.gameObject);
            Object.Destroy(popupPrefab);
            Object.Destroy(pagePrefab);
            settings.backAction.Dispose();
            Object.Destroy(settings);
            yield return null;
        }

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator DisposeAfterExplicitCloseDoesNotReadDismissResult() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<DismissFailurePopup>();
            var session = panel.Open();
            panel.FailAfterClose = true;
            panel.Close(17, true);
            Assert.DoesNotThrow(panel.Dispose);
            Assert.DoesNotThrow(panel.Dispose);
            Assert.That(panel.DismissReads, Is.Zero);
            Assert.That(await session.Result, Is.EqualTo(17));
            Assert.That(await session.Hidden, Is.True);
            Assert.That(panel.CloseCount, Is.EqualTo(1));
            await UniTask.NextFrame();
            Assert.That(panel == null, Is.True);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator DisposeReadsDismissalBeforeOnCloseReleasesContext() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<DismissFailurePopup>();
            var session = panel.Open();
            panel.FailAfterClose = true;
            Assert.DoesNotThrow(panel.Dispose);
            Assert.DoesNotThrow(panel.Dispose);
            Assert.That(panel.DismissReads, Is.EqualTo(1));
            Assert.That(await session.Result, Is.EqualTo(-1));
            Assert.That(await session.Hidden, Is.False);
            Assert.That(panel.CapturedToken.IsCancellationRequested, Is.True);
            Assert.That(panel.CloseCount, Is.EqualTo(1));
            Assert.That(UISdk.Top, Is.Null);
            await UniTask.NextFrame();
            Assert.That(panel == null, Is.True);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator DisposeWithThrowingDismissalStillCancelsSettlesAndDestroys() => UniTask.ToCoroutine(async () => {
            UISdk.InstantTransitions = false;
            var panel = await UISdk.CreateAsync<DismissFailurePopup>();
            var session = panel.Open();
            panel.ThrowOnDismiss = true;
            var expected = panel.DismissError;
            Assert.That(Assert.Throws<InvalidOperationException>(panel.Dispose), Is.SameAs(expected));
            Assert.DoesNotThrow(panel.Dispose);
            Assert.That(panel.DismissReads, Is.EqualTo(1));
            Assert.That(Assert.Throws<InvalidOperationException>(() => session.Result.GetAwaiter().GetResult()), Is.SameAs(expected));
            Assert.That(await session.Shown, Is.False);
            Assert.That(await session.Hidden, Is.False);
            Assert.That(panel.CapturedToken.IsCancellationRequested, Is.True);
            Assert.Throws<ObjectDisposedException>(() => { _ = panel.CapturedToken.WaitHandle; });
            Assert.That(panel.CloseCount, Is.EqualTo(1));
            Assert.That(UISdk.Top, Is.Null);
            Assert.That(UISdk.IsOpen<DismissFailurePopup>(), Is.False);
            await UniTask.NextFrame();
            Assert.That(panel == null, Is.True);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator DisposeBeforeFirstOpenNeverReadsDismissal() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<DismissFailurePopup>();
            panel.ThrowOnDismiss = true;
            Assert.DoesNotThrow(panel.Dispose);
            Assert.That(panel.DismissReads, Is.Zero);
            Assert.That(panel.CloseCount, Is.Zero);
            await UniTask.NextFrame();
            Assert.That(panel == null, Is.True);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator DisposeDuringHideKeepsExplicitResultWithoutReadingDismissal() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<DismissFailurePopup>();
            var session = panel.Open();
            UISdk.InstantTransitions = false;
            panel.FailAfterClose = true;
            panel.Close(23);
            Assert.That(session.Hidden.Status, Is.EqualTo(UniTaskStatus.Pending));
            Assert.DoesNotThrow(panel.Dispose);
            Assert.That(panel.DismissReads, Is.Zero);
            Assert.That(await session.Result, Is.EqualTo(23));
            Assert.That(await session.Hidden, Is.False);
            await UniTask.NextFrame();
            Assert.That(panel == null, Is.True);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator DisposeFromCancellationKeepsReservedExplicitResult() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<DismissFailurePopup>();
            var session = panel.Open();
            panel.ThrowOnDismiss = true;
            panel.CapturedToken.Register(panel.Dispose);
            Assert.DoesNotThrow(() => panel.Close(29, true));
            Assert.That(panel.DismissReads, Is.Zero);
            Assert.That(await session.Result, Is.EqualTo(29));
            Assert.That(await session.Hidden, Is.False);
            Assert.That(panel.CloseCount, Is.EqualTo(1));
            await UniTask.NextFrame();
            Assert.That(panel == null, Is.True);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator ThrowingDismissalAndCallbacksPreserveEveryErrorAndReleaseCover() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<DismissFailurePopup>();
            var upper = await UISdk.CreateAsync<TestPage>();
            var session = panel.Open();
            upper.Open();
            Assert.That(((IPage)upper).CoverTargets, Does.Contain(panel));
            panel.ThrowOnDismiss = true;
            panel.CapturedToken.Register(() => throw new ArgumentException("cancel failed"));
            panel.Closed = () => throw new NotSupportedException("close failed");
            var error = Assert.Throws<AggregateException>(panel.Dispose);
            Assert.That(error.Flatten().InnerExceptions.Count, Is.EqualTo(3));
            Assert.That(error.Flatten().InnerExceptions, Does.Contain(panel.DismissError));
            Assert.That(Assert.Throws<InvalidOperationException>(() => session.Result.GetAwaiter().GetResult()), Is.SameAs(panel.DismissError));
            Assert.That(await session.Hidden, Is.False);
            Assert.That(panel.CapturedToken.IsCancellationRequested, Is.True);
            Assert.That(panel.DismissReads, Is.EqualTo(1));
            Assert.That(panel.CloseCount, Is.EqualTo(1));
            Assert.That(((IPage)upper).CoverTargets, Has.No.Member(panel));
            Assert.That(((IPanel)panel).Group.alpha, Is.EqualTo(1).Within(.001f));
            Assert.That(UISdk.Top, Is.SameAs(upper));
            Assert.DoesNotThrow(panel.Dispose);
            await UniTask.NextFrame();
            Assert.That(panel == null, Is.True);
            upper.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator DismissCloseOverloadsLeaveSessionOpenWhenGetterThrows() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<DismissFailurePopup>();
            var session = panel.Open();
            panel.ThrowOnDismiss = true;
            Assert.That(Assert.Throws<InvalidOperationException>(panel.Close), Is.SameAs(panel.DismissError));
            Assert.That(Assert.Throws<InvalidOperationException>(() => panel.Close(true)), Is.SameAs(panel.DismissError));
            Assert.That(panel.DismissReads, Is.EqualTo(2));
            Assert.That(panel.CapturedToken.IsCancellationRequested, Is.False);
            Assert.That(session.Result.Status, Is.EqualTo(UniTaskStatus.Pending));
            Assert.That(session.Hidden.Status, Is.EqualTo(UniTaskStatus.Pending));
            Assert.That(UISdk.Top, Is.SameAs(panel));
            Assert.That(((IPanel)panel).State, Is.EqualTo(UIElementState.Shown));
            panel.Close(31, true);
            Assert.That(await session.Result, Is.EqualTo(31));
            Assert.That(await session.Hidden, Is.True);
            Assert.DoesNotThrow(panel.Close);
            Assert.DoesNotThrow(() => panel.Close(true));
            Assert.DoesNotThrow(panel.Dispose);
            Assert.That(panel.DismissReads, Is.EqualTo(2));
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator DefaultBackPropagatesDismissalErrorAndCanBeRetried() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<DismissFailurePopup>();
            var session = panel.Open();
            panel.ThrowOnDismiss = true;
            Exception error = null;
            try { await UISdk.BackAsync(); }
            catch (Exception ex) { error = ex; }
            Assert.That(error, Is.SameAs(panel.DismissError));
            Assert.That(UISdk.Top, Is.SameAs(panel));
            Assert.That(panel.CapturedToken.IsCancellationRequested, Is.False);
            Assert.That(session.Result.Status, Is.EqualTo(UniTaskStatus.Pending));
            panel.ThrowOnDismiss = false;
            await UISdk.BackAsync();
            Assert.That(await session.Result, Is.EqualTo(-1));
            Assert.That(await session.Hidden, Is.True);
            Assert.That(panel.DismissReads, Is.EqualTo(2));
            panel.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator CloseAllContinuesPastThrowingDismissalWithoutCorruptingItsSession() => UniTask.ToCoroutine(async () => {
            var lower = await UISdk.CreateAsync<DismissFailurePopup>();
            var upper = await UISdk.CreateAsync<DismissFailurePopup>();
            var first = lower.Open();
            var second = upper.Open();
            upper.ThrowOnDismiss = true;
            Assert.That(Assert.Throws<InvalidOperationException>(() => UISdk.CloseAll(instant: true)), Is.SameAs(upper.DismissError));
            Assert.That(await first.Result, Is.EqualTo(-1));
            Assert.That(await first.Hidden, Is.True);
            Assert.That(second.Result.Status, Is.EqualTo(UniTaskStatus.Pending));
            Assert.That(upper.CapturedToken.IsCancellationRequested, Is.False);
            Assert.That(UISdk.Top, Is.SameAs(upper));
            Assert.That(upper.DismissReads, Is.EqualTo(1));
            upper.Close(41, true);
            lower.Dispose(); upper.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator FailedOpenFaultsResultOnDismissalErrorAndStillRollsBackCover() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<DismissFailurePopup>();
            var upper = await UISdk.CreateAsync<TestPage>();
            panel.ThrowOnDismiss = true;
            panel.Opened = () => {
                upper.Open();
                throw new ArgumentException("open failed");
            };
            var error = Assert.Throws<AggregateException>(() => panel.Open());
            var session = panel.Session;
            Assert.That(error.Flatten().InnerExceptions.Count, Is.EqualTo(2));
            Assert.That(error.Flatten().InnerExceptions, Does.Contain(panel.DismissError));
            Assert.That(Assert.Throws<InvalidOperationException>(() => session.Result.GetAwaiter().GetResult()), Is.SameAs(panel.DismissError));
            Assert.That(await session.Shown, Is.False);
            Assert.That(await session.Hidden, Is.True);
            Assert.That(panel.CapturedToken.IsCancellationRequested, Is.True);
            Assert.That(panel.gameObject.activeSelf, Is.False);
            Assert.That(panel.GetComponentInChildren<RaycastBlocker>(true).raycastTarget, Is.False);
            Assert.That(((IPage)upper).CoverTargets, Has.No.Member(panel));
            Assert.That(UISdk.Top, Is.SameAs(upper));
            Assert.That(panel.DismissReads, Is.EqualTo(1));
            Assert.DoesNotThrow(panel.Dispose);
            upper.Dispose();
        });
    }
}