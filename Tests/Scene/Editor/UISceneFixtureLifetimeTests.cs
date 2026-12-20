using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using RiseOn.UI.Scene.Tests;
using UnityEditor;
using UnityEngine;

namespace RiseOn.UI.Scene.Editor.Tests {
    public sealed class UISceneFixtureLifetimeTests {
        [Test, Category("Gui")]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public void CleanupRetainsThePreparedScenesAndRepeatedSetupNeedsNoCompilation() {
            if (!UISceneFixtureSetup.IsDisposableHost)
                Assert.Ignore("Scene generator tests require the disposable host marker in the harness-created project.");
            if (Application.isBatchMode)
                Assert.Ignore("The disposable Scene fixture is prepared in the rendered Editor lane.");
            var fixture = new UISceneFixtureSetup();
            try {
                fixture.Setup();
                var paths = Directory.GetFiles(UISceneFixtureSetup.Folder, "*", SearchOption.AllDirectories).OrderBy(path => path, StringComparer.Ordinal).ToArray();
                var bytes = paths.Select(File.ReadAllBytes).ToArray();
                fixture.Cleanup();
                Assert.That(Directory.Exists(UISceneFixtureSetup.Folder), Is.True, "Only deleting the disposable host retires its generated Scene data.");
                Assert.That(Directory.GetFiles(UISceneFixtureSetup.Folder, "*", SearchOption.AllDirectories).OrderBy(path => path, StringComparer.Ordinal), Is.EqualTo(paths));
                fixture.Setup();
                for (var i = 0; i < paths.Length; i++) Assert.That(File.ReadAllBytes(paths[i]), Is.EqualTo(bytes[i]), paths[i]);
                Assert.That(EditorApplication.isCompiling, Is.False, "Preparing the disposable fixture before UTF must avoid an in-test compilation.");
            } finally {
                fixture.Cleanup();
            }
        }
    }
}