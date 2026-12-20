using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RiseOn.UI.Editor.Tests {
    public sealed class UIGroupPublicationTests {
        private readonly Dictionary<string, byte[]> backups = new();
        private readonly List<(string Path, bool HadMeta)> newDirectories = new();
        [SetUp]
        public void SetUp() {
            for (var path = Path.GetDirectoryName(UIGroupsFile.Path); !Directory.Exists(path); path = Path.GetDirectoryName(path))
                newDirectories.Add((path, File.Exists(path + ".meta")));
            foreach (var path in new[] { UIGroupsFile.Path, FloatTextGroupsFile.Path }) {
                backups[path] = File.Exists(path) ? File.ReadAllBytes(path) : null;
                backups[path + ".meta"] = File.Exists(path + ".meta") ? File.ReadAllBytes(path + ".meta") : null;
            }
        }
        [TearDown]
        public void TearDown() {
            foreach (var pair in backups) {
                if (pair.Value == null) { if (File.Exists(pair.Key)) File.Delete(pair.Key); }
                else File.WriteAllBytes(pair.Key, pair.Value);
            }
            backups.Clear();
            foreach (var directory in newDirectories) {
                if (!Directory.Exists(directory.Path) || Directory.EnumerateFileSystemEntries(directory.Path).Any()) continue;
                Directory.Delete(directory.Path);
                if (!directory.HadMeta) File.Delete(directory.Path + ".meta");
            }
            newDirectories.Clear();
            AssetDatabase.Refresh();
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase("members"), TestCase("overlap"), TestCase("gap")]
        public void RuntimeFieldsNeverBecomePendingAndIdentityRevertLeavesThemAlone(string field) {
            var settings = ScriptableObject.CreateInstance<UISettings>();
            try {
                settings.groups.Add(new() { name = "Published", number = 9475 });
                settings.floatTextGroups.Add(new() { name = "PublishedText", number = 9476 });
                UIGroupsFile.Apply(settings);
                FloatTextGroupsFile.Apply(settings);
                var uiBytes = File.ReadAllBytes(UIGroupsFile.Path);
                var textBytes = File.ReadAllBytes(FloatTextGroupsFile.Path);
                if (field is "members") settings.groups[0].elementGuids.Add("runtime-edit");
                if (field is "overlap") settings.floatTextGroups[0].overlap = FloatTextOverlap.Queue;
                if (field is "gap") settings.floatTextGroups[0].gap = .75f;
                Assert.That(UIGroupsFile.CanApply(settings), Is.True, "Publication validates only the identities it writes.");
                Assert.That(FloatTextGroupsFile.CanApply(settings), Is.True);
                Assert.That(UIGroupsFile.IsCurrent(settings), Is.True, "Members are runtime settings, not generated identities.");
                Assert.That(FloatTextGroupsFile.IsCurrent(settings), Is.True, "Overlap and Gap are runtime settings, not generated identities.");
                Assert.That(UIGroupsFile.IsCurrent(settings, 9475), Is.True);
                Assert.That(FloatTextGroupsFile.IsCurrent(settings, 9476), Is.True);
                settings.groups[0].name = "Pending";
                settings.floatTextGroups[0].name = "PendingText";
                UIGroupsFile.Revert(settings);
                FloatTextGroupsFile.Revert(settings);
                Assert.That(settings.groups[0].name, Is.EqualTo("Published"));
                Assert.That(settings.floatTextGroups[0].name, Is.EqualTo("PublishedText"));
                if (field is "members") Assert.That(settings.groups[0].elementGuids, Is.EqualTo(new[] { "runtime-edit" }));
                if (field is "overlap") Assert.That(settings.floatTextGroups[0].overlap, Is.EqualTo(FloatTextOverlap.Queue));
                if (field is "gap") Assert.That(settings.floatTextGroups[0].gap, Is.EqualTo(.75f));
                Assert.That(File.ReadAllBytes(UIGroupsFile.Path), Is.EqualTo(uiBytes));
                Assert.That(File.ReadAllBytes(FloatTextGroupsFile.Path), Is.EqualTo(textBytes));
            } finally { settings.backAction.Dispose(); Object.DestroyImmediate(settings); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void OnlyAdditionalfilesDefinePublication() {
            var settings = ScriptableObject.CreateInstance<UISettings>();
            try {
                settings.groups.Add(new() { name = "Published", number = 9475 });
                settings.floatTextGroups.Add(new() { name = "PublishedText", number = 9476 });
                Directory.CreateDirectory(Path.GetDirectoryName(UIGroupsFile.Path)!);
                File.WriteAllText(UIGroupsFile.Path, UIGroupsFile.Text(settings));
                File.WriteAllText(FloatTextGroupsFile.Path, FloatTextGroupsFile.Text(settings));
                Assert.That(UIGroupsFile.IsCurrent(settings), Is.True);
                Assert.That(FloatTextGroupsFile.IsCurrent(settings), Is.True);
                settings.groups[0].name = "Changed";
                settings.floatTextGroups[0].name = "ChangedText";
                Assert.That(UIGroupsFile.IsCurrent(settings), Is.False);
                Assert.That(FloatTextGroupsFile.IsCurrent(settings), Is.False);
                Assert.DoesNotThrow(() => UIGroupsFile.Revert(settings));
                Assert.DoesNotThrow(() => FloatTextGroupsFile.Revert(settings));
                Assert.That(settings.groups[0].name, Is.EqualTo("Published"));
                Assert.That(settings.floatTextGroups[0].name, Is.EqualTo("PublishedText"));
            } finally { settings.backAction.Dispose(); Object.DestroyImmediate(settings); }
        }

        [Test, Timeout(int.MaxValue)]
        public void PersistedFixtureRestoresAbsentDirectoryMetasFromItsStoredReceipt() {
            var folder = "Assets/UIFixtureReceipt_" + Guid.NewGuid().ToString("N");
            var path = folder + "/Resources/Marker.txt";
            const string ReceiptKey = "DirectoryMetaRestore";
            RiseOn.UI.Tests.PersistedSettingsFixture.Begin(ReceiptKey, path);
            try {
                Directory.CreateDirectory(Path.GetDirectoryName(path));
                File.WriteAllText(path, "Fixture marker");
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                Assert.That(File.Exists(folder + "/Resources.meta"), Is.True);
                RiseOn.UI.Tests.PersistedSettingsFixture.Restore(ReceiptKey);
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                Assert.That(Directory.Exists(folder), Is.False, "The persisted receipt must remove absent parents and their imported metas.");
                Assert.That(File.Exists(folder + ".meta"), Is.False);
            } finally {
                RiseOn.UI.Tests.PersistedSettingsFixture.Restore(ReceiptKey);
                if (AssetDatabase.IsValidFolder(folder)) AssetDatabase.DeleteAsset(folder);
                if (File.Exists(folder + ".meta")) File.Delete(folder + ".meta");
            }
        }
    }
}