using System;
using System.Collections.Generic;
using RiseOn.Core.Editor;
using UnityEditor;

namespace RiseOn.UI.Editor {
    [InitializeOnLoad]
    internal static class UIIssueProviderRegistration {
        static UIIssueProviderRegistration() {
            Revision.RegisterContext("ui.authoring", UISetupAction.AuthoringState);
            var actions = new List<ICoreAction>();
            foreach (var id in new[] { UISetupAction.Create, UISetupAction.Save, UISetupAction.Resources })
                ProviderRegistry.Register<EmptyActionInput>(new UISetupAction(id), actions);
            ProviderRegistry.Register<UICatalogInput>(new UISetupAction(UISetupAction.PreviewCatalog), actions);
            ProviderRegistry.Register<UICatalogInput>(new UISetupAction(UISetupAction.ApplyCatalog), actions);
            ProviderRegistry.Register(new UIIssueProvider(), actions.ToArray());
        }
    }
    internal static class UIIssueIdentity {
        internal static SettingsIssue TagIf(SettingsIssue issue, bool enabled, string rule, string safe) => enabled ? Tag(issue, rule, safe) : issue;
        // Private messages are compared only within the current collection.
        // Distinct diagnostics within a validator family survive; identical repeats coalesce.
        internal static SettingsIssue Tag(SettingsIssue issue, string rule, string safe) =>
            issue.WithPrivateIdentity(rule, safe);
    }
    internal sealed class UIIssueProvider : IIssueProvider {
        public string Id => "ui";
        public string DisplayName => "RiseOn UI (settings; excludes HUD and group-use scan)";
        public IEnumerable<IssueDescriptor> Collect(IssueCollectContext context) => CollectSafely(() => UISettingsProvider.Issues(UISettingsProvider.Find(fresh: true), true));
        internal static IssueDescriptor[] CollectSafely(Func<IEnumerable<SettingsIssue>> collect) {
            try { return SettingsIssueProjection.DescribeAll("ui", collect()); }
            // Core exposes provider exceptions. Do not retain private messages or inner exceptions.
            catch { throw new InvalidOperationException("UI diagnostics could not be collected. Review UI settings in the Editor."); }
        }
    }
}