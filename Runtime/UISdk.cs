using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using RiseOn.Core.UI;
using UnityEngine;

namespace RiseOn.UI {
    /// <summary>The entry point for creating panels, navigating, and blocking input.</summary>
    public static class UISdk {
        /// <summary>Creates a hidden, caller-owned Toast from the Elements catalog.</summary>
        public static UniTask<TToast> CreateToastAsync<TToast>(CancellationToken token = default) where TToast : Toast {
            return UIRoot.Current.CreateNotificationAsync<TToast>(token);
        }

        /// <summary>Creates a hidden, caller-owned BusyIndicator from the Elements catalog.</summary>
        public static UniTask<TBusyIndicator> CreateBusyIndicatorAsync<TBusyIndicator>(CancellationToken token = default) where TBusyIndicator : BusyIndicator {
            return UIRoot.Current.CreateNotificationAsync<TBusyIndicator>(token);
        }

        public static FloatTextHandle ShowFloatText(string text, FloatTextPosition position, FloatTextStyle style,
            FloatTextLayer layer = FloatTextLayer.Low, FloatTextGroup? group = null, UnityEngine.Object owner = null) {
            return UIRoot.Current.FloatTexts.Show(text, position, style, layer, group, owner);
        }

        /// <summary>Shows synchronized lines as one queue/replacement/cancellation unit, fitted together inside the screen safe area.
        /// Each line owns its presentation lease from block activation until completion; delayed lines stay invisible until their delay.</summary>
        public static FloatTextHandle ShowFloatTextBlock(IReadOnlyList<FloatTextLine> lines, FloatTextPosition position, FloatTextStyle style,
            FloatTextLayer layer = FloatTextLayer.Low, FloatTextGroup? group = null, UnityEngine.Object owner = null) {
            return UIRoot.Current.FloatTexts.ShowBlock(lines, position, style, layer, group, owner);
        }

        /// <summary>Ensure at least count idle labels are available on this layer.</summary>
        public static void PrewarmFloatTexts(int count, FloatTextLayer layer = FloatTextLayer.Low) {
            UIRoot.Current.FloatTexts.Prewarm(count, layer);
        }

        public static void ClearFloatTexts(FloatTextLayer? layer = null, bool instant = false) {
            UIRoot.Available?.FloatTexts?.Clear(layer, instant);
        }

        public static IPanel Top => UIRoot.Current.Top;
        public static bool IsInputBlocked => UIRoot.Current.IsInputBlocked;
        /// <summary>True while Debug has requested that registered UI surfaces be hidden.</summary>
        public static bool IsDebugUiHidden => UIVisibilityPolicy.IsHidden;

        /// <summary>Registers a game-owned CanvasGroup. By default Debug hides its visuals and preserves its existing interaction rules.</summary>
        public static IDisposable RegisterVisibilityTarget(string id, CanvasGroup target, UIVisibilityMode defaultMode = UIVisibilityMode.HideAndInteractable) {
            return UIVisibilityPolicy.Register(id, target, defaultMode);
        }

        /// <summary>Changes a registered game UI surface without changing other surfaces.</summary>
        public static void SetVisibilityMode(string id, UIVisibilityMode mode) {
            UIVisibilityPolicy.SetMode(id, mode);
        }
        /// <summary>The configured scene GUIDs and their preload groups, frozen when the UI root initializes.<br/>
        /// An empty map leaves the optional Scene module inactive.</summary>
        internal static IReadOnlyDictionary<string, IReadOnlyList<UIGroup>> SceneGroups => UIRoot.Current.SceneGroups;
        public static bool InstantTransitions {
            get => UIRoot.Current.InstantTransitions;
            set => UIRoot.Current.InstantTransitions = value;
        }

        public static event Action<bool> InputBlockedChanged {
            add => UIRoot.ListenForInput(value, true);
            remove => UIRoot.ListenForInput(value, false);
        }

        /// <summary>
        /// Creates a hidden instance of the type registered in Project Settings > RiseOn > UI.<br/>
        /// The caller owns the instance and must call Dispose when it is no longer needed.<br/>
        /// Cancellation throws OperationCanceledException and cleans up any created instance.
        /// </summary>
        public static UniTask<TPanel> CreateAsync<TPanel>(CancellationToken token = default) where TPanel : Component, IPanel {
            return UIRoot.Current.CreateAsync<TPanel>(token);
        }

        /// <summary>Preloads a use case's elements until this handle is disposed; live panels keep their own references.</summary>
        public static UniTask<UIGroupHandle> LoadGroupAsync(UIGroup group, CancellationToken token = default) {
            return UIRoot.Current.Catalog.LoadGroupAsync(group, token);
        }

        /// <summary>Shows the package-owned HUD; repeated requests for the current type share its session.<br/>
        /// While switching, only the latest pending request survives: superseded sessions complete Shown and Hidden with false.<br/>
        /// Loading failures fault Shown and complete Hidden with false, leaving the previous HUD unchanged.</summary>
        public static UISession ShowHud<THud>(HudSwitch mode = HudSwitch.Sequential) where THud : Hud {
            return UIRoot.Current.ShowHud(typeof(THud), mode);
        }

        /// <summary>Hides the HUD and retains its instance for the next request of that type.</summary>
        public static void HideHud(bool instant = false) {
            UIRoot.Available?.HideHud(instant);
        }

        public static UniTask BackAsync() {
            return UIRoot.Current.BackAsync();
        }

        public static bool IsOpen<TPanel>() where TPanel : IPanel {
            return UIRoot.Current.IsOpen<TPanel>();
        }

        /// <summary>Closes a snapshot from top to bottom, stopping before until; returns false if until is absent.</summary>
        public static bool CloseAll(IPanel until = null, bool instant = false) {
            return UIRoot.Available?.CloseAll(until, instant) ?? false;
        }

        public static InputBlock BlockInput() {
            return UIRoot.Current.BlockInput();
        }

        /// <summary>Closes the current and waiting toasts; input blocking does not delay clearing.</summary>
        public static void ClearToasts(bool instant = false) {
            UIRoot.Available?.Toasts?.Clear(instant);
        }
    }

    /// <summary>A copyable input lease; disposing any copy releases that lease only once.</summary>
    public readonly struct InputBlock : IDisposable {
        private readonly UIRoot root;
        private readonly long id;

        internal InputBlock(UIRoot root, long id) {
            this.root = root;
            this.id = id;
        }

        public void Dispose() {
            if (root != null) root.ReleaseInput(id);
        }
    }
}