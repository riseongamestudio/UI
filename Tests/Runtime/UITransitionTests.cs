using System;
using System.Collections;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using LitMotion;
using NUnit.Framework;
using RiseOn.Transition;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace RiseOn.UI.Tests {
    public sealed class UITransitionTests {
        private const string Assets = "Packages/com.riseon.ui/Runtime/Transitions/";
        private readonly List<Object> created = new();
        private RectTransform stage;
        private UISettings settings;
        private readonly ManualMotionDispatcher clock = new();

        [SetUp]
        public void SetUp() {
            clock.Reset();
            settings = ScriptableObject.CreateInstance<UISettings>();
            UIRoot.OverrideForTests(settings);
            created.Add(UIRoot.Current.gameObject);
            stage = new GameObject("Transition stage", typeof(RectTransform)).GetComponent<RectTransform>();
            stage.sizeDelta = new Vector2(1000f, 800f);
            created.Add(stage.gameObject);
        }

        [TearDown]
        public void TearDown() {
            for (var i = created.Count - 1; i >= 0; i--) if (created[i] != null) Object.DestroyImmediate(created[i]);
            created.Clear();
            settings.backAction.Dispose();
            Object.DestroyImmediate(settings);
            clock.Reset();
        }

        private UIElement Prefab(string kind) {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>($"Packages/com.riseon.ui/Runtime/Elements/Panels/{kind}/{kind}.prefab");
            var element = Object.Instantiate(prefab, stage).GetComponent<UIElement>();
            if (element is IPanel panel) panel.Attach(UIRoot.Current);
            element.transitionScheduler = clock.Scheduler;
            return element;
        }

        private TestPopup Popup(float duration) {
            var go = new GameObject("Game popup", typeof(RectTransform), typeof(CanvasGroup));
            go.SetActive(false);
            go.transform.SetParent(stage, false);
            var popup = go.AddComponent<TestPopup>();
            popup.Configure(duration);
            ((IPanel)popup).Attach(UIRoot.Current);
            popup.transitionScheduler = clock.Scheduler;
            return popup;
        }

        private static void Field(UIElement owner, string name, object value) {
            using var serialized = new SerializedObject(owner);
            using var propertyHandle1 = serialized.FindProperty(name);
            propertyHandle1.boxedValue = value;
            serialized.ApplyModifiedPropertiesWithoutUndo();
        }

        private TransitionSingle Fade(float from = 0f) {
            var asset = ScriptableObject.CreateInstance<TransitionSingle>();
            var fade = new TransitionUnboundTarget<IPanel>();
            fade.Branch(static p => p.Group).Add(static g => g.alpha,
                new MultiplicationModifier<CanvasGroup, float>(new ConstantSource<float>(from), Ease.Linear));
            asset.Set(fade);
            created.Add(asset);
            return asset;
        }

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator PopupAssetFadesBackdropAndPopsOnlyContent() => UniTask.ToCoroutine(async () => {
            var popup = Prefab("Popup");
            var panel = (IPanel)popup;
            var scale = panel.Content.localScale;
            var backdropScale = panel.Backdrop.transform.localScale;
            var show = ((IUIElement)popup).ShowAsync();
            Assert.That(panel.Backdrop.alpha, Is.EqualTo(0f).Within(.001f));
            Assert.That(panel.Content.localScale.magnitude, Is.LessThan(.001f));
            Assert.That(panel.Backdrop.transform.localScale, Is.EqualTo(backdropScale));
            Assert.That(popup.RectTF.localScale, Is.EqualTo(Vector3.one));
            clock.Update(.1);
            Assert.That(panel.Backdrop.alpha, Is.InRange(.01f, .99f));
            Assert.That(panel.Content.localScale, Is.Not.EqualTo(scale));
            clock.Update(1);
            Assert.That(await show, Is.True);
            Assert.That(panel.Content.localScale, Is.EqualTo(scale));
            Assert.That(panel.Backdrop.alpha, Is.EqualTo(1f).Within(.001f));
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator PageAssetSlidesContentFromRight() => UniTask.ToCoroutine(async () => {
            var page = Prefab("Page");
            var panel = (IPanel)page;
            var rest = panel.Content.anchoredPosition;
            var show = ((IUIElement)page).ShowAsync();
            Assert.That(panel.Content.anchoredPosition.x, Is.GreaterThan(rest.x + 100f));
            Assert.That(page.RectTF.anchoredPosition, Is.EqualTo(Vector2.zero));
            clock.Update(1);
            Assert.That(await show, Is.True);
            Assert.That(panel.Content.anchoredPosition, Is.EqualTo(rest));
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator StackedPopupInstancesOwnIndependentRuns() => UniTask.ToCoroutine(async () => {
            var lower = Prefab("Popup");
            var upper = Prefab("Popup");
            ((IUIElement)lower).ShowImmediate();
            var show = ((IUIElement)upper).ShowAsync();
            Assert.That(((IPanel)upper).Backdrop.alpha, Is.EqualTo(0f).Within(.001f));
            Assert.That(((IPanel)lower).Backdrop.alpha, Is.EqualTo(1f).Within(.001f));
            upper.CancelTransition();
            Assert.That(await show, Is.False);
            Assert.That(((IPanel)lower).Content.localScale, Is.EqualTo(Vector3.one));
            Assert.That(((IPanel)lower).Backdrop.alpha, Is.EqualTo(1f).Within(.001f));
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator AssetDurationDrivesProgress() => Duration(false);

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator CustomDurationDrivesProgress() => Duration(true);

        private IEnumerator Duration(bool custom) => UniTask.ToCoroutine(async () => {
            var popup = Popup(.8f);
            var field = new AssignedTransition { Asset = Fade(), Target = popup };
            if (custom) {
                field.Source = TransitionSource.Custom;
                field.Custom.Add((IPanel)popup).Branch(static p => p.Group).Add(static g => g.alpha,
                    new MultiplicationModifier<CanvasGroup, float>(new ConstantSource<float>(0f), Ease.Linear));
            }
            Field(popup, nameof(UIElement.transition), field);
            var start = System.Diagnostics.Stopwatch.StartNew();
            var show = ((IUIElement)popup).ShowAsync();
            clock.Update(.16);
            Assert.That(((IPanel)popup).Group.alpha, Is.EqualTo(.2f).Within(.001f));
            Assert.That(show.Status, Is.EqualTo(UniTaskStatus.Pending));
            clock.Update(.65);
            Assert.That(await show, Is.True);
            Assert.That(((IPanel)popup).Group.alpha, Is.EqualTo(1f).Within(.001f));
            TestContext.WriteLine($"Duration clock={clock.Time:F3} s; wall={start.Elapsed.TotalSeconds:F3} s (information only)");
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator ReversalContinuesFromCurrentProgressAndCancellationReleasesRun() => UniTask.ToCoroutine(async () => {
            var popup = Popup(1f);
            Field(popup, nameof(UIElement.transition), new AssignedTransition { Asset = Fade(), Target = popup });
            var show = ((IUIElement)popup).ShowAsync();
            clock.Update(.2);
            var before = ((IPanel)popup).Group.alpha;
            var hide = ((IUIElement)popup).HideAsync();
            Assert.That(await show, Is.False);
            Assert.That(((IPanel)popup).Group.alpha, Is.EqualTo(before).Within(.001f));
            clock.Update(.01);
            Assert.That(((IPanel)popup).Group.alpha, Is.LessThan(before));
            popup.CancelTransition();
            Assert.That(await hide, Is.False);
            Assert.That(((IPanel)popup).Group.alpha, Is.EqualTo(1f).Within(.001f));
            var next = ((IUIElement)popup).ShowAsync();
            clock.Update(1.1);
            Assert.That(await next, Is.True);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator DefaultCoverMatchesFadeAndThirtyPercentLeftShift() => UniTask.ToCoroutine(async () => {
            var covering = Prefab("Page");
            var target = Prefab("Popup");
            var page = (IPage)covering;
            ((IUIElement)covering).ShowImmediate();
            var rest = target.RectTF.anchoredPosition;
            page.AddCoverTarget((IPanel)target);
            Assert.That(((IPanel)target).Group.alpha, Is.EqualTo(0f).Within(.001f));
            Assert.That(target.RectTF.anchoredPosition.x, Is.EqualTo(rest.x - stage.rect.width * .3f).Within(.01f));
            page.RemoveCoverTarget((IPanel)target);
            Assert.That(((IPanel)target).Group.alpha, Is.EqualTo(1f).Within(.001f));
            Assert.That(target.RectTF.anchoredPosition, Is.EqualTo(rest));
            await UniTask.CompletedTask;
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator PriorityCoverFadesPopupsAndSlidesOtherPanels() => UniTask.ToCoroutine(async () => {
            var covering = Prefab("Page");
            var popup = Prefab("Popup");
            var page = Prefab("Page");
            var list = ScriptableObject.CreateInstance<TransitionPriorityList>();
            created.Add(list);
            list.SetTargetType<IPanel>();
            var field = new SuppliedTransition<IPanel> { Asset = list };
            var fade = new TransitionUnboundTarget<IPopup>();
            fade.Branch(static p => p.Group).Add(static g => g.alpha,
                new MultiplicationModifier<CanvasGroup, float>(new ConstantSource<float>(0f)));
            var slide = new TransitionUnboundTarget<IPanel>();
            slide.Branch(static p => p.RectTF).Add(static r => r.anchoredPosition,
                new AdditionModifier<RectTransform, Vector2>(new ConstantSource<Vector2>(new Vector2(-100f, 0f))));
            list.Priority.Items.Add(TransitionPriorityItem.Inline(fade));
            list.Priority.Items.Add(TransitionPriorityItem.Inline(slide));
            Field(covering, nameof(Page<Unit>.coverTransition), field);
            ((IUIElement)covering).ShowImmediate();
            ((IPage)covering).AddCoverTarget((IPanel)popup);
            ((IPage)covering).AddCoverTarget((IPanel)page);
            Assert.That(((IPanel)popup).Group.alpha, Is.EqualTo(0f).Within(.001f));
            Assert.That(popup.RectTF.anchoredPosition, Is.EqualTo(Vector2.zero));
            Assert.That(((IPanel)page).Group.alpha, Is.EqualTo(1f).Within(.001f));
            Assert.That(page.RectTF.anchoredPosition.x, Is.EqualTo(-100f).Within(.001f));
            await UniTask.CompletedTask;
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator UnmatchedCoverTargetIsUntouched() => UniTask.ToCoroutine(async () => {
            var covering = Prefab("Page");
            var target = Prefab("Page");
            var field = new SuppliedTransition<IPanel> { Source = TransitionSource.Custom };
            var fade = new TransitionUnboundTarget<IPopup>();
            fade.Branch(static p => p.Group).Add(static g => g.alpha,
                new MultiplicationModifier<CanvasGroup, float>(new ConstantSource<float>(0f)));
            field.Custom.Items.Add(TransitionPriorityItem.Inline(fade));
            Field(covering, nameof(Page<Unit>.coverTransition), field);
            ((IUIElement)covering).ShowImmediate();
            ((IPage)covering).AddCoverTarget((IPanel)target);
            Assert.That(((IPanel)target).Group.alpha, Is.EqualTo(1f).Within(.001f));
            Assert.That(target.RectTF.anchoredPosition, Is.EqualTo(Vector2.zero));
            await UniTask.CompletedTask;
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator CoverTracksCoveringPagesShowAndReversal() => UniTask.ToCoroutine(async () => {
            var covering = Prefab("Page");
            var target = Prefab("Popup");
            ((IPage)covering).AddCoverTarget((IPanel)target);
            var show = ((IUIElement)covering).ShowAsync();
            clock.Update(.1);
            var alpha = ((IPanel)target).Group.alpha;
            Assert.That(alpha, Is.InRange(.01f, .99f));
            var hide = ((IUIElement)covering).HideAsync();
            Assert.That(await show, Is.False);
            Assert.That(((IPanel)target).Group.alpha, Is.EqualTo(alpha).Within(.001f));
            clock.Update(1);
            Assert.That(await hide, Is.True);
            Assert.That(((IPanel)target).Group.alpha, Is.EqualTo(1f).Within(.001f));
            Assert.That(((IPage)covering).CoverTargets, Is.Empty);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator BrokenCoverReportsOnceAndLeavesTargetsUntouched() => UniTask.ToCoroutine(async () => {
            var covering = Prefab("Page");
            var first = Prefab("Popup");
            var second = Prefab("Page");
            Field(covering, nameof(Page<Unit>.coverTransition), new SuppliedTransition<IPanel>());
            ((IUIElement)covering).ShowImmediate();
            LogAssert.Expect(LogType.Error, "RiseOn Transitions: Missing transition asset.");
            ((IPage)covering).AddCoverTarget((IPanel)first);
            ((IPage)covering).AddCoverTarget((IPanel)second);
            ((IPage)covering).RemoveCoverTarget((IPanel)first);
            ((IPage)covering).AddCoverTarget((IPanel)first);
            Assert.That(((IPanel)first).Group.alpha, Is.EqualTo(1f));
            Assert.That(((IPanel)second).Group.alpha, Is.EqualTo(1f));
            Assert.That(first.RectTF.anchoredPosition, Is.EqualTo(Vector2.zero));
            LogAssert.NoUnexpectedReceived();
            await UniTask.CompletedTask;
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        [Explicit("Asset Database frozen Transitions regression lane; select this test explicitly until phase 7b.")]
        public IEnumerator BrokenAssignedShowCompletesInstantly() => UniTask.ToCoroutine(async () => {
            // Unity's PlayMode adapter can include explicit tests when selecting an assembly.
            if (System.Environment.GetEnvironmentVariable("RISEON_UI_VERIFY_FROZEN_TRANSITIONS") is not "1")
                Assert.Ignore("Asset Database frozen Transitions regression lane: opt in with RISEON_UI_VERIFY_FROZEN_TRANSITIONS=1.");
            UITestLane.RequireAssetDatabase();
            var popup = Popup(10f);
            Field(popup, nameof(UIElement.transition), new AssignedTransition { Target = popup });
            LogAssert.Expect(LogType.Error, "RiseOn Transitions: Missing Single asset.");
            var show = ((IUIElement)popup).ShowAsync();
            Assert.That(show.Status, Is.EqualTo(UniTaskStatus.Succeeded),
                "An invalid definition must skip Duration and its input blocker, just as an instant show does.");
            Assert.That(await show, Is.True);
            Assert.That(((IPanel)popup).State, Is.EqualTo(UIElementState.Shown));
            Assert.That(popup.GetComponentInChildren<RiseOn.Core.UI.RaycastBlocker>(true).raycastTarget, Is.False);
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator PrefabVariantPlaysGameAssetThroughUIElement() => UniTask.ToCoroutine(async () => {
            var folder = "Assets/UITransitionVariant_" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", System.IO.Path.GetFileName(folder));
            GameObject template = null;
            GameObject live = null;
            try {
                var basePrefab = AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.riseon.ui/Runtime/Elements/Panels/Popup/Popup.prefab");
                var packageAsset = AssetDatabase.LoadAssetAtPath<TransitionSingle>(Assets + "UI Popup Show.asset");
                Assert.That(AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(packageAsset), folder + "/Game Show.asset"), Is.True);
                var gameAsset = AssetDatabase.LoadAssetAtPath<TransitionSingle>(folder + "/Game Show.asset");
                var fade = new TransitionUnboundTarget<IPopup>();
                fade.Branch(static p => p.Group).Add(static g => g.alpha,
                    new MultiplicationModifier<CanvasGroup, float>(new ConstantSource<float>(0f), Ease.Linear));
                gameAsset.Set(fade);
                EditorUtility.SetDirty(gameAsset);
                AssetDatabase.SaveAssetIfDirty(gameAsset);
                template = (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(basePrefab);
                var element = template.GetComponent<UIElement>();
                Field(element, "transition", new AssignedTransition { Asset = gameAsset, Target = element });
                UnityEditor.PrefabUtility.RecordPrefabInstancePropertyModifications(element);
                var variant = UnityEditor.PrefabUtility.SaveAsPrefabAsset(template, folder + "/Game Popup.prefab");
                Assert.That(UnityEditor.PrefabUtility.GetPrefabAssetType(variant), Is.EqualTo(PrefabAssetType.Variant));
                Object.DestroyImmediate(template);
                live = Object.Instantiate(variant, stage);
                element = live.GetComponent<UIElement>();
                element.transitionScheduler = clock.Scheduler;
                var show = ((IUIElement)element).ShowAsync();
                Assert.That(((IPanel)element).Group.alpha, Is.EqualTo(0f).Within(.001f));
                Assert.That(((IPanel)element).Content.localScale, Is.EqualTo(Vector3.one));
                Assert.That(((IPanel)element).Backdrop.alpha, Is.EqualTo(1f));
                clock.Update(1);
                Assert.That(await show, Is.True);
                using var serialized = new SerializedObject(basePrefab.GetComponent<UIElement>());
                using var propertyHandle2 = serialized.FindProperty(nameof(UIElement.transition));
                Assert.That(((AssignedTransition)propertyHandle2.boxedValue).Asset, Is.SameAs(packageAsset));
            } finally {
                if (template != null) Object.DestroyImmediate(template);
                if (live != null) Object.DestroyImmediate(live);
                AssetDatabase.DeleteAsset(folder);
            }
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator SourceChangesTakeEffectOnNextRun() => UniTask.ToCoroutine(async () => {
            var popup = Popup(.2f);
            var field = new AssignedTransition { Asset = Fade(), Target = popup };
            Field(popup, nameof(UIElement.transition), field);
            var show = ((IUIElement)popup).ShowAsync();
            Field(popup, nameof(UIElement.transition), new AssignedTransition { Asset = Fade(.5f), Target = popup });
            var hide = ((IUIElement)popup).HideAsync();
            Assert.That(await show, Is.False);
            clock.Update(1);
            Assert.That(await hide, Is.True);
            var next = ((IUIElement)popup).ShowAsync();
            Assert.That(((IPanel)popup).Group.alpha, Is.EqualTo(.5f).Within(.001f));
            clock.Update(1);
            Assert.That(await next, Is.True);
        });
    }
}