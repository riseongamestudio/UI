using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using RiseOn.Core.Editor;
using UnityEditor;

namespace RiseOn.UI.Editor.Tests {
    public sealed class AiProviderTests {
        [TestCase(BuildTarget.NoTarget, true, IssueSeverity.Error, "all", "build")]
        [TestCase(BuildTarget.NoTarget, false, IssueSeverity.Warning, "all", "settings")]
        [TestCase(BuildTarget.Android, false, IssueSeverity.Warning, "Android", "build")]
        [TestCase(BuildTarget.iOS, true, IssueSeverity.Error, "iOS", "build")]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public void PolicyIsPreserved(BuildTarget target, bool blocking, IssueSeverity severity, string platform, string scope) {
            var issue = new SettingsIssue(target, blocking, "private");
            var descriptor = UIIssueProvider.CollectSafely(() => new[] { UIIssueIdentity.Tag(issue, "policy.test", "Review UI settings.") }).Single();
            Assert.That(descriptor.target, Is.EqualTo(platform));
            Assert.That(descriptor.severity, Is.EqualTo(severity));
            Assert.That(descriptor.scope, Is.EqualTo(scope));
            Assert.That(descriptor.blocking, Is.EqualTo(blocking));
        }
        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test] public void InformationalNotesRemainSettingsOnly() {
            var issue = SettingsIssue.Info("private", "private-button", () => Assert.Fail("Callback invoked"));
            var descriptor = UIIssueProvider.CollectSafely(() => new[] { UIIssueIdentity.Tag(issue, "policy.test", "Review UI settings.") }).Single();
            Assert.That(descriptor.severity, Is.EqualTo(IssueSeverity.Info));
            Assert.That(descriptor.scope, Is.EqualTo("settings"));
            Assert.That(descriptor.fixes, Is.Empty);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test] public void ProjectionPreservesPolicyAndNeverRunsCallback() {
            var calls = 0;
            var issue = new SettingsIssue(BuildTarget.Android, false, "private-guid-private-path", "private-button", () => calls++);
            var descriptor = UIIssueProvider.CollectSafely(() => new[] { UIIssueIdentity.Tag(issue, "test.invalid", "Review UI settings.") }).Single();
            Assert.That(calls, Is.Zero);
            Assert.That(descriptor.target, Is.EqualTo("Android"));
            Assert.That(descriptor.severity, Is.EqualTo(IssueSeverity.Warning));
            Assert.That(descriptor.blocking, Is.False);
            Assert.That(descriptor.fixes, Is.Empty); Assert.That(descriptor.edit, Is.Null);
            Assert.That(descriptor.id + descriptor.subject + descriptor.message, Does.Not.Contain("private"));
            Assert.That(issue.Message, Is.EqualTo("private-guid-private-path"));
            Assert.That(issue.FixLabel, Is.EqualTo("private-button"));
            Assert.That(issue.Fix, Is.Not.Null);
        }
        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test] public void RepeatedDiagnosticsCoalesceDistinctDiagnosticsSurvive() {
            SettingsIssue Make(string text) => new SettingsIssue(BuildTarget.NoTarget, true, text);
            var result = UIIssueProvider.CollectSafely(() => new[] { UIIssueIdentity.Tag(Make("one"), "test.invalid", "Review UI settings."), UIIssueIdentity.Tag(Make("one"), "test.invalid", "Review UI settings."), UIIssueIdentity.Tag(Make("two"), "test.invalid", "Review UI settings.") });
            Assert.That(result.Length, Is.EqualTo(2));
            Assert.That(result.All(x => x.blocking && x.severity == IssueSeverity.Error && x.scope == "build"), Is.True);
        }
        static IEnumerable<SettingsIssue> FailureAfterYield() {
            yield return UIIssueIdentity.Tag(new SettingsIssue(BuildTarget.NoTarget, true, "private"), "test.invalid", "Review UI settings.");
            throw new Exception("private-path-private-exception");
        }
        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test] public void LazyFailureIsAtomicAndSanitized() {
            var error = Assert.Throws<InvalidOperationException>(() => UIIssueProvider.CollectSafely(FailureAfterYield));
            Assert.That(error.ToString(), Does.Not.Contain("private"));
            Assert.That(error.InnerException, Is.Null);
        }
        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test] public void NoIssuesIsAnEmptyReadOnlyResult() { Assert.That(UIIssueProvider.CollectSafely(() => Array.Empty<SettingsIssue>()), Is.Empty); }
        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test] public void IdentityIsDeterministicAndOpaque() {
            IssueDescriptor Make() { var issue = new SettingsIssue(BuildTarget.Android, false, "private-guid-private-path"); return UIIssueProvider.CollectSafely(() => new[] { UIIssueIdentity.Tag(issue, "test.invalid", "Review UI settings.") }).Single(); }
            Assert.That(Make().id, Is.EqualTo(Make().id));
            Assert.That(Make().subject, Is.EqualTo("diagnostic-0"));
        }
        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test] public void DisabledTagIsAnExactNoOp() {
            var issue = new SettingsIssue(BuildTarget.NoTarget, true, "private");
            Assert.That(UIIssueIdentity.TagIf(issue, false, null, null), Is.SameAs(issue));
            Assert.That(issue.Identity, Is.Null);
        }
    }
}