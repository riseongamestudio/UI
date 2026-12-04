using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using RiseOn.Utils.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Pool;

namespace RiseOn.UI {
    internal sealed class UIRoot : MonoBehaviour {
        internal const string PrefabResourceName = "RiseOnUIRoot";
        private static UIRoot instance;

        private readonly Dictionary<Type, UIElement> prefabs = new();
        private readonly List<IPanel> livePanels = new();
        private readonly List<IPanel> openPanels = new();
        private readonly Dictionary<IPanel, IPage> coverers = new();
        private readonly HashSet<long> inputBlocks = new();
        private Transform stack;
        private RaycastBlocker inputBlocker;
        private InputAction backAction;
        private long nextBlockId;
        private bool dispatchingBack;
        private bool publishingInput;
        private bool notifiedBlocked;
        private bool stopped;

        internal static UIRoot Current {
            get {
                if (instance == null || instance.stopped) throw new InvalidOperationException("UISdk is unavailable before UIRoot initialization or after root destruction/application quit.");
                return instance;
            }
        }

        internal IPanel Top => openPanels.Count is 0 ? null : openPanels[^1];
        internal bool IsInputBlocked => inputBlocks.Count is not 0;
        internal bool InstantTransitions { get; set; }
        internal event Action<bool> InputBlockedChanged;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() {
            instance = null;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Initialize() {
            var settings = UISettings.Load();
            try {
                CreateRoot(settings);
            } finally {
                if (string.IsNullOrEmpty(settings.name)) Destroy(settings);
            }
        }

        internal static void OverrideForTests(UISettings settings) {
            if (instance != null) {
                var previous = instance;
                try { previous.Shutdown(); }
                finally { Destroy(previous.gameObject); }
            }
            instance = null;
            CreateRoot(settings);
        }

        private static void CreateRoot(UISettings settings) {
            var prefab = settings.rootPrefab;
            if (prefab == null || !ValidateLayers(prefab)) prefab = Resources.Load<GameObject>(PrefabResourceName);
            if (prefab == null) throw new InvalidOperationException($"The package Resources/{PrefabResourceName} prefab is missing.");
            if (!ValidateLayers(prefab)) throw new InvalidOperationException("The package root prefab has invalid UI layers.");
            var rootObject = Instantiate(prefab);
            rootObject.name = PrefabResourceName;
            DontDestroyOnLoad(rootObject);
            var root = rootObject.GetComponent<UIRoot>();
            if (root == null) root = rootObject.AddComponent<UIRoot>();
            try {
                var canvas = rootObject.GetComponent<Canvas>();
                if (canvas == null || canvas.renderMode is not RenderMode.ScreenSpaceOverlay) Debug.LogError("RiseOn.UI supports only a Screen Space - Overlay root Canvas.", root);
                foreach (var layer in rootObject.GetComponentsInChildren<UILayer>(true)) {
                    if (layer.Kind is UILayerKind.Stack) root.stack = layer.transform;
                    if (layer.Kind is UILayerKind.Blocker) {
                        root.inputBlocker = layer.GetComponentInChildren<RaycastBlocker>(true);
                        if (root.inputBlocker == null) root.inputBlocker = layer.gameObject.AddComponent<RaycastBlocker>();
                        root.inputBlocker.raycastTarget = false;
                    }
                }
                foreach (var element in settings.elements) {
                    if (element == null) continue;
                    if (element is not IPanel) {
                        Debug.LogError($"UISettings element {element.GetType().FullName} does not implement IPanel.", settings);
                        continue;
                    }
                    if (!root.prefabs.TryAdd(element.GetType(), element)) Debug.LogError($"UISettings registers {element.GetType().FullName} more than once; keeping the first prefab.", settings);
                }
                root.backAction = settings.backAction.Clone();
                root.backAction.performed += root.OnBackPerformed;
                root.backAction.Enable();
                instance = root;
            } catch {
                root.Shutdown();
                Destroy(rootObject);
                throw;
            }

            static bool ValidateLayers(GameObject prefab) {
                var counts = new int[(int)UILayerKind.FloatTextTop + 1];
                var valid = true;
                foreach (var layer in prefab.GetComponentsInChildren<UILayer>(true)) {
                    var index = (int)layer.Kind;
                    if (index < 0 || index >= counts.Length) {
                        Debug.LogError($"UI root {prefab.name} has an unknown UILayerKind {index}.", prefab);
                        valid = false;
                    } else counts[index]++;
                }
                for (var i = 0; i < counts.Length; i++) {
                    if (counts[i] is 1) continue;
                    Debug.LogError($"UI root {prefab.name} requires exactly one {(UILayerKind)i} layer; found {counts[i]} (missing or duplicate).", prefab);
                    valid = false;
                }
                return valid;
            }
        }

        internal async UniTask<TPanel> CreateAsync<TPanel>(CancellationToken ct) where TPanel : Component, IPanel {
            ct.ThrowIfCancellationRequested();
            if (!prefabs.TryGetValue(typeof(TPanel), out var prefab)) throw new InvalidOperationException($"No prefab registered for {typeof(TPanel).FullName}. Register it in UISettings.elements in Resources/{UISettings.ResourceName}.");
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, destroyCancellationToken);
            var instances = await InstantiateAsync((TPanel)(Component)prefab, new() { parent = stack }, linked.Token);
            if (instances == null || instances.Length is 0) throw new OperationCanceledException(linked.Token);
            if (linked.IsCancellationRequested || stopped) {
                foreach (var item in instances) Destroy(item.gameObject);
                throw new OperationCanceledException(linked.Token);
            }
            var panel = instances[0];
            try {
                panel.Attach(this);
                livePanels.Add(panel);
                // Activate once so Unity invokes OnDestroy even if this instance is never opened.
                panel.gameObject.SetActive(true);
                panel.HideImmediate();
                linked.Token.ThrowIfCancellationRequested();
                return panel;
            } catch {
                panel.Dispose();
                throw;
            }
        }

        internal void Open(IPanel panel) {
            if (stopped || !livePanels.Contains(panel)) throw new InvalidOperationException("This panel's UIRoot is no longer available.");
            openPanels.Add(panel);
            panel.RectTF.SetAsLastSibling();
        }

        internal void RemoveOpen(IPanel panel) {
            openPanels.Remove(panel);
        }

        internal void ReleaseCover(IPanel panel) {
            if (panel is not IPage page) return;
            var errors = new UIErrors();
            using (ListPool<IPanel>.Get(out var targets)) {
                targets.AddRange(page.CoverTargets);
                foreach (var target in targets) {
                    try { page.RemoveCoverTarget(target); }
                    catch (Exception ex) { errors.Add(ex); }
                }
            }
            errors.ThrowIfAny();
        }

        internal void RemoveCoverTargets(IPanel panel) {
            var errors = new UIErrors();
            foreach (var live in livePanels) {
                try { (live as IPage)?.RemoveCoverTarget(panel); }
                catch (Exception ex) { errors.Add(ex); }
            }
            try { ReleaseCover(panel); }
            catch (Exception ex) { errors.Add(ex); }
            errors.ThrowIfAny();
        }

        internal void Remove(IPanel panel) {
            if (!livePanels.Remove(panel)) return;
            openPanels.Remove(panel);
            var errors = new UIErrors();
            try { RemoveCoverTargets(panel); }
            catch (Exception ex) { errors.Add(ex); }
            try { RecomputeCovering(); }
            catch (Exception ex) { errors.Add(ex); }
            errors.ThrowIfAny();
        }

        internal bool IsOpen<TPanel>() where TPanel : IPanel {
            foreach (var panel in openPanels) {
                if (panel is TPanel) return true;
            }
            return false;
        }

        internal bool CloseAll(IPanel until, bool instant) {
            var index = until is null ? -1 : openPanels.IndexOf(until);
            if (until is not null && index < 0) return false;
            var errors = new UIErrors();
            using (ListPool<(IPanel Panel, UISession Session)>.Get(out var snapshot)) {
                for (var i = openPanels.Count - 1; i > index; i--) snapshot.Add((openPanels[i], openPanels[i].OpenSession));
                foreach (var entry in snapshot) {
                    if (!openPanels.Contains(entry.Panel) || entry.Panel.OpenSession != entry.Session) continue;
                    try { entry.Panel.Close(instant); }
                    catch (Exception ex) { errors.Add(ex); }
                }
            }
            errors.ThrowIfAny();
            return true;
        }

        internal InputBlock BlockInput() {
            var id = ++nextBlockId;
            inputBlocks.Add(id);
            var errors = new UIErrors();
            try { PublishInputBlocked(); }
            catch (Exception ex) {
                errors.Add(ex);
                // Roll back only the unreturned lease, then notify listeners of the resulting state.
                inputBlocks.Remove(id);
                try { PublishInputBlocked(); }
                catch (Exception rollbackError) { errors.Add(rollbackError); }
            }
            errors.ThrowIfAny();
            return new InputBlock(this, id);
        }

        internal void ReleaseInput(long id) {
            if (stopped || !inputBlocks.Remove(id)) return;
            PublishInputBlocked();
        }

        private void PublishInputBlocked() {
            if (inputBlocker != null) inputBlocker.raycastTarget = IsInputBlocked;
            if (publishingInput) return;
            publishingInput = true;
            var errors = new UIErrors();
            try {
                while (notifiedBlocked != IsInputBlocked) {
                    notifiedBlocked = IsInputBlocked;
                    var listeners = InputBlockedChanged;
                    if (listeners is null) continue;
                    foreach (Action<bool> listener in listeners.GetInvocationList()) {
                        try { listener(notifiedBlocked); }
                        catch (Exception ex) { errors.Add(ex); }
                    }
                }
            } finally { publishingInput = false; }
            errors.ThrowIfAny();
        }

        private void OnBackPerformed(InputAction.CallbackContext context) {
            BackAsync().Forget();
        }

        internal UniTask BackAsync() {
            return BackAsync(Top);
        }

        internal async UniTask BackAsync(IPanel panel) {
            if (stopped || IsInputBlocked || dispatchingBack) return;
            // A closing panel remains the visual top after leaving the logical stack.
            IPanel visualTop = null;
            foreach (var live in livePanels) {
                if (live.State is UIElementState.Hidden) continue;
                if (visualTop is null || live.RectTF.GetSiblingIndex() > visualTop.RectTF.GetSiblingIndex()) visualTop = live;
            }
            if (visualTop is not null && visualTop.State is UIElementState.Showing or UIElementState.Hiding) return;
            if (panel is null) {
                TryDispatchHudBack();
                return;
            }
            if (!openPanels.Contains(panel) || panel.State is UIElementState.Showing or UIElementState.Hiding) return;
            dispatchingBack = true;
            try {
                await panel.BackAsync(openPanels.Count is 1 && Top == panel);
            } finally {
                dispatchingBack = false;
            }

            static bool TryDispatchHudBack() {
                // HUD Back dispatch joins here when HUD support is introduced.
                return false;
            }
        }

        internal void RecomputeCovering() {
            var errors = new UIErrors();
            coverers.Clear();
            IPage pageAbove = null;
            for (var i = openPanels.Count - 1; i >= 0; i--) {
                var panel = openPanels[i];
                if (pageAbove is not null) {
                    coverers.Add(panel, pageAbove);
                    try { pageAbove.AddCoverTarget(panel); }
                    catch (Exception ex) { errors.Add(ex); }
                }
                if (panel is IPage page) pageAbove = page;
            }
            using (ListPool<IPanel>.Get(out var targets)) {
                foreach (var panel in livePanels) {
                    if (panel is not IPage page) continue;
                    var isOpen = openPanels.Contains(page);
                    targets.Clear();
                    targets.AddRange(page.CoverTargets);
                    foreach (var target in targets) {
                        if (isOpen) {
                            if (coverers.TryGetValue(target, out var coverer) && coverer == page) continue;
                        } else {
                            // Closing pages rewind covers until a target opens above them.
                            if (livePanels.Contains(target) && target.RectTF.GetSiblingIndex() < page.RectTF.GetSiblingIndex()) continue;
                        }
                        try { page.RemoveCoverTarget(target); }
                        catch (Exception ex) { errors.Add(ex); }
                    }
                }
            }
            errors.ThrowIfAny();
        }

        private void OnApplicationQuit() {
            Shutdown();
        }

        private void OnDestroy() {
            Shutdown();
        }

        private void Shutdown() {
            if (stopped) return;
            stopped = true;
            var errors = new UIErrors();
            try { backAction?.Dispose(); }
            catch (Exception ex) { errors.Add(ex); }
            backAction = null;
            using (ListPool<IPanel>.Get(out var snapshot)) {
                snapshot.AddRange(livePanels);
                foreach (var panel in snapshot) {
                    try { panel.Dispose(); }
                    catch (Exception ex) { errors.Add(ex); }
                }
            }
            inputBlocks.Clear();
            if (inputBlocker != null) inputBlocker.raycastTarget = false;
            InputBlockedChanged = null;
            if (instance == this) instance = null;
            errors.ThrowIfAny();
        }
    }
}