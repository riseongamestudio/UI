using System;
using System.IO;
using System.Linq;
using RiseOn.UI.Editor;
using UnityEditor;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Build;
using UnityEditor.AddressableAssets.Build.DataBuilders;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;
using RiseOn.UI.Tests;

namespace RiseOn.UI.Editor.Tests {
    /// <summary>Builds the disposable content consumed by the Packed test profile.</summary>
    internal static class UIPackedTestContent {
        internal const string ResultPath = "Library/RiseOn/UI/PackedTestContent.json";
        private const string ReceiptKey = "Packed";
        private const string SettingsPath = "Assets/RiseOn/UI/Resources/RiseOnUISettings.asset";
        private const string FixtureFolder = "Assets/IntegrationContent";

        [MenuItem("RiseOn/UI Integration/Build Packed", priority = 1000)]
        private static void Packed() {
            if (Directory.Exists(FixtureFolder) || File.Exists(FixtureFolder + ".meta") || AssetDatabase.IsValidFolder(FixtureFolder) || UISettingsProvider.Find() != null)
                throw new InvalidOperationException("Packed content requires its own clean test project.");
            PersistedSettingsFixture.Begin(ReceiptKey, SettingsPath);
            try { Prepare(); }
            catch {
                Restore();
                throw;
            }
        }

        private static void Prepare() {
            Directory.CreateDirectory(FixtureFolder);
            Directory.CreateDirectory("Assets/RiseOn/UI/Resources");
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            var config = AddressableAssetSettings.Create(FixtureFolder + "/Addressables", "UIPackedAddressables", true, true);
            PersistedSettingsFixture.SelectAddressables(config);
            var settings = ScriptableObject.CreateInstance<UISettings>();
            AssetDatabase.CreateAsset(settings, SettingsPath);
            UIAddressables.RepairAll(settings);
            foreach (var path in new[] {
                "Runtime/Elements/Panels/Popup/Popup.prefab", "Runtime/Elements/Hud/Hud.prefab", "Runtime/Elements/Widgets/Widget.prefab",
                "Runtime/Elements/Toasts/Concretes/SimpleToast.prefab", "Runtime/Elements/BusyIndicators/Concretes/SimpleBusyIndicator.prefab"
            }) {
                var source = AssetDatabase.LoadAssetAtPath<GameObject>("Packages/com.riseon.ui/" + path);
                var copy = "Assets/IntegrationContent/" + source.GetComponent<UIElement>().GetType().Name + ".prefab";
                if (!AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(source), copy)) throw new InvalidOperationException("Could not copy " + path);
                var contents = UnityEditor.PrefabUtility.LoadPrefabContents(copy);
                try {
                    var element = contents.GetComponent<UIElement>();
                    if (element is IPanel or Hud) element.widgets.Add(new RiseOn.Serialization.SerType<Widget>(typeof(StubWidget)));
                    UnityEditor.PrefabUtility.SaveAsPrefabAsset(contents, copy);
                } finally { UnityEditor.PrefabUtility.UnloadPrefabContents(contents); }
                UICatalogEditor.Add(settings, AssetDatabase.AssetPathToGUID(copy));
            }
            var texture = new Texture2D(8, 8);
            texture.SetPixels(Enumerable.Repeat(Color.blue, 64).ToArray());
            texture.Apply();
            File.WriteAllBytes("Assets/IntegrationContent/Blue.png", texture.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(texture);
            AssetDatabase.ImportAsset("Assets/IntegrationContent/Blue.png", ImportAssetOptions.ForceSynchronousImport);
            var importer = (TextureImporter)AssetImporter.GetAtPath("Assets/IntegrationContent/Blue.png");
            importer.textureType = TextureImporterType.Sprite;
            importer.spriteImportMode = SpriteImportMode.Single;
            importer.isReadable = true;
            importer.textureCompression = TextureImporterCompression.Uncompressed;
            importer.SaveAndReimport();
            var popupContents = UnityEditor.PrefabUtility.LoadPrefabContents("Assets/IntegrationContent/StubPopup.prefab");
            try {
                (popupContents.GetComponent<UnityEngine.UI.Image>() ?? popupContents.AddComponent<UnityEngine.UI.Image>()).sprite = AssetDatabase.LoadAssetAtPath<Sprite>("Assets/IntegrationContent/Blue.png");
                UnityEditor.PrefabUtility.SaveAsPrefabAsset(popupContents, "Assets/IntegrationContent/StubPopup.prefab");
            } finally { UnityEditor.PrefabUtility.UnloadPrefabContents(popupContents); }
            settings.groups.Add(new UISettings.Group { name = "Notifications", number = 8801, elementGuids = settings.catalog.Select(entry => entry.guid).ToList() });
            UIAddressables.RepairAll(settings);
            PersistedSettingsFixture.Save(settings);
            // Retain the phase 5a test's original addresses alongside the catalog GUIDs.
            foreach (var item in new[] { ("SimpleToast", "phase5a.toast"), ("SimpleBusyIndicator", "phase5a.indicator") }) {
                var copy = "Assets/IntegrationContent/" + item.Item1 + "Alias.prefab";
                AssetDatabase.CopyAsset("Assets/IntegrationContent/" + item.Item1 + ".prefab", copy);
                var entry = config.CreateOrMoveEntry(AssetDatabase.AssetPathToGUID(copy), config.DefaultGroup);
                entry.address = item.Item2;
            }
            if (config.groups.Any(group => group == null) || settings.catalog.Any(entry => config.FindAssetEntry(entry.guid)?.address != entry.guid)) throw new InvalidOperationException("Incomplete packed catalog.");
            AssetDatabase.SaveAssets();
            AddressableAssetSettings.BuildPlayerContent(out var built);
            if (!string.IsNullOrEmpty(built.Error)) throw new InvalidOperationException(built.Error);
            var catalog = Directory.GetFiles(UnityEngine.AddressableAssets.Addressables.BuildPath, "catalog.*", SearchOption.AllDirectories)
                .Single(path => Path.GetExtension(path) is ".bin" or ".json");
            File.WriteAllText("Assets/IntegrationContent/catalog-path.txt", Path.GetFullPath(catalog));
            config.ActivePlayModeDataBuilderIndex = config.DataBuilders.FindIndex(builder => builder is BuildScriptPackedPlayMode);
            PersistedSettingsFixture.Save(config);
            var result = config.ActivePlayModeDataBuilder.BuildData<AddressablesPlayModeBuildResult>(new AddressablesDataBuilderInput(config));
            if (!string.IsNullOrEmpty(result.Error)) throw new InvalidOperationException(result.Error);
            AssetDatabase.SaveAssets();
            Directory.CreateDirectory(Path.GetDirectoryName(ResultPath));
            File.WriteAllText(ResultPath, "{\"builder\":\"BuildScriptPackedPlayMode\",\"catalogCount\":" + settings.catalog.Count + ",\"clean\":true}");
        }

        [MenuItem("RiseOn/UI Integration/Verify Packed Reopen", priority = 1000)]
        private static void VerifyReopen() {
            if (!PersistedSettingsFixture.IsActive(ReceiptKey)) throw new InvalidOperationException("Packed setup did not leave a receipt.");
            var settings = AssetDatabase.LoadAssetAtPath<UISettings>(SettingsPath);
            var group = settings == null ? null : settings.groups.SingleOrDefault(item => item.number is 8801);
            if (group == null || group.elementGuids.Count is not 5 || !group.elementGuids.ToHashSet().SetEquals(settings.catalog.Select(item => item.guid)))
                throw new InvalidOperationException("Packed group 8801 and all five memberships must survive Editor reopen.");
        }

        [MenuItem("RiseOn/UI Integration/Restore Packed Settings", priority = 1000)]
        private static void Restore() {
            if (!PersistedSettingsFixture.IsActive(ReceiptKey)) return;
            // Importing a previous default while the temporary groups exist can register
            // those groups with it again. Remove the owned assets before restoring bytes.
            if (AssetDatabase.IsValidFolder(FixtureFolder) && !AssetDatabase.DeleteAsset(FixtureFolder))
                throw new IOException("Could not remove the packed UI fixture.");
            PersistedSettingsFixture.Restore(ReceiptKey);
        }

        [MenuItem("RiseOn/UI Integration/Verify Packed Restore", priority = 1000)]
        private static void VerifyRestored() {
            PersistedSettingsFixture.VerifyRestored(ReceiptKey);
            if (Directory.Exists(FixtureFolder) || AssetDatabase.LoadAssetAtPath<UISettings>(SettingsPath) != null)
                throw new InvalidOperationException("Packed fixture settings still exist after restore.");
        }
    }
}