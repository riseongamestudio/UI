using System;
using System.Collections;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using LitMotion;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace RiseOn.UI.Tests {
    public sealed class NotificationTests {
        private readonly List<IDisposable> created = new();
        private UISettings settings;
        private float now;
        private readonly ManualMotionDispatcher clock = new();
        private GameObject toastPrefab;
        private GameObject indicatorPrefab;
        private GameObject eventsObject;
        private EventSystem events;

        [UnitySetUp]
        public IEnumerator SetUp() {
            settings = ScriptableObject.CreateInstance<UISettings>();
            UIRoot.OverrideForTests(settings);
            UISdk.InstantTransitions = true;
            now = 0f;
            clock.Reset();
            UIRoot.Current.enabled = false;
            UIRoot.Current.Toasts.time = () => now;
            UIRoot.Current.BusyIndicators.time = () => now;
            toastPrefab = new GameObject("Toast template", typeof(RectTransform), typeof(CanvasGroup));
            toastPrefab.SetActive(false);
            toastPrefab.AddComponent<TestToast>().Configure();
            indicatorPrefab = new GameObject("BusyIndicator template", typeof(RectTransform), typeof(CanvasGroup));
            indicatorPrefab.SetActive(false);
            indicatorPrefab.AddComponent<TestBusyIndicator>().Configure();
            events = EventSystem.current;
            if (events == null) {
                eventsObject = new GameObject("Notification events", typeof(EventSystem));
                events = eventsObject.GetComponent<EventSystem>();
            }
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown() {
            foreach (var item in created) item.Dispose();
            created.Clear();
            clock.Reset();
            Object.Destroy(toastPrefab);
            Object.Destroy(indicatorPrefab);
            if (eventsObject != null) Object.Destroy(eventsObject);
            Object.Destroy(settings);
            Object.Destroy(UIRoot.Current.gameObject);
            yield return null;
        }

        private TestToast Toast(float seconds = 0f, float duration = .04f) {
            toastPrefab.GetComponent<TestToast>().Configure(seconds, duration);
            var toast = UIRoot.Current.CreateNotification(toastPrefab.GetComponent<TestToast>());
            toast.transitionScheduler = clock.Scheduler;
            created.Add(toast);
            return toast;
        }

        private TestBusyIndicator Indicator() {
            var indicator = UIRoot.Current.CreateNotification(indicatorPrefab.GetComponent<TestBusyIndicator>());
            indicator.transitionScheduler = clock.Scheduler;
            created.Add(indicator);
            return indicator;
        }

        private void Advance(float seconds) { TickAt(now + seconds); }

        private void TickAt(float next) {
            var delta = Mathf.Max(0, next - now);
            now = next;
            clock.Update(delta);
            UIRoot.Current.Toasts.Tick(delta, now);
            UIRoot.Current.BusyIndicators.Tick(now);
        }

        private void AdvanceUntil(Func<bool> complete) {
            for (var tick = 0; !complete(); tick++) {
                Assert.That(tick, Is.LessThan(20000), "The state did not complete after 1000 simulated seconds.");
                Advance(.05f);
            }
        }

        private async UniTask<T> Complete<T>(UniTask<T> task) {
            AdvanceUntil(() => task.Status is not UniTaskStatus.Pending);
            return await task;
        }

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator ToastFifoAndRepeatedShowKeepTheSameSession() => UniTask.ToCoroutine(async () => {
            var first = Toast();
            var second = Toast();
            var a = first.Show();
            var b = second.Show();
            Assert.That(first.Show(), Is.SameAs(a));
            Assert.That(second.Show(), Is.SameAs(b));
            Assert.That(await Complete(a.Shown), Is.True);
            Assert.That(b.Shown.Status, Is.EqualTo(UniTaskStatus.Pending));
            first.Hide();
            Assert.That(await a.Result, Is.EqualTo(ToastResult.Canceled));
            Assert.That(await Complete(a.Hidden), Is.True);
            Assert.That(await Complete(b.Shown), Is.True);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator OverflowDropsTheOldestOfFiveWaitingToasts() => UniTask.ToCoroutine(async () => {
            var front = Toast().Show();
            var sessions = new List<ToastSession>();
            for (var i = 0; i < 6; i++) sessions.Add(Toast().Show());
            Assert.That(await sessions[0].Result, Is.EqualTo(ToastResult.Dropped));
            Assert.That(await sessions[0].Shown, Is.False);
            Assert.That(await sessions[0].Hidden, Is.True);
            for (var i = 1; i < sessions.Count; i++) {
                Assert.That(sessions[i].Result.Status, Is.EqualTo(UniTaskStatus.Pending));
                Assert.That(sessions[i].Shown.Status, Is.EqualTo(UniTaskStatus.Pending));
            }
            Assert.That(front.Result.Status, Is.EqualTo(UniTaskStatus.Pending));
            UISdk.ClearToasts(true);
            await UniTask.NextFrame();
            foreach (var session in sessions) Assert.That(session.Hidden.Status, Is.EqualTo(UniTaskStatus.Succeeded));
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator BlockedInputDefersPresentationButDoesNotStopQueueExpiry() => UniTask.ToCoroutine(async () => {
            using var block = UISdk.BlockInput();
            var toast = Toast();
            var session = toast.Show();
            await UniTask.NextFrame();
            Assert.That(toast.gameObject.activeSelf, Is.False);
            Assert.That(session.Shown.Status, Is.EqualTo(UniTaskStatus.Pending));
            UIRoot.Current.Toasts.Tick(0f, now + 30.01f);
            Assert.That(await session.Result, Is.EqualTo(ToastResult.Expired));
            Assert.That(await Complete(session.Shown), Is.False);
            Assert.That(await Complete(session.Hidden), Is.True);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator HoldingTheBannerPausesItsTimeout() => UniTask.ToCoroutine(async () => {
            var toast = Toast(.12f);
            var session = toast.Show();
            Assert.That(await Complete(session.Shown), Is.True);
            var pointer = new PointerEventData(events) { pointerId = 3 };
            ExecuteEvents.Execute(toast.gameObject, pointer, ExecuteEvents.pointerDownHandler);
            UIRoot.Current.Toasts.Tick(.2f, now);
            Assert.That(session.Result.Status, Is.EqualTo(UniTaskStatus.Pending));
            ExecuteEvents.Execute(toast.gameObject, pointer, ExecuteEvents.pointerUpHandler);
            UIRoot.Current.Toasts.Tick(.2f, now);
            Assert.That(await session.Result, Is.EqualTo(ToastResult.TimedOut));
            Assert.That(await Complete(session.Hidden), Is.True);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator InputBlockPausesTheVisibleToastAndResumesAfterRelease() => UniTask.ToCoroutine(async () => {
            var toast = Toast(.12f);
            var session = toast.Show();
            Assert.That(await Complete(session.Shown), Is.True);
            var block = UISdk.BlockInput();
            UIRoot.Current.Toasts.Tick(.2f, now);
            Assert.That(session.Result.Status, Is.EqualTo(UniTaskStatus.Pending));
            ExecuteEvents.Execute(toast.gameObject, new PointerEventData(events), ExecuteEvents.pointerClickHandler);
            Assert.That(session.Result.Status, Is.EqualTo(UniTaskStatus.Pending));
            block.Dispose();
            UIRoot.Current.Toasts.Tick(.2f, now);
            Assert.That(await session.Result, Is.EqualTo(ToastResult.TimedOut));
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator TimeoutBeginsOnlyAfterEntranceAndIgnoresTimeScale() => UniTask.ToCoroutine(async () => {
            UISdk.InstantTransitions = false;
            var previous = Time.timeScale;
            Time.timeScale = 0f;
            try {
                var toast = Toast(.12f, .16f);
                var session = toast.Show();
                UIRoot.Current.Toasts.Tick(1f, now);
                Assert.That(session.Shown.Status, Is.EqualTo(UniTaskStatus.Pending));
                Assert.That(session.Result.Status, Is.EqualTo(UniTaskStatus.Pending));
                Assert.That(await Complete(session.Shown), Is.True);
                Advance(.13f);
                Assert.That(await session.Result, Is.EqualTo(ToastResult.TimedOut));
                Assert.That(await Complete(session.Hidden), Is.True);
            } finally { Time.timeScale = previous; }
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator TapClosesBeforeInvokingTheCallbackExactlyOnce() => UniTask.ToCoroutine(async () => {
            UISdk.InstantTransitions = false;
            var toast = Toast();
            var calls = 0;
            ToastSession session = null;
            session = toast.Show(() => {
                Assert.That(toast.gameObject.activeSelf, Is.False);
                Assert.That(session.Hidden.Status, Is.EqualTo(UniTaskStatus.Succeeded));
                calls++;
            });
            await Complete(session.Shown);
            var pointer = new PointerEventData(events);
            ExecuteEvents.Execute(toast.gameObject, pointer, ExecuteEvents.pointerClickHandler);
            ExecuteEvents.Execute(toast.gameObject, pointer, ExecuteEvents.pointerClickHandler);
            Assert.That(await session.Result, Is.EqualTo(ToastResult.Tapped));
            Assert.That(calls, Is.Zero);
            await Complete(session.Hidden);
            await UniTask.NextFrame();
            toast.Dispose();
            Assert.That(calls, Is.EqualTo(1));
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator SwipeLeftDismissesWithoutTapping() => Swipe(new Vector2(-100f, 0f));
        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator SwipeRightDismissesWithoutTapping() => Swipe(new Vector2(100f, 0f));
        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator SwipeUpDismissesWithoutTapping() => Swipe(new Vector2(0f, 100f));

        private IEnumerator Swipe(Vector2 delta) => UniTask.ToCoroutine(async () => {
            var toast = Toast();
            var calls = 0;
            var session = toast.Show(() => calls++);
            await Complete(session.Shown);
            var scale = UIRoot.Current.GetComponent<Canvas>().scaleFactor;
            var pointer = new PointerEventData(events) { pointerId = 1, pressPosition = new Vector2(300f, 300f), position = new Vector2(300f, 300f) + delta * scale };
            ExecuteEvents.Execute(toast.gameObject, pointer, ExecuteEvents.pointerDownHandler);
            ExecuteEvents.Execute(toast.gameObject, pointer, ExecuteEvents.beginDragHandler);
            ExecuteEvents.Execute(toast.gameObject, pointer, ExecuteEvents.dragHandler);
            ExecuteEvents.Execute(toast.gameObject, pointer, ExecuteEvents.endDragHandler);
            ExecuteEvents.Execute(toast.gameObject, pointer, ExecuteEvents.pointerClickHandler);
            Assert.That(await session.Result, Is.EqualTo(ToastResult.Swiped));
            Assert.That(calls, Is.Zero);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator ShortOrDownwardDragDoesNotDismissOrTap() => UniTask.ToCoroutine(async () => {
            var toast = Toast();
            var session = toast.Show();
            await Complete(session.Shown);
            var pointer = new PointerEventData(events) { pressPosition = new Vector2(300f, 300f), position = new Vector2(300f, 200f) };
            ExecuteEvents.Execute(toast.gameObject, pointer, ExecuteEvents.beginDragHandler);
            ExecuteEvents.Execute(toast.gameObject, pointer, ExecuteEvents.endDragHandler);
            ExecuteEvents.Execute(toast.gameObject, pointer, ExecuteEvents.pointerClickHandler);
            Assert.That(session.Result.Status, Is.EqualTo(UniTaskStatus.Pending));
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator TwoWaitingPreviewsAreVisibleWithoutStartingTheirSessions() => UniTask.ToCoroutine(async () => {
            var front = Toast();
            await Complete(front.Show().Shown);
            var queue = new[] { Toast(.08f), Toast(.08f), Toast(.08f) };
            foreach (var toast in queue) toast.Show();
            UIRoot.Current.Toasts.Tick(.14f, now);
            Assert.That(queue[0].gameObject.activeSelf, Is.True);
            Assert.That(queue[1].gameObject.activeSelf, Is.True);
            Assert.That(queue[2].gameObject.activeSelf, Is.False);
            foreach (var toast in queue) {
                Assert.That(toast.Session.Shown.Status, Is.EqualTo(UniTaskStatus.Pending));
                Assert.That(toast.Session.Result.Status, Is.EqualTo(UniTaskStatus.Pending));
                Assert.That(((IUIElement)toast).Group.blocksRaycasts, Is.False);
            }
            Assert.That(UIRoot.Current.toast.GetComponent<ToastLayer>().CloseAll.gameObject.activeSelf, Is.True);
            Assert.That(UIRoot.Current.toast.GetComponent<ToastLayer>().Container.GetComponent<UnityEngine.UI.SafeArea>().enabled, Is.True);
            UIRoot.Current.toast.GetComponent<ToastLayer>().CloseAll.onClick.Invoke();
            await UniTask.NextFrame();
            Assert.That(front.gameObject.activeSelf, Is.False);
            foreach (var toast in queue) Assert.That(toast.gameObject.activeSelf, Is.False);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator CancelCurrentAndQueuedAndPreCanceledShowsCompleteTheirSessions() => UniTask.ToCoroutine(async () => {
            var first = Toast();
            using var activeCancellation = new CancellationTokenSource();
            var active = first.Show(token: activeCancellation.Token);
            await Complete(active.Shown);
            using var queuedCancellation = new CancellationTokenSource();
            var queued = Toast().Show(token: queuedCancellation.Token);
            queuedCancellation.Cancel();
            activeCancellation.Cancel();
            var canceled = Toast().Show(token: new CancellationToken(true));
            foreach (var session in new[] { active, queued, canceled }) {
                Assert.That(await session.Result, Is.EqualTo(ToastResult.Canceled));
                Assert.That(await Complete(session.Hidden), Is.True);
            }
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator WaitingPreviewHidesTextAndPromotionPreservesDisabledLabels() => UniTask.ToCoroutine(async () => {
            var front = Toast();
            await Complete(front.Show().Shown);
            var waiting = Toast();
            var label = new GameObject("Waiting title", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
            label.transform.SetParent(waiting.transform, false);
            label.text = "Waiting title must not show through the active banner";
            var hidden = new GameObject("Optional label", typeof(RectTransform), typeof(TMPro.TextMeshProUGUI)).GetComponent<TMPro.TMP_Text>();
            hidden.transform.SetParent(waiting.transform, false);
            hidden.enabled = false;
            var session = waiting.Show();
            Assert.That(label.enabled, Is.False);
            Assert.That(hidden.enabled, Is.False);
            // Another enqueue refreshes the preview; it must retain the original label state.
            Toast().Show();
            Assert.That(label.enabled, Is.False);
            front.Hide();
            await Complete(session.Shown);
            Assert.That(label.enabled, Is.True);
            Assert.That(hidden.enabled, Is.False);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator EndingAWaitingPreviewRestoresTextBeforeReuse() => UniTask.ToCoroutine(async () => {
            var front = Toast();
            await Complete(front.Show().Shown);
            var waiting = Toast();
            var label = new GameObject("Waiting title", typeof(RectTransform), typeof(Text)).GetComponent<Text>();
            label.transform.SetParent(waiting.transform, false);
            var first = waiting.Show();
            Assert.That(label.enabled, Is.False);
            waiting.Hide();
            Assert.That(await first.Hidden, Is.True);
            Assert.That(label.enabled, Is.True, "A finished preview must release its temporary text state.");
            label.enabled = false;
            var next = waiting.Show();
            front.Hide();
            await Complete(next.Shown);
            Assert.That(label.enabled, Is.False, "Reuse must preserve the caller's current state.");
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator ClearAllHasAFixedGapBelowTheStack() => UniTask.ToCoroutine(async () => {
            var front = Toast();
            await Complete(front.Show().Shown);
            Toast().Show();
            Toast().Show();
            Canvas.ForceUpdateCanvases();
            var close = (RectTransform)UIRoot.Current.toast.GetComponent<ToastLayer>().CloseAll.transform;
            var stack = new Vector3[4];
            var control = new Vector3[4];
            front.RectTF.GetWorldCorners(stack);
            close.GetWorldCorners(control);
            // Compare in the stack container's point space, independently of DPI/canvas scale.
            var parent = front.Slot.parent;
            var frontBottom = parent.InverseTransformPoint(stack[0]).y;
            var controlTop = parent.InverseTransformPoint(control[1]).y;
            Assert.That(frontBottom - controlTop, Is.GreaterThanOrEqualTo(24f));
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator ClearAllFollowsATallAnimatedFrontAndResizedSafeContainer() => UniTask.ToCoroutine(async () => {
            UISdk.InstantTransitions = false;
            var front = Toast(0f, .2f);
            front.RectTF.sizeDelta = new Vector2(600f, 300f);
            var session = front.Show();
            Toast().Show();
            await Complete(session.Shown);
            CheckGap();
            // Device rotation/cutouts resize the native SafeArea container.
            // Drive its geometry directly here; this is not native-screen simulation.
            var layer = UIRoot.Current.toast.GetComponent<ToastLayer>();
            var safeArea = layer.Container.GetComponent<UnityEngine.UI.SafeArea>();
            var wasEnabled = safeArea.enabled;
            try {
                safeArea.enabled = false;
                layer.Container.sizeDelta += new Vector2(-80f, -100f);
                Canvas.ForceUpdateCanvases();
                CheckGap();
            } finally { safeArea.enabled = wasEnabled; }

            void CheckGap() {
                Canvas.ForceUpdateCanvases();
                // Exercise the root lifecycle hook while its normal Update is disabled by this fixture.
                UIRoot.Current.SendMessage("LateUpdate", SendMessageOptions.RequireReceiver);
                var stack = new Vector3[4];
                var control = new Vector3[4];
                front.RectTF.GetWorldCorners(stack);
                ((RectTransform)UIRoot.Current.toast.GetComponent<ToastLayer>().CloseAll.transform).GetWorldCorners(control);
                var parent = front.Slot.parent;
                Assert.That(parent.InverseTransformPoint(stack[0]).y - parent.InverseTransformPoint(control[1]).y,
                    Is.GreaterThanOrEqualTo(24f));
            }
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator DisposeCutsOffQueuedEnteringVisibleAndLeavingToasts() => UniTask.ToCoroutine(async () => {
            UISdk.InstantTransitions = false;
            var entering = Toast(0f, .2f);
            var a = entering.Show();
            var queued = Toast();
            var b = queued.Show();
            queued.Dispose();
            entering.Dispose();
            Assert.That(await Complete(a.Shown), Is.False);
            Assert.That(await Complete(a.Hidden), Is.False);
            Assert.That(await Complete(b.Hidden), Is.False);
            var visible = Toast();
            var c = visible.Show();
            await Complete(c.Shown);
            visible.Dispose();
            Assert.That(await Complete(c.Hidden), Is.False);
            var leaving = Toast(0f, .2f);
            var d = leaving.Show();
            await Complete(d.Shown);
            leaving.Hide();
            Assert.That(d.Hidden.Status, Is.EqualTo(UniTaskStatus.Pending));
            leaving.Dispose();
            leaving.Dispose();
            Assert.That(await Complete(d.Hidden), Is.False);
            Assert.That(leaving.gameObject.activeSelf, Is.False);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator HideAllowsReuseAndOldCancellationCannotCloseTheNewSession() => UniTask.ToCoroutine(async () => {
            var toast = Toast();
            using var cancellation = new CancellationTokenSource();
            var first = toast.Show(token: cancellation.Token);
            await Complete(first.Shown);
            toast.Hide();
            await Complete(first.Hidden);
            var second = toast.Show();
            cancellation.Cancel();
            await Complete(second.Shown);
            Assert.That(second, Is.Not.SameAs(first));
            Assert.That(second.Result.Status, Is.EqualTo(UniTaskStatus.Pending));
            Assert.That(await first.Result, Is.EqualTo(ToastResult.Canceled));
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator BusyIndicatorBlocksImmediatelyAndNeverShowsForAShortRequest() => UniTask.ToCoroutine(async () => {
            var indicator = Indicator();
            var session = indicator.Show();
            Assert.That(UISdk.IsInputBlocked, Is.True);
            Assert.That(indicator.Show(), Is.SameAs(session));
            Assert.That(indicator.gameObject.activeSelf, Is.False);
            indicator.Hide();
            Assert.That(UISdk.IsInputBlocked, Is.False);
            Assert.That(await Complete(session.Shown), Is.False);
            Assert.That(await Complete(session.Hidden), Is.True);
            Advance(0.55f);
            Assert.That(indicator.gameObject.activeSelf, Is.False);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator BusyIndicatorDelayMinimumAndInputReleaseAreIndependent() => UniTask.ToCoroutine(async () => {
            UISdk.InstantTransitions = false;
            var indicator = Indicator();
            var session = indicator.Show();
            TickAt(now);
            Assert.That(indicator.gameObject.activeSelf, Is.False);
            Assert.That(await Complete(session.Shown), Is.True);
            Assert.That(now, Is.GreaterThanOrEqualTo(.5f));
            var shown = now;
            indicator.Hide();
            Assert.That(UISdk.IsInputBlocked, Is.False);
            Assert.That(indicator.gameObject.activeSelf, Is.True);
            Assert.That(UIRoot.Current.busyIndicator.GetComponent<BusyIndicatorLayer>().dim.gameObject.activeSelf, Is.True);
            Assert.That(await Complete(session.Hidden), Is.True);
            Assert.That(now - shown, Is.GreaterThanOrEqualTo(.5f));
            Assert.That(UIRoot.Current.busyIndicator.GetComponent<BusyIndicatorLayer>().dim.gameObject.activeSelf, Is.False);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator ReleasedBusyIndicatorDoesNotCatchRaysDuringMinimumOrExit() => UniTask.ToCoroutine(async () => {
            UISdk.InstantTransitions = false;
            var button = new GameObject("Underlying input", typeof(RectTransform), typeof(Image), typeof(Button));
            var rect = (RectTransform)button.transform;
            rect.SetParent(UIRoot.Current.panel.transform, false);
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            var indicator = Indicator();
            var session = indicator.Show();
            await Complete(session.Shown);
            Canvas.ForceUpdateCanvases();
            indicator.Hide();
            await UniTask.NextFrame();
            Assert.That(UISdk.IsInputBlocked, Is.False);
            AssertRaysReachButton(events, button);
            AdvanceUntil(() => ((IUIElement)indicator).State is UIElementState.Hiding);
            AssertRaysReachButton(events, button);
            await Complete(session.Hidden);

            static void AssertRaysReachButton(EventSystem events, GameObject button) {
                var pointer = new PointerEventData(events) { position = new Vector2(Screen.width * .5f, Screen.height * .5f) };
                var hits = new List<RaycastResult>();
                events.RaycastAll(pointer, hits);
                Assert.That(hits.Count, Is.GreaterThan(0));
                Assert.That(hits[0].gameObject, Is.SameAs(button));
            }
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator BusyIndicatorKeepsTheVisibleRequestThenChoosesTheNewestHeldOne() => UniTask.ToCoroutine(async () => {
            var first = Indicator();
            var a = first.Show();
            await Complete(a.Shown);
            var second = Indicator();
            var b = second.Show();
            var newest = Indicator();
            var c = newest.Show();
            Advance(0.1f);
            Assert.That(UIRoot.Current.BusyIndicators.Visible, Is.SameAs(first));
            Assert.That(b.Shown.Status, Is.EqualTo(UniTaskStatus.Pending));
            first.Hide();
            Assert.That(UISdk.IsInputBlocked, Is.True);
            await Complete(c.Shown);
            Assert.That(UIRoot.Current.BusyIndicators.Visible, Is.SameAs(newest));
            Assert.That(b.Shown.Status, Is.EqualTo(UniTaskStatus.Pending));
            newest.Hide();
            await Complete(b.Shown);
            Assert.That(UIRoot.Current.BusyIndicators.Visible, Is.SameAs(second));
            second.Hide();
            Assert.That(UISdk.IsInputBlocked, Is.False);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator LaterRequestsDoNotReplaceTheFirstDuringItsInitialDelay() => UniTask.ToCoroutine(async () => {
            var first = Indicator();
            var a = first.Show();
            var second = Indicator();
            var b = second.Show();
            Assert.That(await Complete(a.Shown), Is.True);
            Assert.That(b.Shown.Status, Is.EqualTo(UniTaskStatus.Pending));
            Assert.That(UIRoot.Current.BusyIndicators.Visible, Is.SameAs(first));
            first.Hide();
            Assert.That(await Complete(b.Shown), Is.True);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator BusyIndicatorSwapHasNoSecondDelay() => UniTask.ToCoroutine(async () => {
            var first = Indicator();
            await Complete(first.Show().Shown);
            Advance(0.51f);
            var next = Indicator();
            var session = next.Show();
            first.Hide();
            // An eligible swap completes on this tick in Instant mode, without a new delay phase.
            TickAt(now);
            Assert.That(session.Shown.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(await Complete(session.Shown), Is.True);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator BusyIndicatorDisposeCutsOffDelayAndVisibleMinimum() => UniTask.ToCoroutine(async () => {
            var delayed = Indicator();
            var a = delayed.Show();
            delayed.Dispose();
            delayed.Dispose();
            Assert.That(UISdk.IsInputBlocked, Is.False);
            Assert.That(await Complete(a.Shown), Is.False);
            Assert.That(await Complete(a.Hidden), Is.False);
            var visible = Indicator();
            var b = visible.Show();
            await Complete(b.Shown);
            var next = Indicator();
            var c = next.Show();
            visible.Dispose();
            Assert.That(await Complete(b.Hidden), Is.False);
            Assert.That(visible.gameObject.activeSelf, Is.False);
            Assert.That(await Complete(c.Shown), Is.True);
            Assert.That(UISdk.IsInputBlocked, Is.True);
            next.Dispose();
            Assert.That(UISdk.IsInputBlocked, Is.False);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator BusyIndicatorQueuedReleaseAndReuseDoNotLeakInputBlocks() => UniTask.ToCoroutine(async () => {
            var first = Indicator();
            await Complete(first.Show().Shown);
            var waiting = Indicator();
            var queued = waiting.Show();
            waiting.Hide();
            Assert.That(await Complete(queued.Shown), Is.False);
            Assert.That(await Complete(queued.Hidden), Is.True);
            var again = waiting.Show();
            Assert.That(again, Is.Not.SameAs(queued));
            waiting.Dispose();
            Assert.That(await Complete(again.Hidden), Is.False);
            Assert.That(UISdk.IsInputBlocked, Is.True);
            first.Dispose();
            Assert.That(UISdk.IsInputBlocked, Is.False);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator BusyIndicatorAndExternalBlockKeepIndependentInputCounts() => UniTask.ToCoroutine(async () => {
            var block = UISdk.BlockInput();
            var indicator = Indicator();
            indicator.Show();
            indicator.Hide();
            Assert.That(UISdk.IsInputBlocked, Is.True);
            block.Dispose();
            Assert.That(UISdk.IsInputBlocked, Is.False);
            await UniTask.NextFrame();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator BusyIndicatorReshowDuringMinimumAndExitReacquiresInput() => UniTask.ToCoroutine(async () => {
            UISdk.InstantTransitions = false;
            var indicator = Indicator();
            indicator.Configure(.25f);
            var first = indicator.Show();
            await Complete(first.Shown);
            indicator.Hide();
            Assert.That(UISdk.IsInputBlocked, Is.False);
            Assert.That(indicator.Show(), Is.SameAs(first));
            Assert.That(UISdk.IsInputBlocked, Is.True);
            indicator.Hide();
            await Complete(first.Hidden);
            var next = indicator.Show();
            await Complete(next.Shown);
            Advance(0.51f);
            indicator.Hide();
            AdvanceUntil(() => ((IUIElement)indicator).State is UIElementState.Hiding);
            Assert.That(indicator.Show(), Is.SameAs(next));
            Assert.That(UISdk.IsInputBlocked, Is.True);
            indicator.Hide();
            Assert.That(await Complete(next.Hidden), Is.True);
            Assert.That(UISdk.IsInputBlocked, Is.False);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator ReshowingTheOutgoingBusyIndicatorKeepsItsSessionAndInputUntilReleased() => UniTask.ToCoroutine(async () => {
            UISdk.InstantTransitions = false;
            var first = Indicator();
            var a = first.Show();
            await Complete(a.Shown);
            Advance(0.51f);
            var next = Indicator();
            var b = next.Show();
            first.Hide();
            AdvanceUntil(() => UIRoot.Current.BusyIndicators.Visible == next);
            Assert.That(first.Show(), Is.SameAs(a));
            await Complete(b.Shown);
            Assert.That(a.Hidden.Status, Is.EqualTo(UniTaskStatus.Pending));
            next.Hide();
            AdvanceUntil(() => UIRoot.Current.BusyIndicators.Visible == first && ((IUIElement)first).State is UIElementState.Shown);
            first.Hide();
            Assert.That(UISdk.IsInputBlocked, Is.False);
            Assert.That(await Complete(a.Hidden), Is.True);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator InputReleaseListenerCanDisposeTheBusyIndicatorReentrantly() => UniTask.ToCoroutine(async () => {
            var indicator = Indicator();
            var session = indicator.Show();
            Action<bool> listener = blocked => { if (!blocked) indicator.Dispose(); };
            UISdk.InputBlockedChanged += listener;
            try {
                indicator.Hide();
                Assert.That(UISdk.IsInputBlocked, Is.False);
                Assert.That(await Complete(session.Hidden), Is.False);
            } finally { UISdk.InputBlockedChanged -= listener; }
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator InputReleaseListenerCanReshowTheBusyIndicatorWithoutLosingItsNewHold() => UniTask.ToCoroutine(async () => {
            var indicator = Indicator();
            var session = indicator.Show();
            Action<bool> listener = blocked => { if (!blocked) indicator.Show(); };
            UISdk.InputBlockedChanged += listener;
            try {
                indicator.Hide();
                Assert.That(UISdk.IsInputBlocked, Is.True);
                Assert.That(indicator.Show(), Is.SameAs(session));
                Assert.That(session.Hidden.Status, Is.EqualTo(UniTaskStatus.Pending));
            } finally { UISdk.InputBlockedChanged -= listener; }
            indicator.Hide();
            Assert.That(UISdk.IsInputBlocked, Is.False);
            Assert.That(await Complete(session.Hidden), Is.True);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator AFailingInputListenerDoesNotReleaseAReentrantNewSession() => UniTask.ToCoroutine(async () => {
            var indicator = Indicator();
            BusyIndicatorSession nested = null;
            var entered = false;
            Action<bool> listener = blocked => {
                if (!blocked || entered) return;
                entered = true;
                indicator.Hide();
                nested = indicator.Show();
                throw new InvalidOperationException("show callback failure");
            };
            UISdk.InputBlockedChanged += listener;
            try {
                var error = Assert.Catch<Exception>(() => indicator.Show());
                Assert.That(error.Message, Does.Contain("show callback failure"));
                Assert.That(nested, Is.Not.Null);
                Assert.That(indicator.Show(), Is.SameAs(nested));
                Assert.That(UISdk.IsInputBlocked, Is.True);
            } finally { UISdk.InputBlockedChanged -= listener; }
            indicator.Hide();
            Assert.That(UISdk.IsInputBlocked, Is.False);
            Assert.That(await Complete(nested.Hidden), Is.True);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator ReentrantHoldKeepsItsLeaseWhenTheVisibleSessionIsReused() {
            return ReentrantHold(false);
        }

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator ReentrantHoldSurvivesAFailingOuterCallback() {
            return ReentrantHold(true);
        }

        private IEnumerator ReentrantHold(bool failCallback) => UniTask.ToCoroutine(async () => {
            var indicator = Indicator();
            var session = indicator.Show();
            Assert.That(await Complete(session.Shown), Is.True);
            indicator.Hide();
            Assert.That(session.Hidden.Status, Is.EqualTo(UniTaskStatus.Pending));
            Assert.That(UISdk.IsInputBlocked, Is.False);
            BusyIndicatorSession nested = null;
            var entered = false;
            Action<bool> listener = blocked => {
                if (!blocked || entered) return;
                entered = true;
                indicator.Hide();
                nested = indicator.Show();
                if (failCallback) throw new InvalidOperationException("reused hold callback failure");
            };
            UISdk.InputBlockedChanged += listener;
            try {
                if (failCallback) {
                    var error = Assert.Catch<Exception>(() => indicator.Show());
                    Assert.That(error.Message, Does.Contain("reused hold callback failure"));
                } else Assert.That(indicator.Show(), Is.SameAs(session));
                Assert.That(nested, Is.SameAs(session));
                Assert.That(indicator.Held, Is.True);
                Assert.That(UISdk.IsInputBlocked, Is.True);
            } finally { UISdk.InputBlockedChanged -= listener; }
            indicator.Hide();
            Assert.That(UISdk.IsInputBlocked, Is.False, "Only the inner hold can own a lease after reentry.");
            indicator.Dispose();
            Assert.That(UISdk.IsInputBlocked, Is.False);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator FadeThroughSwapUsesSequentialContents() => Swap(BusyIndicatorLayer.SwapStyle.FadeThrough);
        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator SlideUpSwapMovesBothContents() => Swap(BusyIndicatorLayer.SwapStyle.SlideUp);
        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator ScalePopSwapUsesScaleAndAlpha() => Swap(BusyIndicatorLayer.SwapStyle.ScalePop);
        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator CrossFadeSwapOverlapsContents() => Swap(BusyIndicatorLayer.SwapStyle.CrossFade);
        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator NoneSwapChangesWithoutAnimating() => Swap(BusyIndicatorLayer.SwapStyle.None);

        private IEnumerator Swap(BusyIndicatorLayer.SwapStyle style) => UniTask.ToCoroutine(async () => {
            UISdk.InstantTransitions = false;
            var layer = UIRoot.Current.busyIndicator.GetComponent<BusyIndicatorLayer>();
            layer.Swap = style;
            layer.SwapSeconds = .4f;
            var first = Indicator();
            var firstSession = first.Show();
            await Complete(firstSession.Shown);
            Advance(0.51f);
            var second = Indicator();
            var session = second.Show();
            first.Hide();
            var swapStart = now;
            TickAt(swapStart);
            Assert.That(UIRoot.Current.BusyIndicators.Visible, Is.SameAs(second));
            if (style is BusyIndicatorLayer.SwapStyle.None) Assert.That(first.gameObject.activeSelf, Is.False);
            if (style is not BusyIndicatorLayer.SwapStyle.None) {
                TickAt(swapStart + .07f);
                var outgoingAlpha = ((IUIElement)first).Group.alpha;
                var incomingAlpha = ((IUIElement)second).Group.alpha;
                Assert.That(outgoingAlpha, Is.LessThan(1f));
                if (style is BusyIndicatorLayer.SwapStyle.FadeThrough) Assert.That(incomingAlpha, Is.EqualTo(0f).Within(.001f));
                else Assert.That(incomingAlpha, Is.InRange(.001f, .999f));
                if (style is BusyIndicatorLayer.SwapStyle.SlideUp) {
                    Assert.That(second.RectTF.anchoredPosition.y, Is.LessThan(0f));
                    Assert.That(first.RectTF.anchoredPosition.y, Is.GreaterThan(0f));
                }
                if (style is BusyIndicatorLayer.SwapStyle.ScalePop) Assert.That(second.RectTF.localScale.x, Is.LessThan(1f));
                Assert.That(layer.dim.gameObject.activeSelf, Is.True);
            }
            TickAt(swapStart + .41f);
            Assert.That(await Complete(session.Shown), Is.True);
            Assert.That(await Complete(firstSession.Hidden), Is.True);
            Assert.That(first.gameObject.activeSelf, Is.False);
            Assert.That(second.RectTF.localScale, Is.EqualTo(Vector3.one));
            Assert.That(((IUIElement)second).Group.alpha, Is.EqualTo(1f).Within(.001f));
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator DisposeBusyIndicatorDuringEntranceExitAndSwapCutsImmediately() => UniTask.ToCoroutine(async () => {
            UISdk.InstantTransitions = false;
            var entering = Indicator();
            var a = entering.Show();
            AdvanceUntil(() => entering.gameObject.activeSelf);
            entering.Dispose();
            Assert.That(await Complete(a.Hidden), Is.False);
            Assert.That(UISdk.IsInputBlocked, Is.False);
            var exiting = Indicator();
            var b = exiting.Show();
            await Complete(b.Shown);
            exiting.Hide();
            AdvanceUntil(() => ((IUIElement)exiting).State is UIElementState.Hiding);
            exiting.Dispose();
            Assert.That(await Complete(b.Hidden), Is.False);
            var first = Indicator();
            var c = first.Show();
            await Complete(c.Shown);
            Advance(0.51f);
            var next = Indicator();
            var d = next.Show();
            first.Hide();
            AdvanceUntil(() => UIRoot.Current.BusyIndicators.Visible == next);
            next.Dispose();
            Assert.That(await Complete(d.Hidden), Is.False);
            Assert.That(c.Hidden.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(UISdk.IsInputBlocked, Is.False);
            await UniTask.NextFrame();
            Assert.That(UIRoot.Current.busyIndicator.GetComponent<BusyIndicatorLayer>().dim.gameObject.activeSelf, Is.False);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator OutgoingHiddenContinuationCanDisposeTheIncomingBusyIndicator() {
            return UniTask.ToCoroutine(async () => {
                UISdk.InstantTransitions = false;
                var first = Indicator();
                var a = first.Show();
                await Complete(a.Shown);
                Advance(0.51f);
                var next = Indicator();
                var b = next.Show();
                var continuation = DisposeNextAsync(a, next);
                first.Hide();
                await CompleteOperation(this, continuation);
                Assert.That(await Complete(b.Hidden), Is.False);
                Assert.That(UISdk.IsInputBlocked, Is.False);
                await UniTask.NextFrame();

                static async UniTask DisposeNextAsync(BusyIndicatorSession session, BusyIndicator next) {
                    await session.Hidden;
                    next.Dispose();
                }
            });

            static async UniTask CompleteOperation(NotificationTests @this, UniTask task) {
                @this.AdvanceUntil(() => task.Status is not UniTaskStatus.Pending);
                await task;
            }
        }

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator ToastRaycastsOnlyInsideTheBanner() => UniTask.ToCoroutine(async () => {
            var toast = Toast();
            await Complete(toast.Show().Shown);
            Canvas.ForceUpdateCanvases();
            await UniTask.NextFrame();
            var corners = new Vector3[4];
            toast.RectTF.GetWorldCorners(corners);
            var center = RectTransformUtility.WorldToScreenPoint(null, (corners[0] + corners[2]) * .5f);
            var pointer = new PointerEventData(events) { position = center };
            var hits = new List<RaycastResult>();
            events.RaycastAll(pointer, hits);
            Assert.That(hits.Exists(hit => hit.gameObject == toast.gameObject), Is.True);
            pointer.position = new Vector2(Screen.width * .5f, Screen.height * .2f);
            hits.Clear();
            events.RaycastAll(pointer, hits);
            Assert.That(hits.Exists(hit => hit.gameObject.transform.IsChildOf(UIRoot.Current.toast.transform)), Is.False);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator BackDoesNotCloseNotificationsAndBusyIndicatorSwallowsBack() => UniTask.ToCoroutine(async () => {
            var toast = Toast().Show();
            await Complete(toast.Shown);
            await UISdk.BackAsync();
            Assert.That(toast.Result.Status, Is.EqualTo(UniTaskStatus.Pending));
            var busy = Indicator().Show();
            await UISdk.BackAsync();
            Assert.That(UISdk.IsInputBlocked, Is.True);
            Assert.That(busy.Hidden.Status, Is.EqualTo(UniTaskStatus.Pending));
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator RootReplacementCompletesEveryNotificationAndDropsInput() => UniTask.ToCoroutine(async () => {
            var toast = Toast().Show();
            var queued = Toast().Show();
            var indicator = Indicator().Show();
            UIRoot.OverrideForTests(settings);
            Assert.That(await Complete(toast.Hidden), Is.False);
            Assert.That(await Complete(queued.Hidden), Is.False);
            Assert.That(await Complete(indicator.Hidden), Is.False);
            Assert.That(UISdk.IsInputBlocked, Is.False);
            await UniTask.NextFrame();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator ClearToastsAnimatesOnlyTheFrontWhileInputIsBlocked() => UniTask.ToCoroutine(async () => {
            UISdk.InstantTransitions = false;
            var front = Toast(0f, .15f);
            var active = front.Show();
            await Complete(active.Shown);
            var waiting = Toast().Show();
            using var block = UISdk.BlockInput();
            UISdk.ClearToasts();
            Assert.That(await Complete(waiting.Hidden), Is.True);
            Assert.That(await Complete(waiting.Shown), Is.False);
            Assert.That(active.Hidden.Status, Is.EqualTo(UniTaskStatus.Pending));
            Assert.That(await Complete(active.Hidden), Is.True);
            Assert.That(await active.Result, Is.EqualTo(ToastResult.Canceled));
            Assert.That(front.gameObject.activeSelf, Is.False);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator WorkerThreadCancellationRemovesOnlyItsOwnWaitingToast() => UniTask.ToCoroutine(async () => {
            var active = Toast().Show();
            await Complete(active.Shown);
            using var cancellation = new CancellationTokenSource();
            var canceled = Toast().Show(token: cancellation.Token);
            await UniTask.RunOnThreadPool(() => cancellation.Cancel());
            Assert.That(await canceled.Result, Is.EqualTo(ToastResult.Canceled));
            Assert.That(await Complete(canceled.Hidden), Is.True);
            Assert.That(active.Result.Status, Is.EqualTo(UniTaskStatus.Pending));
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator ExternalDestroyEndsNotificationSessionsAndReleasesInput() => UniTask.ToCoroutine(async () => {
            var toast = Toast();
            var toastSession = toast.Show();
            var indicator = Indicator();
            var busySession = indicator.Show();
            Object.Destroy(toast.gameObject);
            Object.Destroy(indicator.gameObject);
            await UniTask.NextFrame();
            Assert.That(await Complete(toastSession.Hidden), Is.False);
            Assert.That(await Complete(busySession.Hidden), Is.False);
            Assert.That(UISdk.IsInputBlocked, Is.False);
        });

        [UnityTest, Category("Gui")]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator PackageTemplatesRenderWithStackAndRootDim() {
            UITestLane.RequireGraphics("GPU GUI");
            var cameraObject = new GameObject("Notification capture background", typeof(Camera));
            var background = cameraObject.GetComponent<Camera>();
            background.clearFlags = CameraClearFlags.SolidColor;
            background.backgroundColor = new Color(.16f, .17f, .19f, 1f);
            background.cullingMask = 0;
            try {

                UISdk.InstantTransitions = false;
                var template = AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.riseon.ui/Runtime/Elements/Toasts/Concretes/SimpleToast.prefab").GetComponent<SimpleToast>();
                var front = UIRoot.Current.CreateNotification(template);
                front.transitionScheduler = clock.Scheduler;
                created.Add(front);
                front.Title = "Saved successfully";
                front.Body = "Your changes are ready.\nTap to view the details.\nThis third line is clipped.";
                var session = front.Show();
                yield return Complete(session.Shown).ToCoroutine();
                for (var i = 0; i < 2; i++) {
                    var behind = UIRoot.Current.CreateNotification(template);
                    behind.transitionScheduler = clock.Scheduler;
                    created.Add(behind);
                    behind.Title = "Waiting notification " + (i + 1);
                    behind.Show();
                }
                Canvas.ForceUpdateCanvases();
                foreach (var graphic in UIRoot.Current.GetComponentsInChildren<UnityEngine.UI.Graphic>())
                    ShaderUtil.CompilePass(graphic.materialForRendering, 0, forceSync: true);
                yield return null;
                yield return new WaitForEndOfFrame();
                Capture("toast-stack.png", front.RectTF);
                UISdk.ClearToasts(true);
                Assert.That(front.gameObject.activeSelf, Is.False);
                Assert.That(UIRoot.Current.toast.GetComponent<ToastLayer>().CloseAll.gameObject.activeSelf, Is.False);
                var indicatorTemplate = AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.riseon.ui/Runtime/Elements/BusyIndicators/Concretes/SimpleBusyIndicator.prefab").GetComponent<SimpleBusyIndicator>();
                var indicator = UIRoot.Current.CreateNotification(indicatorTemplate);
                indicator.transitionScheduler = clock.Scheduler;
                created.Add(indicator);
                var busy = indicator.Show();
                yield return Complete(busy.Shown).ToCoroutine();
                Canvas.ForceUpdateCanvases();
                foreach (var graphic in UIRoot.Current.GetComponentsInChildren<UnityEngine.UI.Graphic>())
                    ShaderUtil.CompilePass(graphic.materialForRendering, 0, forceSync: true);
                yield return null;
                yield return new WaitForEndOfFrame();
                Capture("busy-indicator.png");

            } finally { Object.Destroy(cameraObject); }

            static void Capture(string name, RectTransform banner = null) {
                var screenshot = ScreenCapture.CaptureScreenshotAsTexture();
                try {
                    Assert.That(screenshot.width, Is.GreaterThan(0));
                    if (banner != null) {
                        var point = RectTransformUtility.WorldToScreenPoint(null, banner.TransformPoint(new Vector2(-330f, -20f)));
                        var pixel = screenshot.GetPixel((int)point.x, (int)point.y);
                        Debug.Log($"NOTIFICATION_GPU_BACKGROUND {pixel}");
                        Assert.That(pixel.r, Is.EqualTo(.12f).Within(.05f));
                        Assert.That(pixel.g, Is.EqualTo(.14f).Within(.05f));
                        Assert.That(pixel.b, Is.EqualTo(.18f).Within(.05f));
                    }
                    var folder = Environment.GetEnvironmentVariable("RISEON_UI_CAPTURE_PATH");
                    if (!string.IsNullOrEmpty(folder)) System.IO.File.WriteAllBytes(System.IO.Path.Combine(folder, name), screenshot.EncodeToPNG());
                } finally { Object.Destroy(screenshot); }
            }
        }
    }
}