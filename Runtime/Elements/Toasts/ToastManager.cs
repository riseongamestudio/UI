using System.Collections.Generic;
using UnityEngine;

namespace RiseOn.UI {
    internal sealed class ToastManager {
        private const int WaitingLimit = 5;
        private const float WaitingSeconds = 30f;
        private readonly List<Toast> waiting = new();
        private readonly UIRoot root;
        internal System.Func<float> time;
        internal float Now => time?.Invoke() ?? Time.unscaledTime;
        private readonly ToastLayer layer;
        private readonly Vector3[] corners = new Vector3[4];
        private Toast current;

        internal bool Instant => root.InstantTransitions;
        internal bool Blocked => root.IsInputBlocked;

        internal ToastManager(UIRoot root, ToastLayer layer) {
            this.root = root;
            this.layer = layer;
            layer.CloseAll.onClick.AddListener(() => Clear(false));
        }

        internal bool IsCurrent(Toast toast) {
            return current == toast;
        }

        internal void Enqueue(Toast toast) {
            if (root.IsStopped) throw new System.InvalidOperationException("This toast's UI root has stopped.");
            waiting.Add(toast);
            if (waiting.Count > WaitingLimit && (current != null || Blocked)) waiting[0].End(ToastResult.Dropped, true);
            Promote();
            Refresh();
        }

        internal void RemoveWaiting(Toast toast) {
            waiting.Remove(toast);
            Refresh();
        }

        internal void Completed(Toast toast) {
            if (current == toast) current = null;
            Refresh();
        }

        internal void Forget(Toast toast) {
            waiting.Remove(toast);
            if (current == toast) current = null;
            root.RemoveNotification(toast);
            Refresh();
        }

        internal void Tick(float delta, float now) {
            foreach (var toast in waiting.ToArray()) {
                if (now - toast.EnqueuedAt >= WaitingSeconds) toast.End(ToastResult.Expired, true);
            }
            Promote();
            if (current != null) current.Tick(delta, Blocked);
        }

        internal void Clear(bool instant) {
            var active = current;
            var snapshot = waiting.ToArray();
            foreach (var toast in snapshot) toast.End(ToastResult.Canceled, true);
            if (active != null) active.End(ToastResult.Canceled, instant);
        }

        private void Promote() {
            if (current != null || Blocked || waiting.Count == 0) return;
            current = waiting[0];
            waiting.RemoveAt(0);
            current.Slot.anchoredPosition = Vector2.zero;
            current.Slot.localScale = Vector3.one;
            current.Slot.SetAsLastSibling();
            current.Present();
            Refresh();
        }

        private void Refresh() {
            for (var i = 0; i < waiting.Count; i++) {
                var toast = waiting[i];
                var preview = !root.IsStopped && current != null && i < 2;
                toast.Preview(preview);
                toast.Slot.anchoredPosition = new Vector2(0f, -12f * (i + 1));
                toast.Slot.localScale = Vector3.one * (1f - .04f * (i + 1));
                toast.Slot.SetAsFirstSibling();
            }
            if (current != null) current.Slot.SetAsLastSibling();
            layer.CloseAll.gameObject.SetActive(!root.IsStopped && (current != null ? 1 : 0) + waiting.Count >= 2);
            layer.CloseAll.transform.SetAsLastSibling();
            RefreshLayout();
        }

        // Measure only geometry each frame. Replaying Refresh would reset preview transitions.
        internal void RefreshLayout() {
            if (!layer.CloseAll.gameObject.activeSelf) return;
            var close = (RectTransform)layer.CloseAll.transform;
            var bottom = layer.Container.rect.yMax;
            if (current != null) Include(this, current.RectTF, ref bottom);
            for (var i = 0; i < Mathf.Min(2, waiting.Count); ++i) if (waiting[i].gameObject.activeSelf) Include(this, waiting[i].RectTF, ref bottom);
            close.anchoredPosition = new Vector2(0f, Mathf.Floor(bottom - layer.Container.rect.yMax - 24f - close.rect.yMax));

            static void Include(ToastManager manager, RectTransform banner, ref float bottom) {
                banner.GetWorldCorners(manager.corners);
                for (var i = 0; i < manager.corners.Length; ++i) bottom = Mathf.Min(bottom, manager.layer.Container.InverseTransformPoint(manager.corners[i]).y);
            }
        }
    }
}