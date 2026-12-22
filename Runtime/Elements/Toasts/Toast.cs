using System;
using System.Collections.Generic;
using System.Threading;
using TMPro;
using UnityEngine.UI;
using Cysharp.Threading.Tasks;
using RiseOn.Core;
using Sirenix.OdinInspector;
using UnityEngine;
using UnityEngine.EventSystems;

namespace RiseOn.UI {
    /// <summary>An owned notification banner. Hide keeps the instance; Dispose ends it immediately.</summary>
    public abstract class Toast : UIElement, IDisposable, IPointerDownHandler, IPointerUpHandler, IPointerClickHandler, IBeginDragHandler, IDragHandler, IEndDragHandler {
        [SerializeField, MinValue(0f)] protected internal float displaySeconds = 5f;
        [SerializeField, MinValue(1f)] protected float swipeDistance = 40f;

        private readonly HashSet<int> pressed = new();
        private readonly Dictionary<Graphic, bool> previewText = new();
        private ToastManager owner;
        private CancellationTokenRegistration cancellation;
        private bool disposed;
        private bool dragged;
        private bool ending;
        private float remaining;
        internal ToastSession Session { get; private set; }
        internal RectTransform Slot { get; private set; }
        internal float EnqueuedAt { get; private set; }
        internal bool Ending => ending;

        internal void Attach(ToastManager manager, RectTransform slot) {
            owner = manager;
            Slot = slot;
        }

        public virtual ToastSession Show(Action onTap = null, CancellationToken token = default) {
            if (disposed) throw new ObjectDisposedException(GetType().Name);
            if (owner == null) throw new InvalidOperationException("Create the toast before calling Show.");
            if (Session != null) return Session;
            var session = new ToastSession(onTap);
            Session = session;
            ending = false;
            remaining = displaySeconds;
            pressed.Clear();
            dragged = false;
            EnqueuedAt = owner.Now;
            if (token.IsCancellationRequested) {
                End(ToastResult.Canceled, true);
                return session;
            }
            try { owner.Enqueue(this); } catch { End(ToastResult.Canceled, true); throw; }
            var registration = token.Register(() => {
                // Cancellation may originate on a worker thread; all UI mutation runs on the player loop.
                CancelAsync(this, session).Forget();
            });
            if (Session == session && !ending) cancellation = registration;
            else registration.Dispose();
            return session;

            static async UniTask CancelAsync(Toast toast, ToastSession session) {
                await UniTask.SwitchToMainThread();
                if (toast != null && toast.Session == session) toast.End(ToastResult.Canceled, false);
            }
        }

        /// <summary>Closes this presentation with Canceled, keeping this instance for another Show.</summary>
        public virtual void Hide() {
            End(ToastResult.Canceled, false);
        }

        public void Dispose() {
            if (disposed) return;
            disposed = true;
            try { End(ToastResult.Canceled, true, true); } finally {
                cancellation.Dispose();
                owner?.Forget(this);
                owner = null;
                if (Slot != null) Destroy(Slot.gameObject);
                else if (this != null) Destroy(gameObject);
            }
        }

        internal void Preview(bool show) {
            if (ending) return;
            var element = (IUIElement)this;
            if (show) element.ShowImmediate();
            else ForceHidden();
            SetPreviewTextHidden(show);
            element.Group.interactable = false;
            element.Group.blocksRaycasts = false;
        }

        private void SetPreviewTextHidden(bool hidden) {
            if (hidden) {
                foreach (var graphic in GetComponentsInChildren<Graphic>(true)) {
                    if (graphic is not (TMP_Text or Text) || previewText.ContainsKey(graphic)) continue;
                    previewText.Add(graphic, graphic.enabled);
                    graphic.enabled = false;
                }
                return;
            }
            foreach (var item in previewText) if (item.Key != null) item.Key.enabled = item.Value;
            previewText.Clear();
        }

        internal void Present() {
            SetPreviewTextHidden(false);
            ForceHidden();
            var element = (IUIElement)this;
            element.Group.interactable = true;
            element.Group.blocksRaycasts = true;
            if (owner.Instant) element.ShowImmediate();
            else PresentAsync(this, Session).Forget(Debug.LogException);

            static async UniTask PresentAsync(Toast toast, ToastSession session) {
                try { await ((IUIElement)toast).ShowAsync(); } catch {
                    if (toast != null && toast.Session == session) toast.End(ToastResult.Canceled, true);
                    throw;
                }
            }
        }

        internal void Tick(float delta, bool blocked) {
            if (Session == null || ending || ((IUIElement)this).State is not UIElementState.Shown) return;
            // Do not charge the frame that finishes the entrance against the display time.
            if (Session.Shown.Status is UniTaskStatus.Pending) { Session.TrySetShown(true); return; }
            if (blocked || pressed.Count != 0 || displaySeconds <= 0f) return;
            remaining -= delta;
            if (remaining <= 0f) End(ToastResult.TimedOut, false);
        }

        internal void End(ToastResult reason, bool instant, bool disposing = false) {
            var session = Session;
            if (session == null) return;
            if (ending && !instant) return;
            ending = true;
            cancellation.Dispose();
            cancellation = default;
            pressed.Clear();
            var active = owner.IsCurrent(this);
            owner.RemoveWaiting(this);
            session.End(reason);
            // Result continuations may dispose this instance or complete this presentation.
            if (Session != session) return;
            if (instant || !active || owner.Instant) {
                ForceHidden();
                SetPreviewTextHidden(false);
                Complete(this, session, !disposing);
            } else {
                HideAsync(this, session).Forget(Debug.LogException);
            }

            static async UniTask HideAsync(Toast toast, ToastSession session) {
                var complete = false;
                try { complete = await ((IUIElement)toast).HideAsync(); } finally {
                    if (toast != null && toast.Session == session) Complete(toast, session, complete);
                }
            }

            static void Complete(Toast @this, ToastSession session, bool animated) {
                if (@this.Session != session) return;
                @this.Session = null;
                @this.ending = false;
                try { @this.owner.Completed(@this); } finally { session.Finish(animated); }
            }
        }

        protected override void OnDestroy() {
            Dispose();
            base.OnDestroy();
        }

        void IPointerDownHandler.OnPointerDown(PointerEventData eventData) {
            if (CanInteract()) { pressed.Add(eventData.pointerId); dragged = false; }
        }
        void IPointerUpHandler.OnPointerUp(PointerEventData eventData) {
            pressed.Remove(eventData.pointerId);
        }
        void IPointerClickHandler.OnPointerClick(PointerEventData eventData) {
            if (!dragged && CanInteract()) End(ToastResult.Tapped, false);
        }
        void IBeginDragHandler.OnBeginDrag(PointerEventData eventData) {
            dragged = true;
        }
        void IDragHandler.OnDrag(PointerEventData eventData) { }
        void IEndDragHandler.OnEndDrag(PointerEventData eventData) {
            pressed.Remove(eventData.pointerId);
            if (!CanInteract()) return;
            RectTransformUtility.ScreenPointToLocalPointInRectangle(Slot, eventData.pressPosition, eventData.pressEventCamera, out var start);
            RectTransformUtility.ScreenPointToLocalPointInRectangle(Slot, eventData.position, eventData.pressEventCamera, out var end);
            var delta = end - start;
            if (Mathf.Abs(delta.x) >= swipeDistance || delta.y >= swipeDistance) End(ToastResult.Swiped, false);
        }

        private bool CanInteract() {
            return Session != null && !ending && owner.IsCurrent(this) && !owner.Blocked && ((IUIElement)this).State is UIElementState.Shown;
        }
    }
}