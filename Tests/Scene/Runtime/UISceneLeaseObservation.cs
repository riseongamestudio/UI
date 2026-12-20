using System;
using RiseOn.UI.Editor;
using UnityEditor;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.ResourceManagement.AsyncOperations;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("RiseOn.UI.Scene.Editor.Tests")]

namespace RiseOn.UI.Scene.Tests {
    // These assets are never instantiated by panel/HUD tests. Only scene group
    // preloads retain their public Addressables operations after a probe releases.
    public static class UISceneLeaseObservation {
        private static string first, second;
        internal static string First => first;
        internal static string Second => second;

        internal static void Register(UISettings settings, string folder) {
            first = Add<UISceneFirstPreload>(settings, folder);
            second = Add<UISceneSecondPreload>(settings, folder);
        }

        private static string Add<T>(UISettings settings, string folder) where T : Widget {
            var template = new GameObject(typeof(T).Name, typeof(RectTransform), typeof(CanvasGroup));
            template.SetActive(false);
            try {
                template.AddComponent<T>().SetupEditor();
                var prefab = UnityEditor.PrefabUtility.SaveAsPrefabAsset(template, folder + "/" + typeof(T).Name + ".prefab");
                var guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(prefab));
                UIAddressables.Register(settings, guid);
                settings.catalog.Add(new UISettings.Element { guid = guid, typeName = typeof(T).FullName, assemblyName = typeof(T).Assembly.GetName().Name });
                return guid;
            } finally { UnityEngine.Object.DestroyImmediate(template); }
        }

        internal static void Remove(UISettings settings) {
            foreach (var guid in new[] { first, second }) {
                if (string.IsNullOrEmpty(guid)) continue;
                UIAddressables.Remove(settings, guid);
                AssetDatabase.DeleteAsset(AssetDatabase.GUIDToAssetPath(guid));
            }
            first = second = null;
        }

        // Diagnostic only: current-manager cache visibility is not UI owner cardinality.
        public static int RetainedAssets() => (Retained(first) ? 1 : 0) + (Retained(second) ? 1 : 0);

        private static bool Retained(string guid) {
            if (string.IsNullOrEmpty(guid)) return false;
            var handle = Addressables.LoadAssetAsync<GameObject>(guid);
            var alreadyLoaded = handle.IsDone && handle.Status is AsyncOperationStatus.Succeeded;
            Addressables.Release(handle);
            return alreadyLoaded && handle.IsValid();
        }
    }
}