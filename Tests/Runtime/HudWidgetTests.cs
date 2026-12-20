using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using LitMotion;
using NUnit.Framework;
using RiseOn.Serialization;
using UnityEngine;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace RiseOn.UI.Tests {
    public sealed class HudWidgetTests {
        private UISettings settings;
        private readonly ManualMotionDispatcher clock = new();
        private readonly List<GameObject> templates = new();
        private TestHud hud;
        private TestPage page;
        private TestPopup popup;

        [UnitySetUp]
        public IEnumerator SetUp() {
            clock.Reset();
            settings = ScriptableObject.CreateInstance<UISettings>();
            hud = Template<TestHud>(this);
            Template<OtherHud>(this);
            Template<LastHud>(this);
            Template<TestWidget>(this);
            page = Template<TestPage>(this);
            page.Configure(.12f);
            popup = Template<TestPopup>(this);
            popup.Configure(.12f);
            UIRoot.OverrideForTests(settings);
            UISdk.InstantTransitions = true;
            yield return null;

            static T Template<T>(HudWidgetTests @this) where T : UIElement {
                var go = new GameObject(typeof(T).Name, typeof(RectTransform), typeof(CanvasGroup));
                go.SetActive(false);
                @this.templates.Add(go);
                var element = go.AddComponent<T>();
                element.SetupEditor();
                using (var serialized = new UnityEditor.SerializedObject(element)) {
                    using var propertyHandle1 = serialized.FindProperty(nameof(UIElement.transDuration));
                    propertyHandle1.floatValue = .12f;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                }
                @this.settings.testPrefabs.Add(element);
                return element;
            }
        }

        [UnityTearDown]
        public IEnumerator TearDown() {
            Object.Destroy(UIRoot.Current.gameObject);
            foreach (var template in templates) Object.Destroy(template);
            templates.Clear();
            settings.backAction.Dispose();
            Object.Destroy(settings);
            yield return null;
            clock.Reset();
        }

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator SupersededActiveHudDoesNotActivateItsClone() => UniTask.ToCoroutine(async () => {
            hud.gameObject.SetActive(true);
            var activations = 0;
            TestHud.Creating = () => activations++;
            try {
                var superseded = UISdk.ShowHud<TestHud>();
                Assert.That(superseded.Shown.Status, Is.EqualTo(UniTaskStatus.Pending), "Native creation is in flight.");
                var final = UISdk.ShowHud<OtherHud>();
                Assert.That(await superseded.Shown, Is.False);
                Assert.That(await final.Shown, Is.True);
                Assert.That(activations, Is.Zero, "A superseded active HUD prefab must not activate its clone during native integration.");
                await UniTask.NextFrame();
                Assert.That(UIRoot.Current.GetComponentsInChildren<TestHud>(true), Is.Empty);
            } finally { TestHud.Creating = null; }
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator SameHudSharesSessionAndHideRetainsItsInstance() => UniTask.ToCoroutine(async () => {
            var session = UISdk.ShowHud<TestHud>();
            Assert.That(await session.Shown, Is.True);
            var instance = Find<TestHud>();
            Assert.That(UISdk.ShowHud<TestHud>(), Is.SameAs(session));
            UISdk.HideHud(true);
            Assert.That(await session.Hidden, Is.True);
            Assert.That(instance.gameObject.activeSelf, Is.False);
            var reopened = UISdk.ShowHud<TestHud>();
            Assert.That(await reopened.Shown, Is.True);
            Assert.That(Find<TestHud>(), Is.SameAs(instance));
            Assert.That(reopened, Is.Not.SameAs(session));
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator SequentialHidesOldBeforeShowingNewAndDestroysIt() => UniTask.ToCoroutine(async () => {
            UISdk.InstantTransitions = false;
            var first = UISdk.ShowHud<TestHud>();
            await first.Shown;
            var old = Find<TestHud>();
            var next = UISdk.ShowHud<OtherHud>(HudSwitch.Sequential);
            await UniTask.WaitUntil(() => ((IUIElement)old).State is UIElementState.Hiding);
            var other = Find<OtherHud>();
            Assert.That(((IUIElement)other).State, Is.EqualTo(UIElementState.Hidden));
            Assert.That(await first.Hidden, Is.True);
            Assert.That(await next.Shown, Is.True);
            await UniTask.NextFrame();
            Assert.That(old == null, Is.True);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator SimultaneousStartsBothTransitionsAndInstantSkipsThem() => UniTask.ToCoroutine(async () => {
            UISdk.InstantTransitions = false;
            var first = UISdk.ShowHud<TestHud>();
            await first.Shown;
            var old = Find<TestHud>();
            var second = UISdk.ShowHud<OtherHud>(HudSwitch.Simultaneous);
            await UniTask.WaitUntil(() => Find<OtherHud>() != null && ((IUIElement)Find<OtherHud>()).State is UIElementState.Showing);
            Assert.That(((IUIElement)old).State, Is.EqualTo(UIElementState.Hiding));
            Assert.That(await second.Shown, Is.True);
            await first.Hidden;
            var third = UISdk.ShowHud<LastHud>(HudSwitch.Instant);
            Assert.That(await third.Shown, Is.True);
            Assert.That(await second.Hidden, Is.True);
            Assert.That(((IUIElement)Find<LastHud>()).State, Is.EqualTo(UIElementState.Shown));
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator BurstDropsIntermediateRequestsAndOnlyLastIsShown() => UniTask.ToCoroutine(async () => {
            await UISdk.ShowHud<TestHud>().Shown;
            var skipped = UISdk.ShowHud<OtherHud>();
            var last = UISdk.ShowHud<LastHud>();
            Assert.That(await skipped.Shown, Is.False);
            Assert.That(await skipped.Hidden, Is.False);
            Assert.That(await last.Shown, Is.True);
            Assert.That(Find<OtherHud>() == null, Is.True);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator MissingPrefabFaultsSessionAndKeepsPreviousHud() => UniTask.ToCoroutine(async () => {
            await UISdk.ShowHud<TestHud>().Shown;
            var previous = Find<TestHud>();
            settings.testPrefabs.RemoveAll(element => element is OtherHud);
            // Reinitialize to snapshot the catalog without this type.
            UIRoot.OverrideForTests(settings);
            UISdk.InstantTransitions = true;
            await UISdk.ShowHud<TestHud>().Shown;
            previous = Find<TestHud>();
            var failed = UISdk.ShowHud<OtherHud>();
            Exception error = null;
            try { await failed.Shown; } catch (Exception ex) { error = ex; }
            Assert.That(error, Is.TypeOf<InvalidOperationException>());
            Assert.That(await failed.Hidden, Is.False);
            Assert.That(Find<TestHud>(), Is.SameAs(previous));
            Assert.That(previous.gameObject.activeSelf, Is.True);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator PageCoversHudPopupDoesNotAndBlockedBackIsSwallowed() => UniTask.ToCoroutine(async () => {
            await UISdk.ShowHud<TestHud>().Shown;
            var instance = Find<TestHud>();
            var popup = await UISdk.CreateAsync<TestPopup>();
            popup.Open();
            Assert.That(instance.IsCovered, Is.False);
            var page = await UISdk.CreateAsync<TestPage>();
            page.Open();
            Assert.That(instance.IsCovered, Is.True);
            page.Close();
            Assert.That(instance.IsCovered, Is.False);
            popup.Close();
            await UISdk.BackAsync();
            Assert.That(instance.BackCount, Is.EqualTo(1));
            using (UISdk.BlockInput()) await UISdk.BackAsync();
            Assert.That(instance.BackCount, Is.EqualTo(1));
            Assert.That(instance.CoveredCount, Is.EqualTo(2));
            page.Dispose();
            popup.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator WidgetSharesLifetimeAndPopupRaisesImmediatelyThenLowersAfterHidden() => UniTask.ToCoroutine(async () => {
            Declare(hud);
            Declare(popup);
            await UISdk.ShowHud<TestHud>().Shown;
            var widget = Find<TestWidget>();
            Assert.That(widget.gameObject.activeSelf, Is.True);
            var panel = await UISdk.CreateAsync<TestPopup>();
            var shows = widget.ShownCount;
            UISdk.InstantTransitions = false;
            var session = panel.Open();
            Assert.That(widget.transform.GetSiblingIndex(), Is.EqualTo(panel.transform.GetSiblingIndex() + 1));
            Assert.That(widget.ShownCount, Is.EqualTo(shows));
            await session.Shown;
            panel.Close();
            Assert.That(widget.transform.GetSiblingIndex(), Is.GreaterThan(panel.transform.GetSiblingIndex()));
            await session.Hidden;
            Assert.That(widget.transform.GetSiblingIndex(), Is.LessThan(panel.transform.GetSiblingIndex()));
            Assert.That(widget.ShownCount, Is.EqualTo(shows));
            Assert.That(Find<TestWidget>(), Is.SameAs(widget));
            panel.Dispose();
            UISdk.HideHud(true);
            Assert.That(widget != null, Is.True, "A hidden retained HUD still declares its widget.");
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator PageCutsOffHudWidgetsAndCloseAllRestoresThem() => UniTask.ToCoroutine(async () => {
            Declare(hud);
            await UISdk.ShowHud<TestHud>().Shown;
            var widget = Find<TestWidget>();
            var page = await UISdk.CreateAsync<TestPage>();
            page.Open();
            Assert.That(widget.gameObject.activeSelf, Is.False);
            var popup = await UISdk.CreateAsync<TestPopup>();
            popup.Open();
            Assert.That(widget.gameObject.activeSelf, Is.False);
            await UISdk.BackAsync();
            Assert.That(UISdk.Top, Is.SameAs(page));
            UISdk.CloseAll(instant: true);
            Assert.That(widget.gameObject.activeSelf, Is.True);
            Assert.That(widget.ShownCount, Is.EqualTo(2));
            popup.Dispose();
            page.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator LastLiveDeclarerDisposalDestroysWidgetAndRecreatesForNextOwner() => UniTask.ToCoroutine(async () => {
            Declare(popup);
            var first = await UISdk.CreateAsync<TestPopup>();
            var second = await UISdk.CreateAsync<TestPopup>();
            first.Open();
            var widget = Find<TestWidget>();
            first.Close();
            first.Dispose();
            Assert.That(widget != null, Is.True);
            second.Dispose();
            await UniTask.NextFrame();
            Assert.That(widget == null, Is.True);
            var third = await UISdk.CreateAsync<TestPopup>();
            third.Open();
            Assert.That(Find<TestWidget>(), Is.Not.Null);
            third.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator NullWidgetWarnsOnceAndDoesNotPreventOpening() => UniTask.ToCoroutine(async () => {
            popup.widgets.Add(default);
            LogAssert.Expect(LogType.Warning, "TestPopup declares a missing, null, or unregistered widget (); ignoring it.");
            var panel = await UISdk.CreateAsync<TestPopup>();
            Assert.That(await panel.Open().Shown, Is.True);
            panel.Close();
            panel.Open();
            panel.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator MissingSerTypeIdentityIsPreservedAndWarnsOnce() => UniTask.ToCoroutine(async () => {
            var identity = JsonUtility.FromJson<SerType<Widget>>("{\"localName\":\"DeletedWidget\",\"namespaceName\":\"Deleted\",\"assemblyName\":\"Deleted\"}");
            popup.widgets.Add(identity);
            LogAssert.Expect(LogType.Warning, "TestPopup declares a missing, null, or unregistered widget (Deleted.DeletedWidget, Deleted); ignoring it.");
            var panel = await UISdk.CreateAsync<TestPopup>();
            Assert.That(await panel.Open().Shown, Is.True);
            panel.Close();
            panel.Open();
            Assert.That(panel.widgets[0], Is.EqualTo(identity));
            panel.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator ButtonIgnoresRepeatedAndBlockedClicksAndDisposesWhenDestroyed() => UniTask.ToCoroutine(async () => {
            var go = new GameObject("Open", typeof(RectTransform), typeof(Button));
            var button = go.AddComponent<OpenPanelButton>();
            button.panelType = new SerType<IPanel>(typeof(TestPopup));
            var click = go.GetComponent<Button>().onClick;
            using (UISdk.BlockInput()) click.Invoke();
            Assert.That(UIRoot.Current.GetComponentsInChildren<TestPopup>(true), Is.Empty);
            click.Invoke();
            click.Invoke();
            await UniTask.WaitUntil(() => UISdk.Top is not null);
            Assert.That(UIRoot.Current.GetComponentsInChildren<TestPopup>(true), Has.Length.EqualTo(1));
            Object.Destroy(go);
            await UniTask.NextFrame();
            Assert.That(UIRoot.Current.GetComponentsInChildren<TestPopup>(true), Is.Empty);
            Assert.That(UISdk.Top, Is.Null);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator ButtonDestroyedDuringCreationLeavesNoPanelAndBackButtonCloses() => UniTask.ToCoroutine(async () => {
            var go = new GameObject("Open", typeof(RectTransform), typeof(Button));
            var button = go.AddComponent<OpenPanelButton>();
            button.panelType = new SerType<IPanel>(typeof(TestPopup));
            // Use an active template, like the shipped Popup. Its clone could otherwise run Awake during native integration.
            popup.gameObject.SetActive(true);
            var activations = 0;
            TestPopup.Creating = () => activations++;
            try {
                go.GetComponent<Button>().onClick.Invoke();
                Assert.That(button.opening, Is.True, "The click must start creation before this test cancels it.");
                Object.DestroyImmediate(go);
                while (button.opening) {
                    Assert.That(UIRoot.Current.GetComponentsInChildren<TestPopup>(), Is.Empty, "Canceled clones must stay off the active Canvas.");
                    Assert.That(UISdk.Top, Is.Null);
                    await UniTask.NextFrame();
                }
                Assert.That(activations, Is.Zero, "Even between frame boundaries the canceled clone must not activate or register input.");
                // Native rollback uses Destroy; inspect both active and inactive objects after Unity flushes it.
                await UniTask.NextFrame();
                Assert.That(UIRoot.Current.GetComponentsInChildren<TestPopup>(true), Is.Empty);
            } finally {
                TestPopup.Creating = null;
                if (go != null) Object.Destroy(go);
            }
            var panel = await UISdk.CreateAsync<TestPopup>();
            panel.Open();
            var back = new GameObject("Back", typeof(RectTransform), typeof(Button), typeof(BackButton));
            back.GetComponent<Button>().onClick.Invoke();
            Assert.That(UISdk.Top, Is.Null);
            panel.Dispose();
            Object.Destroy(back);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator ButtonDisposesAfterHiddenAndAllowsAnotherOpening() => UniTask.ToCoroutine(async () => {
            var go = new GameObject("Open", typeof(RectTransform), typeof(Button));
            try {
                var button = go.AddComponent<OpenPanelButton>();
                button.panelType = new SerType<IPanel>(typeof(TestPopup));
                go.GetComponent<Button>().onClick.Invoke();
                await UniTask.WaitUntil(() => UISdk.Top is not null);
                var first = UISdk.Top;
                var session = first.OpenSession;
                first.Close();
                Assert.That(await session.Hidden, Is.True);
                await UniTask.NextFrame();
                Assert.That(UIRoot.Current.GetComponentsInChildren<TestPopup>(true), Is.Empty);
                go.GetComponent<Button>().onClick.Invoke();
                await UniTask.WaitUntil(() => UISdk.Top is not null);
                Assert.That(UISdk.Top, Is.Not.SameAs(first));
                Assert.That(UIRoot.Current.GetComponentsInChildren<TestPopup>(true), Has.Length.EqualTo(1));
            } finally { Object.Destroy(go); }
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator WidgetStartsWithPanelWithoutFullRectInputAndHonorsInstantClose() => UniTask.ToCoroutine(async () => {
            Declare(popup);
            UISdk.InstantTransitions = false;
            var panel = await UISdk.CreateAsync<TestPopup>();
            var widget = Find<TestWidget>();
            panel.transitionScheduler = widget.transitionScheduler = clock.Scheduler;
            double? panelStarted = null;
            double? widgetStarted = null;
            panel.Transitioned = _ => panelStarted ??= clock.Time;
            widget.Transitioned = _ => widgetStarted ??= clock.Time;
            var session = panel.Open();
            Assert.That(((IUIElement)widget).State, Is.EqualTo(UIElementState.Showing));
            Assert.That(widget.GetComponentInChildren<RiseOn.Core.UI.RaycastBlocker>(true).raycastTarget, Is.False);
            clock.Update(.2f);
            await session.Shown;
            Assert.That(panelStarted, Is.Not.Null);
            Assert.That(widgetStarted, Is.EqualTo(panelStarted));
            panel.Close(true);
            Assert.That(((IUIElement)widget).State, Is.EqualTo(UIElementState.Hidden));
            panel.Dispose();
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator FailingHudHideCompletesHiddenAndAllowsRetry() => UniTask.ToCoroutine(async () => {
            var session = UISdk.ShowHud<TestHud>();
            await session.Shown;
            var instance = Find<TestHud>();
            instance.Transitioned = _ => throw new InvalidOperationException("hud hide failed");
            LogAssert.Expect(LogType.Exception, new System.Text.RegularExpressions.Regex("hud hide failed"));
            UISdk.HideHud(true);
            Assert.That(await session.Hidden, Is.False);
            instance.Transitioned = null;
            var retry = UISdk.ShowHud<TestHud>();
            Assert.That(await retry.Shown, Is.True);
            UISdk.HideHud(true);
            Assert.That(await retry.Hidden, Is.True);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator FailingWidgetHideDoesNotLeaveItsClosingPanelOrSessionVisible() => UniTask.ToCoroutine(async () => {
            Declare(popup);
            var panel = await UISdk.CreateAsync<TestPopup>();
            var session = panel.Open();
            await session.Shown;
            Find<TestWidget>().Transitioned = value => { if (value <= 0) throw new InvalidOperationException("widget hide failed"); };
            Assert.Throws<InvalidOperationException>(() => panel.Close(true));
            Assert.That(await session.Hidden, Is.True);
            Assert.That(((IUIElement)panel).State, Is.EqualTo(UIElementState.Hidden));
            panel.Dispose();
        });

        private static void Declare(UIElement host) {
            host.widgets.Add(new SerType<Widget>(typeof(TestWidget)));
        }

        private static T Find<T>() where T : Component {
            return UIRoot.Current.GetComponentInChildren<T>(true);
        }
    }
}