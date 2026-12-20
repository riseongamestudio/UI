using UnityEngine;

namespace RiseOn.UI {
    /// <summary>Limits the editor picker to components in the owner hierarchy.</summary>
    internal sealed class PanelMemberAttribute : PropertyAttribute {
        internal bool RootFallback { get; }
        internal PanelMemberAttribute(bool rootFallback = true) { RootFallback = rootFallback; }
    }
}