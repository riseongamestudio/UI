using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using RiseOn.Core;
using UnityEngine;

namespace RiseOn.UI {
    public abstract class Panel<TResult> : UIElement, IPanel, IDisposable {
        [SerializeField, PanelMember, SectionGroup("Panel")]
        protected internal CanvasGroup backdrop;

        [SerializeField, PanelMember, SectionGroup("Panel")]
        protected internal RectTransform content;

        CanvasGroup IPanel.Backdrop => backdrop != null ? backdrop : ((IUIElement)this).Group;
        RectTransform IPanel.Content => content != null ? content : RectTF;

        private UIRoot owner;
        private CancellationTokenSource openCts;
        private bool isOpen;
        private bool isDisposed;
        private bool closingLifecycle;
        internal bool CanAcquireCover => !isDisposed && owner != null && !owner.IsStopped;

        public virtual TResult DismissResult => default;
        internal UISession<TResult> Session { get; private set; }
        /// <summary>
        /// Canceled before OnClose; replaced on every new opening.<br/>
        /// Reopening this panel from its own closing callbacks is unsupported and throws InvalidOperationException.
        /// </summary>
        protected CancellationToken OpenToken => openCts?.Token ?? new CancellationToken(true);

        UISession IPanel.OpenSession => Session;
        UISession IPanel.Open(bool instant) => Open(instant);

        void IPanel.Attach(UIRoot root) {
            owner = root;
        }

        UniTask IPanel.BackAsync(bool isAlone) {
            return OnBackAsync(isAlone);
        }

        protected virtual UniTask OnBackAsync(bool isAlone) {
            Close();
            return UniTask.CompletedTask;
        }

        protected virtual void OnOpen() { }

        /// <summary>
        /// Runs after OpenToken is canceled.<br/>
        /// Reopening this panel inside this callback is unsupported and throws InvalidOperationException.
        /// </summary>
        protected virtual void OnClose() { }

        /// <summary>
        /// Starts a new session, or returns the current session if already open.<br/>
        /// Reopening this panel from its own closing callbacks is unsupported and throws InvalidOperationException.
        /// </summary>
        public virtual UISession<TResult> Open(bool instant = false) {
            if (closingLifecycle) throw new InvalidOperationException("Reopening a panel from its own closing callbacks is not supported. Open it after Close returns.");
            if (isDisposed) throw new ObjectDisposedException(GetType().Name);
            if (owner == null) throw new InvalidOperationException("Create the panel with UISdk.CreateAsync before opening it.");
            if (isOpen) {
                Debug.LogWarning($"{name} is already opening or open.", this);
                return Session;
            }

            var previous = Session;
            var session = new UISession<TResult>();
            Session = session;
            openCts = new CancellationTokenSource();
            isOpen = true;
            try {
                owner.Open(this);
                previous?.TrySetHidden(false);
                if (IsCurrent(session, true)) OnOpen();
                if (owner != null) owner.RefreshWidgets(instant);
                if (IsCurrent(session, true)) TransitionSession(session, true, instant || owner.InstantTransitions);
                if (owner != null) owner.RecomputeCovering();
            } catch (Exception ex) {
                var errors = new UIErrors();
                errors.Add(ex);
                AbortOpen(session, ref errors);
                errors.ThrowIfAny();
            }
            return session;
        }

        public void Close() {
            Close(false);
        }

        /// <summary>A failing DismissResult getter leaves the current session open and propagates its exception.</summary>
        public void Close(bool instant) {
            if (isDisposed || !isOpen) return;
            Close(DismissResult, instant);
        }

        public void Close(TResult result) {
            Close(result, false);
        }

        public virtual void Close(TResult result, bool instant) {
            if (isDisposed || !isOpen) return;
            // Reserve before callbacks so reentrant disposal preserves this close's result.
            Session.ReserveResult(result);
            CloseCore(instant, disposing: false);
        }

        private void CloseCore(bool instant, bool disposing) {
            if (!isOpen) return;
            var session = Session;
            var tokenSource = openCts;
            closingLifecycle = true;
            isOpen = false;
            var errors = new UIErrors();
            try {
                try {
                    if (owner != null) owner.RemoveOpen(this);
                } catch (Exception ex) { errors.Add(ex); }
                try { tokenSource.Cancel(); } catch (Exception ex) { errors.Add(ex); }
                try { OnClose(); } catch (Exception ex) { errors.Add(ex); }
            } finally {
                openCts = null;
                closingLifecycle = false;
                tokenSource.Dispose();
            }
            session.TrySetShown(false);
            session.CompleteResult();
            try {
                if (!disposing && owner != null) owner.RefreshWidgets(instant);
            } catch (Exception ex) { errors.Add(ex); }
            try {
                if (!disposing && IsCurrent(session, false)) TransitionSession(session, false, instant || (owner != null && owner.InstantTransitions));
                else session.TrySetHidden(false);
            } catch (Exception ex) { errors.Add(ex); }
            try {
                if (!disposing && owner != null) owner.RecomputeCovering();
            } catch (Exception ex) { errors.Add(ex); }
            errors.ThrowIfAny();
        }

        public void Back() {
            if (owner != null && !isDisposed) owner.BackAsync(this).Forget();
        }

        /// <summary>
        /// Immediately disposes this instance, schedules its destruction, and completes interrupted session milestones with false.<br/>
        /// The caller of UISdk.CreateAsync owns disposal; repeated calls are harmless, including after root destruction.
        /// </summary>
        public virtual void Dispose() {
            if (isDisposed) return;
            // Mark first: cancellation and session continuations may call Dispose again.
            isDisposed = true;
            var errors = new UIErrors();
            try {
                ReserveDismissResult(Session, ref errors);
            } finally {
                try {
                    try { CloseCore(instant: true, disposing: true); } catch (Exception ex) { errors.Add(ex); }
                } finally {
                    try { CancelTransition(); } catch (Exception ex) { errors.Add(ex); }
                    try {
                        Session?.CompleteResult();
                    } catch (Exception ex) { errors.Add(ex); } finally {
                        Session?.TrySetShown(false);
                        Session?.TrySetHidden(false);
                        try {
                            if (owner != null) owner.Remove(this);
                        } catch (Exception ex) { errors.Add(ex); } finally {
                            if (this != null) Destroy(gameObject);
                        }
                    }
                }
            }
            errors.ThrowIfAny();
        }

        protected override void OnDestroy() {
            try { Dispose(); } finally { base.OnDestroy(); }
        }

        private bool IsCurrent(UISession<TResult> session, bool opened) {
            return !isDisposed && Session == session && isOpen == opened;
        }

        private void AbortOpen(UISession<TResult> session, ref UIErrors errors) {
            if (!IsCurrent(session, true)) return;
            ReserveDismissResult(session, ref errors);
            var tokenSource = openCts;
            openCts = null;
            isOpen = false;
            if (owner != null) owner.RemoveOpen(this);
            try { tokenSource.Cancel(); } catch (Exception ex) { errors.Add(ex); } finally { tokenSource.Dispose(); }
            // Cancellation callbacks can reopen this instance. Never hide their new session.
            if (IsCurrent(session, false)) {
                try { ForceHidden(); } catch (Exception ex) { errors.Add(ex); }
                try {
                    if (IsCurrent(session, false) && owner != null) owner.RemoveCoverTargets(this);
                } catch (Exception ex) { errors.Add(ex); }
            }
            session.TrySetHidden(IsCurrent(session, false));
            session.TrySetShown(false);
            session.CompleteResult();
            try {
                if (owner != null) owner.RecomputeCovering();
            } catch (Exception ex) { errors.Add(ex); }
        }

        private void ReserveDismissResult(UISession<TResult> session, ref UIErrors errors) {
            if (session is null || session.HasResult) return;
            try { session.ReserveResult(DismissResult); } catch (Exception ex) {
                session.ReserveException(ex);
                errors.Add(ex);
            }
        }

        private void TransitionSession(UISession<TResult> session, bool show, bool instant) {
            if (!instant) {
                CompleteAsync(this, session, show).Forget();
                return;
            }
            var errors = new UIErrors();
            try {
                var element = (IUIElement)this;
                if (show) element.ShowImmediate();
                else element.HideImmediate();
                if (show) session.TrySetShown(IsCurrent(session, true));
            } catch (Exception ex) { errors.Add(ex); }
            if (!show) {
                try { CompleteHidden(this, session); } catch (Exception ex) { errors.Add(ex); }
            }
            errors.ThrowIfAny();

            static async UniTask CompleteAsync(Panel<TResult> panel, UISession<TResult> session, bool show) {
                var complete = false;
                var errors = new UIErrors();
                try {
                    var element = (IUIElement)panel;
                    complete = await (show ? element.ShowAsync() : element.HideAsync());
                } catch (Exception ex) {
                    errors.Add(ex);
                    if (show) panel.AbortOpen(session, ref errors);
                } finally {
                    if (show) session.TrySetShown(complete);
                    else {
                        try { CompleteHidden(panel, session); } catch (Exception ex) { errors.Add(ex); }
                    }
                }
                errors.ThrowIfAny();
            }

            static void CompleteHidden(Panel<TResult> @this, UISession<TResult> session) {
                var hidden = @this.IsCurrent(session, false) && ((IUIElement)@this).State is UIElementState.Hidden;
                try {
                    if (hidden && @this.owner != null) @this.owner.ReleaseCover(@this);
                } finally { session.TrySetHidden(hidden); }
            }
        }
    }
}