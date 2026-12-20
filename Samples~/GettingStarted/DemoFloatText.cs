using Sirenix.OdinInspector;
using UnityEngine;

namespace RiseOn.UI.Samples {
    [CreateAssetMenu(menuName = "RiseOn/UI Sample/FloatText Style")]
    [HideMonoScript]
    public sealed class DemoFloatText : ScriptableObject {
        public FloatTextStyle Style = new() { fontSize = 44, color = Color.white };
    }
}