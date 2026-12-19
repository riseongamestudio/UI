using System;
using System.Collections.Generic;
using RiseOn.Core.Editor;
using Sirenix.OdinInspector.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace RiseOn.UI.Editor {
    internal static class UIGroupUsage {
        internal static SortedSet<string> Find(int number) {
            var usages = new SortedSet<string>(StringComparer.Ordinal);
            var name = System.Enum.GetName(typeof(UIGroup), number);
            if (name != null) foreach (var path in CodeRename.Preview(typeof(UIGroup), new[] { (name, "__RiseOnRemoved_" + number) }).Paths) usages.Add(path);
            var ids = new HashSet<int> { number };
            var loaded = new HashSet<ulong>();
            for (var i = 0; i < SceneManager.sceneCount; ++i) {
                var scene = SceneManager.GetSceneAt(i);
                if (!scene.isLoaded) continue;
                loaded.Add(scene.handle.GetRawData());
                InspectScene(scene, scene.path, ids, usages);
            }
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null && loaded.Add(stage.scene.handle.GetRawData())) InspectScene(stage.scene, stage.assetPath, ids, usages);
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab t:ScriptableObject t:Scene", new[] { "Assets" })) {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)) {
                    var scene = EditorSceneManager.OpenPreviewScene(path);
                    try {
                        InspectScene(scene, path, ids, usages);
                    } finally {
                        EditorSceneManager.ClosePreviewScene(scene);
                    }
                } else {
                    foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path)) Inspect(asset, path, ids, usages);
                }
            }
            return usages;

            static void InspectScene(Scene scene, string path, HashSet<int> ids, ISet<string> usages) {
                if (string.IsNullOrEmpty(path)) path = $"Unsaved scene {scene.name} ({scene.handle})";
                foreach (var root in scene.GetRootGameObjects()) Inspect(root, path, ids, usages);
            }

            static void Inspect(UnityEngine.Object asset, string path, HashSet<int> ids, ISet<string> usages) {
                if (!asset) return;
                if (asset is GameObject gameObject) {
                    foreach (var component in gameObject.GetComponentsInChildren<Component>(true)) Inspect(component, path, ids, usages);
                    return;
                }
                using var serialized = new SerializedObject(asset);
                using var tree = PropertyTree.Create(asset);
                var property = serialized.GetIterator();
                while (property.Next(true)) {
                    if (property.propertyType is SerializedPropertyType.Enum && tree.GetPropertyAtUnityPath(property.propertyPath)?.ValueEntry?.TypeOfValue == typeof(UIGroup) && ids.Contains(property.intValue)) usages.Add($"{path}: {asset.name}.{property.propertyPath}");
                }
            }
        }
    }
}
