using UnityEngine;

namespace RiseOn.UI {
    /// <summary>A package-owned HUD that reads game state directly and lives below panels.</summary>
    public abstract class Hud : UIElement {
        public bool IsCovered { get; private set; }

        internal void SetCovered(bool covered) {
            if (IsCovered == covered) return;
            IsCovered = covered;
            OnCoveredChanged(covered);
        }

        internal void DispatchBack() {
            OnBack();
        }

        protected virtual void OnCoveredChanged(bool covered) { }
        protected virtual void OnBack() { }
    }

    public enum HudSwitch { Sequential, Simultaneous, Instant }
}