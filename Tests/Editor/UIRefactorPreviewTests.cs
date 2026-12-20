using System;
using System.IO;
using NUnit.Framework;
using RiseOn.UI.Editor;
using RiseOn.Core.Editor;
using UnityEditor;

namespace RiseOn.UI.Editor.Tests {
    public sealed class UIRefactorPreviewTests {
        [Test, Timeout(int.MaxValue)]
        public void CompilerPlanPresentationIsReusedInsteadOfRebuildingEveryPath() {
            var folder = "Assets/UIRefactorPreview_" + Guid.NewGuid().ToString("N");
            using var reloadScope = new AssemblyReloadScope();
            try {
                Directory.CreateDirectory(folder);
                File.WriteAllText(folder + "/Preview.asmdef", "{\"name\":\"UIRefactorPreviewFixture\",\"references\":[\"RiseOn.UI.Editor.Tests\"],\"includePlatforms\":[\"Editor\"],\"optionalUnityReferences\":[\"TestAssemblies\"]}");
                File.WriteAllText(folder + "/Consumer.cs", "using RiseOn.UI.Editor.Tests; internal static class PreviewConsumer { internal const GroupPreviewFixture Value = GroupPreviewFixture.Original; }");
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                var plan = CodeRename.Preview(typeof(GroupPreviewFixture), new[] { ("Original", "Renamed") });
                Assert.That(plan.Paths, Does.Contain(Path.GetFullPath(folder + "/Consumer.cs")));
                var first = UIRefactorPreview.Prepare(plan);
                var second = UIRefactorPreview.Prepare(plan);
                Assert.That(second, Is.SameAs(first), "An immutable plan's presentation must be built once.");

            } finally {
                AssetDatabase.DeleteAsset(folder);
            }
        }
        [Test, Timeout(int.MaxValue)]
        public void RevisionHashesLongAssemblyDefinitionPaths() {
            if (Path.DirectorySeparatorChar is not '\\') Assert.Ignore("Windows Mono extended paths only.");
            var folder = Path.GetFullPath("Assets/UIRevisionLongPath_" + Guid.NewGuid().ToString("N") + "~");
            var child = folder;
            while (child.Length < 270) child = Path.Combine(child, new string('a', 40));
            var ioFolder = folder.StartsWith(@"\\", StringComparison.Ordinal) ? @"\\?\UNC\" + folder[2..] : @"\\?\" + folder;
            var ioChild = ioFolder + child[folder.Length..];
            Directory.CreateDirectory(ioChild);
            var settings = UnityEngine.ScriptableObject.CreateInstance<UISettings>();
            try {
                var assemblyFile = Path.Combine(ioChild, "Fixture.asmdef");
                File.WriteAllText(assemblyFile, "{\"name\":\"LongPathFixture\"}");
                string first = null;
                Assert.DoesNotThrow(() => first = UIGroupsFile.Revision(settings), "Revision must open an existing asmdef through its long physical path.");
                File.WriteAllText(assemblyFile, "{\"name\":\"LongPathFixtureChanged\"}");
                Assert.That(UIGroupsFile.Revision(settings), Is.Not.EqualTo(first));
            } finally {
                UnityEngine.Object.DestroyImmediate(settings);
                Directory.Delete(ioFolder, recursive: true);
            }
        }

        [Test, Timeout(int.MaxValue)]
        public void PreviewAndRuntimeDoNotExposeUnusedPresentationOrOwnershipCounters() {
            var root = UnityEditor.PackageManager.PackageInfo.FindForPackageName("com.riseon.ui").resolvedPath;
            foreach (var file in new[] { "Editor/UIRefactorPreview.cs", "Runtime/Resources/UIResources.cs", "Runtime/UIRoot.cs",
                "Runtime/FloatText/FloatTextService.cs", "Runtime/Elements/Toasts/ToastManager.cs" }) {
                var source = File.ReadAllText(Path.Combine(root, file));
                Assert.That(source, Does.Not.Match(@"\b(?:Message|GroupHandleCount|LivePanelCount|ActiveCount|WaitingCount)\s*=>"));
            }
        }
    }
}