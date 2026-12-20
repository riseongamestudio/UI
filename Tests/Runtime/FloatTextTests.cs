using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace RiseOn.UI.Tests {
    [Category("Packed")]
    public sealed class FloatTextTests {
        private UISettings settings;
        private readonly List<GameObject> objects = new();
        private FloatTextService Service => UIRoot.Current.FloatTexts;
        private static FloatTextStyle Style(float hold = 1000) => new() {
            showDuration = 0,
            holdDuration = hold,
            hideDuration = .2f,
            offset = Vector2.zero
        };
        private GameObject ObjectWith(string name, params Type[] components) {
            var go = new GameObject(name, components);
            objects.Add(go);
            return go;
        }

        [UnitySetUp]
        public IEnumerator SetUp() {
            settings = ScriptableObject.CreateInstance<UISettings>();
            settings.floatTextGroups.Add(new UISettings.FloatTextGroupDefinition { number = 111, name = "Free", overlap = FloatTextOverlap.Free });
            settings.floatTextGroups.Add(new UISettings.FloatTextGroupDefinition { number = 222, name = "Replace", overlap = FloatTextOverlap.Replace });
            settings.floatTextGroups.Add(new UISettings.FloatTextGroupDefinition { number = 333, name = "Queue", overlap = FloatTextOverlap.Queue, gap = .1f });
            UIRoot.OverrideForTests(settings);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown() {
            foreach (var go in objects) if (go != null) Object.Destroy(go);
            objects.Clear();
            Object.Destroy(UIRoot.Current.gameObject);
            settings.backAction.Dispose();
            Object.Destroy(settings);
            yield return null;
        }

        private FloatTextHandle Show(FloatTextPosition position, FloatTextStyle style = null,
            FloatTextLayer layer = FloatTextLayer.Low, int? group = null, Object owner = null) =>
            UISdk.ShowFloatText("+1", position, style ?? Style(), layer, group.HasValue ? (FloatTextGroup)group.Value : null, owner);

        // Regression: Unity destroyed-object equality must never merge a non-null owner lane with the ownerless lane.
        [TestCase(222)]
        [TestCase(333)]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public void DestroyedOwnerRemainsDistinctFromOwnerlessLane(int group) {
            var owner = ObjectWith("Destroyed lane owner");
            var owned = Show(FloatTextPosition.Screen(Vector2.zero), group: group, owner: owner);
            Object.DestroyImmediate(owner);
            Assert.That(owner == null, Is.True, "Negative control: Unity fake-null must be reached.");
            Assert.That(ReferenceEquals(owner, null), Is.False);
            var ownerless = Show(FloatTextPosition.Screen(Vector2.zero), group: group);
            Assert.That(owned.Completion.Status, Is.EqualTo(UniTaskStatus.Pending));
            Assert.That(ownerless.Completion.Status, Is.EqualTo(UniTaskStatus.Pending));
            Assert.That(ActiveTextViews(), Is.EqualTo(2), "Replace must not cancel another owner; Queue must not delay it.");
            var sameOwner = Show(FloatTextPosition.Screen(Vector2.zero), group: group, owner: owner);
            Assert.That(ownerless.Completion.Status, Is.EqualTo(UniTaskStatus.Pending));
            Assert.That(owned.Completion.Status, Is.EqualTo(group == 222 ? UniTaskStatus.Succeeded : UniTaskStatus.Pending));
            Assert.That(sameOwner.Completion.Status, Is.EqualTo(UniTaskStatus.Pending));
            Assert.That(ActiveTextViews(), Is.EqualTo(2));
        }

        private TextMeshProUGUI Text(FloatTextLayer layer = FloatTextLayer.Low) =>
            (layer is FloatTextLayer.Low ? UIRoot.Current.floatTextLow : UIRoot.Current.floatTextHigh).GetComponentInChildren<TextMeshProUGUI>();

        private static int ActiveTextViews() =>
            UIRoot.Current.floatTextLow.GetComponentsInChildren<TextMeshProUGUI>().Length +
            UIRoot.Current.floatTextHigh.GetComponentsInChildren<TextMeshProUGUI>().Length;

        private static void AssertScreen(TMP_Text text, Vector2 expected) {
            var actual = RectTransformUtility.WorldToScreenPoint(null, text.rectTransform.position);
            Assert.That(Vector2.Distance(actual, expected), Is.LessThan(.05f));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void ScreenCoordinatesAndBothLayersNeverCaptureRaycasts() {
            Show(FloatTextPosition.Screen(new Vector2(123, 234)));
            Show(FloatTextPosition.Screen(new Vector2(312, 231)), layer: FloatTextLayer.High);
            Assert.That(ActiveTextViews(), Is.EqualTo(2));
            AssertScreen(Text(), new Vector2(123, 234));
            AssertScreen(Text(FloatTextLayer.High), new Vector2(312, 231));
            foreach (var text in UIRoot.Current.GetComponentsInChildren<TMP_Text>()) {
                Assert.That(text.raycastTarget, Is.False);
                var group = text.GetComponent<CanvasGroup>();
                Assert.That(group.blocksRaycasts, Is.False);
                Assert.That(group.interactable, Is.False);
            }
            Assert.That(UIRoot.Current.floatTextLow.sortingOrder, Is.LessThan(UIRoot.Current.hud.sortingOrder));
            Assert.That(UIRoot.Current.floatTextHigh.sortingOrder, Is.GreaterThan(UIRoot.Current.raycastBlocker.GetComponent<Canvas>().sortingOrder));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void WorldReprojectsWhenCameraMovesAndEndsWhenItIsDestroyed() {
            var camera = ObjectWith("Camera", typeof(Camera)).GetComponent<Camera>();
            var world = new Vector3(1, 1, 10);
            var handle = Show(FloatTextPosition.World(world, camera));
            camera.transform.position = new Vector3(2, 0, 0);
            Service.Tick(.01f);
            AssertScreen(Text(), camera.WorldToScreenPoint(world));
            Object.DestroyImmediate(camera.gameObject);
            Service.Tick(0);
            Assert.That(handle.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase(true)]
        [TestCase(false)]
        public void FollowMovesAndLosingEitherDependencySucceeds(bool destroyCamera) {
            var camera = ObjectWith("Camera", typeof(Camera)).GetComponent<Camera>();
            var target = ObjectWith("Target").transform;
            target.position = new Vector3(1, 1, 10);
            var offset = new Vector3(0, 2, 0);
            var handle = Show(FloatTextPosition.Follow(target, camera, offset));
            target.position += Vector3.right;
            camera.transform.position += Vector3.up;
            Service.Tick(.01f);
            AssertScreen(Text(), camera.WorldToScreenPoint(target.position + offset));
            Object.DestroyImmediate(destroyCamera ? camera.gameObject : target.gameObject);
            Service.Tick(0);
            Assert.That(handle.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void AnchorTracksNormalizedRectPointAndEndsOnRectDestruction() {
            var rect = ObjectWith("Anchor", typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(UIRoot.Current.hud.transform, false);
            rect.sizeDelta = new Vector2(200, 100);
            rect.anchoredPosition = new Vector2(10, 20);
            var handle = Show(FloatTextPosition.Anchor(rect, Vector2.one));
            rect.anchoredPosition += new Vector2(30, 50);
            rect.sizeDelta *= 2;
            Service.Tick(.01f);
            AssertScreen(Text(), RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.max)));
            Object.DestroyImmediate(rect.gameObject);
            Service.Tick(0);
            Assert.That(handle.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
        }

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator RootClockFinishesScreenTextAndCompletionSupportsMultipleAwaiters() => UniTask.ToCoroutine(async () => {
            var style = Style(.02f);
            style.showDuration = .02f;
            style.hideDuration = .02f;
            var handle = Show(FloatTextPosition.Screen(Vector2.one), style);
            await UniTask.WhenAll(handle.Completion, handle.Completion);
            Assert.That(ActiveTextViews(), Is.Zero);
            await handle.Completion;
        });

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void CancelCanAnimateOrEndImmediatelyAndCopiesAreIdempotent() {
            var handle = Show(FloatTextPosition.Screen(Vector2.one));
            var copy = handle;
            handle.Cancel();
            Service.Tick(.05f);
            Assert.That(handle.Completion.Status, Is.EqualTo(UniTaskStatus.Pending));
            copy.Cancel(true);
            Assert.That(handle.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            copy.Cancel();
            default(FloatTextHandle).Cancel();
            Assert.That(default(FloatTextHandle).Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase(false)]
        [TestCase(true)]
        public void ClearSelectsLayerAndCompletesItsQueuedRequests(bool instant) {
            var low = Show(FloatTextPosition.Screen(Vector2.zero), group: 333);
            var queued = Show(FloatTextPosition.Screen(Vector2.zero), group: 333);
            var high = Show(FloatTextPosition.Screen(Vector2.zero), layer: FloatTextLayer.High);
            UISdk.ClearFloatTexts(FloatTextLayer.Low, instant);
            Assert.That(queued.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(low.Completion.Status, Is.EqualTo(instant ? UniTaskStatus.Succeeded : UniTaskStatus.Pending));
            Assert.That(high.Completion.Status, Is.EqualTo(UniTaskStatus.Pending));
            Service.Tick(.21f);
            Assert.That(low.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(ActiveTextViews(), Is.EqualTo(1));
            UISdk.ClearFloatTexts(instant: true);
            Assert.That(high.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void CancelDoesNotRestartAnAlreadyRunningNaturalHide() {
            var handle = Show(FloatTextPosition.Screen(Vector2.zero), Style(0));
            Service.Tick(.1f);
            handle.Cancel();
            Service.Tick(.11f);
            Assert.That(handle.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void FreeAndNoneOverlapWithoutCombiningText() {
            for (var i = 0; i < 3; i++) Show(FloatTextPosition.Screen(Vector2.zero), group: 111);
            Show(FloatTextPosition.Screen(Vector2.zero));
            Assert.That(ActiveTextViews(), Is.EqualTo(4));
            foreach (var text in UIRoot.Current.GetComponentsInChildren<TMP_Text>()) Assert.That(text.text, Is.EqualTo("+1"));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void ReplaceIsScopedToGroupAndOwnerAndOverrideWinsOverStyle() {
            var owner = ObjectWith("Owner");
            var other = ObjectWith("Other");
            var style = Style();
            style.group = (FloatTextGroup)222;
            var first = Show(FloatTextPosition.Screen(Vector2.zero), style, owner: owner);
            var independent = Show(FloatTextPosition.Screen(Vector2.zero), style, owner: other);
            var next = Show(FloatTextPosition.Screen(Vector2.zero), style, layer: FloatTextLayer.High, owner: owner);
            Assert.That(first.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(independent.Completion.Status, Is.EqualTo(UniTaskStatus.Pending));
            Assert.That(next.Completion.Status, Is.EqualTo(UniTaskStatus.Pending));
            Show(FloatTextPosition.Screen(Vector2.zero), style, group: 0, owner: owner);
            Assert.That(next.Completion.Status, Is.EqualTo(UniTaskStatus.Pending));
            Assert.That(ActiveTextViews(), Is.EqualTo(3));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void QueuedLifetimeDoesNotIncludeThePreviousRequestsTick() {
            settings.floatTextGroups.First(group => group.number == 333).gap = 0;
            UIRoot.OverrideForTests(settings);
            var style = Style(.5f);
            style.hideDuration = 0;
            var first = Show(FloatTextPosition.Screen(Vector2.zero), style, group: 333);
            var second = Show(FloatTextPosition.Screen(Vector2.zero), style, group: 333);
            var third = Show(FloatTextPosition.Screen(Vector2.zero), style, group: 333);
            Service.Tick(.5f);
            Assert.That(first.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(second.Completion.Status, Is.EqualTo(UniTaskStatus.Pending));
            Assert.That(third.Completion.Status, Is.EqualTo(UniTaskStatus.Pending));
            Service.Tick(.5f);
            Assert.That(second.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(third.Completion.Status, Is.EqualTo(UniTaskStatus.Pending));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void GapIsExcludedFromNewRequestsLifetime() {
            var style = Style(.05f);
            style.hideDuration = 0;
            var first = Show(FloatTextPosition.Screen(Vector2.zero), style, group: 333);
            var second = Show(FloatTextPosition.Screen(Vector2.zero), style, group: 333);
            first.Cancel(true);
            Service.Tick(.1f);
            Assert.That(second.Completion.Status, Is.EqualTo(UniTaskStatus.Pending));
            Service.Tick(.05f);
            Assert.That(second.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void QueueWaitsForCompletionAndGapWhileOwnersRunIndependently() {
            var owner = ObjectWith("Owner");
            var other = ObjectWith("Other");
            var first = Show(FloatTextPosition.Screen(Vector2.zero), group: 333, owner: owner);
            var second = Show(FloatTextPosition.Screen(Vector2.zero), group: 333, owner: owner);
            var third = Show(FloatTextPosition.Screen(Vector2.zero), group: 333, owner: other);
            Assert.That(ActiveTextViews(), Is.EqualTo(2));
            first.Cancel(true);
            Service.Tick(.09f);
            Assert.That(ActiveTextViews(), Is.EqualTo(1));
            Service.Tick(.02f);
            Assert.That(ActiveTextViews(), Is.EqualTo(2));
            Assert.That(second.Completion.Status, Is.EqualTo(UniTaskStatus.Pending));
            Assert.That(third.Completion.Status, Is.EqualTo(UniTaskStatus.Pending));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void CompletionCanShowAnotherReplacementWithoutCancelingTheNewestRequest() {
            var first = Show(FloatTextPosition.Screen(Vector2.zero), group: 222);
            FloatTextHandle newest = default;
            first.Completion.GetAwaiter().OnCompleted(() => newest = Show(FloatTextPosition.Screen(Vector2.zero), group: 222));
            var superseded = Show(FloatTextPosition.Screen(Vector2.zero), group: 222);
            Assert.That(first.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(superseded.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(newest.Completion.Status, Is.EqualTo(UniTaskStatus.Pending));
            Assert.That(ActiveTextViews(), Is.EqualTo(1));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void DestroyedPooledViewsAreDiscardedAndActiveViewsReleaseEffectState() {
            var first = Show(FloatTextPosition.Screen(Vector2.zero));
            var pooled = Text();
            first.Cancel(true);
            Object.DestroyImmediate(pooled.gameObject);
            var effect = new ProbeEffect();
            var style = Style();
            style.effects.Add(effect);
            var second = Show(FloatTextPosition.Screen(Vector2.zero), style);
            Object.DestroyImmediate(Text().gameObject);
            Service.Tick(0);
            Assert.That(second.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(effect.resets, Is.EqualTo(1));
            Assert.That(ActiveTextViews(), Is.Zero);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void QueuedDestroyedDependencyAndCanceledTailNeverStart() {
            var rect = ObjectWith("Anchor", typeof(RectTransform)).GetComponent<RectTransform>();
            Show(FloatTextPosition.Screen(Vector2.zero), group: 333);
            var destroyed = Show(FloatTextPosition.Anchor(rect, Vector2.zero), group: 333);
            var canceled = Show(FloatTextPosition.Screen(Vector2.zero), group: 333);
            canceled.Cancel();
            Object.DestroyImmediate(rect.gameObject);
            Service.Tick(0);
            Assert.That(canceled.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(destroyed.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(ActiveTextViews(), Is.EqualTo(1));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void MissingDependencyCompletesBeforeReservingAPooledObject() {
            var handle = Show(FloatTextPosition.Follow(null, null, Vector3.zero));
            Assert.That(handle.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(ActiveTextViews(), Is.Zero);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void PoolReusesOnlyItsLayerAndClearsTextAndEffects() {
            var effect = new ProbeEffect();
            var style = Style();
            style.effects.Add(effect);
            var first = Show(FloatTextPosition.Screen(Vector2.zero), style);
            var text = Text();
            Service.Tick(.01f);
            Assert.That(effect.applies, Is.GreaterThan(0));
            first.Cancel(true);
            Assert.That(effect.resets, Is.EqualTo(1));
            Assert.That(text.text, Is.Empty);
            Show(FloatTextPosition.Screen(Vector2.zero));
            Assert.That(Text(), Is.SameAs(text));
            Show(FloatTextPosition.Screen(Vector2.zero), layer: FloatTextLayer.High);
            Assert.That(Text(FloatTextLayer.High), Is.Not.SameAs(text));
        }

        [Test]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public void PresentationLeaseStartsOnlyWhenVisibleAndReleasesBeforeReuse() {
            var acquired = 0;
            var released = 0;
            var style = Style();
            style.present = (label, logical) => {
                Assert.That(logical, Is.EqualTo("ABC"));
                acquired++;
                label.text = logical;
                return new Lease(() => { Assert.That(label.text, Is.EqualTo("ABC")); released++; });
            };
            var position = FloatTextPosition.Screen(Vector2.zero);
            var first = UISdk.ShowFloatText("<wave>ABC</wave>", position, style, group: (FloatTextGroup)333);
            var next = UISdk.ShowFloatText("ABC", position, style, group: (FloatTextGroup)333);
            Assert.That(acquired, Is.EqualTo(1));
            next.Cancel(true);
            Assert.That(released, Is.Zero);
            first.Cancel(true);
            first.Cancel(true);
            Assert.That(released, Is.EqualTo(1));
            style.present = (label, logical) => {
                label.text = "wrong";
                return new Lease(() => released++);
            };
            Assert.Throws<InvalidOperationException>(() => UISdk.ShowFloatText("ABC", position, style));
            Assert.That(released, Is.EqualTo(2));
            Assert.That(ActiveTextViews(), Is.Zero);
        }

        [Test]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public void ReentrantPresenterCannotRecycleItsLabelUnderTheNewRequest() {
            var style = Style();
            var released = 0;
            var position = FloatTextPosition.Screen(Vector2.zero);
            FloatTextHandle newest = default;
            TMP_Text original = null;
            style.present = (label, logical) => {
                original = label;
                label.text = logical;
                newest = Show(position, group: 222);
                return new Lease(() => released++);
            };
            var first = UISdk.ShowFloatText("old", position, style, group: (FloatTextGroup)222);
            Assert.That(first.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(released, Is.EqualTo(1));
            Assert.That(Text(), Is.Not.SameAs(original));
            Assert.That(Text().text, Is.EqualTo("+1"));
            Assert.That(ActiveTextViews(), Is.EqualTo(1));
            newest.Cancel(true);
        }

        private sealed class Lease : IDisposable {
            private readonly Action release;
            public Lease(Action release) => this.release = release;
            public void Dispose() => release();
        }

        [Test]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public void PrewarmKeepsIdleViewsSeparateAndBoundsClampResetsOnReuse() {
            var parent = UIRoot.Current.floatTextHigh.transform;
            var before = parent.childCount;
            UISdk.PrewarmFloatTexts(2, FloatTextLayer.High);
            UISdk.PrewarmFloatTexts(2, FloatTextLayer.High);
            Assert.That(parent.childCount, Is.EqualTo(before + 2));
            Assert.That(Text(FloatTextLayer.High), Is.Null);
            var style = Style();
            style.clampToLayer = true;
            style.edgePadding = 12;
            style.useGradient = true;
            style.gradient = new VertexGradient(Color.red);
            var offscreen = new Vector2(-1000, -1000);
            var handle = Show(FloatTextPosition.Screen(offscreen), style, FloatTextLayer.High);
            var label = Text(FloatTextLayer.High);
            Assert.That(parent.childCount, Is.EqualTo(before + 2));
            Assert.That(label.enableVertexGradient, Is.True);
            Assert.That(label.colorGradient.topLeft, Is.EqualTo(Color.red));
            var bounds = ((RectTransform)parent).rect;
            Assert.That(parent.InverseTransformPoint(label.rectTransform.position).x, Is.GreaterThanOrEqualTo(bounds.xMin + 11.99f));
            Assert.That(parent.InverseTransformPoint(label.rectTransform.position).y, Is.GreaterThanOrEqualTo(bounds.yMin + 11.99f));
            handle.Cancel(true);
            Show(FloatTextPosition.Screen(offscreen), layer: FloatTextLayer.High);
            Assert.That(Text(FloatTextLayer.High), Is.SameAs(label));
            Assert.That(label.enableVertexGradient, Is.False);
            Assert.That(label.fontSharedMaterial, Is.SameAs(label.font.material));
            AssertScreen(label, offscreen);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void NestedGlyphMarkupKeepsTmpFormattingAndPoolReuseDoesNotAnimatePlainText() {
            const string Plain = "UABCZ";
            const string Formatted = "U<b><color=#FF0000>ABC</color></b>Z";
            var position = FloatTextPosition.Screen(new Vector2(200, 300));
            var style = Style(1);
            var reference = UISdk.ShowFloatText(Plain, position, style);
            var text = Text();
            Assert.That(text.font, Is.Not.Null, "The PlayMode host must provide TMP Essential Resources.");
            text.ForceMeshUpdate(true);
            var plainVertices = Snapshot();
            reference.Cancel(true);

            reference = UISdk.ShowFloatText(Formatted, position, style);
            Assert.That(Text(), Is.SameAs(text));
            text.ForceMeshUpdate(true);
            var formattedVertices = Snapshot();
            reference.Cancel(true);

            var animated = UISdk.ShowFloatText(
                "U<b><color=#FF0000><wave>A<shake>B</shake>C</wave></color></b>Z", position, style);
            Assert.That(Text(), Is.SameAs(text));
            Assert.That(text.text, Is.EqualTo(Formatted));
            Service.Tick(.173f);
            Assert.That(text.textInfo.characterCount, Is.EqualTo(5));
            Assert.That(text.textInfo.characterInfo[1].style & FontStyles.Bold, Is.EqualTo(FontStyles.Bold));
            Assert.That(text.textInfo.characterInfo[1].color, Is.EqualTo(new Color32(255, 0, 0, 255)));
            AssertGlyph(formattedVertices, 0, false);
            AssertGlyph(formattedVertices, 4, false);
            for (var i = 1; i <= 3; i++) AssertGlyph(formattedVertices, i, true);
            animated.Cancel(true);
            Assert.That(animated.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(text.text, Is.Empty);

            var reused = UISdk.ShowFloatText(Plain, position, style);
            Assert.That(Text(), Is.SameAs(text), "Exercise the same pooled TMP label, not a fresh view.");
            for (var frame = 0; frame < 3; frame++) {
                Service.Tick(.137f);
                text.ForceMeshUpdate(true); // A stale OnPreRenderText subscriber must not affect the new message.
                Assert.That(text.text, Is.EqualTo(Plain));
                Assert.That(text.textInfo.characterCount, Is.EqualTo(5));
                for (var i = 0; i < 5; i++) AssertGlyph(plainVertices, i, false);
            }
            Assert.That(reused.Completion.Status, Is.EqualTo(UniTaskStatus.Pending));

            Vector3[][] Snapshot() {
                Assert.That(text.textInfo.characterCount, Is.EqualTo(5));
                var result = new Vector3[5][];
                for (var i = 0; i < result.Length; i++) {
                    var glyph = text.textInfo.characterInfo[i];
                    Assert.That(glyph.isVisible, Is.True, $"glyph {i} must have real TMP geometry");
                    result[i] = new Vector3[4];
                    Array.Copy(text.textInfo.meshInfo[glyph.materialReferenceIndex].vertices, glyph.vertexIndex, result[i], 0, 4);
                }
                return result;
            }

            void AssertGlyph(Vector3[][] expected, int index, bool changed) {
                var glyph = text.textInfo.characterInfo[index];
                Assert.That(glyph.isVisible, Is.True);
                var distance = 0f;
                for (var corner = 0; corner < 4; corner++)
                    distance += Vector3.Distance(expected[index][corner], text.textInfo.meshInfo[glyph.materialReferenceIndex].vertices[glyph.vertexIndex + corner]);
                if (changed) Assert.That(distance, Is.GreaterThan(.001f), $"tagged glyph {index} must animate");
                else Assert.That(distance, Is.LessThan(.0001f), $"glyph {index} must keep its unanimated geometry");
            }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void ShutdownCompletesActiveAndQueuedRequests() {
            var first = Show(FloatTextPosition.Screen(Vector2.zero), group: 333);
            var second = Show(FloatTextPosition.Screen(Vector2.zero), group: 333);
            Service.Shutdown();
            Assert.That(first.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(second.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void UnknownGroupFailsWithoutAnObjectOrPendingRequest() {
            Assert.Throws<ArgumentException>(() => Show(FloatTextPosition.Screen(Vector2.zero), group: 987654321));
            Assert.That(ActiveTextViews(), Is.Zero);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase(true)]
        [TestCase(false)]
        public void WarmFrameLoopAllocatesZeroBytesWithLiveProjectionsAndTransitions(bool animate) {
            var camera = ObjectWith("Camera", typeof(Camera)).GetComponent<Camera>();
            var target = ObjectWith("Target").transform;
            target.position = Vector3.forward * 10;
            var rect = ObjectWith("Anchor", typeof(RectTransform)).GetComponent<RectTransform>();
            rect.SetParent(UIRoot.Current.hud.transform, false);
            var style = Style();
            style.showDuration = animate ? 1000 : 0;
            Show(FloatTextPosition.Follow(target, camera, Vector3.zero), style);
            Show(FloatTextPosition.World(Vector3.forward * 10, camera), style);
            Show(FloatTextPosition.Anchor(rect, Vector2.one), style);
            Show(FloatTextPosition.Screen(Vector2.one), style);
            for (var i = 0; i < 100; i++) Service.Tick(.001f);
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 120; i++) {
                target.position += Vector3.right * .001f;
                camera.transform.position += Vector3.up * .001f;
                rect.anchoredPosition += Vector2.right * .001f;
                Service.Tick(.001f);
            }
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Debug.Log($"FLOATTEXT_GC animate={animate} frames=120 texts=4 bytes={allocated}");
            Assert.That(allocated, Is.Zero, "Warm synchronous FloatText tick, including transition Apply and live projections.");
        }

        private sealed class ProbeEffect : RiseOn.TextEffect.ITextEffect {
            internal int applies;
            internal int resets;
            public void Apply(TMP_Text text, float progress) => applies++;
            public void Reset(TMP_Text text) => resets++;
        }
    }
}