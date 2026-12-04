using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using LitMotion;
using RiseOn.Transitions;
using RiseOn.Utils;
using UnityEngine;

namespace RiseOn.UI {
    public abstract class Page<TResult> : Panel<TResult>, IPage {
        [SerializeField, SectionGroup("Transition")]
        private TransitionUnboundTarget<IPanel> coverTransition;

        private readonly HashSet<IPanel> coverTargets = new();

        [NonSerialized]
        private bool isCoverTransitionLinked;

        protected Page() {
            coverTransition = CreateDefaultCoverTransition();

            static TransitionUnboundTarget<IPanel> CreateDefaultCoverTransition() {
                // Fade covered roots and shift them left by 30%.
                var coverTransition = new TransitionUnboundTarget<IPanel>();
                coverTransition.Branch(static panel => panel.Group).Add(static group => group.alpha, new MultiplicationModifier<CanvasGroup, float>(
                    new ConstantSource<float>(0f), Ease.OutQuad));
                coverTransition.Branch(static panel => panel.RectTF).Add(static root => root.anchoredPosition, new AdditionModifier<RectTransform, Vector2>(
                    new ProductSource<RectTransform, Vector2>(
                        new OffsetSource(Direction.Left, OffsetSource.Distance.Parent)
                      , new ConstantSource<Vector2>(new Vector2(.3f, .3f)))
                  , Ease.InCubic));
                return coverTransition;
            }
        }

        IReadOnlyCollection<IPanel> IPage.CoverTargets => coverTargets;

        void IPage.AddCoverTarget(IPanel target) {
            if (coverTargets.Add(target)) ApplyCoverTransition(target, 1f - TransProgress);
        }

        void IPage.RemoveCoverTarget(IPanel target) {
            if (coverTargets.Remove(target)) ApplyCoverTransition(target, 1f);
        }

        protected override UniTask OnBackAsync(bool isAlone) {
            // ReSharper disable once ConditionIsAlwaysTrueOrFalse
            return isAlone ? UniTask.CompletedTask : base.OnBackAsync(isAlone);
        }

        protected override void OnTransition(float t) {
            base.OnTransition(t);

            var errors = new UIErrors();
            foreach (var target in coverTargets) {
                try { ApplyCoverTransition(target, 1f - t); }
                catch (Exception ex) { errors.Add(ex); }
            }
            errors.ThrowIfAny();
        }

        protected override void OnHidden() {
            base.OnHidden();

            var errors = new UIErrors();
            try {
                foreach (var target in coverTargets) {
                    try { ApplyCoverTransition(target, 1f); }
                    catch (Exception ex) { errors.Add(ex); }
                }
            } finally { coverTargets.Clear(); }
            errors.ThrowIfAny();
        }

        private void ApplyCoverTransition(IPanel target, float t) {
            if (Application.isPlaying && !isCoverTransitionLinked) {
                coverTransition.Link(this);
                isCoverTransitionLinked = true;
            }

            coverTransition.Apply(target, t);
        }
    }

    public abstract class Page : Page<Unit> { }
}