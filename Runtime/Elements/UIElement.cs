using System;
using System.Threading;
using System.Collections.Generic;
using RiseOn.Serialization;
using Cysharp.Threading.Tasks;
using LitMotion;
using RiseOn.Transition;
using RiseOn.Core;
using RiseOn.Core.UI;
using Sirenix.OdinInspector;
using UnityEngine;

namespace RiseOn.UI {
    [HideMonoScript]
    [RequireComponent(typeof(RectTransform))]
    [RequireComponent(typeof(CanvasGroup))]
    public abstract class UIElement : MonoBehaviour, IUIElement {
        [SerializeField, Required, PanelMember(false)]
        protected internal RaycastBlocker transBlocker;

        [SerializeField, SectionGroup("Timing"), LabelText("Duration"), MinValue(0f)]
        protected internal float transDuration = .5f;

        [SerializeField, LabelText("Show")]
        protected internal AssignedTransition transition = new();

        [ShowInInspector, SectionGroup("Debug"), ReadOnly]
        private UIElementState state;

        [ShowInInspector, SectionGroup("Debug"), ReadOnly, ProgressBar(0, 1)]
        private float transProgress;

        [SerializeField, ShowIf(nameof(DeclaresWidgets)), SectionList, RegisteredUIType(typeof(Widget))]
        internal List<SerType<Widget>> widgets = new();
        private bool DeclaresWidgets => this is IPanel or Hud;

        internal static Action<UIElement> setupTransition;
        internal virtual SuppliedTransition<IPanel> Cover => null;

        private CanvasGroup canvasGroup;
        internal event Action<UIElement> Destroyed;
        private TransitionOp curTransOp;

        private TransitionRun transitionRun;

        // Tests drive the same motion with LitMotion's public manual dispatcher.
        internal IMotionScheduler transitionScheduler = MotionScheduler.UpdateIgnoreTimeScale;

        internal virtual IEnumerable<string> Problems() {
            if (transBlocker == null) yield return $"{name}.{nameof(transBlocker)} is not set. Run SetupEditor.";
            else if (transBlocker.transform != transform && !transBlocker.transform.IsChildOf(transform))
                yield return $"{name}.{nameof(transBlocker)} must be inside this element.";
            if (GetComponent<CanvasGroup>() == null) yield return $"{name} needs a CanvasGroup.";
            if (transition == null) yield return $"{name}.{nameof(transition)} is not set. Run SetupEditor.";
            if (this is IPage && Cover == null) yield return $"{name}.Cover is not set. Run SetupEditor.";
        }

        protected virtual void Awake() {
            if (transBlocker == null) throw new InvalidOperationException($"{name} needs a transition RaycastBlocker. Run SetupEditor on its prefab.");
        }

        protected virtual void OnDestroy() {
            try { CancelTransition(); } finally { Destroyed?.Invoke(this); }
        }

        internal void ForceHidden() {
            state = UIElementState.Hidden;
            transProgress = 0f;
            transBlocker.raycastTarget = false;
            gameObject.SetActive(false);
            CancelTransition();
        }

        internal void CancelTransition() {
            var previous = curTransOp;
            curTransOp = default;
            var previousRun = transitionRun;
            transitionRun = null;
            try { previous.TryCancel(); } finally { previousRun?.Dispose(); }
        }

        [Button]
        public virtual void SetupEditor() {
            transition ??= new AssignedTransition();
            if (transition.Target == null) transition.Target = this;
            setupTransition?.Invoke(this);
            if (transBlocker == null) {
                var child = transform.Find("TransitionBlocker");
                if (child == null) child = new GameObject("TransitionBlocker", typeof(RectTransform)).transform;
                child.SetParent(transform, false);
                transBlocker = child.GetComponent<RaycastBlocker>();
                if (transBlocker == null) transBlocker = child.gameObject.AddComponent<RaycastBlocker>();
            }
            var rect = (RectTransform)transBlocker.transform;
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            rect.SetAsLastSibling();
            transBlocker.raycastTarget = false;
        }

        protected virtual void Reset() {
            SetupEditor();
        }

        [TransitionMember]
        public RectTransform RectTF => (RectTransform)transform;

        UIElementState IUIElement.State => state;
        [TransitionMember]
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
                            @this.transitionRun ??= @this.transition.Begin(@this, @this.destroyCancellationToken);
                            @this.transitionRun.Apply(@this.transProgress);
                            await LMotion
                                .Create(@this.transProgress, target, @this.transDuration * distance)
                                .WithScheduler(@this.transitionScheduler)
                                .Bind(t => {
                                    if (exception is not null || !trans.IsSameAs(@this.curTransOp)) return;
                                    try { SetTransProgress(@this, trans, t); } catch (Exception ex) { exception = ex; }
                                })
                                .ToUniTask(token);
                        }
                    }
                } catch (Exception ex) { exception = exception is null ? ex : new AggregateException(exception, ex); }

                var isOwner = trans.IsSameAs(@this.curTransOp);
                if (isOwner && exception is OperationCanceledException && token.IsCancellationRequested) {
                    @this.curTransOp = default;
                    trans.TrySetResult(false);
                    return;
                }
                if (isOwner) {
                    try {
                        var hidden = !isShow || exception is not null;
                        SetState(@this, hidden ? UIElementState.Hidden : UIElementState.Shown);
                        if (hidden) {
                            @this.transProgress = 0f;
                            @this.gameObject.SetActive(false);
                        }
                        isOwner = trans.IsSameAs(@this.curTransOp);
                        if (isOwner) {
                            @this.curTransOp = default;
                            if (hidden) {
                                @this.transitionRun?.Dispose();
                                @this.transitionRun = null;
                                @this.OnHidden();
                            }
                        }
                    } catch (Exception ex) { exception = exception is null ? ex : new AggregateException(exception, ex); }
                }

                if (!isOwner && exception != null && (exception as OperationCanceledException) == null) Debug.LogException(exception, @this);
                if (!isOwner || exception == null) trans.TrySetResult(isOwner);
                else trans.TrySetException(exception);
            }

            static void SetState(UIElement @this, UIElementState value) {
                @this.state = value;
                @this.transBlocker.raycastTarget = @this is not Widget && value is UIElementState.Showing or UIElementState.Hiding;
            }

            static void SetTransProgress(UIElement @this, TransitionOp trans, float t) {
                @this.transitionRun ??= @this.transition.Begin(@this, @this.destroyCancellationToken);

                @this.transProgress = t;
                @this.transitionRun.Apply(t);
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
                if (cts is null || tcs.Task.Status is not UniTaskStatus.Pending) return false;

                try { cts.Cancel(); } finally {
                    tcs.TrySetResult(false);
                    cts.Dispose();
                }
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