using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using RiseOn.Utils;
using Sirenix.OdinInspector;
using UnityEngine;
using UnityEngine.InputSystem;

namespace RiseOn.UI {
    public class UIManager : Singleton<IUIManager>, IUIManager {
        [SerializeField, Required]
        private RectTransform panelRoot;

        [SerializeField, SectionGroup("Elements")]
        private ObjectTypeMap<IPage> pages;

        [SerializeField, SectionGroup("Elements")]
        private ObjectTypeMap<IPopup> popups;

        [SerializeField, SectionGroup("Configs")]
        private InputAction backAction = new(type: InputActionType.Button, binding: "*/{Back}");

        [ShowInInspector, SectionGroup("Debug"), ReadOnly]
        private readonly List<IPanel> livePanels = new();

        [ShowInInspector, SectionGroup("Debug"), ReadOnly]
        private readonly List<IPanel> openPanels = new();

        private readonly Dictionary<IPanel, IPage> coverers = new();
        private readonly List<IPanel> coverTargetsBuffer = new();

        [ShowInInspector, SectionGroup("Configs")]
        public bool InstantTransitions { get; set; }

        protected override void OnAwake() {
            base.OnAwake();

            pages.Build(this);
            popups.Build(this);
        }

        protected virtual void OnEnable() {
            backAction.performed += OnBackPerformed;
            backAction.Enable();
        }

        protected virtual void OnDisable() {
            backAction.Disable();
            backAction.performed -= OnBackPerformed;
        }

        protected override void OnDestroy() {
            backAction.Dispose();
            var panels = new List<IPanel>(livePanels);
            foreach (var panel in panels) DestroyPanel(panel, destroyObject: true);
            base.OnDestroy();
        }

        private void OnBackPerformed(InputAction.CallbackContext context) {
            BackAsync().Forget();
        }

        public virtual async UniTask<TPanel> CreateAsync<TPanel>(CancellationToken ct = default) where TPanel : Component, IPanel {
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, destroyCancellationToken);
            // Unity's awaiter does not throw when canceled; it hands back no instances instead.
            var instances = await InstantiateAsync(GetPrefab(this), new() { parent = panelRoot }, linked.Token);
            if (instances == null || instances.Length <= 0) throw new OperationCanceledException(linked.Token);
            if (linked.IsCancellationRequested) {
                foreach (var instance in instances) Destroy(instance.gameObject);
                throw new OperationCanceledException(linked.Token);
            }
            var panel = instances.PeekFront();

            livePanels.Add(panel);
            panel.GetCancellationTokenOnDestroy().Register(() => DestroyPanel(panel, destroyObject: false));
            try {
                panel.HideImmediate();
            } catch {
                DestroyPanel(panel, destroyObject: true);
                throw;
            }
            return panel;

            static TPanel GetPrefab(UIManager @this) {
                var type = typeof(TPanel);

                if (typeof(IPage).IsAssignableFrom(type)) return (TPanel)@this.pages[type];
                if (typeof(IPopup).IsAssignableFrom(type)) return (TPanel)@this.popups[type];

                throw new ArgumentException($"{nameof(UIManager)} has no prefab map for {type.Name}.");
            }
        }

        PanelSession<TResult> IUIManager.Open<TResult>(Panel<TResult> panel, bool instant) {
            if (!livePanels.Contains(panel) || panel.destroyCancellationToken.IsCancellationRequested) throw new ArgumentException($"The panel was not created by {nameof(UIManager)}.{nameof(CreateAsync)}, or it has been destroyed.", nameof(panel));
            if (openPanels.Contains(panel)) {
                Debug.LogWarning($"{panel.RectTF.name} is already opening or open.", panel.RectTF);
                return panel.Session;
            }

            var previous = panel.Session;
            var wasHidden = ((IUIElement)panel).State is UIElementState.Hidden;
            var session = new PanelSession<TResult>();
            panel.Session = session;
            openPanels.Add(panel);
            panel.RectTF.SetAsLastSibling();
            previous?.TrySetHidden(wasHidden);

            try {
                // A session waiter may close, reopen, or destroy the panel synchronously.
                if (livePanels.Contains(panel) && panel.Session == session && openPanels.Contains(panel)) {
                    TransitionSession(panel, session, isShow: true, instant || InstantTransitions);
                }
            } finally {
                RecomputeCovering();
            }
            return session;
        }

        void IUIManager.Close<TResult>(Panel<TResult> panel, TResult result, bool instant) {
            if (!openPanels.Remove(panel)) return;

            var session = panel.Session;
            session.TrySetResult(result);
            session.TrySetShown(false);

            try {
                if (!livePanels.Contains(panel) || panel.Session != session || openPanels.Contains(panel)) {
                    session.TrySetHidden(false);
                } else {
                    TransitionSession(panel, session, isShow: false, instant || InstantTransitions);
                }
            } finally {
                RecomputeCovering();
            }
        }

        private static void TransitionSession<TResult>(IUIElement panel, PanelSession<TResult> session, bool isShow, bool instant) {
            var task = CompleteAsync(panel, isShow, instant, isShow ? session.TrySetShown : session.TrySetHidden);
            if (instant) task.GetAwaiter().GetResult();
            else task.Forget();

            static async UniTask CompleteAsync(IUIElement panel, bool isShow, bool instant, Func<bool, bool> complete) {
                try {
                    bool completed;
                    if (instant) {
                        if (isShow) panel.ShowImmediate();
                        else panel.HideImmediate();
                        completed = true;
                    } else {
                        completed = await (isShow ? panel.ShowAsync() : panel.HideAsync());
                    }

                    complete(completed);
                } catch {
                    complete(false);
                    throw;
                }
            }
        }

        void IUIManager.Destroy(IPanel panel) {
            DestroyPanel(panel, destroyObject: true);
        }

        private void DestroyPanel(IPanel panel, bool destroyObject) {
            if (!livePanels.Remove(panel)) return;

            openPanels.Remove(panel);
            panel.CompleteDestroyedSession();
            var component = panel as Component;
            if (destroyObject && component != null) Destroy(component.gameObject);

            foreach (var live in livePanels) (live as IPage)?.RemoveCoverTarget(panel);

            var page = panel as IPage;
            if (page != null) {
                coverTargetsBuffer.Clear();
                coverTargetsBuffer.AddRange(page.CoverTargets);
                foreach (var target in coverTargetsBuffer) page.RemoveCoverTarget(target);
            }

            RecomputeCovering();
        }

        public virtual UniTask BackAsync() {
            if (!openPanels.TryPeekBack(out var top)) return UniTask.CompletedTask;

            return BackAsync(top);
        }

        UniTask IUIManager.BackAsync(IPanel panel) {
            return BackAsync(panel);
        }

        private UniTask BackAsync(IPanel panel) {
            if (!openPanels.Contains(panel)) return UniTask.CompletedTask;

            return panel.BackAsync(isAlone: openPanels.Count == 1 && openPanels.PeekFront() == panel);
        }

        private void RecomputeCovering() {
            coverers.Clear();
            var pageAbove = (IPage)null;
            // Add first so another page already covers each target before an old effect is removed.
            for (var i = openPanels.Count - 1; i >= 0; i--) {
                var panel = openPanels[i];
                if (pageAbove != null) {
                    coverers.Add(panel, pageAbove);
                    pageAbove.AddCoverTarget(panel);
                }

                var page = panel as IPage;
                if (page != null) pageAbove = page;
            }

            foreach (var panel in livePanels) {
                var page = panel as IPage;
                if (page == null) continue;

                var isOpen = openPanels.Contains(page);
                coverTargetsBuffer.Clear();
                coverTargetsBuffer.AddRange(page.CoverTargets);
                foreach (var target in coverTargetsBuffer) {
                    if (isOpen) {
                        if (coverers.TryGetValue(target, out var coverer) && coverer == page) continue;
                    } else {
                        // Closing pages rewind their covers until a target is opened above them.
                        if (livePanels.Contains(target) && target.RectTF.GetSiblingIndex() < page.RectTF.GetSiblingIndex()) continue;
                    }

                    page.RemoveCoverTarget(target);
                }
            }
        }
    }
}