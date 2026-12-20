using System;
using System.IO;
using NUnit.Framework;
using RiseOn.UI.Tests;
using UnityEditor;

namespace RiseOn.UI.Editor.Tests {
    public sealed class PersistedSettingsFixtureTests {
        [Test, Timeout(int.MaxValue)]
        public void RestorePreservesAbsentAndEmptyNonAssetOutputs() {
            var key = "NonAssetOutputs-" + Guid.NewGuid().ToString("N");
            var folder = "Library/UIFixtureOutputs-" + Guid.NewGuid().ToString("N");
            Directory.CreateDirectory(folder);
            var absent = folder + "/Absent.json";
            var empty = folder + "/Empty.json";
            File.WriteAllBytes(empty, Array.Empty<byte>());
            PersistedSettingsFixture.Begin(key, absent, empty);
            try {
                File.WriteAllText(absent, "generated mapping");
                File.WriteAllText(empty, "generated checkpoint");
                PersistedSettingsFixture.Restore(key);
                Assert.That(File.Exists(absent), Is.False);
                Assert.That(File.ReadAllBytes(empty), Is.Empty);
            } finally {
                PersistedSettingsFixture.Restore(key);
                if (File.Exists(absent)) File.Delete(absent);
                if (File.Exists(empty)) File.Delete(empty);
                Directory.Delete(folder);
            }
        }

        [Test, Timeout(int.MaxValue)]
        public void RestoreRemovesImportedParentsFromAssetDatabase() {
            var key = "ImportedParents-" + Guid.NewGuid().ToString("N");
            var root = "Assets/UIFixtureParents_" + Guid.NewGuid().ToString("N");
            var folder = root + "/Resources";
            var file = folder + "/Fixture.txt";
            PersistedSettingsFixture.Begin(key, file, file + ".meta");
            try {
                Directory.CreateDirectory(folder);
                File.WriteAllText(file, "fixture");
                AssetDatabase.ImportAsset(file, ImportAssetOptions.ForceSynchronousImport);
                Assert.That(AssetDatabase.GetAllAssetPaths(), Does.Contain(folder), "The control must exercise an imported parent.");
                PersistedSettingsFixture.Restore(key);
                Assert.That(Directory.Exists(root), Is.False);
                Assert.That(AssetDatabase.GetAllAssetPaths(), Does.Not.Contain(folder), "UTF sees AssetDatabase paths before any later refresh.");
                Assert.That(AssetDatabase.GetAllAssetPaths(), Does.Not.Contain(root));
            } finally {
                PersistedSettingsFixture.Restore(key);
                AssetDatabase.DeleteAsset(root);
            }
        }
    }
}