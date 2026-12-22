using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using System.Threading;
using Cysharp.Threading.Tasks;
using RiseOn.Core;
using RiseOn.Scene;
using UnityEngine;

namespace RiseOn.UI.Scene {
    /// <summary>Owns UI acquisitions by operation until an exact destination scene accepts them.</summary>
    internal static class UISceneModule {
        private sealed class Operation {
            internal InputBlock input;
            internal readonly CancellationTokenSource lifetime = new();
            internal readonly List<UIGroupHandle> groups = new();
        }

        private static IDisposable registration;
        private static readonly Dictionary<long, Operation> operations = new();
        private static readonly Dictionary<ulong, List<UIGroupHandle>> scenes = new();

        internal static object Registration => registration;

        internal static KeyValuePair<long, UIGroupHandle[]>[] SnapshotPending() {
            var snapshot = new KeyValuePair<long, UIGroupHandle[]>[operations.Count];
            var index = 0;
            foreach (var row in operations) snapshot[index++] = new KeyValuePair<long, UIGroupHandle[]>(row.Key, row.Value.groups.ToArray());
            return snapshot;
        }

        internal static KeyValuePair<ulong, UIGroupHandle[]>[] SnapshotScenes() {
            var snapshot = new KeyValuePair<ulong, UIGroupHandle[]>[scenes.Count];
            var index = 0;
            foreach (var row in scenes) snapshot[index++] = new KeyValuePair<ulong, UIGroupHandle[]>(row.Key, row.Value.ToArray());
            return snapshot;
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset() {
            var errors = new List<Exception>();
            var previous = registration;
            registration = null;
            try { previous?.Dispose(); }
            catch (Exception error) { errors.Add(error); }
            var pending = new List<Operation>(operations.Values);
            var loaded = new List<List<UIGroupHandle>>(scenes.Values);
            operations.Clear();
            scenes.Clear();
            foreach (var operation in pending) {
                try { operation.lifetime.Cancel(); }
                catch (Exception error) { errors.Add(error); }
                Release(operation.groups, errors);
                try { operation.input.Dispose(); }
                catch (Exception error) { errors.Add(error); }
                operation.lifetime.Dispose();
            }
            foreach (var groups in loaded) Release(groups, errors);
            Throw(errors);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterAssembliesLoaded)]
        private static void Register() {
            registration ??= SceneSdk.Register(new SceneHooks {
                TransitionStarted = Started,
                PrepareDestination = Prepare,
                Covered = Covered,
                SourceUnloaded = Unloaded,
                TransitionEnded = Ended
            });
        }

        private static void Started(SceneContext context) {
            if (UISdk.SceneGroups.Count is 0) return;
            var operation = new Operation();
            operations.Add(context.OperationId, operation);
            operation.input = UISdk.BlockInput();
        }

        internal static async UniTask Prepare(SceneContext context, CancellationToken token, IProgress<float> progress) {
            if (!operations.TryGetValue(context.OperationId, out var operation)) return;
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, operation.lifetime.Token);
            var acquired = new List<UIGroupHandle>();
            try {
                linked.Token.ThrowIfCancellationRequested();
                progress.Report(0);
                if (UISdk.SceneGroups.TryGetValue(context.Target.Guid, out var groups)) {
                    for (var i = 0; i < groups.Count; i++) {
                        acquired.Add(await UISdk.LoadGroupAsync(groups[i], linked.Token));
                        linked.Token.ThrowIfCancellationRequested();
                        progress.Report((i + 1f) / groups.Count);
                    }
                }
                linked.Token.ThrowIfCancellationRequested();
                progress.Report(1);
                operation.groups.AddRange(acquired);
            } catch (Exception error) {
                var errors = new List<Exception> { error };
                Release(acquired, errors);
                Throw(errors);
                throw;
            }
        }

        private static void Covered(SceneContext context) {
            if (operations.ContainsKey(context.OperationId)) UISdk.CloseAll(instant: true);
        }

        internal static void Unloaded(SceneContext context, SceneHandle source) {
            if (!scenes.Remove(source.Value, out var groups)) return;
            var errors = new List<Exception>();
            Release(groups, errors);
            Throw(errors);
        }

        private static void Ended(SceneContext context, Result<SceneHandle, SceneCode> result) {
            if (!operations.Remove(context.OperationId, out var operation)) return;
            var errors = new List<Exception>();
            try {
                // Failure can leave an activated destination loaded. The result does not name it.
                var target = context.TargetHandle;
                if (context.Operation is not SceneOperation.Unload && target.IsLoaded) {
                    if (!scenes.TryGetValue(target.Value, out var groups)) scenes.Add(target.Value, groups = new List<UIGroupHandle>());
                    groups.AddRange(operation.groups);
                    operation.groups.Clear();
                }
            } catch (Exception error) { errors.Add(error); }
            finally {
                Release(operation.groups, errors);
                operation.lifetime.Dispose();
                try { operation.input.Dispose(); }
                catch (Exception error) { errors.Add(error); }
            }
            Throw(errors);
            if (result.Code is SceneCode.Succeeded && context.Operation is not SceneOperation.Unload && context.TargetHandle.IsLoaded) {
                foreach (var row in UIRoot.Current.ScenePreloads) {
                    if (row.sceneGuid != context.Target.Guid || row.hud.Type is not { } type) continue;
                    UIRoot.Current.ShowHud(type, HudSwitch.Sequential);
                    break;
                }
            }
        }

        private static void Release(List<UIGroupHandle> groups, List<Exception> errors) {
            var snapshot = groups.ToArray();
            groups.Clear();
            foreach (var group in snapshot) {
                try { group.Dispose(); }
                catch (Exception error) { errors.Add(error); }
            }
        }

        private static void Throw(List<Exception> errors) {
            if (errors.Count is 1) ExceptionDispatchInfo.Capture(errors[0]).Throw();
            if (errors.Count > 1) throw new AggregateException(errors);
        }
    }
}