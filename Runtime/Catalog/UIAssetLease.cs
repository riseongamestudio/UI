using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

namespace RiseOn.UI {
    /// <summary>Owns one LoadAssetAsync reference, including while the operation is pending.</summary>
    internal sealed class UIAssetLease : IDisposable {
        private AsyncOperationHandle<GameObject> handle;
        private bool released;

        internal GameObject Prefab => handle.Result;
        internal bool IsReleased => released;
        internal bool IsHandleValid => handle.IsValid();
        internal bool IsRetained => !released && handle.IsValid() && handle.IsDone && handle.Status is AsyncOperationStatus.Succeeded && handle.Result != null;

        internal static async UniTask<UIAssetLease> LoadAsync(string guid, string typeName, string assemblyName, CancellationToken token) {
            token.ThrowIfCancellationRequested();
            var lease = new UIAssetLease { handle = Addressables.LoadAssetAsync<GameObject>(guid) };
            try {
                await UniTask.WaitUntil(() => lease.handle.IsDone, cancellationToken: token);
                token.ThrowIfCancellationRequested();
                if (lease.handle.Status is not AsyncOperationStatus.Succeeded || lease.Prefab == null)
                    throw new InvalidOperationException($"RiseOn.UI could not load element {guid}. Check Project Settings > RiseOn > UI.", lease.handle.OperationException);
                UIElement panel = null;
                var count = 0;
                foreach (var child in lease.Prefab.GetComponentsInChildren<Transform>(true)) {
                    foreach (var component in child.GetComponents<Component>()) {
                        if (component == null) throw InvalidPrefab(guid, typeName, "missing script");
                        if (component is UIElement element) { count++; panel = element; }
                    }
                }
                if (count is not 1 || panel == null || panel.gameObject != lease.Prefab || panel is not (IPanel or Hud or Widget or Toast or BusyIndicator)) throw InvalidPrefab(guid, typeName, "requires exactly one panel, Hud, Widget, Toast, or BusyIndicator on the prefab root");
                var type = panel.GetType();
                if (type.FullName != typeName || type.Assembly.GetName().Name != assemblyName) throw InvalidPrefab(guid, typeName, $"found {type.FullName} ({type.Assembly.GetName().Name})");
                return lease;
            } catch (Exception ex) {
                var errors = new UIErrors();
                errors.Add(ex);
                try { lease.Dispose(); }
                catch (Exception cleanupError) { errors.Add(cleanupError); }
                errors.ThrowIfAny();
                throw;
            }

            static InvalidOperationException InvalidPrefab(string guid, string typeName, string reason) {
                return new InvalidOperationException($"Invalid UI prefab {guid} for {typeName}: {reason}. Fix Project Settings > RiseOn > UI.");
            }
        }

        public void Dispose() {
            if (released) return;
            released = true;
            if (handle.IsValid()) Addressables.Release(handle);
        }
    }
}