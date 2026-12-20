using RiseOn.Debug;
using RiseOn.Core.UI;
using UnityEngine;

namespace RiseOn.UI {
    /// <summary>Optional bridge; core UI has no Debug dependency.</summary>
    internal static class UIDebugVisibility {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Initialize() {
            DebugToolsSdk.VisibilityChangedEvent -= Changed;
            DebugToolsSdk.VisibilityChangedEvent += Changed;
            UIVisibilityPolicy.SetHidden(DebugToolsSdk.IsUiHidden);
        }
        private static void Changed(bool visible) { UIVisibilityPolicy.SetHidden(!visible); }
    }
}