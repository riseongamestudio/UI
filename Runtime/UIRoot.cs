using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using RiseOn.Utils.UI;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Pool;

namespace RiseOn.UI {
    /// <summary>The root of the UI: one Canvas per layer, held by reference so a game's root prefab can order, rename or add objects around them.<br/>
    /// The layers are listed from bottom to top, the order of their sorting orders in the package prefab.</summary>
    internal sealed class UIRoot : MonoBehaviour {
        internal const string PrefabResourceName = "RiseOnUIRoot";
        private static UIRoot instance;

        [SerializeField] internal Canvas floatTextLow;
        [SerializeField] internal Canvas hud;
        [SerializeField] internal Canvas panel;
        [SerializeField] internal Canvas toast;
        [SerializeField] internal Canvas busyIndicator;
        /// <summary>The raycast-blocking layer, with its own Canvas on the same GameObject; it takes clicks while input is blocked.</summary>
        [SerializeField] internal RaycastBlocker raycastBlocker;
        [SerializeField] internal Canvas floatTextHigh;

        private readonly Dictionary<Type, UIElement> prefabs = new();
        private readonly Dictionary<IPanel, UIAssetLease> instanceLeases = new();
        private readonly List<IPanel> livePanels = new();
        private readonly List<IPanel> openPanels = new();
        private readonly Dictionary<IPanel, IPage> coverers = new();
        private readonly HashSet<long> inputBlocks = new();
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

        internal UIResources Catalog { get; private set; }

        internal int LivePanelCount => livePanels.Count;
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

        /// <summary>The layers from bottom to top, with the name of the field that holds each.</summary>
        internal (string Name, Canvas Canvas)[] Layers() {
            return new[] {
                (nameof(floatTextLow), floatTextLow), (nameof(hud), hud), (nameof(panel), panel), (nameof(toast), toast),
                (nameof(busyIndicator), busyIndicator), (nameof(raycastBlocker), raycastBlocker != null ? raycastBlocker.GetComponent<Canvas>() : null), (nameof(floatTextHigh), floatTextHigh)
            };
        }

        /// <summary>What makes a root prefab unusable, one message for each, naming the field.<br/>
        /// The root object must hold a <see cref="UIRoot"/>, every layer must be set and inside the root, and the raycastBlocker must have its own Canvas on the same GameObject.<br/>
        /// The order of the layers is not checked: a game may order them as it needs.</summary>
        internal static IEnumerable<string> Problems(GameObject root) {
            var ui = root.GetComponent<UIRoot>();
            if (ui == null) {
                yield return $"The root object {root.name} has no {nameof(UIRoot)} component.";
                yield break;
            }
            foreach (var (name, canvas) in ui.Layers()) {
                if (name is nameof(raycastBlocker)) continue;
                if (canvas == null) yield return $"{nameof(UIRoot)}.{name} is not set.";
                else if (!canvas.transform.IsChildOf(root.transform)) yield return $"{nameof(UIRoot)}.{name} points outside the root.";
            }
            if (ui.raycastBlocker == null) yield return $"{nameof(UIRoot)}.{nameof(raycastBlocker)} is not set.";
            else if (!ui.raycastBlocker.transform.IsChildOf(root.transform)) yield return $"{nameof(UIRoot)}.{nameof(raycastBlocker)} points outside the root.";
            else if (ui.raycastBlocker.GetComponent<Canvas>() == null)
                yield return $"{nameof(UIRoot)}.{nameof(raycastBlocker)} has no Canvas on its own GameObject.";
        }

        private static void CreateRoot(UISettings settings) {
            var prefab = settings.rootPrefab;
            if (prefab != null && !IsValid(prefab)) prefab = null;
            if (prefab == null) {
                prefab = Resources.Load<GameObject>(PrefabResourceName);
                if (prefab == null) throw new InvalidOperationException($"The package Resources/{PrefabResourceName} prefab is missing.");
                if (!IsValid(prefab)) throw new InvalidOperationException("The package root prefab is invalid.");
            }
            if (!prefab.activeSelf) throw new InvalidOperationException("The UI root must be active. Activate it in Project Settings > RiseOn > UI before initializing UISdk.");
            var rootObject = Instantiate(prefab);
            rootObject.name = PrefabResourceName;
            DontDestroyOnLoad(rootObject);
            var root = rootObject.GetComponent<UIRoot>();
            try {
                var canvas = rootObject.GetComponent<Canvas>();
                if (canvas == null || canvas.renderMode is not RenderMode.ScreenSpaceOverlay) Debug.LogError("RiseOn.UI supports only a Screen Space - Overlay root Canvas.", root);
                root.raycastBlocker.raycastTarget = false;
                root.Catalog = new UIResources(settings);
                foreach (var element in settings.testPrefabs) {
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

            static bool IsValid(GameObject prefab) {
                var valid = true;
                foreach (var problem in Problems(prefab)) {
                    Debug.LogError($"UI root {prefab.name} is invalid: {problem}", prefab);
                    valid = false;
                }
                return valid;
            }
        }

        internal async UniTask<TPanel> CreateAsync<TPanel>(CancellationToken ct) where TPanel : Component, IPanel {
            ct.ThrowIfCancellationRequested();
            RequireActivePanel(this.panel);
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct, destroyCancellationToken);
            UIAssetLease lease = null;
            TPanel panel = null;
            TPanel[] instances = null;
            try {
                if (!prefabs.TryGetValue(typeof(TPanel), out var prefab)) {
                    lease = await Catalog.LoadPanelAsync(typeof(TPanel), linked.Token);
                    prefab = lease.Prefab.GetComponent<TPanel>() as UIElement;
                }
                if (prefab is not TPanel template) throw new InvalidOperationException($"The registered prefab for {typeof(TPanel).FullName} has a different panel type. Fix Project Settings > RiseOn > UI.");
                RequireActivePanel(this.panel);
                // Always observe the native operation through completion before releasing its template lease.
                // Cancellation is checked afterwards so every produced clone remains available for rollback.
                instances = await InstantiateAsync(template, new InstantiateParameters { parent = this.panel.transform });
                if (instances == null || instances.Length is 0) throw new OperationCanceledException(linked.Token);
                if (linked.IsCancellationRequested || stopped) {
                    throw new OperationCanceledException(linked.Token);
                }
                RequireActivePanel(this.panel);
                panel = instances[0];
                panel.Attach(this);
                livePanels.Add(panel);
                // Activate once so Unity invokes OnDestroy even if this instance is never opened.
                panel.gameObject.SetActive(true);
                if (panel == null || !panel.gameObject.activeInHierarchy) throw new InvalidOperationException("UI panel activation failed. Keep the Panel layer and all its ancestors active during CreateAsync.");
                panel.HideImmediate();
                linked.Token.ThrowIfCancellationRequested();
                if (stopped || panel == null || !livePanels.Contains(panel)) throw new OperationCanceledException(linked.Token);
                if (lease != null) {
                    instanceLeases.Add(panel, lease);
                    lease = null;
                }
                return panel;
            } catch (Exception ex) {
                var errors = new UIErrors();
                errors.Add(ex);
                try { if (panel != null) panel.Dispose(); }
                catch (Exception cleanupError) { errors.Add(cleanupError); }
                if (instances != null) foreach (var clone in instances) {
                    try { if (clone != null) Destroy(clone.gameObject); }
                    catch (Exception cleanupError) { errors.Add(cleanupError); }
                }
                try { lease?.Dispose(); }
                catch (Exception releaseError) { errors.Add(releaseError); }
                errors.ThrowIfAny();
                throw;
            }

            static void RequireActivePanel(Canvas panel) {
                if (panel == null || !panel.gameObject.activeInHierarchy)
                    throw new InvalidOperationException("Cannot create a UI panel while the Panel layer or an ancestor is inactive or missing. Keep the UI root hierarchy active in Project Settings > RiseOn > UI.");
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
            try {
                if (instanceLeases.Remove(panel, out var lease)) lease.Dispose();
            } catch (Exception ex) { errors.Add(ex); }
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
            if (raycastBlocker != null) raycastBlocker.raycastTarget = IsInputBlocked;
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
            try { Catalog?.Dispose(); }
            catch (Exception ex) { errors.Add(ex); }
            inputBlocks.Clear();
            if (raycastBlocker != null) raycastBlocker.raycastTarget = false;
            InputBlockedChanged = null;
            if (instance == this) instance = null;
            errors.ThrowIfAny();
        }
    }
}