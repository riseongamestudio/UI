using System.Collections.Generic;

namespace RiseOn.UI {
    /// <summary>
    /// Provides the package's non-generic page view for its stack, covering, and prefab maps.<br/>
    /// Not intended for implementation outside the package.<br/>
    /// The user contract is <see cref="Panel{TResult}"/>, <see cref="Page"/>, and <see cref="Popup"/>.
    /// </summary>
    public interface IPage : IPanel {
        protected internal IReadOnlyCollection<IPanel> CoverTargets { get; }

        /// <summary>
        /// Adds a target and applies this page's cover at its current progress while its root is available.<br/>
        /// Calls after disposal or during root shutdown do nothing.
        /// </summary>
        protected internal void AddCoverTarget(IPanel target);

        /// <summary>
        /// Removes a target and releases this page's cover on it.
        /// </summary>
        protected internal void RemoveCoverTarget(IPanel target);
    }
}