using System;
using System.IO;
using RiseOn.Core.Editor;
using UnityEditor;
using UnityEngine;


namespace RiseOn.UI.Editor {
    internal sealed class UIRootVariantWindow : EditorWindow {
        private UnityEngine.EntityId settingsId;
        private int epoch;
        private string assetPath;
        private string error;

        internal static void Open(UnityEngine.EntityId settingsId) {
            var window = CreateInstance<UIRootVariantWindow>();
            window.settingsId = settingsId;
            window.epoch = UISettingsProvider.PageEpoch;
            window.assetPath = AssetDatabase.GenerateUniqueAssetPath("Assets/RiseOn/UI/UIRoot.prefab");
            window.titleContent = new GUIContent("Create Root Variant");
            window.minSize = new Vector2(340, 230);
            window.ShowUtility();
        }

        private void OnGUI() {
            using var page = SettingsPage.Begin();
            if (error != null) HelpBoxUtility.Draw(error, MessageType.Error);
            HelpBoxUtility.Draw("Create and assign a project prefab variant of the package root.", MessageType.Info);
            assetPath = EditorGUILayout.TextField("Asset path", assetPath);
            var settings = EditorUtility.EntityIdToObject(settingsId) as UISettings;
            using var disabled = new EditorGUI.DisabledScope(settings == null || epoch != UISettingsProvider.PageEpoch);
            if (!GUILayout.Button("Create Variant")) return;
            try {
                var path = assetPath.Trim().Replace('\\', '/');
                if (!path.StartsWith("Assets/", StringComparison.Ordinal) || path.Contains("..", StringComparison.Ordinal)
                    || Path.GetExtension(path) is not ".prefab" || !AssetDatabase.IsValidFolder(Path.GetDirectoryName(path)?.Replace('\\', '/')))
                    throw new InvalidOperationException("Choose a .prefab path inside an existing Assets folder.");
                if (File.Exists(path) || File.Exists(path + ".meta")) throw new InvalidOperationException("That asset path is already occupied. Choose an unused path.");
                UISettingsProvider.CreateRootVariant(settingsId, path);
                Close();
            } catch (Exception exception) { error = exception.Message; }
        }
    }
}