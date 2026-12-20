using System.Linq;
using NUnit.Framework;
using RiseOn.UI.Editor;
using UnityEditor;

namespace RiseOn.UI.Editor.Tests {
    public sealed class UIPlatformRulesTests {
        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase(false)]
        [TestCase(true)]
        public void AndroidSafeAreaIssueReflectsPlayerSettingWithoutChangingIt(bool enabled) {
            var previous = PlayerSettings.Android.renderOutsideSafeArea;
            try {
                PlayerSettings.Android.renderOutsideSafeArea = enabled;
                var issues = UIPlatformRules.Issues().ToArray();
                Assert.That(issues.Length, Is.EqualTo(enabled ? 0 : 1));
                if (!enabled) {
                    Assert.That(issues[0].Target, Is.EqualTo(BuildTarget.Android));
                    Assert.That(issues[0].Blocking, Is.False);
                    Assert.That(issues[0].Message, Does.Contain("Render outside safe area"));
                    Assert.That(issues[0].FixLabel, Is.EqualTo("Open Player settings"));
                }
                Assert.That(PlayerSettings.Android.renderOutsideSafeArea, Is.EqualTo(enabled));
            } finally { PlayerSettings.Android.renderOutsideSafeArea = previous; }
        }
    }
}