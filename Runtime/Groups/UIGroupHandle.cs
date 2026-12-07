using System;

namespace RiseOn.UI {
    /// <summary>A copyable preload lease; disposing any copy releases that handle only once.</summary>
    public readonly struct UIGroupHandle : IDisposable {
        private readonly UIResources resources;
        private readonly long id;

        internal UIGroupHandle(UIResources resources, long id) {
            this.resources = resources;
            this.id = id;
        }

        public void Dispose() {
            resources?.ReleaseGroup(id);
        }
    }
}