using Sirenix.OdinInspector;

using System.Linq;

using System;

using System.Collections.Generic;

using System.Collections.ObjectModel;

using System.Threading;

using Cysharp.Threading.Tasks;

using RiseOn.Core.UI;

using RiseOn.Transition;

using UnityEngine;

using UnityEngine.InputSystem;

using UnityEngine.Pool;



namespace RiseOn.UI {

    /// <summary>The root of the UI: one Canvas per layer, held by reference so a game's root prefab can order, rename or add objects around them.<br/>

    /// The layers are listed from bottom to top, the order of their sorting orders in the package prefab.</summary>

    [HideMonoScript]

    internal sealed partial class UIRoot : MonoBehaviour {

        internal const string PrefabResourceName = "RiseOnUIRoot";

        private static UIRoot instance;



        [SerializeField, PanelMember(false)] internal Canvas floatTextLow;

        [SerializeField, PanelMember(false)] internal Canvas hud;

        [SerializeField, PanelMember(false)] internal Canvas panel;

        [SerializeField, PanelMember(false)] internal Canvas toast;

        [SerializeField, PanelMember(false)] internal Canvas busyIndicator;

        /// <summary>The raycast-blocking layer, with its own Canvas on the same GameObject; it takes clicks while input is blocked.</summary>

        [SerializeField, PanelMember(false)] internal RaycastBlocker raycastBlocker;

        [SerializeField, PanelMember(false)] internal Canvas floatTextHigh;



        private readonly Dictionary<Type, UIElement> prefabs = new();

        private readonly Dictionary<IPanel, UIAssetLease> instanceLeases = new();

        private readonly List<IPanel> livePanels = new();

        private readonly List<IPanel> openPanels = new();

        private readonly Dictionary<IPanel, IPage> coverers = new();

        private readonly HashSet<long> inputBlocks = new();
        private readonly List<IDisposable> visibilityRegistrations = new();

        private InputAction backAction;

        private Transform creationStaging;

        private long nextBlockId;

        private bool dispatchingBack;

        private bool publishingInput;

        private bool notifiedBlocked;

        private bool stopped;



        internal static UIRoot Available => instance != null && !instance.stopped ? instance : null;



        internal static void ListenForInput(Action<bool> listener, bool add) {

            if (instance == null) return;

            if (add) {

                if (!instance.stopped) instance.InputBlockedChanged += listener;

            } else instance.InputBlockedChanged -= listener;

        }



        internal static UIRoot Current {

            get {

                if (instance == null || instance.stopped) throw new InvalidOperationException("UISdk is unavailable before UIRoot initialization or after root destruction/application quit.");

                return instance;

            }

        }



        internal UIResources Catalog { get; private set; }

        internal FloatTextService FloatTexts { get; private set; }

        [SerializeField] internal SuppliedTransition<CanvasGroup> floatTextShow = new();

        [SerializeField] internal SuppliedTransition<CanvasGroup> floatTextHold = new();

        [SerializeField] internal SuppliedTransition<CanvasGroup> floatTextHide = new();



        internal IReadOnlyList<UISettings.ScenePreload> ScenePreloads => scenePreloads;

        private List<UISettings.ScenePreload> scenePreloads;

        private IReadOnlyDictionary<string, IReadOnlyList<UIGroup>> sceneGroups;

        internal IReadOnlyDictionary<string, IReadOnlyList<UIGroup>> SceneGroups {

            get {

                if (sceneGroups != null) return sceneGroups;

                var snapshot = new Dictionary<string, IReadOnlyList<UIGroup>>(StringComparer.Ordinal);

                foreach (var row in scenePreloads) {

                    if (row == null || row.groups == null || !Guid.TryParseExact(row.sceneGuid, "N", out _) || !snapshot.TryAdd(row.sceneGuid, row.groups.AsReadOnly()))

                        throw new InvalidOperationException("UI Scene rows require valid, unique scene GUIDs. Fix Project Settings > RiseOn > UI.");

                }

                return sceneGroups = new ReadOnlyDictionary<string, IReadOnlyList<UIGroup>>(snapshot);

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

                try { previous.Shutdown(); } finally { Destroy(previous.gameObject); }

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

            if (!ui.enabled) yield return "The UIRoot component must be enabled to update timed UI requests.";

            if (ui.floatTextShow == null) yield return "UIRoot.floatTextShow is not set.";

            if (ui.floatTextHold == null) yield return "UIRoot.floatTextHold is not set.";

            if (ui.floatTextHide == null) yield return "UIRoot.floatTextHide is not set.";

            if (ui.toast != null) {

                var layer = ui.toast.GetComponent<ToastLayer>();

                if (layer == null) yield return "UIRoot.toast needs a ToastLayer component.";

                else foreach (var problem in layer.Problems()) yield return problem;

            }

            if (ui.busyIndicator != null) {

                var layer = ui.busyIndicator.GetComponent<BusyIndicatorLayer>();

                if (layer == null) yield return "UIRoot.busyIndicator needs a BusyIndicatorLayer component.";

                else foreach (var problem in layer.Problems()) yield return problem;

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

            var prefab = settings.customRootView;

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

                root.RegisterVisibilityLayers();
                root.Catalog = new UIResources(settings);

                InitializeNotifications(root);

                root.FloatTexts = new FloatTextService(root, settings);

                root.scenePreloads = new List<UISettings.ScenePreload>();

                foreach (var row in settings.scenePreloads) {

                    root.scenePreloads.Add(row == null ? null : new UISettings.ScenePreload { sceneGuid = row.sceneGuid, hud = row.hud, groups = row.groups == null ? null : new List<UIGroup>(row.groups) });

                }

                foreach (var element in settings.testPrefabs) {

                    if (element == null) continue;

                    if (element is not (IPanel or Hud or Widget or Toast or BusyIndicator)) {

                        Debug.LogError($"UISettings element {element.GetType().FullName} is not a panel, Hud, Widget, Toast, or BusyIndicator.", settings);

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



            static void InitializeNotifications(UIRoot @this) {

                var toastLayer = @this.toast.GetComponent<ToastLayer>();

                var indicatorLayer = @this.busyIndicator.GetComponent<BusyIndicatorLayer>();

                if (toastLayer == null || indicatorLayer == null)

                    throw new InvalidOperationException("The Toast and BusyIndicator root layers need their layer components.");

                @this.Toasts = new ToastManager(@this, toastLayer);

                @this.BusyIndicators = new BusyIndicatorManager(@this, indicatorLayer);

            }

        }



        private void RegisterVisibilityLayers() {
            visibilityRegistrations.Add(RegisterVisibilityLayer(nameof(floatTextLow), floatTextLow));
            visibilityRegistrations.Add(RegisterVisibilityLayer(nameof(hud), hud));
            visibilityRegistrations.Add(RegisterVisibilityLayer(nameof(panel), panel));
            visibilityRegistrations.Add(RegisterVisibilityLayer(nameof(toast), toast));
            visibilityRegistrations.Add(RegisterVisibilityLayer(nameof(busyIndicator), busyIndicator));
            visibilityRegistrations.Add(RegisterVisibilityLayer(nameof(floatTextHigh), floatTextHigh));
            visibilityRegistrations.Add(RegisterVisibilityLayer(nameof(raycastBlocker), raycastBlocker == null ? null : raycastBlocker.GetComponent<Canvas>()));

            static IDisposable RegisterVisibilityLayer(string id, Canvas canvas) {
                if (canvas == null) return null;
                if (!canvas.TryGetComponent<CanvasGroup>(out var group)) group = canvas.gameObject.AddComponent<CanvasGroup>();
                return UIVisibilityPolicy.Register("RiseOn.UI." + id, group, UIVisibilityMode.HideAndInteractable);
            }
        }

        internal async UniTask<TPanel> CreateAsync<TPanel>(CancellationToken token) where TPanel : Component, IPanel {

            return (TPanel)await CreatePanelAsync(typeof(TPanel), token);

        }



        internal async UniTask<IPanel> CreatePanelAsync(Type type, CancellationToken token) {

            if (type is null || type.IsAbstract || !typeof(UIElement).IsAssignableFrom(type) || !typeof(IPanel).IsAssignableFrom(type))

                throw new ArgumentException("Choose a concrete UIElement implementing IPanel.", nameof(type));

            token.ThrowIfCancellationRequested();

            RequireActivePanel(this.panel);

            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, destroyCancellationToken);

            UIAssetLease lease = null;

            IPanel panel = null;

            UIElement[] instances = null;

            try {

                if (!prefabs.TryGetValue(type, out var prefab)) {

                    lease = await Catalog.LoadElementAsync(type, linked.Token);

                    prefab = lease.Prefab.GetComponent<UIElement>();

                }

                if (prefab == null || prefab.GetType() != type || prefab is not IPanel) throw new InvalidOperationException($"The registered prefab for {type.FullName} has a different panel type. Fix Project Settings > RiseOn > UI.");

                RequireActivePanel(this.panel);

                // Always observe the native operation through completion before releasing its template lease.

                // Cancellation is checked afterwards so every produced clone remains available for rollback.

                instances = await InstantiateAsync(prefab, new InstantiateParameters { parent = CreationStaging() });

                if (instances == null || instances.Length is 0 || linked.IsCancellationRequested || stopped)

                    throw new OperationCanceledException(linked.Token);

                RequireActivePanel(this.panel);

                var clone = instances[0];

                clone.gameObject.SetActive(false);

                clone.transform.SetParent(this.panel.transform, false);

                panel = (IPanel)clone;

                panel.Attach(this);

                livePanels.Add(panel);

                // Activate once so Unity invokes OnDestroy even if this instance is never opened.

                clone.gameObject.SetActive(true);

                if (clone == null || !clone.gameObject.activeInHierarchy) throw new InvalidOperationException("UI panel activation failed. Keep the Panel layer and all its ancestors active during CreateAsync.");

                panel.HideImmediate();

                linked.Token.ThrowIfCancellationRequested();

                if (stopped || (Component)panel == null || !livePanels.Contains(panel)) throw new OperationCanceledException(linked.Token);

                if (lease != null) {

                    instanceLeases.Add(panel, lease);

                    lease = null;

                }

                await PrepareWidgetsAsync((UIElement)panel, linked.Token);

                linked.Token.ThrowIfCancellationRequested();

                if (stopped || (Component)panel == null || !livePanels.Contains(panel)) throw new OperationCanceledException(linked.Token);

                return panel;

            } catch (Exception ex) {

                var errors = new UIErrors();

                errors.Add(ex);

                try { if ((Component)panel != null) panel.Dispose(); } catch (Exception cleanupError) { errors.Add(cleanupError); }

                if (instances != null) foreach (var clone in instances) {

                        try { if (clone != null) Destroy(clone.gameObject); } catch (Exception cleanupError) { errors.Add(cleanupError); }

                    }

                try { lease?.Dispose(); } catch (Exception releaseError) { errors.Add(releaseError); }

                errors.ThrowIfAny();

                throw;

            }



            static void RequireActivePanel(Canvas panel) {

                if (panel == null || !panel.gameObject.activeInHierarchy)

                    throw new InvalidOperationException("Cannot create a UI panel while the Panel layer or an ancestor is inactive or missing. Keep the UI root hierarchy active in Project Settings > RiseOn > UI.");

            }

        }



        private Transform CreationStaging() {

            if (creationStaging != null) return creationStaging;

            // Native integration of an active prefab under a live Canvas can run Awake before the await resumes.

            var staging = new GameObject("UI creation staging", typeof(RectTransform));

            staging.SetActive(false);

            creationStaging = staging.transform;

            creationStaging.SetParent(transform, false);

            return creationStaging;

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

            RefreshWidgets();

            if (panel is not IPage page) return;

            var errors = new UIErrors();

            using (ListPool<IPanel>.Get(out var targets)) {

                targets.AddRange(page.CoverTargets);

                foreach (var target in targets) {

                    try { page.RemoveCoverTarget(target); } catch (Exception ex) { errors.Add(ex); }

                }

            }

            errors.ThrowIfAny();

        }



        internal void RemoveCoverTargets(IPanel panel) {

            var errors = new UIErrors();

            foreach (var live in livePanels) {

                try { (live as IPage)?.RemoveCoverTarget(panel); } catch (Exception ex) { errors.Add(ex); }

            }

            try { ReleaseCover(panel); } catch (Exception ex) { errors.Add(ex); }

            errors.ThrowIfAny();

        }



        internal void Remove(IPanel panel) {

            if (!livePanels.Remove(panel)) return;

            openPanels.Remove(panel);

            var errors = new UIErrors();

            try { RemoveCoverTargets(panel); } catch (Exception ex) { errors.Add(ex); }

            try { RecomputeCovering(); } catch (Exception ex) { errors.Add(ex); }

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

                    try { entry.Panel.Close(instant); } catch (Exception ex) { errors.Add(ex); }

                }

            }

            errors.ThrowIfAny();

            return true;

        }



        internal InputBlock BlockInput() {

            var id = ++nextBlockId;

            inputBlocks.Add(id);

            var errors = new UIErrors();

            try { PublishInputBlocked(); } catch (Exception ex) {

                errors.Add(ex);

                // Roll back only the unreturned lease, then notify listeners of the resulting state.

                inputBlocks.Remove(id);

                try { PublishInputBlocked(); } catch (Exception rollbackError) { errors.Add(rollbackError); }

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

                        try { listener(notifiedBlocked); } catch (Exception ex) { errors.Add(ex); }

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

                if (currentHud != null && ((IUIElement)currentHud).State is UIElementState.Shown) {

                    dispatchingBack = true;

                    try { currentHud.DispatchBack(); } finally { dispatchingBack = false; }

                }

                return;

            }

            if (!openPanels.Contains(panel) || panel.State is UIElementState.Showing or UIElementState.Hiding) return;

            dispatchingBack = true;

            try {

                await panel.BackAsync(openPanels.Count is 1 && Top == panel);

            } finally {

                dispatchingBack = false;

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

                    try { pageAbove.AddCoverTarget(panel); } catch (Exception ex) { errors.Add(ex); }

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

                        try { page.RemoveCoverTarget(target); } catch (Exception ex) { errors.Add(ex); }

                    }

                }

            }

            try {

                var covered = openPanels.Exists(panel => panel is IPage);

                currentHud?.SetCovered(covered);

                RefreshWidgets();

            } catch (Exception ex) { errors.Add(ex); }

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

            try { backAction?.Dispose(); } catch (Exception ex) { errors.Add(ex); }

            backAction = null;

            try { ShutdownNotifications(this); } catch (Exception ex) { errors.Add(ex); }

            try { FloatTexts?.Shutdown(); } catch (Exception ex) { errors.Add(ex); }

            using (ListPool<IPanel>.Get(out var snapshot)) {

                snapshot.AddRange(livePanels);

                foreach (var panel in snapshot) {

                    try { panel.Dispose(); } catch (Exception ex) { errors.Add(ex); }

                }

            }

            try { ShutdownOwnedElements(this); } catch (Exception ex) { errors.Add(ex); }

            try { Catalog?.Dispose(); } catch (Exception ex) { errors.Add(ex); }

            inputBlocks.Clear();
            foreach (var registration in visibilityRegistrations) {
                try { registration?.Dispose(); } catch (Exception ex) { errors.Add(ex); }
            }
            visibilityRegistrations.Clear();

            if (raycastBlocker != null) raycastBlocker.raycastTarget = false;

            InputBlockedChanged = null;

            if (instance == this) instance = null;

            errors.ThrowIfAny();



            static void ShutdownOwnedElements(UIRoot @this) {

                var pending = @this.pendingHud;

                @this.pendingHud = null;

                if (pending is not null) {

                    CompleteSuperseded(pending.session);

                    pending.cancellation.Dispose();

                }

                var active = @this.activeHud;

                if (active is not null) {

                    CompleteSuperseded(active.session);

                    if (active == @this.activeHud) active.cancellation.Cancel();

                }

                if (@this.hudSession is not null) CompleteSuperseded(@this.hudSession);

                var errors = new UIErrors();

                foreach (var element in @this.ownedElements.Keys.ToArray()) {

                    try { @this.DestroyOwned(element); } catch (Exception ex) { errors.Add(ex); }

                }

                @this.widgets.Clear();

                @this.widgetOwners.Clear();

                errors.ThrowIfAny();

            }



            static void ShutdownNotifications(UIRoot @this) {

                var errors = new UIErrors();

                var snapshot = new List<UIElement>(@this.notifications);

                foreach (var element in snapshot) {

                    try { if (element != null) ((IDisposable)element).Dispose(); } catch (Exception ex) { errors.Add(ex); }

                }

                @this.notifications.Clear();

                errors.ThrowIfAny();

            }

        }

    }

}