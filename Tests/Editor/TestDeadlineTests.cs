using System.Collections;
using System.Reflection;
using NUnit.Framework;
using UnityEngine.TestTools;

namespace RiseOn.UI.Editor.Tests {
    public sealed class TestDeadlineTests {
        [Test, Timeout(int.MaxValue)]
        public void SynchronousTestUsesTheExternalProcessDeadline() {
            Assert.That(CurrentDeadline(), Is.EqualTo(int.MaxValue));
        }

        [UnityTest, Timeout(int.MaxValue)]
        public IEnumerator CoroutineTestUsesTheExternalProcessDeadline() {
            yield return null;
            Assert.That(CurrentDeadline(), Is.EqualTo(int.MaxValue));
        }

        private static int CurrentDeadline() {
            var type = typeof(UnityTestAttribute).Assembly.GetType("UnityEngine.TestRunner.NUnitExtensions.Runner.UnityTestExecutionContext", true);
            var context = type.GetProperty("CurrentContext", BindingFlags.Public | BindingFlags.Static).GetValue(null);
            return (int)type.GetProperty("TestCaseTimeout").GetValue(context);
        }
    }
}