using System;
using System.Collections.Generic;
using System.Threading;
using Cysharp.Threading.Tasks;
using UnityEngine.Pool;

namespace RiseOn.UI {
    /// <summary>Catalog snapshots and preload leases, independent of panel and session lifetimes.</summary>
    internal sealed class UIResources : IDisposable {
        private readonly Dictionary<(string Type, string Assembly), string> catalog = new();
        private readonly Dictionary<string, (string Type, string Assembly)> elements = new();
        private readonly Dictionary<int, string[]> groups = new();
        private readonly Dictionary<long, List<UIAssetLease>> groupLeases = new();
        private readonly CancellationTokenSource lifetime;
        private long nextId;
        private bool stopped;


        internal bool IsDisposed => stopped;

        internal KeyValuePair<long, UIAssetLease[]>[] SnapshotGroups() {
            var snapshot = new KeyValuePair<long, UIAssetLease[]>[groupLeases.Count];
            var index = 0;
            foreach (var row in groupLeases) snapshot[index++] = new KeyValuePair<long, UIAssetLease[]>(row.Key, row.Value.ToArray());
            return snapshot;
        }

        internal bool Contains(Type type) {
            return catalog.ContainsKey((type.FullName, type.Assembly.GetName().Name));
        }

        internal UIResources(UISettings settings) {
            foreach (var entry in settings.catalog) {
                if (string.IsNullOrEmpty(entry.guid) || string.IsNullOrEmpty(entry.typeName) || string.IsNullOrEmpty(entry.assemblyName) || !elements.TryAdd(entry.guid, (entry.typeName, entry.assemblyName)))
                    throw new InvalidOperationException("UISettings contains a missing or duplicate prefab/type identity. Fix Project Settings > RiseOn > UI.");
                if (!catalog.TryAdd((entry.typeName, entry.assemblyName), entry.guid))
                    throw new InvalidOperationException($"UISettings registers {entry.typeName} more than once. Fix Project Settings > RiseOn > UI.");
            }
            foreach (var group in settings.groups) {
                if (group.number <= 0) throw new InvalidOperationException($"UI group {group.name} requires a positive persistent number. Fix Project Settings > RiseOn > UI.");
                var unique = new HashSet<string>(group.elementGuids);
                foreach (var guid in unique) {
                    if (!catalog.ContainsValue(guid)) throw new InvalidOperationException($"UI group {group.name} refers to unregistered element {guid}. Fix Project Settings > RiseOn > UI.");
                }
                var guids = new string[unique.Count];
                unique.CopyTo(guids);
                if (!groups.TryAdd(group.number, guids)) throw new InvalidOperationException($"UI groups share number {group.number}. Fix Project Settings > RiseOn > UI.");
            }
            lifetime = new CancellationTokenSource();
        }

        internal async UniTask<UIAssetLease> LoadElementAsync(Type type, CancellationToken token) {
            if (stopped) throw new ObjectDisposedException(nameof(UIResources));
            if (!catalog.TryGetValue((type.FullName, type.Assembly.GetName().Name), out var guid))
                throw new InvalidOperationException($"No prefab registered for {type.FullName}. Register it in Project Settings > RiseOn > UI (Resources/{UISettings.ResourceName}).");
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
            return await UIAssetLease.LoadAsync(guid, elements[guid].Type, elements[guid].Assembly, linked.Token);
        }

        internal async UniTask<UIGroupHandle> LoadGroupAsync(UIGroup group, CancellationToken token) {
            token.ThrowIfCancellationRequested();
            if (stopped) throw new ObjectDisposedException(nameof(UIResources));
            if (!groups.TryGetValue((int)group, out var guids)) throw new InvalidOperationException($"UI group {group} ({(int)group}) is not registered. Check Project Settings > RiseOn > UI.");
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, lifetime.Token);
            var leases = new List<UIAssetLease>(guids.Length);
            try {
                foreach (var guid in guids) leases.Add(await UIAssetLease.LoadAsync(guid, elements[guid].Type, elements[guid].Assembly, linked.Token));
                linked.Token.ThrowIfCancellationRequested();
                var id = ++nextId;
                groupLeases.Add(id, leases);
                return new UIGroupHandle(this, id);
            } catch (Exception ex) {
                var errors = new UIErrors();
                errors.Add(ex);
                Release(leases, ref errors);
                errors.ThrowIfAny();
                throw;
            }
        }

        internal void ReleaseGroup(long id) {
            if (!groupLeases.Remove(id, out var leases)) return;
            var errors = new UIErrors();
            Release(leases, ref errors);
            errors.ThrowIfAny();
        }

        private static void Release(List<UIAssetLease> leases, ref UIErrors errors) {
            foreach (var lease in leases) {
                try { lease.Dispose(); }
                catch (Exception ex) { errors.Add(ex); }
            }
        }

        public void Dispose() {
            if (stopped) return;
            stopped = true;
            var errors = new UIErrors();
            try { lifetime.Cancel(); }
            catch (Exception ex) { errors.Add(ex); }
            finally {
                using (ListPool<List<UIAssetLease>>.Get(out var snapshot)) {
                    snapshot.AddRange(groupLeases.Values);
                    groupLeases.Clear();
                    foreach (var leases in snapshot) Release(leases, ref errors);
                }
                lifetime.Dispose();
            }
            errors.ThrowIfAny();
        }
    }
}