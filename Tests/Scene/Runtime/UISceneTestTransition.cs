using System;
using System.Collections.Generic;
using UnityEngine;
using System.Threading;
using System.Threading.Tasks;
using RiseOn.Scene;

namespace RiseOn.UI.Scene.Tests {
    public sealed class UISceneTestTransition : SceneTransition {
        internal static SceneTransitionKind kind;
        internal static Action<SceneContext> exit;
        internal static Func<SceneContext, Task> exitAsync;
        internal static Action<SceneContext> enter;
        internal static TaskCompletionSource<bool> gate;
        private bool covered;
        private static readonly HashSet<Canvas> ownedHosts = new();

        public override void Initialize(SceneContext context) {
            ownedHosts.Add(context.Host);
        }

        internal static void ReleaseFixtureHosts() {
            foreach (var host in ownedHosts) {
                if (host == null) continue;
                host.gameObject.SetActive(false);
                UnityEngine.Object.Destroy(host.gameObject);
            }
            ownedHosts.Clear();
        }

        public override SceneTransitionKind Kind => kind;
        public override bool IsCovered => covered;
        public override bool SupportsUnloadFirst => Kind is SceneTransitionKind.Cover;

        public override async Task CoverAsync(SceneContext context, CancellationToken token) {
            exit?.Invoke(context);
            if (exitAsync != null) await exitAsync(context);
            if (gate != null) await gate.Task;
            token.ThrowIfCancellationRequested();
            covered = true;
        }

        public override Task RevealAsync(SceneContext context, CancellationToken token) {
            enter?.Invoke(context);
            return Task.CompletedTask;
        }

        public override Task RestoreAsync(SceneContext context) { return Task.CompletedTask; }
    }
}