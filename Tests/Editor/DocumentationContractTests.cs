using System.IO;
using NUnit.Framework;

namespace RiseOn.UI.Editor.Tests {
    public sealed class DocumentationContractTests {
        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void RootGuideStatesTheVerifiedNonOverlayBehavior() {
            var root = UnityEditor.PackageManager.PackageInfo.FindForPackageName("com.riseon.ui").resolvedPath;
            var text = File.ReadAllText(Path.Combine(root, "Runtime/README.md"));
            Assert.That(text, Does.Contain("a non-Overlay Canvas logs an error and continues with the selected root"));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void SampleGuideDistinguishesTheDemoComponentFromTheSceneIdentity() {
            var root = UnityEditor.PackageManager.PackageInfo.FindForPackageName("com.riseon.ui").resolvedPath;
            var text = File.ReadAllText(Path.Combine(root, "Samples~/GettingStarted/README.md"));
            Assert.That(text, Does.Contain("assign the UIDemo component on that object to Demo, and select Destination with the SceneId picker"));
        }
    }
}