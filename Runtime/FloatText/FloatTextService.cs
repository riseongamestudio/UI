using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using RiseOn.TextEffect;
using TMPro;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RiseOn.UI {
    /// <summary>One root-owned clock; pools are separate per layer. No tasks, iterators or delegates in the frame loop.</summary>
    internal sealed class FloatTextService {
        internal sealed class Request {
            internal FloatTextService service;
            internal readonly UniTaskCompletionSource completion = new();
            internal FloatTextPosition position;
            internal FloatTextStyle style;
            internal FloatTextLayer layer;
            internal Lane lane;
            internal View view;
            internal TextEffectRun run;
            internal Line[] lines;
            internal float age;
            internal bool hiding;
            internal bool starting;
            internal bool done;
            internal bool wasActive;
        }

        internal sealed class View {
            internal TextMeshProUGUI text;
            internal CanvasGroup group;
            // Layout and delayed visibility must never override an active transition's alpha or scale.
            internal CanvasGroup layout;
            internal RectTransform Frame => (RectTransform)layout.transform;
            internal void Destroy() {
                if (layout != null) Object.Destroy(layout.gameObject);
                else if (text != null) Object.Destroy(text.gameObject);
            }
        }

        internal sealed class Line {
            internal string text;
            internal FloatTextStyle style;
            internal Vector2 offset;
            internal float delay;
            internal View view;
            internal TextEffectRun run;
            internal bool ended;
        }

        internal sealed class Lane {
            internal int group;
            internal Object owner;
            internal FloatTextOverlap overlap;
            internal float gap;
            internal float readyAt;
            internal readonly List<Request> items = new();
        }

        private readonly UIRoot root;
        private readonly Dictionary<int, UISettings.FloatTextGroupDefinition> definitions = new();
        private readonly List<Request> requests = new();
        private readonly List<Lane> lanes = new();
        private readonly Stack<View> lowPool = new();
        private readonly Stack<View> highPool = new();
        private float clock;
        private bool stopped;
        private bool ticking;

        internal FloatTextService(UIRoot root, UISettings settings) {
            this.root = root;
            foreach (var definition in settings.floatTextGroups) {
                if (definition.number <= 0 || definitions.ContainsKey(definition.number))
                    throw new InvalidOperationException("FloatText groups need unique positive persistent numbers.");
                definitions.Add(definition.number, new UISettings.FloatTextGroupDefinition {
                    number = definition.number,
                    name = definition.name,
                    overlap = definition.overlap,
                    gap = definition.gap
                });
            }
        }

        internal FloatTextHandle Show(string text, FloatTextPosition position, FloatTextStyle style, FloatTextLayer layer, FloatTextGroup? group, Object owner) {
            return ShowCore(text, position, style, layer, group, owner, null);
        }

        internal FloatTextHandle ShowBlock(IReadOnlyList<FloatTextLine> lines, FloatTextPosition position, FloatTextStyle style, FloatTextLayer layer, FloatTextGroup? group, Object owner) {
            if (lines == null) throw new ArgumentNullException(nameof(lines));
            if (lines.Count == 0) throw new ArgumentException("A FloatText block needs at least one line.", nameof(lines));
            if (style == null) throw new ArgumentNullException(nameof(style));
            var snapshot = new Line[lines.Count];
            for (var i = 0; i < snapshot.Length; i++) {
                var line = lines[i];
                if (!float.IsFinite(line.delay) || line.delay < 0 || !float.IsFinite(line.offset.x) || !float.IsFinite(line.offset.y))
                    throw new ArgumentException("Line delays and offsets must be finite and delays nonnegative.", nameof(lines));
                var appearance = line.style ?? style;
                appearance.Validate();
                snapshot[i] = new Line { text = line.text ?? "", offset = line.offset, delay = line.delay, style = appearance.Resolve(root) };
            }
            return ShowCore(null, position, style, layer, group, owner, snapshot);
        }

        private FloatTextHandle ShowCore(string text, FloatTextPosition position, FloatTextStyle style, FloatTextLayer layer, FloatTextGroup? group, Object owner, Line[] lines) {
            if (stopped) throw new InvalidOperationException("The FloatText root has stopped.");
            if (style == null) throw new ArgumentNullException(nameof(style));
            if (layer is not FloatTextLayer.Low and not FloatTextLayer.High) throw new ArgumentOutOfRangeException(nameof(layer));
            var number = (int)(group ?? style.group);
            UISettings.FloatTextGroupDefinition definition = null;
            if (number != 0 && !definitions.TryGetValue(number, out definition))
                throw new ArgumentException($"FloatTextGroup {number} is not registered in Project Settings > RiseOn > UI > FloatText.", nameof(group));
            var request = new Request { service = this, position = position, style = style, layer = layer, lines = lines };
            if (!position.IsAlive) {
                request.done = true;
                request.service = null;
                request.style = null;
                request.lines = null;
                request.position = default;
                request.completion.TrySetResult();
                return new FloatTextHandle(request);
            }
            style.Validate();
            request.style = style.Resolve(root);
            Lane lane = null;
            Request[] replaced = null;
            if (definition != null && definition.overlap is not FloatTextOverlap.Free) {
                // Reference equality preserves the identity of destroyed Unity owners; destruction never merges their queues.
                for (var i = 0; i < lanes.Count; i++) {
                    if (lanes[i].group == number && ReferenceEquals(lanes[i].owner, owner)) { lane = lanes[i]; break; }
                }
                if (lane == null) {
                    lane = new Lane { group = number, owner = owner, overlap = definition.overlap, gap = Mathf.Max(0, definition.gap) };
                    lanes.Add(lane);
                }
                if (lane.overlap is FloatTextOverlap.Replace) {
                    replaced = lane.items.ToArray();
                }
                request.lane = lane;
                lane.items.Add(request);
            }
            requests.Add(request);
            // Queued requests hold their text without reserving TMP objects.
            if (lines == null) pendingText.Add(request, text ?? "");
            // Publish this request before completing the old snapshot. A continuation's later Show can replace it.
            if (replaced != null) for (var i = 0; i < replaced.Length; i++) Finish(replaced[i]);
            if (request.done) return new FloatTextHandle(request);
            try {
                if (lane == null || lane.items.Count == 1 && (lane.overlap is FloatTextOverlap.Replace || clock >= lane.readyAt)) Start(request);
            } catch { Finish(request); throw; }
            return new FloatTextHandle(request);
        }

        private readonly Dictionary<Request, string> pendingText = new();

        private void Start(Request request) {
            if (request.lines != null) { StartBlock(request); return; }
            var view = Rent(request.layer);
            request.wasActive = true;
            // A presenter may cancel or replace this request synchronously. Keep the label
            // private until its lease is ready so a nested Show cannot rent a half-bound view.
            try {
                var run = new TextEffectRun(view.text, view.group, pendingText[request], request.style);
                if (request.done) {
                    run.Dispose();
                    Recycle(view, request.layer);
                    return;
                }
                request.run = run;
                request.view = view;
            } catch {
                Recycle(view, request.layer);
                throw;
            }
            pendingText.Remove(request);
            Place(request);
        }

        private View Rent(FloatTextLayer layer) {
            var pool = Pool(layer);
            View view = null;
            while (pool.Count > 0 && view == null) {
                var candidate = pool.Pop();
                if (candidate.text != null && candidate.group != null && candidate.layout != null) view = candidate;
                else candidate.Destroy();
            }
            view ??= CreateView(layer);
            view.group.alpha = 1;
            view.text.rectTransform.localScale = Vector3.one;
            view.text.rectTransform.localRotation = Quaternion.identity;
            view.Frame.SetAsLastSibling();
            view.Frame.localPosition = Vector3.zero;
            view.Frame.localScale = Vector3.one;
            view.layout.alpha = 1;
            view.text.rectTransform.localPosition = Vector3.zero;
            view.text.gameObject.SetActive(true);
            return view;
        }

        private void StartBlock(Request request) {
            request.wasActive = true;
            request.starting = true;
            var lines = request.lines;
            try {
                for (var i = 0; i < lines.Length; i++) {
                    var line = lines[i];
                    var view = Rent(request.layer);
                    try {
                        var run = new TextEffectRun(view.text, view.group, line.text, line.style);
                        if (request.done) {
                            run.Dispose();
                            Recycle(view, request.layer);
                            return;
                        }
                        line.run = run;
                        line.view = view;
                        if (line.delay > 0) view.layout.alpha = 0;
                    } catch {
                        Recycle(view, request.layer);
                        throw;
                    }
                }
                PlaceBlock(request);
            } finally { request.starting = false; }
        }

        internal void Prewarm(int count, FloatTextLayer layer) {
            if (stopped) throw new InvalidOperationException("The FloatText root has stopped.");
            if (count < 0) throw new ArgumentOutOfRangeException(nameof(count));
            if (layer is not FloatTextLayer.Low and not FloatTextLayer.High) throw new ArgumentOutOfRangeException(nameof(layer));
            var pool = Pool(layer);
            while (pool.Count < count) {
                var view = CreateView(layer);
                view.text.gameObject.SetActive(false);
                pool.Push(view);
            }
        }

        private View CreateView(FloatTextLayer layer) {
            var parent = Canvas(layer);
            if (parent == null || !parent.gameObject.activeInHierarchy)
                throw new InvalidOperationException("Cannot show FloatText on a missing or inactive layer.");
            var go = new GameObject("FloatText", typeof(RectTransform), typeof(CanvasGroup));
            var frame = new GameObject("FloatText Layout", typeof(RectTransform), typeof(CanvasGroup));
            frame.transform.SetParent(parent.transform, false);
            var layout = frame.GetComponent<CanvasGroup>();
            layout.blocksRaycasts = false;
            layout.interactable = false;
            go.transform.SetParent(frame.transform, false);
            var text = go.AddComponent<TextMeshProUGUI>();
            text.raycastTarget = false;
            text.richText = true;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.alignment = TextAlignmentOptions.Center;
            text.rectTransform.sizeDelta = new Vector2(1000, 200);
            var group = go.GetComponent<CanvasGroup>();
            group.blocksRaycasts = false;
            group.interactable = false;
            return new View { text = text, group = group, layout = layout };
        }

        internal void Tick(float delta) {
            if (stopped) return;
            if (ticking) throw new InvalidOperationException("FloatText cannot tick recursively.");
            ticking = true;
            delta = Mathf.Max(0, delta);
            var startedAt = clock;
            clock += delta;
            try {
                // Requests added by callbacks are advanced next tick. Finished entries are compacted after iteration.
                var count = requests.Count;
                for (var i = 0; i < count && !stopped; i++) {
                    var request = requests[i];
                    if (request.done) continue;
                    try {
                        if (!request.position.IsAlive || LostView(request)) { Finish(request); continue; }
                        var activeDelta = delta;
                        if (!request.wasActive) {
                            var lane = request.lane;
                            if (lane.items[0] != request || clock < lane.readyAt) continue;
                            activeDelta = Mathf.Max(0, clock - Mathf.Max(startedAt, lane.readyAt));
                            Start(request);
                            if (request.done) continue;
                        }
                        if (request.lines != null) AdvanceBlock(request, activeDelta);
                        else if (request.run.Advance(Mathf.Max(0, activeDelta), out var remaining)) Finish(request, clock - remaining);
                        else Place(request);
                    } catch (Exception ex) {
                        Finish(request);
                        Debug.LogException(ex);
                    }
                }
                for (var i = requests.Count - 1; i >= 0; i--) if (requests[i].done) requests.RemoveAt(i);
                for (var i = lanes.Count - 1; i >= 0; i--) if (lanes[i].items.Count == 0 && clock >= lanes[i].readyAt) lanes.RemoveAt(i);
            } finally { ticking = false; }
        }

        private void Place(Request request) {
            if (!request.position.TryScreenPoint(out var screen)) { Finish(request); return; }
            var parent = (RectTransform)Canvas(request.layer).transform;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screen, null, out var local);
            var point = local + request.run.Offset;
            var label = request.view.text;
            if (request.style.clampToLayer) {
                var bounds = parent.rect;
                var padding = Mathf.Max(0, request.style.edgePadding);
                var half = AnimatedExtents(label);
                var room = Vector2.Max(Vector2.zero, bounds.size * .5f - half - Vector2.one * padding);
                var center = bounds.center - (Vector2)label.rectTransform.localPosition;
                point = Vector2.Max(center - room, Vector2.Min(center + room, point));
            }
            request.view.Frame.localPosition = point;
        }

        // Project both axes of the animated label into the frame, before UI applies safe-area fitting.
        private static Vector2 AnimatedExtents(TextMeshProUGUI label) {
            var rect = label.rectTransform;
            var rotation = rect.localRotation;
            var scale = rect.localScale;
            var x = rotation * Vector3.right * (label.preferredWidth * scale.x * .5f);
            var y = rotation * Vector3.up * (label.preferredHeight * scale.y * .5f);
            return new Vector2(Mathf.Abs(x.x) + Mathf.Abs(y.x), Mathf.Abs(x.y) + Mathf.Abs(y.y));
        }

        private static bool LostView(Request request) {
            if (request.view != null && (request.view.text == null || request.view.group == null || request.view.layout == null)) return true;
            if (request.lines != null) {
                for (var i = 0; i < request.lines.Length; i++) {
                    var view = request.lines[i].view;
                    if (view != null && (view.text == null || view.group == null || view.layout == null)) return true;
                }
            }
            return false;
        }

        private void AdvanceBlock(Request request, float delta) {
            var before = request.age;
            request.age += delta;
            var lines = request.lines;
            var allEnded = true;
            var remaining = delta;
            for (var i = 0; i < lines.Length && !request.done; i++) {
                var line = lines[i];
                if (line.ended) continue;
                if (request.age < line.delay) { allEnded = false; continue; }
                if (before < line.delay) line.view.layout.alpha = 1;
                var step = Mathf.Max(0, request.age - Mathf.Max(before, line.delay));
                var ended = line.run.Advance(step, out var unused);
                if (request.done) return;
                if (ended) {
                    line.ended = true;
                    line.view.layout.alpha = 0;
                    remaining = Mathf.Min(remaining, unused);
                } else allEnded = false;
            }
            if (request.done) return;
            if (allEnded) Finish(request, clock - remaining);
            else PlaceBlock(request);
        }

        private void PlaceBlock(Request request) {
            if (!request.position.TryScreenPoint(out var screen)) { Finish(request); return; }
            var parent = (RectTransform)Canvas(request.layer).transform;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, screen, null, out var local);
            // Reserve the entire block, including delayed/finished lines, to avoid layout jumps during reveal.
            var min = new Vector2(float.PositiveInfinity, float.PositiveInfinity);
            var max = new Vector2(float.NegativeInfinity, float.NegativeInfinity);
            var lines = request.lines;
            for (var i = 0; i < lines.Length; i++) {
                var line = lines[i];
                var half = AnimatedExtents(line.view.text);
                var point = line.offset + line.run.Offset + (Vector2)line.view.text.rectTransform.localPosition;
                min = Vector2.Min(min, point - half);
                max = Vector2.Max(max, point + half);
            }
            var safe = Screen.safeArea;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, safe.min, null, out var safeMin);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(parent, safe.max, null, out var safeMax);
            safeMin = Vector2.Max(safeMin, parent.rect.min);
            safeMax = Vector2.Min(safeMax, parent.rect.max);
            var padding = Mathf.Max(0, request.style.edgePadding);
            var center = (safeMin + safeMax) * .5f;
            var available = Vector2.Max(Vector2.zero, safeMax - safeMin - Vector2.one * (padding * 2));
            var size = max - min;
            var fit = Mathf.Min(1, Mathf.Min(size.x > 0 ? available.x / size.x : 1, size.y > 0 ? available.y / size.y : 1));
            var blockCenter = (min + max) * (.5f * fit);
            var room = Vector2.Max(Vector2.zero, (available - size * fit) * .5f);
            var wanted = local + blockCenter;
            wanted.x = Mathf.Clamp(wanted.x, center.x - room.x, center.x + room.x);
            wanted.y = Mathf.Clamp(wanted.y, center.y - room.y, center.y + room.y);
            var origin = wanted - blockCenter;
            for (var i = 0; i < lines.Length; i++) {
                var line = lines[i];
                var rect = line.view.Frame;
                rect.localScale = new Vector3(fit, fit, 1);
                rect.localPosition = origin + (line.offset + line.run.Offset) * fit;
            }
        }

        internal void Cancel(Request request, bool instant) {
            if (request.done) return;
            if (request.lines != null) {
                if (instant || !request.wasActive || request.starting) { Finish(request); return; }
                if (request.hiding) return;
                request.hiding = true;
                var active = false;
                for (var i = 0; i < request.lines.Length; i++) {
                    var line = request.lines[i];
                    if (line.ended) continue;
                    if (request.age < line.delay || line.style.hideDuration <= 0) {
                        line.ended = true;
                        if (line.view != null) line.view.layout.alpha = 0;
                    } else { line.run?.Hide(); active = true; }
                }
                if (!active) Finish(request);
                return;
            }
            if (instant || request.view == null || request.style.hideDuration <= 0) { Finish(request); return; }
            request.run?.Hide();
        }

        internal void Clear(FloatTextLayer? layer, bool instant) {
            var count = requests.Count;
            for (var i = 0; i < count; i++) {
                var request = requests[i];
                if (layer == null || request.layer == layer) Cancel(request, instant);
            }
        }

        private void Finish(Request request, float? completedAt = null) {
            if (request.done) return;
            request.done = true;
            request.run?.Dispose();
            request.run = null;
            if (request.lines != null) {
                var lines = request.lines;
                request.lines = null;
                for (var i = 0; i < lines.Length; i++) {
                    lines[i].run?.Dispose();
                    lines[i].run = null;
                    var lineView = lines[i].view;
                    lines[i].view = null;
                    if (lineView != null) Recycle(lineView, request.layer);
                }
            }
            pendingText.Remove(request);
            var lane = request.lane;
            if (lane != null) {
                lane.items.Remove(request);
                if (request.wasActive) lane.readyAt = (completedAt ?? clock) + lane.gap;
            }
            var view = request.view;
            request.view = null;
            if (view != null) Recycle(view, request.layer);
            request.style = null;
            request.lane = null;
            request.position = default;
            request.service = null;
            request.completion.TrySetResult();
        }

        private void Recycle(View view, FloatTextLayer layer) {
            if (stopped || view.text == null || view.group == null || view.layout == null) {
                view.Destroy();
                return;
            }
            view.text.text = "";
            view.text.gameObject.SetActive(false);
            Pool(layer).Push(view);
        }

        internal void Shutdown() {
            if (stopped) return;
            stopped = true;
            Clear(null, true);
            requests.Clear();
            lanes.Clear();
            DestroyPool(lowPool);
            DestroyPool(highPool);

            static void DestroyPool(Stack<View> pool) {
                while (pool.Count > 0) {
                    var view = pool.Pop();
                    view.Destroy();
                }
            }
        }

        private Canvas Canvas(FloatTextLayer layer) => layer is FloatTextLayer.Low ? root.floatTextLow : root.floatTextHigh;
        private Stack<View> Pool(FloatTextLayer layer) => layer is FloatTextLayer.Low ? lowPool : highPool;
    }
}