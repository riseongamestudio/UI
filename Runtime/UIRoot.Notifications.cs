using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace RiseOn.UI {
    internal sealed partial class UIRoot {
        private readonly HashSet<UIElement> notifications = new();
        private readonly Dictionary<UIElement, UIAssetLease> notificationLeases = new();
        internal bool IsStopped => stopped;
        internal ToastManager Toasts { get; private set; }
        internal BusyIndicatorManager BusyIndicators { get; private set; }

        internal async UniTask<T> CreateNotificationAsync<T>(CancellationToken token) where T : UIElement {
            token.ThrowIfCancellationRequested();
            if (stopped) throw new InvalidOperationException("This UI root has stopped.");
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, destroyCancellationToken);
            UIAssetLease lease = null;
            T clone = null;
            try {
                if (!prefabs.TryGetValue(typeof(T), out var prefab)) {
                    lease = await Catalog.LoadElementAsync(typeof(T), linked.Token);
                    prefab = lease.Prefab.GetComponent<UIElement>();
                }
                linked.Token.ThrowIfCancellationRequested();
                if (stopped) throw new OperationCanceledException(linked.Token);
                if (prefab is not T template) throw new InvalidOperationException($"The registered prefab for {typeof(T).FullName} has a different element type.");
                clone = CreateNotification(template);
                linked.Token.ThrowIfCancellationRequested();
                if (stopped || clone == null || !notifications.Contains(clone)) throw new OperationCanceledException(linked.Token);
                if (lease != null) {
                    notificationLeases.Add(clone, lease);
                    lease = null;
                }
                return clone;
            } catch (Exception error) {
                var errors = new UIErrors();
                errors.Add(error);
                try { if (clone != null) ((IDisposable)clone).Dispose(); } catch (Exception cleanupError) { errors.Add(cleanupError); }
                try { lease?.Dispose(); } catch (Exception releaseError) { errors.Add(releaseError); }
                errors.ThrowIfAny();
                throw;
            }
        }

        internal T CreateNotification<T>(T prefab) where T : UIElement {
            if (stopped) throw new InvalidOperationException("This UI root has stopped.");
            if (prefab == null) throw new ArgumentNullException(nameof(prefab));
            if (prefab is not Toast && prefab is not BusyIndicator) throw new ArgumentException("Expected a Toast or BusyIndicator prefab.", nameof(prefab));
            Transform parent = busyIndicator.transform;
            GameObject slot = null;
            T clone = null;
            try {
                if (prefab is Toast) {
                    slot = new GameObject("Toast slot", typeof(RectTransform));
                    var rect = (RectTransform)slot.transform;
                    rect.SetParent(toast.GetComponent<ToastLayer>().Container, false);
                    rect.anchorMin = rect.anchorMax = new Vector2(.5f, 1f);
                    rect.sizeDelta = Vector2.zero;
                    parent = rect;
                }
                if (!parent.gameObject.activeInHierarchy) throw new InvalidOperationException("Keep the notification layer and its ancestors active.");
                clone = Instantiate(prefab, parent, false);
                if (clone is Toast banner) banner.Attach(Toasts, (RectTransform)parent);
                if (clone is BusyIndicator indicator) indicator.Attach(BusyIndicators);
                notifications.Add(clone);
                clone.Destroyed += RemoveNotification;
                clone.gameObject.SetActive(true);
                if (stopped || clone == null || !notifications.Contains(clone)) throw new InvalidOperationException("The notification was destroyed during initialization.");
                clone.ForceHidden();
                return clone;
            } catch {
                if (clone != null) ((IDisposable)clone).Dispose();
                if (slot != null) Destroy(slot);
                throw;
            }
        }

        internal void RemoveNotification(UIElement element) {
            notifications.Remove(element);
            element.Destroyed -= RemoveNotification;
            if (notificationLeases.Remove(element, out var lease)) lease.Dispose();
        }

        private void LateUpdate() {
            if (stopped) return;
            // Native SafeArea and the default motion scheduler update before this phase.
            Toasts?.RefreshLayout();
        }

        private void Update() {
            if (stopped) return;
            FloatTexts?.Tick(Time.unscaledDeltaTime);
            Toasts?.Tick(Time.unscaledDeltaTime, Time.unscaledTime);
            BusyIndicators?.Tick();
        }
    }
}