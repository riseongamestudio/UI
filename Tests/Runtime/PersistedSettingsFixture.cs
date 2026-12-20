using System;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Settings;
using UnityEditor.Build.Profile;
using UnityEngine;
using Object = UnityEngine.Object;

[assembly: InternalsVisibleTo("RiseOn.UI.Editor.Tests")]
[assembly: InternalsVisibleTo("RiseOn.UI.Scene.Tests")]
[assembly: InternalsVisibleTo("RiseOn.UI.Scene.Editor.Tests")]

namespace RiseOn.UI.Tests {
    internal static class PersistedSettingsFixture {
        [Serializable]
        private sealed class Receipt {
            public bool restored;
            public bool hadDefaultObject;
            public string addressablesPath;
            public int playModeBuilder;
            public string profilePath;
            public string[] scenePaths;
            public bool[] sceneEnabled;
            public FileSnapshot[] files;
            public DirectorySnapshot[] directories;
        }

        [Serializable]
        private sealed class FileSnapshot {
            public string path;
            public string content;
            public bool existed;
        }

        [Serializable]
        private sealed class DirectorySnapshot {
            public string path;
            public bool hadMeta;
            public string meta;
        }

        internal static void Begin(string key, params string[] files) {
            var path = PathFor(key);
            if (Read(key) is { restored: false }) throw new InvalidOperationException("Restore the previous fixture before starting: " + key);
            var config = AddressableAssetSettingsDefaultObject.Settings;
            var configPath = AssetDatabase.GetAssetPath(config);
            var profile = BuildProfile.GetActiveBuildProfile();
            var scenes = profile != null && profile.overrideGlobalScenes ? profile.scenes : EditorBuildSettings.globalScenes;
            var paths = files.Append(configPath).Where(file => !string.IsNullOrEmpty(file))
                .Select(file => file.Replace('\\', '/'))
                .SelectMany(file => file.StartsWith("Assets/", StringComparison.Ordinal) && !file.EndsWith(".meta", StringComparison.Ordinal)
                    ? new[] { file, file + ".meta" } : new[] { file }).Distinct(StringComparer.Ordinal).ToArray();
            var absentDirectories = new System.Collections.Generic.Dictionary<string, bool>();
            foreach (var file in paths) {
                for (var directory = Path.GetDirectoryName(file); !string.IsNullOrEmpty(directory) && !Directory.Exists(directory); directory = Path.GetDirectoryName(directory))
                    absentDirectories.TryAdd(directory, File.Exists(directory + ".meta"));
            }
            var receipt = new Receipt {
                hadDefaultObject = EditorBuildSettings.TryGetConfigObject(AddressableAssetSettingsDefaultObject.kDefaultConfigObjectName,
                    out AddressableAssetSettingsDefaultObject _),
                addressablesPath = configPath,
                playModeBuilder = config == null ? -1 : config.ActivePlayModeDataBuilderIndex,
                profilePath = profile != null && profile.overrideGlobalScenes ? AssetDatabase.GetAssetPath(profile) : "",
                scenePaths = scenes.Select(scene => scene.path).ToArray(),
                sceneEnabled = scenes.Select(scene => scene.enabled).ToArray(),
                directories = absentDirectories.Select(pair => new DirectorySnapshot { path = pair.Key, hadMeta = pair.Value,
                    meta = pair.Value ? Convert.ToBase64String(File.ReadAllBytes(pair.Key + ".meta")) : "" }).ToArray(),
                files = paths.Select(file => new FileSnapshot {
                    path = file,
                    existed = File.Exists(file),
                    content = File.Exists(file) ? Convert.ToBase64String(File.ReadAllBytes(file)) : ""
                }).ToArray()
            };
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonUtility.ToJson(receipt));
        }

        internal static bool IsActive(string key) {
            return Read(key) is { restored: false };
        }

        internal static void SelectAddressables(AddressableAssetSettings config) {
            AddressableAssetSettingsDefaultObject.Settings = config;
            if (EditorBuildSettings.TryGetConfigObject(AddressableAssetSettingsDefaultObject.kDefaultConfigObjectName,
                out AddressableAssetSettingsDefaultObject selector)) Save(selector);
        }

        internal static void SetScenes(EditorBuildSettingsScene[] scenes) {
            var profile = BuildProfile.GetActiveBuildProfile();
            if (profile != null && profile.overrideGlobalScenes) {
                profile.scenes = scenes;
                Save(profile);
            } else EditorBuildSettings.globalScenes = scenes;
        }

        internal static void Save(Object asset) {
            EditorUtility.SetDirty(asset);
            AssetDatabase.SaveAssetIfDirty(asset);
        }

        internal static void Restore(string key) {
            if (Read(key) is not { restored: false } receipt) return;
            foreach (var snapshot in receipt.files) {
                if (!snapshot.existed) {
                    if (snapshot.path.StartsWith("Assets/", StringComparison.Ordinal) && !snapshot.path.EndsWith(".meta", StringComparison.Ordinal)) {
                        if ((File.Exists(snapshot.path) || AssetDatabase.LoadMainAssetAtPath(snapshot.path) != null) && !AssetDatabase.DeleteAsset(snapshot.path))
                            throw new IOException("Could not remove fixture asset: " + snapshot.path);
                    } else if (File.Exists(snapshot.path)) File.Delete(snapshot.path);
                    continue;
                }
                var bytes = Convert.FromBase64String(snapshot.content);
                if (!File.Exists(snapshot.path) || !File.ReadAllBytes(snapshot.path).SequenceEqual(bytes)) {
                    Directory.CreateDirectory(Path.GetDirectoryName(snapshot.path));
                    File.WriteAllBytes(snapshot.path, bytes);
                }
            }
            foreach (var snapshot in receipt.files.Where(file => file.existed && file.path.StartsWith("Assets/", StringComparison.Ordinal)
                && !file.path.EndsWith(".meta", StringComparison.Ordinal)))
                AssetDatabase.ImportAsset(snapshot.path, ImportAssetOptions.ForceUpdate | ImportAssetOptions.ForceSynchronousImport);
            var config = string.IsNullOrEmpty(receipt.addressablesPath) ? null : AssetDatabase.LoadAssetAtPath<AddressableAssetSettings>(receipt.addressablesPath);
            if (!string.IsNullOrEmpty(receipt.addressablesPath) && config == null) throw new InvalidOperationException("Original Addressables config is missing.");
            if (receipt.hadDefaultObject || EditorBuildSettings.TryGetConfigObject(AddressableAssetSettingsDefaultObject.kDefaultConfigObjectName,
                out AddressableAssetSettingsDefaultObject _)) SelectAddressables(config);
            if (!receipt.hadDefaultObject && EditorBuildSettings.TryGetConfigObject(AddressableAssetSettingsDefaultObject.kDefaultConfigObjectName,
                out AddressableAssetSettingsDefaultObject fixtureSelector)) {
                EditorBuildSettings.RemoveConfigObject(AddressableAssetSettingsDefaultObject.kDefaultConfigObjectName);
                AssetDatabase.DeleteAsset(AssetDatabase.GetAssetPath(fixtureSelector));
            }

            if (config != null) config.ActivePlayModeDataBuilderIndex = receipt.playModeBuilder;
            var scenes = receipt.scenePaths.Select((path, index) => new EditorBuildSettingsScene(path, receipt.sceneEnabled[index])).ToArray();
            var profile = ReadProfile(receipt);
            if (profile != null) {
                profile.scenes = scenes;
                Save(profile);
            } else EditorBuildSettings.globalScenes = scenes;
            foreach (var directory in (receipt.directories ?? Array.Empty<DirectorySnapshot>()).OrderByDescending(item => item.path.Length)) {
                if (Directory.Exists(directory.path) && Directory.EnumerateFileSystemEntries(directory.path).Any()) continue;
                // UTF compares AssetDatabase paths, including folders. Physical deletion
                // alone leaves imported parents in that inventory until a later refresh.
                var metaPath = directory.path + ".meta";
                var originalMeta = directory.hadMeta ? Convert.FromBase64String(directory.meta) : null;
                if (AssetDatabase.IsValidFolder(directory.path)) {
                    if (!AssetDatabase.DeleteAsset(directory.path)) throw new IOException("Could not remove fixture parent: " + directory.path);
                } else if (Directory.Exists(directory.path)) Directory.Delete(directory.path);
                if (originalMeta != null) File.WriteAllBytes(metaPath, originalMeta);
                else if (!directory.hadMeta && File.Exists(metaPath)) File.Delete(metaPath);
            }
            VerifyContents(receipt);
            receipt.restored = true;
            File.WriteAllText(PathFor(key), JsonUtility.ToJson(receipt));
        }

        internal static void VerifyRestored(string key) {
            if (Read(key) is not { restored: true } receipt) throw new InvalidOperationException("No restored settings receipt: " + key);
            VerifyContents(receipt);
        }

        private static void VerifyContents(Receipt receipt) {
            var selected = AddressableAssetSettingsDefaultObject.Settings;
            if (selected != null && selected.ActivePlayModeDataBuilderIndex != receipt.playModeBuilder)
                throw new InvalidOperationException("Addressables Play Mode builder was not restored.");
            var hasSelector = EditorBuildSettings.TryGetConfigObject(AddressableAssetSettingsDefaultObject.kDefaultConfigObjectName,
                out AddressableAssetSettingsDefaultObject _);
            if (hasSelector != receipt.hadDefaultObject
                || AssetDatabase.GetAssetPath(AddressableAssetSettingsDefaultObject.Settings) != receipt.addressablesPath)
                throw new InvalidOperationException("Default Addressables configuration was not restored.");
            var profile = ReadProfile(receipt);
            var scenes = profile != null ? profile.scenes : EditorBuildSettings.globalScenes;
            if (!scenes.Select(scene => scene.path).SequenceEqual(receipt.scenePaths)
                || !scenes.Select(scene => scene.enabled).SequenceEqual(receipt.sceneEnabled))
                throw new InvalidOperationException("Build scene settings were not restored.");
            foreach (var file in receipt.files) {
                if (File.Exists(file.path) != file.existed || file.existed && !File.ReadAllBytes(file.path).SequenceEqual(Convert.FromBase64String(file.content)))
                    throw new InvalidOperationException("Fixture file was not restored exactly: " + file.path);
            }
        }

        private static BuildProfile ReadProfile(Receipt receipt) {
            return string.IsNullOrEmpty(receipt.profilePath) ? null : AssetDatabase.LoadAssetAtPath<BuildProfile>(receipt.profilePath)
                ?? throw new InvalidOperationException("Original build profile is missing.");
        }

        private static Receipt Read(string key) {
            var path = PathFor(key);
            return File.Exists(path) ? JsonUtility.FromJson<Receipt>(File.ReadAllText(path)) : null;
        }

        private static string PathFor(string key) {
            return "Library/RiseOn/UI/Fixture-" + key + ".json";
        }
    }
}