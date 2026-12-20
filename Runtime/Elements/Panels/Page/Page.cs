using System;
using System.Collections.Generic;
using Cysharp.Threading.Tasks;
using RiseOn.Transition;
using RiseOn.Core;
using UnityEngine;

namespace RiseOn.UI {
    public abstract class Page<TResult> : Panel<TResult>, IPage {
        [SerializeField]
        internal SuppliedTransition<IPanel> coverTransition = new();
        internal override SuppliedTransition<IPanel> Cover => coverTransition;

        private readonly HashSet<IPanel> coverTargets = new();

        private readonly Dictionary<IPanel, TransitionRun> coverRuns = new();

        IReadOnlyCollection<IPanel> IPage.CoverTargets => coverTargets;

        public override void SetupEditor() {
            coverTransition ??= new SuppliedTransition<IPanel>();
            base.SetupEditor();
        }

        void IPage.AddCoverTarget(IPanel target) {
            if (!CanAcquireCover) return;
            if (coverTargets.Add(target)) ApplyCoverTransition(target, 1f - TransProgress);
        }

        void IPage.RemoveCoverTarget(IPanel target) {
            if (!coverTargets.Remove(target)) return;
            if (coverRuns.Remove(target, out var run)) run.Dispose();
        }

        protected override UniTask OnBackAsync(bool isAlone) {
            // ReSharper disable once ConditionIsAlwaysTrueOrFalse
            return isAlone ? UniTask.CompletedTask : base.OnBackAsync(isAlone);
        }

        protected override void OnTransition(float t) {
            base.OnTransition(t);

            var errors = new UIErrors();
            foreach (var target in coverTargets) {
                try { ApplyCoverTransition(target, 1f - t); } catch (Exception ex) { errors.Add(ex); }
            }
            errors.ThrowIfAny();
        }

        protected override void OnHidden() {
            base.OnHidden();

            var errors = new UIErrors();
            try {
                foreach (var target in coverTargets) {
                    try { ApplyCoverTransition(target, 1f); } catch (Exception ex) { errors.Add(ex); }
                }
            } finally {
                coverTargets.Clear();
                foreach (var run in coverRuns.Values) run.Dispose();
                coverRuns.Clear();
            }
            errors.ThrowIfAny();
        }

        private void ApplyCoverTransition(IPanel target, float t) {
            if (!coverRuns.TryGetValue(target, out var run)) {
                run = coverTransition.Begin(new[] { target }, destroyCancellationToken);
                coverRuns.Add(target, run);
            }
            run.Apply(t);
        }

        protected override void OnDestroy() {
            try {
                foreach (var run in coverRuns.Values) run.Dispose();
                coverRuns.Clear();
            } finally { base.OnDestroy(); }
        }
    }

    public abstract class Page : Page<Unit> { }
}