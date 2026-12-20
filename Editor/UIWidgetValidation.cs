using System.Collections.Generic;
using System.Linq;
using RiseOn.Core.Editor;
using UnityEditor;

namespace RiseOn.UI.Editor {
    internal static class UIWidgetValidation {
        internal static IEnumerable<SettingsIssue> Issues(UISettings settings, UIElement host) {
            if (host is not (IPanel or Hud)) yield break;
            foreach (var identity in host.widgets.Distinct()) {
                var type = identity.Type;
                if (type is not null && !type.IsAbstract && settings.catalog.Any(entry =>
                    UICatalogEditor.Panel(entry.guid) is Widget widget && widget.GetType() == type)) continue;
                yield return new SettingsIssue(BuildTarget.NoTarget, false,
                    $"{host.GetType().Name} declares a missing, null, or unregistered widget ({identity}). Register its prefab in Elements or remove the declaration.",
                    "Open Prefab", () => { if (host != null) AssetDatabase.OpenAsset(host.gameObject); });
            }
        }
    }
}