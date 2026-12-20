using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using LitMotion;
using NUnit.Framework;
using RiseOn.Core.UI;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace RiseOn.UI.Tests {
    public sealed class UISdkTests {
        private UISettings settings;
        private readonly ManualMotionDispatcher clock = new();
        private GameObject popupPrefab;
        private GameObject pagePrefab;

        [UnitySetUp]
        public IEnumerator SetUp() {
            clock.Reset();
            settings = ScriptableObject.CreateInstance<UISettings>();
            popupPrefab = new GameObject("PopupTemplate", typeof(RectTransform), typeof(CanvasGroup));
            popupPrefab.SetActive(false);
            var popup = popupPrefab.AddComponent<TestPopup>();
            popup.Configure(.08f);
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
            UISdk.CloseAll(instant: true);
            Object.Destroy(UIRoot.Current.gameObject);
            Object.Destroy(popupPrefab);
            Object.Destroy(pagePrefab);
            settings.backAction.Dispose();
            Object.Destroy(settings);
            yield return null;
            clock.Reset();
        }

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator ShutdownAllowsListenerCleanup() => UniTask.ToCoroutine(async () => {
            var popup = await UISdk.CreateAsync<TestPopup>();
            Action<bool> handler = _ => { };
            UISdk.InputBlockedChanged += handler;
            popup.Closed = () => UISdk.InputBlockedChanged -= handler;
            popup.Open();
            Assert.DoesNotThrow(() => UIRoot.OverrideForTests(settings));
            Assert.That(popup.CloseCount, Is.EqualTo(1));
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator DisposedPageCannotAcquireCoverTargets() => UniTask.ToCoroutine(async () => {
            var page = await UISdk.CreateAsync<TestPage>();
            var target = await UISdk.CreateAsync<TestPopup>();
            page.Dispose();
            Assert.DoesNotThrow(() => ((IPage)page).AddCoverTarget(target));
            Assert.That(((IPage)page).CoverTargets, Is.Empty);
            Assert.DoesNotThrow(() => ((IPage)page).RemoveCoverTarget(target));
            target.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator CreateOpenCloseResult() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<TestPopup>();
            Assert.That(panel.gameObject.activeSelf, Is.False);
            Assert.That(UISdk.Top, Is.Null);
            Assert.That(UISdk.IsOpen<TestPopup>(), Is.False);
            var session = panel.Open();
            Assert.That(await session.Shown, Is.True);
            Assert.That(await session.Shown, Is.True);
            Assert.That(UISdk.Top, Is.SameAs(panel));
            Assert.That(UISdk.IsOpen<TestPopup>(), Is.True);
            panel.Close(42);
            Assert.That(session.Result.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(await session.Result, Is.EqualTo(42));
            Assert.That(await session.Hidden, Is.True);
            Assert.That(await session.Hidden, Is.True);
            Assert.That(panel.CloseCount, Is.EqualTo(1));
            Assert.That(UISdk.Top, Is.Null);
            panel.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator RealTransitionMilestonesAndImmediateResult() => UniTask.ToCoroutine(async () => {
            UISdk.InstantTransitions = false;
            var panel = await UISdk.CreateAsync<TestPopup>();
            panel.transitionScheduler = clock.Scheduler;
            var session = panel.Open();
            Assert.That(session.Shown.Status, Is.EqualTo(UniTaskStatus.Pending));
            clock.Update(.1f);
            var shown = await UniTask.WhenAll(session.Shown, session.Shown);
            Assert.That(shown, Is.EqualTo((true, true)));
            panel.Close(7);
            Assert.That(session.Result.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(await session.Result, Is.EqualTo(7));
            Assert.That(session.Hidden.Status, Is.EqualTo(UniTaskStatus.Pending));
            clock.Update(.1f);
            var hidden = await UniTask.WhenAll(session.Hidden, session.Hidden);
            Assert.That(hidden, Is.EqualTo((true, true)));
            panel.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator InterruptedShowAndReopenDuringHide() => UniTask.ToCoroutine(async () => {
            UISdk.InstantTransitions = false;
            var panel = await UISdk.CreateAsync<TestPopup>();
            panel.transitionScheduler = clock.Scheduler;
            var progress = -1f;
            panel.Transitioned = value => progress = value;
            var first = panel.Open();
            clock.Update(.03f);
            Assert.That(progress, Is.EqualTo(.375f).Within(.001f));
            Assert.That(first.Shown.Status, Is.EqualTo(UniTaskStatus.Pending));
            panel.Close();
            Assert.That(await first.Shown, Is.False);
            Assert.That(await first.Result, Is.EqualTo(-1));
            var second = panel.Open();
            Assert.That(second, Is.Not.SameAs(first));
            Assert.That(await first.Hidden, Is.False);
            clock.Update(.1f);
            Assert.That(await second.Shown, Is.True);
            panel.Close();
            clock.Update(.1f);
            Assert.That(await second.Hidden, Is.True);
            Assert.That(panel.OpenCount, Is.EqualTo(2));
            Assert.That(panel.CloseCount, Is.EqualTo(2));
            panel.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator DisposeOpenIsImmediateAndIdempotent() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<TestPopup>();
            var session = panel.Open();
            var token = panel.CapturedToken;
            panel.Dispose();
            panel.Dispose();
            Assert.That(await session.Result, Is.EqualTo(-1));
            Assert.That(await session.Hidden, Is.False);
            Assert.That(token.IsCancellationRequested, Is.True);
            Assert.That(panel.CloseCount, Is.EqualTo(1));
            Assert.That(UISdk.Top, Is.Null);
            await UniTask.NextFrame();
            Assert.That(panel == null, Is.True);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator DisposeDuringShowOrHideCompletesFalse() => UniTask.ToCoroutine(async () => {
            UISdk.InstantTransitions = false;
            var showing = await UISdk.CreateAsync<TestPopup>();
            showing.transitionScheduler = clock.Scheduler;
            var first = showing.Open();
            showing.Dispose();
            Assert.That(await first.Shown, Is.False);
            Assert.That(await first.Hidden, Is.False);
            var hiding = await UISdk.CreateAsync<TestPopup>();
            hiding.transitionScheduler = clock.Scheduler;
            var second = hiding.Open(true);
            hiding.Close(99);
            hiding.Dispose();
            Assert.That(await second.Result, Is.EqualTo(99));
            Assert.That(await second.Hidden, Is.False);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator ExternalDestroyCleansSessionAndCover() => UniTask.ToCoroutine(async () => {
            var lower = await UISdk.CreateAsync<TestPage>();
            var upper = await UISdk.CreateAsync<TestPage>();
            lower.Open();
            var session = upper.Open();
            Assert.That(((IPanel)lower).Group.alpha, Is.EqualTo(0).Within(.001f));
            Object.Destroy(upper.gameObject);
            await UniTask.NextFrame();
            Assert.That(await session.Result, Is.EqualTo(default(Unit)));
            Assert.That(await session.Hidden, Is.False);
            Assert.That(((IPanel)lower).Group.alpha, Is.EqualTo(1).Within(.001f));
            Assert.That(UISdk.Top, Is.SameAs(lower));
            lower.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator CloseAllUntilAndMissingUntil() => UniTask.ToCoroutine(async () => {
            var a = await UISdk.CreateAsync<TestPopup>();
            var b = await UISdk.CreateAsync<TestPopup>();
            var c = await UISdk.CreateAsync<TestPopup>();
            a.Open(); b.Open(); c.Open();
            Assert.That(UISdk.CloseAll(b), Is.True);
            Assert.That(UISdk.Top, Is.SameAs(b));
            Assert.That(c.CloseCount, Is.EqualTo(1));
            Assert.That(b.CloseCount, Is.Zero);
            Assert.That(UISdk.CloseAll(c), Is.False);
            Assert.That(UISdk.Top, Is.SameAs(b));
            Assert.That(UISdk.CloseAll(), Is.True);
            Assert.That(UISdk.Top, Is.Null);
            Assert.That(UISdk.IsOpen<TestPopup>(), Is.False);
            a.Dispose(); b.Dispose(); c.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator CloseAllUsesSnapshotAndTopDownOrder() => UniTask.ToCoroutine(async () => {
            var a = await UISdk.CreateAsync<TestPopup>();
            var b = await UISdk.CreateAsync<TestPopup>();
            var added = await UISdk.CreateAsync<TestPopup>();
            var order = new List<int>();
            a.Closed = () => order.Add(1);
            b.Closed = () => { order.Add(2); added.Open(); };
            a.Open(); b.Open();
            UISdk.CloseAll();
            CollectionAssert.AreEqual(new[] { 2, 1 }, order);
            Assert.That(UISdk.Top, Is.SameAs(added));
            Assert.That(added.CloseCount, Is.Zero);
            a.Dispose(); b.Dispose(); added.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator InputBlocksCountCopiesEventsAndSwallowBack() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<TestPopup>();
            panel.Open();
            var changes = new List<bool>();
            UISdk.InputBlockedChanged += changes.Add;
            var first = UISdk.BlockInput();
            var copy = first;
            var second = UISdk.BlockInput();
            Assert.That(UIRoot.Current.raycastBlocker.raycastTarget, Is.True);
            await UISdk.BackAsync();
            panel.Back();
            Assert.That(panel.BackCount, Is.Zero);
            first.Dispose(); copy.Dispose();
            default(InputBlock).Dispose();
            Assert.That(UISdk.IsInputBlocked, Is.True);
            second.Dispose(); second.Dispose();
            Assert.That(UISdk.IsInputBlocked, Is.False);
            CollectionAssert.AreEqual(new[] { true, false }, changes);
            await UISdk.BackAsync();
            Assert.That(panel.BackCount, Is.EqualTo(1));
            UISdk.InputBlockedChanged -= changes.Add;
            panel.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator BackSwallowedWhileShowingAndHiding() => UniTask.ToCoroutine(async () => {
            UISdk.InstantTransitions = false;
            var lower = await UISdk.CreateAsync<TestPopup>();
            lower.transitionScheduler = clock.Scheduler;
            var upper = await UISdk.CreateAsync<TestPopup>();
            upper.transitionScheduler = clock.Scheduler;
            lower.Open(true);
            var session = upper.Open();
            await UISdk.BackAsync();
            Assert.That(upper.BackCount, Is.Zero);
            clock.Update(.1f);
            await session.Shown;
            upper.Close();
            await UISdk.BackAsync();
            Assert.That(lower.BackCount, Is.Zero);
            clock.Update(.1f);
            await session.Hidden;
            await UISdk.BackAsync();
            Assert.That(lower.BackCount, Is.EqualTo(1));
            lower.Dispose(); upper.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator BackSerializesAsyncHandlers() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<TestPopup>();
            panel.Open();
            panel.BackGate = new UniTaskCompletionSource();
            var first = UISdk.BackAsync();
            await UISdk.BackAsync();
            panel.Back();
            Assert.That(panel.BackCount, Is.EqualTo(1));
            panel.BackGate.TrySetResult();
            await first;
            Assert.That(UISdk.Top, Is.Null);
            panel.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator PageAloneIgnoresBackAndCoverReleasesToRest() => UniTask.ToCoroutine(async () => {
            var a = await UISdk.CreateAsync<TestPage>();
            var b = await UISdk.CreateAsync<TestPage>();
            a.Open();
            await UISdk.BackAsync();
            Assert.That(UISdk.Top, Is.SameAs(a));
            var rest = ((IPanel)a).Group.alpha;
            b.Open();
            Assert.That(((IPage)b).CoverTargets, Does.Contain(a));
            Assert.That(((IPanel)a).Group.alpha, Is.EqualTo(0).Within(.001f));
            b.Close();
            Assert.That(((IPage)b).CoverTargets, Is.Empty);
            Assert.That(((IPanel)a).Group.alpha, Is.EqualTo(rest).Within(.001f));
            a.Dispose(); b.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator ClosingPageKeepsCoverUntilHiddenOrTargetReopensAbove() => UniTask.ToCoroutine(async () => {
            var a = await UISdk.CreateAsync<TestPage>();
            var b = await UISdk.CreateAsync<TestPage>();
            a.Open(); b.Open();
            b.transitionScheduler = clock.Scheduler;
            UISdk.InstantTransitions = false;
            b.Close();
            Assert.That(((IPage)b).CoverTargets, Does.Contain(a));
            a.Close(true);
            a.Open(true);
            Assert.That(((IPage)b).CoverTargets, Is.Empty);
            Assert.That(((IPanel)a).Group.alpha, Is.EqualTo(1).Within(.001f));
            a.Dispose(); b.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator MissingRegistrationAndCancellationLeaveNoInstance() => UniTask.ToCoroutine(async () => {
            var missing = false;
            try { await UISdk.CreateAsync<UnregisteredPopup>(); } catch (InvalidOperationException ex) {
                missing = ex.Message.Contains(nameof(UnregisteredPopup)) && ex.Message.Contains(UISettings.ResourceName);
            }
            Assert.That(missing, Is.True);
            using var cts = new CancellationTokenSource();
            var task = UISdk.CreateAsync<TestPopup>(cts.Token);
            cts.Cancel();
            var canceled = false;
            try { await task; } catch (OperationCanceledException) { canceled = true; }
            Assert.That(canceled, Is.True);
            await UniTask.NextFrame();
            Assert.That(UIRoot.Current.panel.transform.childCount, Is.Zero);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator OpenAgainWarnsAndReturnsSameSession() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<TestPopup>();
            var session = panel.Open();
            LogAssert.Expect(LogType.Warning, $"{panel.name} is already opening or open.");
            Assert.That(panel.Open(), Is.SameAs(session));
            Assert.That(panel.OpenCount, Is.EqualTo(1));
            panel.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator ResultContinuationCanReopenWithoutStaleHide() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<TestPopup>();
            var old = panel.Open();
            UISession<int> next = null;
            var waiter = ReopenAsync(panel, old, session => next = session);
            panel.Close(12);
            await waiter;
            Assert.That(await old.Result, Is.EqualTo(12));
            Assert.That(await old.Hidden, Is.False);
            Assert.That(await next.Shown, Is.True);
            Assert.That(UISdk.Top, Is.SameAs(panel));
            panel.Dispose();

            static async UniTask ReopenAsync(TestPopup panel, UISession<int> session, Action<UISession<int>> assign) {
                await session.Result;
                assign(panel.Open());
            }
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator DisposeInsideOnClosePreservesExplicitResult() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<TestPopup>();
            var session = panel.Open();
            panel.Closed = panel.Dispose;
            panel.Close(37);
            Assert.That(await session.Result, Is.EqualTo(37));
            Assert.That(await session.Hidden, Is.False);
            Assert.That(panel.CloseCount, Is.EqualTo(1));
            Assert.That(UISdk.Top, Is.Null);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator RootDestructionCompletesSessionsAndDisposeStaysSafe() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<TestPopup>();
            var session = panel.Open();
            var lease = UISdk.BlockInput();
            Object.Destroy(UIRoot.Current.gameObject);
            await UniTask.NextFrame();
            Assert.That(await session.Result, Is.EqualTo(-1));
            Assert.That(await session.Hidden, Is.False);
            Assert.DoesNotThrow(panel.Dispose);
            Assert.DoesNotThrow(lease.Dispose);
            Assert.Throws<InvalidOperationException>(() => { _ = UISdk.Top; });
            UIRoot.OverrideForTests(settings);
            Assert.That(UISdk.IsInputBlocked, Is.False);
            Assert.That(UISdk.InstantTransitions, Is.False);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator DuplicateRegistrationKeepsFirstPrefab() => UniTask.ToCoroutine(async () => {
            var secondPrefab = Object.Instantiate(popupPrefab);
            secondPrefab.name = "SecondPopupTemplate";
            popupPrefab.GetComponent<TestPopup>().PrefabMarker = 17;
            secondPrefab.GetComponent<TestPopup>().PrefabMarker = 93;
            try {
                settings.testPrefabs.Add(secondPrefab.GetComponent<TestPopup>());
                LogAssert.Expect(LogType.Error, $"UISettings registers {typeof(TestPopup).FullName} more than once; keeping the first prefab.");
                UIRoot.OverrideForTests(settings);
                var panel = await UISdk.CreateAsync<TestPopup>();
                Assert.That(panel.name, Does.StartWith("PopupTemplate"));
                Assert.That(panel.PrefabMarker, Is.EqualTo(17));
                panel.Dispose();
            } finally {
                settings.testPrefabs.Remove(secondPrefab.GetComponent<TestPopup>());
                Object.Destroy(secondPrefab);
            }
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator InputAcquisitionAndReleaseExceptionsKeepLeaseState() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<TestPopup>();
            panel.Open();
            Action<bool> listener = _ => throw new InvalidOperationException("input listener");
            UISdk.InputBlockedChanged += listener;
            try {
                var error = Assert.Throws<AggregateException>(() => UISdk.BlockInput());
                Assert.That(error.Flatten().InnerExceptions.Count, Is.EqualTo(2));
                Assert.That(UISdk.IsInputBlocked, Is.False);
                AssertRaycastBlocker(false);
            } finally { UISdk.InputBlockedChanged -= listener; }
            await UISdk.BackAsync();
            Assert.That(panel.CloseCount, Is.EqualTo(1));
            var lease = UISdk.BlockInput();
            UISdk.InputBlockedChanged += listener;
            try {
                Assert.Throws<InvalidOperationException>(lease.Dispose);
                Assert.That(UISdk.IsInputBlocked, Is.False);
                AssertRaycastBlocker(false);
                Assert.DoesNotThrow(lease.Dispose);
            } finally { UISdk.InputBlockedChanged -= listener; }
            using (UISdk.BlockInput()) AssertRaycastBlocker(true);
            AssertRaycastBlocker(false);
            panel.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator FailedInputAcquisitionPreservesListenerLease() => UniTask.ToCoroutine(async () => {
            InputBlock nested = default;
            Action<bool> listener = blocked => {
                if (!blocked) return;
                nested = UISdk.BlockInput();
                throw new InvalidOperationException("nested input");
            };
            UISdk.InputBlockedChanged += listener;
            try {
                Assert.Throws<InvalidOperationException>(() => UISdk.BlockInput());
                Assert.That(UISdk.IsInputBlocked, Is.True);
                AssertRaycastBlocker(true);
            } finally { UISdk.InputBlockedChanged -= listener; }
            nested.Dispose();
            Assert.That(UISdk.IsInputBlocked, Is.False);
            AssertRaycastBlocker(false);
            await UniTask.CompletedTask;
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator OnOpenExceptionRollsBackSessionTokenStackAndCover() => UniTask.ToCoroutine(async () => {
            var lower = await UISdk.CreateAsync<TestPage>();
            var panel = await UISdk.CreateAsync<TestPopup>();
            var upper = await UISdk.CreateAsync<TestPage>();
            lower.Open();
            UISession<int> failed = null;
            panel.Opened = () => {
                failed = panel.Session;
                upper.Open();
                Assert.That(((IPage)upper).CoverTargets, Does.Contain(panel));
                throw new InvalidOperationException("open failed");
            };
            Assert.Throws<InvalidOperationException>(() => panel.Open());
            var token = panel.CapturedToken;
            Assert.That(token.IsCancellationRequested, Is.True);
            Assert.Throws<ObjectDisposedException>(() => { _ = token.WaitHandle; });
            Assert.That(await failed.Result, Is.EqualTo(-1));
            Assert.That(await failed.Shown, Is.False);
            Assert.That(await failed.Hidden, Is.True);
            Assert.That(((IPanel)panel).State, Is.EqualTo(UIElementState.Hidden));
            Assert.That(panel.gameObject.activeSelf, Is.False);
            Assert.That(((IPage)upper).CoverTargets, Has.No.Member(panel));
            Assert.That(UISdk.Top, Is.SameAs(upper));
            panel.Opened = null;
            var next = panel.Open();
            Assert.That(await next.Shown, Is.True);
            Assert.That(next, Is.Not.SameAs(failed));
            Assert.That(panel.CapturedToken.IsCancellationRequested, Is.False);
            lower.Dispose(); panel.Dispose(); upper.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator CloseAllPreservesReopenedSessionOfSamePanel() => UniTask.ToCoroutine(async () => {
            var a = await UISdk.CreateAsync<TestPopup>();
            var b = await UISdk.CreateAsync<TestPopup>();
            var old = a.Open();
            b.Open();
            UISession<int> reopened = null;
            b.Closed = () => { a.Close(true); reopened = a.Open(true); };
            UISdk.CloseAll();
            Assert.That(UISdk.Top, Is.SameAs(a));
            Assert.That(a.CloseCount, Is.EqualTo(1));
            Assert.That(await old.Hidden, Is.True);
            Assert.That(await reopened.Shown, Is.True);
            Assert.That(reopened.Result.Status, Is.EqualTo(UniTaskStatus.Pending));
            a.Dispose(); b.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator CancellationExceptionStillRunsOnCloseAndSettlesSession() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<TestPopup>();
            var session = panel.Open();
            panel.CapturedToken.Register(() => throw new InvalidOperationException("cancel failed"));
            var error = Assert.Throws<AggregateException>(() => panel.Close(81));
            Assert.That(error.Flatten().InnerExceptions.Count, Is.EqualTo(1));
            Assert.That(panel.CloseCount, Is.EqualTo(1));
            Assert.That(panel.CapturedToken.IsCancellationRequested, Is.True);
            Assert.That(await session.Result, Is.EqualTo(81));
            Assert.That(await session.Hidden, Is.True);
            Assert.That(UISdk.Top, Is.Null);
            var next = panel.Open();
            Assert.That(await next.Shown, Is.True);
            panel.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator CancellationAndOnCloseErrorsAreBothPreserved() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<TestPopup>();
            var session = panel.Open();
            panel.CapturedToken.Register(() => throw new InvalidOperationException("cancel failed"));
            panel.Closed = () => throw new ArgumentException("close failed");
            var error = Assert.Throws<AggregateException>(() => panel.Close(82));
            Assert.That(error.Flatten().InnerExceptions.Count, Is.EqualTo(2));
            Assert.That(error.ToString(), Does.Contain("cancel failed"));
            Assert.That(error.ToString(), Does.Contain("close failed"));
            Assert.That(panel.CloseCount, Is.EqualTo(1));
            Assert.That(await session.Result, Is.EqualTo(82));
            Assert.That(await session.Hidden, Is.True);
            Assert.That(UISdk.Top, Is.Null);
            panel.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator CloseAllContinuesAfterOnCloseThrows() => UniTask.ToCoroutine(async () => {
            var a = await UISdk.CreateAsync<TestPopup>();
            var b = await UISdk.CreateAsync<TestPopup>();
            var first = a.Open();
            var second = b.Open();
            b.Closed = () => throw new InvalidOperationException("close all failed");
            Assert.Throws<InvalidOperationException>(() => UISdk.CloseAll());
            Assert.That(await first.Hidden, Is.True);
            Assert.That(await second.Hidden, Is.True);
            Assert.That(a.CloseCount, Is.EqualTo(1));
            Assert.That(b.CloseCount, Is.EqualTo(1));
            Assert.That(UISdk.Top, Is.Null);
            a.Dispose(); b.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator InstantTransitionExceptionRollsBackOpeningAndCanReopen() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<TestPopup>();
            panel.Transitioned = _ => throw new InvalidOperationException("transition failed");
            Assert.Throws<InvalidOperationException>(() => panel.Open());
            var failed = panel.Session;
            Assert.That(await failed.Shown, Is.False);
            Assert.That(await failed.Hidden, Is.True);
            Assert.That(await failed.Result, Is.EqualTo(-1));
            Assert.That(panel.CapturedToken.IsCancellationRequested, Is.True);
            Assert.That(UISdk.Top, Is.Null);
            Assert.That(panel.gameObject.activeSelf, Is.False);
            Assert.That(((IPanel)panel).State, Is.EqualTo(UIElementState.Hidden));
            panel.Transitioned = null;
            Assert.That(await panel.Open().Shown, Is.True);
            panel.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator AnimatedTransitionExceptionCompletesAndRollsBackOpening() => UniTask.ToCoroutine(async () => {
            UISdk.InstantTransitions = false;
            var panel = await UISdk.CreateAsync<TestPopup>();
            panel.transitionScheduler = clock.Scheduler;
            panel.Transitioned = _ => throw new InvalidOperationException("animated transition failed");
            var failures = new List<Exception>();
            Action<Exception> listener = failures.Add;
            UniTaskScheduler.UnobservedTaskException += listener;
            try {
                var failed = panel.Open();
                clock.Update(.1f);
                Assert.That(await failed.Shown, Is.False);
                Assert.That(await failed.Hidden, Is.True);
                Assert.That(await failed.Result, Is.EqualTo(-1));
                // Milestone continuations run inline, before Forget publishes the transition error.
                await UniTask.NextFrame();
                Assert.That(failures.Count, Is.EqualTo(1));
                Assert.That(failures[0].Message, Is.EqualTo("animated transition failed"));
                Assert.That(UISdk.Top, Is.Null);
                panel.Transitioned = null;
                var recovered = panel.Open();
                clock.Update(.1f);
                Assert.That(await recovered.Shown, Is.True);
            } finally { UniTaskScheduler.UnobservedTaskException -= listener; }
            panel.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator OnHiddenExceptionStillReleasesCoverAndCompletesSession() => UniTask.ToCoroutine(async () => {
            var lower = await UISdk.CreateAsync<TestPage>();
            var upper = await UISdk.CreateAsync<TestPage>();
            lower.Open();
            var session = upper.Open();
            upper.Hidden = () => throw new InvalidOperationException("hidden failed before base");
            Assert.Throws<InvalidOperationException>(() => upper.Close());
            Assert.That(await session.Hidden, Is.True);
            Assert.That(((IPage)upper).CoverTargets, Is.Empty);
            Assert.That(((IPanel)lower).Group.alpha, Is.EqualTo(1).Within(.001f));
            Assert.That(UISdk.Top, Is.SameAs(lower));
            Assert.That(upper.gameObject.activeSelf, Is.False);
            lower.Dispose(); upper.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator BackExceptionReleasesDispatchGuard() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<TestPopup>();
            panel.Open();
            panel.BackGate = new UniTaskCompletionSource();
            var first = UISdk.BackAsync();
            await UISdk.BackAsync();
            Assert.That(panel.BackCount, Is.EqualTo(1));
            panel.BackGate.TrySetException(new InvalidOperationException("back failed"));
            var failed = false;
            try { await first; } catch (InvalidOperationException) { failed = true; }
            Assert.That(failed, Is.True);
            Assert.That(UISdk.Top, Is.SameAs(panel));
            panel.BackGate = null;
            await UISdk.BackAsync();
            Assert.That(panel.BackCount, Is.EqualTo(2));
            Assert.That(UISdk.Top, Is.Null);
            panel.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator DisposeWithCallbackErrorsStillDestroysAndReleasesCover() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<TestPopup>();
            var page = await UISdk.CreateAsync<TestPage>();
            var session = panel.Open();
            page.Open();
            panel.CapturedToken.Register(() => throw new InvalidOperationException("dispose cancel failed"));
            panel.Closed = () => throw new ArgumentException("dispose close failed");
            Assert.Throws<AggregateException>(panel.Dispose);
            Assert.DoesNotThrow(panel.Dispose);
            Assert.That(await session.Result, Is.EqualTo(-1));
            Assert.That(await session.Hidden, Is.False);
            Assert.That(((IPage)page).CoverTargets, Has.No.Member(panel));
            await UniTask.NextFrame();
            Assert.That(panel == null, Is.True);
            page.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator ShutdownContinuesDisposingAfterCallbackException() => UniTask.ToCoroutine(async () => {
            var a = await UISdk.CreateAsync<TestPopup>();
            var b = await UISdk.CreateAsync<TestPopup>();
            var first = a.Open();
            var second = b.Open();
            var lease = UISdk.BlockInput();
            a.Closed = () => throw new InvalidOperationException("shutdown close failed");
            Assert.Throws<InvalidOperationException>(() => UIRoot.OverrideForTests(settings));
            Assert.That(await first.Hidden, Is.False);
            Assert.That(await second.Hidden, Is.False);
            Assert.That(await first.Result, Is.EqualTo(-1));
            Assert.That(await second.Result, Is.EqualTo(-1));
            Assert.That(b.CloseCount, Is.EqualTo(1));
            Assert.DoesNotThrow(lease.Dispose);
            await UniTask.NextFrame();
            Assert.That(a == null && b == null, Is.True);
            UIRoot.OverrideForTests(settings);
            Assert.That(UISdk.IsInputBlocked, Is.False);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator FailedOpenPreservesCancellationErrorAndCompletesSession() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<TestPopup>();
            panel.Opened = () => {
                panel.CapturedToken.Register(() => throw new ArgumentException("rollback cancel failed"));
                throw new InvalidOperationException("open failed");
            };
            var error = Assert.Throws<AggregateException>(() => panel.Open());
            Assert.That(error.Flatten().InnerExceptions.Count, Is.EqualTo(2));
            Assert.That(await panel.Session.Shown, Is.False);
            Assert.That(await panel.Session.Hidden, Is.True);
            Assert.That(await panel.Session.Result, Is.EqualTo(-1));
            Assert.That(UISdk.Top, Is.Null);
            panel.Opened = null;
            Assert.That(await panel.Open().Shown, Is.True);
            panel.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator TransitionAndHiddenExceptionsAreBothPreservedOnClose() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<TestPopup>();
            var session = panel.Open();
            panel.Transitioned = _ => throw new InvalidOperationException("hide transition failed");
            panel.Hidden = () => throw new ArgumentException("hidden failed");
            var error = Assert.Throws<AggregateException>(() => panel.Close());
            Assert.That(error.Flatten().InnerExceptions.Count, Is.EqualTo(2));
            Assert.That(await session.Result, Is.EqualTo(-1));
            Assert.That(await session.Hidden, Is.True);
            Assert.That(((IPanel)panel).State, Is.EqualTo(UIElementState.Hidden));
            Assert.That(panel.gameObject.activeSelf, Is.False);
            Assert.That(panel.GetComponentInChildren<RaycastBlocker>(true).raycastTarget, Is.False);
            Assert.That(UISdk.Top, Is.Null);
            panel.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator UserCancellationExceptionInTransitionCannotStrandShowingState() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<TestPopup>();
            panel.Transitioned = _ => throw new OperationCanceledException("user transition cancellation");
            Assert.Throws<OperationCanceledException>(() => panel.Open());
            Assert.That(await panel.Session.Shown, Is.False);
            Assert.That(await panel.Session.Hidden, Is.True);
            Assert.That(((IPanel)panel).State, Is.EqualTo(UIElementState.Hidden));
            Assert.That(panel.GetComponentInChildren<RaycastBlocker>(true).raycastTarget, Is.False);
            Assert.That(UISdk.Top, Is.Null);
            panel.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator FailedReopenRemovesTargetFromHidingPagesCover() => UniTask.ToCoroutine(async () => {
            var lower = await UISdk.CreateAsync<TestPopup>();
            var upper = await UISdk.CreateAsync<TestPage>();
            lower.Open();
            upper.Open();
            upper.transitionScheduler = clock.Scheduler;
            UISdk.InstantTransitions = false;
            upper.Close();
            lower.Close(true);
            Assert.That(((IPage)upper).CoverTargets, Does.Contain(lower));
            lower.Opened = () => throw new InvalidOperationException("reopen failed");
            Assert.Throws<InvalidOperationException>(() => lower.Open());
            Assert.That(((IPage)upper).CoverTargets, Has.No.Member(lower));
            Assert.That(await lower.Session.Hidden, Is.True);
            Assert.That(UISdk.Top, Is.Null);
            lower.Dispose(); upper.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator ReopenFromCancellationIsRejectedUntilOnCloseFinishes() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<TestPopup>();
            var session = panel.Open();
            var oldToken = panel.CapturedToken;
            oldToken.Register(() => panel.Open(true));
            var error = Assert.Throws<AggregateException>(() => panel.Close(19, true));
            var cause = error.Flatten().InnerExceptions[0];
            Assert.That(cause, Is.TypeOf<InvalidOperationException>());
            Assert.That(cause.Message, Does.Contain("own closing callbacks"));
            Assert.That(error.Flatten().InnerExceptions.Count, Is.EqualTo(1));
            Assert.That(panel.CloseToken, Is.EqualTo(oldToken));
            Assert.That(panel.CloseToken.IsCancellationRequested, Is.True);
            Assert.That(panel.CloseCount, Is.EqualTo(1));
            Assert.That(await session.Result, Is.EqualTo(19));
            Assert.That(await session.Hidden, Is.True);
            Assert.That(UISdk.Top, Is.Null);
            Assert.That(panel.gameObject.activeSelf, Is.False);
            Assert.That(await panel.Open(true).Shown, Is.True);
            Assert.That(panel.CapturedToken, Is.Not.EqualTo(oldToken));
            Assert.That(panel.CapturedToken.IsCancellationRequested, Is.False);
            panel.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator ReopenFromOnCloseIsRejectedAndCloseStillCompletes() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<TestPopup>();
            var session = panel.Open();
            panel.Closed = () => panel.Open(true);
            var error = Assert.Throws<InvalidOperationException>(() => panel.Close(true));
            Assert.That(error.Message, Does.Contain("own closing callbacks"));
            Assert.That(panel.CloseToken, Is.EqualTo(panel.CapturedToken));
            Assert.That(panel.CloseToken.IsCancellationRequested, Is.True);
            Assert.That(await session.Result, Is.EqualTo(-1));
            Assert.That(await session.Hidden, Is.True);
            Assert.That(UISdk.Top, Is.Null);
            panel.Closed = null;
            Assert.That(await panel.Open(true).Shown, Is.True);
            panel.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator FailedInputAcquisitionPublishesRollbackAndCallsLaterListeners() => UniTask.ToCoroutine(async () => {
            var first = new List<bool>();
            var last = new List<bool>();
            Action<bool> failing = blocked => {
                AssertRaycastBlocker(UISdk.IsInputBlocked);
                if (blocked) throw new InvalidOperationException("input true failed");
            };
            UISdk.InputBlockedChanged += first.Add;
            UISdk.InputBlockedChanged += failing;
            UISdk.InputBlockedChanged += last.Add;
            try {
                Assert.Throws<InvalidOperationException>(() => UISdk.BlockInput());
                CollectionAssert.AreEqual(new[] { true, false }, first);
                CollectionAssert.AreEqual(first, last);
                Assert.That(UISdk.IsInputBlocked, Is.False);
                AssertRaycastBlocker(false);
            } finally {
                UISdk.InputBlockedChanged -= first.Add;
                UISdk.InputBlockedChanged -= failing;
                UISdk.InputBlockedChanged -= last.Add;
            }
            await UniTask.CompletedTask;
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator ReentrantInputAcquisitionPublishesInOrderToEveryListener() => UniTask.ToCoroutine(async () => {
            var first = new List<bool>();
            var second = new List<bool>();
            InputBlock nested = default;
            Action<bool> listener = blocked => {
                first.Add(blocked);
                if (!blocked) nested = UISdk.BlockInput();
                AssertRaycastBlocker(UISdk.IsInputBlocked);
            };
            UISdk.InputBlockedChanged += listener;
            UISdk.InputBlockedChanged += second.Add;
            try {
                var lease = UISdk.BlockInput();
                lease.Dispose();
                CollectionAssert.AreEqual(new[] { true, false, true }, first);
                CollectionAssert.AreEqual(first, second);
                Assert.That(UISdk.IsInputBlocked, Is.True);
                AssertRaycastBlocker(true);
                lease.Dispose();
                Assert.That(second.Count, Is.EqualTo(3));
            } finally {
                UISdk.InputBlockedChanged -= listener;
                nested.Dispose();
                UISdk.InputBlockedChanged -= second.Add;
            }
            Assert.That(UISdk.IsInputBlocked, Is.False);
            CollectionAssert.AreEqual(new[] { true, false, true, false }, second);
            await UniTask.CompletedTask;
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator InputPublishAggregatesErrorsFromTrueAndRollbackFalse() => UniTask.ToCoroutine(async () => {
            var changes = new List<bool>();
            Action<bool> first = blocked => throw new InvalidOperationException($"first {blocked}");
            Action<bool> second = blocked => throw new ArgumentException($"second {blocked}");
            UISdk.InputBlockedChanged += first;
            UISdk.InputBlockedChanged += second;
            UISdk.InputBlockedChanged += changes.Add;
            try {
                var error = Assert.Throws<AggregateException>(() => UISdk.BlockInput());
                Assert.That(error.Flatten().InnerExceptions.Count, Is.EqualTo(4));
                CollectionAssert.AreEqual(new[] { true, false }, changes);
                Assert.That(UISdk.IsInputBlocked, Is.False);
                AssertRaycastBlocker(false);
            } finally {
                UISdk.InputBlockedChanged -= first;
                UISdk.InputBlockedChanged -= second;
                UISdk.InputBlockedChanged -= changes.Add;
            }
            await UniTask.CompletedTask;
        });

        private static void AssertRaycastBlocker(bool blocked) {
            Assert.That(UIRoot.Current.raycastBlocker.raycastTarget, Is.EqualTo(blocked));
        }
    }
}