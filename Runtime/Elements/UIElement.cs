using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using LitMotion;
using RiseOn.Transitions;
using RiseOn.Utils;
using RiseOn.Utils.UI;
using Sirenix.OdinInspector;
using UnityEngine;

namespace RiseOn.UI {
    [RequireComponent(typeof(RectTransform))]
    [RequireComponent(typeof(CanvasGroup))]
    public abstract class UIElement : MonoBehaviour, IUIElement {
        [SerializeField, Required]
        private RaycastBlocker transBlocker;

        [SerializeField, SectionGroup("Transition"), LabelText("Duration"), MinValue(0f)]
        private float transDuration = .5f;

        [SerializeField, SectionGroup("Transition")]
        private Transition transition = new();

        [ShowInInspector, SectionGroup("Debug"), ReadOnly]
        private UIElementState state;

        [ShowInInspector, SectionGroup("Debug"), ReadOnly, ProgressBar(0, 1)]
        private float transProgress;

        private CanvasGroup canvasGroup;
        private TransitionOp curTransOp;

        [NonSerialized]
        private bool isTransitionLinked;

        public RectTransform RectTF => (RectTransform)transform;

        UIElementState IUIElement.State => state;
        CanvasGroup IUIElement.Group => canvasGroup == null ? canvasGroup = GetComponent<CanvasGroup>() : canvasGroup;
        protected float TransProgress => transProgress;

        UniTask<bool> IUIElement.ShowAsync() {
            switch (state) {
                case UIElementState.Hidden or UIElementState.Hiding: return ChangeStateAsync(isShow: true);
                case UIElementState.Showing: return curTransOp.Task;
                case UIElementState.Shown: return UniTask.FromResult(true);
                default: throw new ArgumentOutOfRangeException();
            }
        }

        UniTask<bool> IUIElement.HideAsync() {
            switch (state) {
                case UIElementState.Shown or UIElementState.Showing: return ChangeStateAsync(isShow: false);
                case UIElementState.Hiding: return curTransOp.Task;
                case UIElementState.Hidden: return UniTask.FromResult(true);
                default: throw new ArgumentOutOfRangeException();
            }
        }

        void IUIElement.ShowImmediate() {
            ChangeStateAsync(isShow: true, instant: true).GetAwaiter().GetResult();
        }

        void IUIElement.HideImmediate() {
            ChangeStateAsync(isShow: false, instant: true).GetAwaiter().GetResult();
        }

        private UniTask<bool> ChangeStateAsync(bool isShow, bool instant = false) {
            var trans = new TransitionOp(destroyCancellationToken);
            var task = trans.Task;
            var oldTransOp = curTransOp.Exchange(trans);
            SetState(this, isShow ? UIElementState.Showing : UIElementState.Hiding);

            // Cancellation can resume waiters and start another operation.
            oldTransOp.TryCancel();
            ChangeStateCoreAsync(this, trans, isShow, instant).Forget();
            return task;

            static async UniTaskVoid ChangeStateCoreAsync(UIElement @this, TransitionOp trans, bool isShow, bool instant) {
                if (!trans.IsSameAs(@this.curTransOp)) {
                    trans.TrySetResult(false);
                    return;
                }

                var token = trans.Token;
                var exception = (Exception)null;

                try {
                    if (isShow) @this.gameObject.SetActive(true);
                    if (trans.IsSameAs(@this.curTransOp)) {
                        var target = isShow ? 1f : 0f;
                        var distance = Mathf.Abs(target - @this.transProgress);
                        if (instant || @this.transDuration <= 0f || distance <= 0f) {
                            SetTransProgress(@this, trans, target);
                        } else {
                            await LMotion
                                .Create(@this.transProgress, target, @this.transDuration * distance)
                                .WithScheduler(MotionScheduler.UpdateIgnoreTimeScale)
                                .Bind(t => {
                                    if (trans.IsSameAs(@this.curTransOp)) SetTransProgress(@this, trans, t);
                                })
                                .ToUniTask(token);
                        }
                    }
                } catch (Exception ex) { exception = ex; }

                var isOwner = trans.IsSameAs(@this.curTransOp);
                if (isOwner && (exception as OperationCanceledException) != null) {
                    @this.curTransOp = default;
                    trans.TrySetResult(false);
                    return;
                }
                if (isOwner) {
                    try {
                        SetState(@this, isShow ? UIElementState.Shown : UIElementState.Hidden);
                        if (!isShow) @this.gameObject.SetActive(false);
                        isOwner = trans.IsSameAs(@this.curTransOp);
                        if (isOwner) {
                            @this.curTransOp = default;
                            if (!isShow) @this.OnHidden();
                        }
                    } catch (Exception ex) { exception ??= ex; }
                }

                if (!isOwner && exception != null && (exception as OperationCanceledException) == null) Debug.LogException(exception, @this);
                if (!isOwner || exception == null) trans.TrySetResult(isOwner);
                else trans.TrySetException(exception);
            }

            static void SetState(UIElement @this, UIElementState value) {
                @this.state = value;
                @this.transBlocker.raycastTarget = value is UIElementState.Showing or UIElementState.Hiding;
            }

            static void SetTransProgress(UIElement @this, TransitionOp trans, float t) {
                if (Application.isPlaying && !@this.isTransitionLinked) {
                    @this.transition.Link(@this);
                    @this.isTransitionLinked = true;
                }

                @this.transProgress = t;
                @this.transition.Apply(t);
                if (trans.IsSameAs(@this.curTransOp)) @this.OnTransition(t);
            }
        }

        /// <summary>
        /// Called when the transition progress changes.<br/>
        /// Opening, closing, or destroying this panel from inside this callback is unsupported.
        /// </summary>
        protected virtual void OnTransition(float t) { }

        /// <summary>
        /// Called when the hide transition completes.<br/>
        /// Opening, closing, or destroying this panel from inside this callback is unsupported.
        /// </summary>
        protected virtual void OnHidden() { }

        private readonly struct TransitionOp {
            private readonly UniTaskCompletionSource<bool> tcs;
            private readonly CancellationTokenSource cts;

            public UniTask<bool> Task => tcs.Task;
            public CancellationToken Token => cts.Token;

            public TransitionOp(CancellationToken ct) {
                tcs = new();
                cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            }

            public bool IsSameAs(TransitionOp other) {
                return tcs == other.tcs;
            }

            public bool TryCancel() {
                if (cts == null || tcs.Task.Status is not UniTaskStatus.Pending) return false;

                cts.Cancel();
                tcs.TrySetResult(false);
                return true;
            }

            public bool TrySetResult(bool value) {
                cts.Dispose();
                return tcs.TrySetResult(value);
            }

            public bool TrySetException(Exception e) {
                cts.Dispose();
                return tcs.TrySetException(e);
            }
        }
    }
}