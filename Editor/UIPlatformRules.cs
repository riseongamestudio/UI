using System.Collections.Generic;
using RiseOn.Core.Editor;
using UnityEditor;

namespace RiseOn.UI.Editor {
    internal static class UIPlatformRules {
        internal static IEnumerable<SettingsIssue> Issues() {
            if (!PlayerSettings.Android.renderOutsideSafeArea)
                yield return new SettingsIssue(BuildTarget.Android, false,
                    "Android Render outside safe area is disabled. Enable it so backgrounds fill the screen and SafeArea can inset interactive content.",
                    "Open Player settings", () => SettingsService.OpenProjectSettings("Project/Player"));
        }
    }
}