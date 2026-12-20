using Sirenix.OdinInspector;
using System;
using Cysharp.Threading.Tasks;
using RiseOn.Scene;
using UnityEngine;
using UnityEngine.EventSystems;

namespace RiseOn.UI.Samples.Scene {
    [HideMonoScript]
    public sealed class DemoSceneStep : MonoBehaviour {
        public UIDemo Demo;
        public SceneId Destination;

        private void Start() {
            DontDestroyOnLoad(gameObject);
            // The sample owns one persistent input root; the destination is a background-only scene.
            if (EventSystem.current != null) DontDestroyOnLoad(EventSystem.current.gameObject);
            ChangeAsync(this).Forget(Debug.LogException);

            static async UniTask ChangeAsync(DemoSceneStep @this) {
                await @this.Demo.Completion;
                var result = await SceneSdk.Load(@this.Destination);
                @this.Demo.Result.sceneChanged = result.Outcome is SceneOutcome.Succeeded;
                if (!@this.Demo.Result.sceneChanged) @this.Demo.Result.error = result.Outcome + ": " + result.Reason;
                @this.Demo.Result.passed &= @this.Demo.Result.sceneChanged;
                @this.Demo.SaveResult();
                if (!@this.Demo.Result.sceneChanged) throw new InvalidOperationException(@this.Demo.Result.error);
            }
        }
    }
}