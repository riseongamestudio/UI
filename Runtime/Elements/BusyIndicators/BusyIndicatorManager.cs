using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using RiseOn.Transition;
using UnityEngine;

namespace RiseOn.UI {
    internal sealed class BusyIndicatorManager {
        private const float DelaySeconds = .5f;
        private const float MinimumSeconds = .5f;
        private enum Presentation { Idle, Entering, Visible, Swapping, Leaving }

        private readonly UIRoot root;
        internal System.Func<float> time;
        internal float Now => time?.Invoke() ?? Time.unscaledTime;
        private readonly BusyIndicatorLayer layer;
        private readonly List<BusyIndicator> held = new();
        private BusyIndicator visible;
        private BusyIndicator pending;
        private BusyIndicator outgoing;
        private TransitionRun incomingRun;
        private TransitionRun outgoingRun;
        private Presentation presentation;
        private float shownAt;
        private float swapStarted;
        private float swapSeconds;
        private BusyIndicatorLayer.SwapStyle swapStyle;

        internal BusyIndicator Visible => visible;

        internal BusyIndicatorManager(UIRoot root, BusyIndicatorLayer layer) {
            this.root = root;
            this.layer = layer;
            layer.SetDim(false);
        }

        internal InputBlock BlockInput() {
            if (root.IsStopped) throw new System.InvalidOperationException("This BusyIndicator's UI root has stopped.");
            return root.BlockInput();
        }

        internal void Hold(BusyIndicator indicator) {
            held.Remove(indicator);
            held.Add(indicator);
            if (indicator == visible && presentation is Presentation.Leaving) Enter(indicator);
            if (presentation is Presentation.Idle && pending == null) pending = indicator;
        }

        internal void Release(BusyIndicator indicator) {
            held.Remove(indicator);
            if (pending == indicator) pending = held.Count == 0 ? null : held[^1];
            if (indicator != visible && indicator != outgoing) indicator.Complete(true);
        }

        internal void Forget(BusyIndicator indicator) {
            held.Remove(indicator);
            if (pending == indicator) pending = held.Count == 0 ? null : held[^1];
            if (indicator == visible || indicator == outgoing) {
                FinishSwap(indicator);
                if (indicator == visible) {
                    visible = null;
                    presentation = Presentation.Idle;
                    layer.SetDim(false);
                    if (!root.IsStopped && held.Count != 0) {
                        visible = held[^1];
                        ((IUIElement)visible).ShowImmediate();
                        shownAt = Now;
                        presentation = Presentation.Visible;
                        layer.SetDim(true);
                        visible.Session.TrySetShown(true);
                    }
                }
            }
            root.RemoveNotification(indicator);
        }

        internal void Tick() {
            Tick(Now);
        }

        internal void Tick(float now) {
            switch (presentation) {
                case Presentation.Idle:
                    if (pending != null && now - pending.RequestedAt >= DelaySeconds) {
                        var next = pending;
                        pending = null;
                        Enter(next);
                    }
                    break;
                case Presentation.Entering:
                    if (((IUIElement)visible).State is UIElementState.Shown) {
                        shownAt = now;
                        presentation = Presentation.Visible;
                        visible.Session.TrySetShown(true);
                    }
                    break;
                case Presentation.Visible:
                    if (!visible.Held && now - shownAt >= MinimumSeconds) {
                        if (held.Count == 0) Leave(this);
                        else Swap(this, held[^1], now);
                    }
                    break;
                case Presentation.Swapping:
                    var progress = swapSeconds <= 0f || root.InstantTransitions ? 1f : Mathf.Clamp01((now - swapStarted) / swapSeconds);
                    var through = swapStyle is BusyIndicatorLayer.SwapStyle.FadeThrough;
                    outgoingRun?.Apply(1f - (through ? Mathf.Clamp01(progress / .35f) : progress));
                    incomingRun?.Apply(through ? Mathf.Clamp01((progress - .35f) / .65f) : progress);
                    if (progress >= 1f) {
                        var incoming = visible;
                        FinishSwap();
                        if (visible == incoming && incoming != null && incoming.Session != null) {
                            shownAt = now;
                            presentation = Presentation.Visible;
                            incoming.Session.TrySetShown(true);
                        }
                    }
                    break;
                case Presentation.Leaving:
                    if (held.Count != 0) {
                        // New requests during the last exit continue the visible chain without a fresh delay.
                        Swap(this, held[^1], now);
                    } else if (((IUIElement)visible).State is UIElementState.Hidden) {
                        var previous = visible;
                        visible = null;
                        presentation = Presentation.Idle;
                        layer.SetDim(false);
                        previous.Complete(true);
                    }
                    break;
            }

            static void Leave(BusyIndicatorManager @this) {
                @this.presentation = Presentation.Leaving;
                if (@this.root.InstantTransitions) ((IUIElement)@this.visible).HideImmediate();
                else ((IUIElement)@this.visible).HideAsync().Forget(Debug.LogException);
            }

            static void Swap(BusyIndicatorManager @this, BusyIndicator next, float now) {
                @this.outgoing = @this.visible;
                @this.visible = next;
                // Set both contents to their rest poses before the shared swap starts.
                ((IUIElement)@this.outgoing).ShowImmediate();
                ((IUIElement)@this.visible).ShowImmediate();
                @this.visible.RectTF.SetAsLastSibling();
                @this.swapStyle = @this.layer.Swap;
                @this.swapSeconds = @this.layer.SwapSeconds;
                @this.swapStarted = now;
                @this.presentation = Presentation.Swapping;
                if (@this.swapStyle is not BusyIndicatorLayer.SwapStyle.None) {
                    var preset = @this.swapStyle switch {
                        BusyIndicatorLayer.SwapStyle.SlideUp => @this.layer.slideIn,
                        BusyIndicatorLayer.SwapStyle.ScalePop => @this.layer.scale,
                        _ => @this.layer.fade
                    };
                    @this.incomingRun = Begin(@this.visible, preset);
                    @this.outgoingRun = Begin(@this.outgoing, @this.swapStyle is BusyIndicatorLayer.SwapStyle.SlideUp ? @this.layer.slideOut : preset);
                    @this.incomingRun.Apply(0f);
                    @this.outgoingRun.Apply(1f);
                } else @this.swapSeconds = 0f;
                if (@this.swapSeconds <= 0f || @this.root.InstantTransitions) {
                    @this.FinishSwap();
                    if (@this.visible == next && next.Session != null) {
                        @this.shownAt = now;
                        @this.presentation = Presentation.Visible;
                        next.Session.TrySetShown(true);
                    }
                }

                static TransitionRun Begin(BusyIndicator indicator, SuppliedTransition<UIElement> field) {
                    return field.Begin(new UIElement[] { indicator }, indicator.destroyCancellationToken);
                }
            }
        }

        private void Enter(BusyIndicator indicator) {
            visible = indicator;
            presentation = Presentation.Entering;
            layer.SetDim(true);
            try {
                if (root.InstantTransitions) ((IUIElement)indicator).ShowImmediate();
                else EnterAsync(indicator).Forget(Debug.LogException);
            } catch { indicator.Dispose(); throw; }

            static async UniTask EnterAsync(BusyIndicator indicator) {
                try { await ((IUIElement)indicator).ShowAsync(); } catch { indicator.Dispose(); throw; }
            }
        }

        private void FinishSwap(BusyIndicator disposed = null) {
            incomingRun?.Dispose();
            outgoingRun?.Dispose();
            incomingRun = outgoingRun = null;
            var previous = outgoing;
            outgoing = null;
            if (previous != null) {
                previous.ForceHidden();
                if (!previous.Held || previous == disposed) previous.Complete(previous != disposed);
            }
        }
    }
}