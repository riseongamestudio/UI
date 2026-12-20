using System;
using System.IO;
using System.Linq;
using RiseOn.Scene.Editor;
using RiseOn.UI.Tests;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.TestTools;

namespace RiseOn.UI.Scene.Tests {
    // SceneBuild.Generate is allowed only in a harness-created disposable host.
    // The marker is never part of the package and is absent from a consumer game.
    public sealed class UISceneFixtureSetup : IPrebuildSetup, IPostBuildCleanup {
        public const string Folder = "Assets/UISceneAcceptance";
        private const string Marker = "ProjectSettings/RiseOn/UI.SceneDisposableHost.marker";

        public static bool IsDisposableHost => File.Exists(Marker)
            && string.Equals(File.ReadAllText(Marker).Trim(), "RiseOn UI Scene disposable host v1", StringComparison.Ordinal);

        public void Setup() {
            if (!IsDisposableHost) return;
            if (SystemInfo.graphicsDeviceType is GraphicsDeviceType.Null) return;
            if (Directory.Exists(Folder)) {
                var paths = new[] { "A", "B", "C" }.Select(name => Folder + "/" + name + ".unity").ToArray();
                if (paths.Any(path => AssetDatabase.LoadAssetAtPath<SceneAsset>(path) == null))
                    throw new IOException("The disposable Scene fixture is incomplete; discard the host project.");
                SceneBuild.Validate(paths);
                new RiseOn.Bootstrap.Testing.BootTestSetup().Setup();
                return;
            }
            try {
                new RiseOn.Bootstrap.Testing.BootTestSetup().Setup();
                Directory.CreateDirectory(Folder);
                CreateScenes();
            } catch {
                Cleanup();
                throw;
            }
        }

        private static void CreateScenes() {
            var previous = EditorSceneManager.GetSceneManagerSetup();
            try {
                var scenes = new EditorBuildSettingsScene[3];
                var names = new[] { "A", "B", "C" };
                for (var i = 0; i < names.Length; i++) {
                    var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                    new GameObject("Activation probe").AddComponent<UISceneActivationProbe>();
                    new GameObject("Test camera").AddComponent<Camera>();
                    var path = Folder + "/" + names[i] + ".unity";
                    EditorSceneManager.SaveScene(scene, path);
                    scenes[i] = new EditorBuildSettingsScene(path, true);
                }
                PersistedSettingsFixture.SetScenes(scenes);
                SceneBuild.Generate();
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                if (SystemInfo.graphicsDeviceType is not GraphicsDeviceType.Null)
                    EditorApplication.ExecuteMenuItem("Window/General/Game");
            } finally {
                if (previous.Any(item => item.isLoaded && item.isActive)) EditorSceneManager.RestoreSceneManagerSetup(previous);
                else EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            }
        }

        public void Cleanup() {
            if (!IsDisposableHost) return;
            // The harness owns the entire disposable project. Keep its scenes and
            // generated catalog together until that project is deleted.
            new RiseOn.Bootstrap.Testing.BootTestSetup().Cleanup();
        }
    }
}