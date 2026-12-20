using System;
using System.IO;
using System.Linq;
using NUnit.Framework;
using RiseOn.Serialization;
using RiseOn.UI.Editor;
using RiseOn.Core.Editor;
using RiseOn.UI.Scene.Editor;
using UnityEditor;
using UnityEditor.Build.Profile;
using UnityEngine;

namespace RiseOn.UI.Scene.Editor.Tests {
    public sealed class UISceneHudSettingsTests {
        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void HudFieldSerializesItsTypeAndChoicesContainOnlyRegisteredHudsAndNone() {
            var settings = ScriptableObject.CreateInstance<UISettings>();
            try {
                settings.scenePreloads.Add(new UISettings.ScenePreload { hud = new SerType<Hud>(typeof(StubHud)) });
                var copy = ScriptableObject.CreateInstance<UISettings>();
                try {
                    JsonUtility.FromJsonOverwrite(JsonUtility.ToJson(settings), copy);
                    Assert.That(copy.scenePreloads.Single().hud.Type, Is.EqualTo(typeof(StubHud)));
                } finally { UnityEngine.Object.DestroyImmediate(copy); }
                Assert.That(UISceneIdEditor.HudChoices(settings).Select(choice => choice.Value), Is.EqualTo(new Type[] { null }));
                var path = "Packages/com.riseon.ui/Runtime/Elements/Hud/Hud.prefab";
                settings.catalog.Add(new UISettings.Element { guid = AssetDatabase.AssetPathToGUID(path) });
                Assert.That(UISceneIdEditor.HudChoices(settings).Select(choice => choice.Value), Is.EqualTo(new[] { null, typeof(StubHud) }));
            } finally { UnityEngine.Object.DestroyImmediate(settings); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void UnregisteredHudBlocksBuildAndDrawingDoesNotRemoveIt() {
            var settings = ScriptableObject.CreateInstance<UISettings>();
            try {
                settings.scenePreloads.Add(new UISettings.ScenePreload { sceneGuid = Guid.NewGuid().ToString("N"), hud = new SerType<Hud>(typeof(StubHud)) });
                var before = JsonUtility.ToJson(settings);
                var issue = UISceneSettings.Issues(settings).Single(item => item.Message.Contains("unregistered HUD"));
                Assert.That(issue.Blocking, Is.True);
                Assert.That(JsonUtility.ToJson(settings), Is.EqualTo(before));
            } finally { UnityEngine.Object.DestroyImmediate(settings); }
        }
        [Test, Timeout(int.MaxValue)]
        public void CachedSceneIssuesFollowAnInMemoryGlobalSceneListEdit() {
            var previous = EditorBuildSettings.globalScenes;
            var profile = BuildProfile.GetActiveBuildProfile();
            var settings = ScriptableObject.CreateInstance<UISettings>();
            var folder = "Assets/UISceneList_" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(folder));
            try {
                BuildProfile.SetActiveBuildProfile(null);
                var package = UnityEditor.PackageManager.PackageInfo.FindForPackageName("com.riseon.ui");
                var source = Path.Combine(package.resolvedPath, "Samples~/GettingStarted/Destination.unity");
                var firstPath = folder + "/First.unity";
                var secondPath = folder + "/Second.unity";
                File.Copy(source, firstPath);
                File.Copy(source, secondPath);
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                var first = new EditorBuildSettingsScene(firstPath, true);
                var second = new EditorBuildSettingsScene(secondPath, true);
                settings.scenePreloads.Add(new UISettings.ScenePreload { sceneGuid = AssetDatabase.AssetPathToGUID(first.path) });
                EditorBuildSettings.scenes = new[] { first };
                Assert.That(UISettingsValidation.ForDraw(settings).Any(IsDisabledScene), Is.False);
                EditorBuildSettings.globalScenes = new[] { second };
                Assert.That(UISettingsValidation.ForDraw(settings).Any(IsDisabledScene), Is.True,
                    "Replacing the global scene list must invalidate Issues even without sceneListChanged or a file save.");
            } finally {
                EditorBuildSettings.scenes = previous;
                BuildProfile.SetActiveBuildProfile(profile);
                AssetDatabase.DeleteAsset(folder);
                UnityEngine.Object.DestroyImmediate(settings);
            }

            static bool IsDisabledScene(SettingsIssue issue) {
                return issue.Message.Contains("missing or disabled scene");
            }
        }
    }
}