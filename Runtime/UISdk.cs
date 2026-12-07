using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;

namespace RiseOn.UI {
    /// <summary>The entry point for creating panels, navigating, and blocking input.</summary>
    public static class UISdk {
        public static IPanel Top => UIRoot.Current.Top;
        public static bool IsInputBlocked => UIRoot.Current.IsInputBlocked;
        public static bool InstantTransitions {
            get => UIRoot.Current.InstantTransitions;
            set => UIRoot.Current.InstantTransitions = value;
        }

        public static event Action<bool> InputBlockedChanged {
            add => UIRoot.Current.InputBlockedChanged += value;
            remove => UIRoot.Current.InputBlockedChanged -= value;
        }

        /// <summary>
        /// Creates a hidden instance of the type registered in Project Settings > RiseOn > UI.<br/>
        /// The caller owns the instance and must call Dispose when it is no longer needed.<br/>
        /// Cancellation throws OperationCanceledException and cleans up any created instance.
        /// </summary>
        public static UniTask<TPanel> CreateAsync<TPanel>(CancellationToken ct = default) where TPanel : Component, IPanel {
            return UIRoot.Current.CreateAsync<TPanel>(ct);
        }

        /// <summary>Preloads a use case's elements until this handle is disposed; live panels keep their own references.</summary>
        public static UniTask<UIGroupHandle> LoadGroupAsync(UIGroup group, CancellationToken ct = default) {
            return UIRoot.Current.Catalog.LoadGroupAsync(group, ct);
        }

        public static UniTask BackAsync() {
            return UIRoot.Current.BackAsync();
        }

        public static bool IsOpen<TPanel>() where TPanel : IPanel {
            return UIRoot.Current.IsOpen<TPanel>();
        }

        /// <summary>Closes a snapshot from top to bottom, stopping before until; returns false if until is absent.</summary>
        public static bool CloseAll(IPanel until = null, bool instant = false) {
            return UIRoot.Current.CloseAll(until, instant);
        }

        public static InputBlock BlockInput() {
            return UIRoot.Current.BlockInput();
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