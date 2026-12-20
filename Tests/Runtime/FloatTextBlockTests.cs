using System;
using System.Collections;
using System.Linq;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace RiseOn.UI.Tests {
    [Category("Packed")]
    public sealed class FloatTextBlockTests {
        private UISettings settings;
        private FloatTextService Service => UIRoot.Current.FloatTexts;
        private static FloatTextStyle Style(float hold = 100) => new() {
            showDuration = 0, holdDuration = hold, hideDuration = 0, offset = Vector2.zero
        };
        private static TextMeshProUGUI[] Labels() => UIRoot.Current.floatTextHigh.GetComponentsInChildren<TextMeshProUGUI>();
        private FloatTextHandle Show(FloatTextLine[] lines, FloatTextStyle style = null, int group = 0) =>
            UISdk.ShowFloatTextBlock(lines, FloatTextPosition.Screen(new Vector2(Screen.width / 2f, Screen.height / 2f)),
                style ?? Style(), FloatTextLayer.High, (FloatTextGroup)group);

        [UnitySetUp]
        public IEnumerator SetUp() {
            settings = ScriptableObject.CreateInstance<UISettings>();
            settings.floatTextGroups.Add(new UISettings.FloatTextGroupDefinition { number = 222, name = "Replace", overlap = FloatTextOverlap.Replace });
            settings.floatTextGroups.Add(new UISettings.FloatTextGroupDefinition { number = 333, name = "Queue", overlap = FloatTextOverlap.Queue, gap = .1f });
            UIRoot.OverrideForTests(settings);
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown() {
            Object.Destroy(UIRoot.Current.gameObject);
            settings.backAction.Dispose();
            Object.Destroy(settings);
            yield return null;
        }

        [Test]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public void DelayedSecondLineKeepsItsOwnStyleAndOneCompletion() {
            var secondStyle = Style(.2f);
            secondStyle.fontSize = 23;
            var handle = Show(new[] {
                new FloatTextLine("Praise", new Vector2(0, 30)),
                new FloatTextLine("Combo", new Vector2(0, -30), .15f, secondStyle)
            }, Style(.1f));
            var labels = Labels();
            var second = labels.Single(text => text.text == "Combo");
            Assert.That(second.fontSize, Is.EqualTo(23));
            Assert.That(second.transform.parent.GetComponent<CanvasGroup>().alpha, Is.Zero);
            Service.Tick(.1f);
            Assert.That(handle.Completion.Status, Is.EqualTo(UniTaskStatus.Pending));
            Assert.That(second.transform.parent.GetComponent<CanvasGroup>().alpha, Is.Zero);
            Service.Tick(.1f);
            Assert.That(second.transform.parent.GetComponent<CanvasGroup>().alpha, Is.GreaterThan(0));
            Assert.That(handle.Completion.Status, Is.EqualTo(UniTaskStatus.Pending));
            Service.Tick(.16f);
            Assert.That(handle.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(Labels(), Is.Empty);
        }

        [Test]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public void QueueDoesNotAcquireLeasesUntilWholePreviousBlockAndGapEnd() {
            var acquired = 0;
            var released = 0;
            var style = Style(.2f);
            style.present = (label, logical) => {
                acquired++;
                label.text = logical;
                return new Lease(() => released++);
            };
            var lines = new[] { new FloatTextLine("A"), new FloatTextLine("B", delay: .2f) };
            var first = Show(lines, style, 333);
            var queued = Show(lines, style, 333);
            Assert.That(acquired, Is.EqualTo(2));
            Service.Tick(.21f);
            Assert.That(first.Completion.Status, Is.EqualTo(UniTaskStatus.Pending));
            Assert.That(acquired, Is.EqualTo(2));
            Service.Tick(.2f);
            Assert.That(first.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(released, Is.EqualTo(2));
            Service.Tick(.08f);
            Assert.That(acquired, Is.EqualTo(2));
            Service.Tick(.02f);
            Assert.That(acquired, Is.EqualTo(4));
            queued.Cancel(true);
            Assert.That(released, Is.EqualTo(4));
        }

        [Test]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public void ReplaceCompletesBothLinesAndAnimatedCancelNeverRevealsPendingLine() {
            var style = Style();
            style.hideDuration = .1f;
            var lines = new[] { new FloatTextLine("A"), new FloatTextLine("B", delay: 1) };
            var first = Show(lines, style, 222);
            var next = Show(lines, style, 222);
            Assert.That(first.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            next.Cancel();
            Service.Tick(.11f);
            Assert.That(next.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(Labels(), Is.Empty);
        }

        [Test]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public void ReentrantSecondPresenterCanReplaceWholeBlockWithoutRecyclingBindingLabel() {
            var released = 0;
            TMP_Text binding = null;
            var style = Style();
            style.present = (label, logical) => {
                label.text = logical;
                binding = label;
                Show(new[] { new FloatTextLine("new") }, group: 222);
                return new Lease(() => released++);
            };
            var old = Show(new[] { new FloatTextLine("first"), new FloatTextLine("second", style: style) }, group: 222);
            Assert.That(old.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Assert.That(released, Is.EqualTo(1));
            Assert.That(Labels().Length, Is.EqualTo(1));
            Assert.That(Labels()[0], Is.Not.SameAs(binding));
            Assert.That(Labels()[0].text, Is.EqualTo("new"));
        }

        [Test]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public void OversizedBlockFitsTogetherInsideSafeAreaWithUniformScaleAndRelativeOffsets() {
            var style = Style();
            style.fontSize = 120;
            style.edgePadding = 10;
            UISdk.ShowFloatTextBlock(new[] {
                new FloatTextLine(new string('W', 100), new Vector2(-10, 100)),
                new FloatTextLine("second", new Vector2(10, -100), delay: 1)
            }, FloatTextPosition.Screen(new Vector2(-10000, -10000)), style, FloatTextLayer.High);
            var labels = Labels();
            Assert.That(labels[0].rectTransform.parent.localScale.x, Is.LessThan(1));
            Assert.That(labels[0].rectTransform.parent.localScale.x, Is.EqualTo(labels[1].rectTransform.parent.localScale.x).Within(.0001));
            var safe = Screen.safeArea;
            foreach (var label in labels) {
                var rect = label.rectTransform;
                Assert.That(rect.localScale.x, Is.EqualTo(rect.localScale.y));
                var center = RectTransformUtility.WorldToScreenPoint(null, rect.position);
                var half = new Vector2(label.preferredWidth, label.preferredHeight) * .5f;
                var lower = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(-half));
                var upper = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(half));
                Assert.That(lower.x, Is.GreaterThanOrEqualTo(safe.xMin - .01));
                Assert.That(lower.y, Is.GreaterThanOrEqualTo(safe.yMin - .01));
                Assert.That(upper.x, Is.LessThanOrEqualTo(safe.xMax + .01));
                Assert.That(upper.y, Is.LessThanOrEqualTo(safe.yMax + .01));
                Assert.That(safe.Contains(center), Is.True);
            }
        }

        [Test]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public void DestroyedLineEndsWholeBlockAndShutdownCompletesQueue() {
            var lines = new[] { new FloatTextLine("A"), new FloatTextLine("B", delay: 1) };
            var first = Show(lines, group: 333);
            var queued = Show(lines, group: 333);
            Object.DestroyImmediate(Labels()[1].gameObject);
            Service.Tick(0);
            Assert.That(first.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
            Service.Shutdown();
            Assert.That(queued.Completion.Status, Is.EqualTo(UniTaskStatus.Succeeded));
        }

        [Test]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public void LayoutPreservesAnimatedTranslationAndFitsRotatedBounds() {
            var position = FloatTextPosition.Screen(Vector2.zero);
            var single = UISdk.ShowFloatText("A", position, Style(), FloatTextLayer.High);
            var label = Labels().Single();
            var offset = new Vector3(70, 30);
            label.rectTransform.localPosition = offset;
            Service.Tick(.1f);
            Assert.That(label.rectTransform.localPosition, Is.EqualTo(offset));
            single.Cancel(true);

            UISdk.ShowFloatTextBlock(new[] { new FloatTextLine("Rotated text") }, position, Style(), FloatTextLayer.High);
            label = Labels().Single();
            var rect = label.rectTransform;
            rect.localRotation = Quaternion.Euler(0, 0, 65);
            rect.localPosition = -offset;
            Service.Tick(.1f);
            var safe = Screen.safeArea;
            foreach (var x in new[] {-1, 1}) foreach (var y in new[] {-1, 1}) {
                var corner = rect.TransformPoint(new Vector3(x * label.preferredWidth, y * label.preferredHeight) * .5f);
                var screen = RectTransformUtility.WorldToScreenPoint(null, corner);
                Assert.That(screen.x, Is.InRange(safe.xMin - .01f, safe.xMax + .01f));
                Assert.That(screen.y, Is.InRange(safe.yMin - .01f, safe.yMax + .01f));
            }
        }

        [Test]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public void WarmBlockTickDoesNotAllocate() {
            Show(new[] { new FloatTextLine("A", new Vector2(0, 30)), new FloatTextLine("B", new Vector2(0, -30)) });
            for (var i = 0; i < 100; i++) Service.Tick(.001f);
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < 120; i++) Service.Tick(.001f);
            var allocated = GC.GetAllocatedBytesForCurrentThread() - before;
            Assert.That(allocated, Is.Zero);
        }

        private sealed class Lease : IDisposable {
            private readonly Action release;
            internal Lease(Action release) => this.release = release;
            public void Dispose() => release();
        }
    }
}