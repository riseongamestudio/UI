using System;
using RiseOn.Core;
using UnityEngine;

namespace RiseOn.UI {
    /// <summary>An owned input-blocking request. Hide releases input immediately and retains the instance.</summary>
    public abstract class BusyIndicator : UIElement, IDisposable {

        private BusyIndicatorManager owner;
        private InputBlock input;
        private long holdAttempt;
        private bool disposed;
        internal bool Held { get; private set; }
        internal float RequestedAt { get; private set; }
        internal BusyIndicatorSession Session { get; private set; }


        internal void Attach(BusyIndicatorManager manager) {
            owner = manager;
            var group = ((IUIElement)this).Group;
            group.interactable = false;
            group.blocksRaycasts = false;
        }

        public virtual BusyIndicatorSession Show() {
            if (disposed) throw new ObjectDisposedException(GetType().Name);
            if (owner == null) throw new InvalidOperationException("Create the BusyIndicator before calling Show.");
            if (Session != null && Held) return Session;
            var continuing = Session != null;
            var session = Session ?? new BusyIndicatorSession();
            Session = session;
            var attempt = ++holdAttempt;
            Held = true;
            RequestedAt = owner.Now;
            try {
                // Publish the request first: input listeners may synchronously release or dispose it.
                var acquired = owner.BlockInput();
                if (disposed || !Held || holdAttempt != attempt) { acquired.Dispose(); return session; }
                input = acquired;
                owner.Hold(this);
            } catch (Exception error) {
                if (!Held || holdAttempt != attempt || disposed) throw;
                Held = false;
                var released = input;
                input = default;
                var errors = new UIErrors();
                errors.Add(error);
                try { released.Dispose(); } catch (Exception rollback) { errors.Add(rollback); }
                if (!Held && holdAttempt == attempt && !disposed) {
                    try {
                        if (!continuing) Complete(false);
                    } catch (Exception rollback) { errors.Add(rollback); }
                    // Completing the session may itself start a new request.
                    if (!Held && holdAttempt == attempt && !disposed) {
                        try { owner.Release(this); } catch (Exception rollback) { errors.Add(rollback); }
                    }
                }
                errors.ThrowIfAny();
                throw;
            }
            return session;
        }

        public virtual void Hide() {
            if (!Held) return;
            Held = false;
            var manager = owner;
            var attempt = holdAttempt;
            var session = Session;
            var releasedInput = input;
            input = default;
            try { releasedInput.Dispose(); }
            finally {
                if (!disposed && !Held && holdAttempt == attempt && Session == session) manager.Release(this);
            }
        }

        public void Dispose() {
            if (disposed) return;
            disposed = true;
            Held = false;
            var released = input;
            input = default;
            try { released.Dispose(); }
            finally {
                try { owner?.Forget(this); }
                finally {
                    ForceHidden();
                    Complete(false);
                    owner = null;
                    if (this != null) Destroy(gameObject);
                }
            }
        }

        internal void Complete(bool animated) {
            var session = Session;
            Session = null;
            session?.TrySetShown(false);
            session?.TrySetHidden(animated);
        }


        protected override void OnDestroy() {
            Dispose();
            base.OnDestroy();
        }
    }
}