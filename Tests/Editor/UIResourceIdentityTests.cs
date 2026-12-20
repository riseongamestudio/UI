using System;
using System.Linq;
using NUnit.Framework;
using RiseOn.UI.Editor;
using UnityEditor;
using UnityEngine;

namespace RiseOn.UI.Editor.Tests {
    public sealed class UIResourceIdentityTests {
        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void EverySettingsObjectAtTheResourcesKeyParticipatesInAmbiguityValidation() {
            var folder = "Assets/UIResourceIdentity_" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", System.IO.Path.GetFileName(folder));
            AssetDatabase.CreateFolder(folder, "Resources");
            var path = folder + "/Resources/" + UISettings.ResourceName + ".asset";
            try {
                var primary = ScriptableObject.CreateInstance<UISettings>();
                primary.name = "Primary Settings";
                AssetDatabase.CreateAsset(primary, path);
                var secondary = ScriptableObject.CreateInstance<UISettings>();
                secondary.name = "Secondary Settings";
                AssetDatabase.AddObjectToAsset(secondary, primary);
                EditorUtility.SetDirty(primary);
                AssetDatabase.SaveAssetIfDirty(primary);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
                AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
                Assert.That(Resources.LoadAll<UISettings>(UISettings.ResourceName).Count(asset => AssetDatabase.GetAssetPath(asset) == path), Is.EqualTo(2), "Both objects participate in the runtime lookup.");
                var issues = UIResourceRules.Issues().Where(issue => issue.Blocking && issue.Message.Contains("ambiguous") && issue.Message.Contains(UISettings.ResourceName)).ToArray();
                Assert.That(issues.Any(issue => issue.Message.Contains(path) && issue.Message.Contains("Secondary Settings")), Is.True, "Validation must enumerate the same objects as runtime, including two objects in one asset file.");
                issues.Single().Fix();
                Assert.That(Selection.objects.Select(AssetDatabase.GetAssetPath), Does.Contain(path));
                Assert.That(Selection.objects.Any(asset => asset == secondary), Is.True, "Show catalogs must select the subasset that the dialog lists.");
                Assert.Throws<UnityEditor.Build.BuildFailedException>(() => UIBuildCheck.Validate(issues, BuildTarget.Android));
            } finally { AssetDatabase.DeleteAsset(folder); }
        }
    }
}