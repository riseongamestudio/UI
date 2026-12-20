using System;
using System.Collections.Generic;
using System.Linq;
using RiseOn.Core.Editor;
using UnityEditor;

namespace RiseOn.UI.Editor {
    [InitializeOnLoad]
    internal static class UIResourceRules {
        internal static bool IsForbidden(string path) {
            return path.StartsWith("Packages/com.riseon.ui/", StringComparison.Ordinal)
                && path.Split('/').Contains("Resources")
                && path is not "Packages/com.riseon.ui/Runtime/Resources/RiseOnUIRoot.prefab";
        }

        private sealed class CatalogIdentity {
            internal string path;
            internal string name;
            internal long localId;
        }
        private static CatalogIdentity[] catalogs = Array.Empty<CatalogIdentity>();
        private static string[] roots = Array.Empty<string>();
        private static string[] forbidden = Array.Empty<string>();
        private static bool dirty = true;
        internal static int InventoryScans { get; private set; }

        static UIResourceRules() {
            EditorApplication.projectChanged += Invalidate;
            ObjectChangeEvents.changesPublished += Changed;
            Invalidate();
        }

        private static void Changed(ref ObjectChangeEventStream changes) {
            for (var i = 0; i < changes.length; ++i) {
                if (changes.GetEventType(i) is not ObjectChangeKind.ChangeAssetObjectProperties) continue;
                changes.GetChangeAssetObjectPropertiesEvent(i, out var change);
                // Scene objects, selection and Editor windows do not change Resources identities.
                if (EditorUtility.EntityIdToObject(change.entityId) is UISettings) {
                    Invalidate();
                    return;
                }
            }
        }
        internal static void Invalidate() {
            dirty = true;
            if (UnityEngine.Application.isBatchMode) return;
            EditorApplication.delayCall -= Rebuild;
            EditorApplication.delayCall += Rebuild;
        }

        internal static void Rebuild() {
            if (!dirty) return;
            (catalogs, roots, forbidden) = ReadInventory();

            dirty = false;

            UISettingsValidation.Invalidate();

        }

        // Explicit diagnostics use a local inventory without replacing the displayed cache.
        private static (CatalogIdentity[] catalogs, string[] roots, string[] forbidden) ReadInventory() {
            InventoryScans++;
            var currentCatalogs = AssetDatabase.FindAssets("t:" + nameof(UISettings)).Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => HasKey(path, UISettings.ResourceName))
                .SelectMany(path => AssetDatabase.LoadAllAssetsAtPath(path).OfType<UISettings>().Select(asset => {
                    AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out string _, out long localId);
                    return new CatalogIdentity { path = path, name = asset.name, localId = localId };
                })).OrderBy(identity => identity.path, StringComparer.Ordinal).ThenBy(identity => identity.name, StringComparer.Ordinal).ToArray();
            var currentRoots = AssetDatabase.FindAssets("t:Prefab").Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => HasKey(path, UIRoot.PrefabResourceName)).OrderBy(path => path, StringComparer.Ordinal).ToArray();
            var currentForbidden = AssetDatabase.FindAssets("").Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => !AssetDatabase.IsValidFolder(path) && IsForbidden(path)).ToArray();
            return (currentCatalogs, currentRoots, currentForbidden);

            static bool HasKey(string path, string key) {
                var parts = path.Split('/');
                if (parts.Any(part => part.Equals("Editor", StringComparison.OrdinalIgnoreCase) || part.Equals("StreamingAssets", StringComparison.OrdinalIgnoreCase))) return false;
                var resources = path.LastIndexOf("/Resources/", StringComparison.OrdinalIgnoreCase);
                return resources >= 0 && System.IO.Path.ChangeExtension(path.Substring(resources + "/Resources/".Length), null).Equals(key, StringComparison.OrdinalIgnoreCase);
            }
        }

        internal static IEnumerable<SettingsIssue> Issues(bool fresh = false) {
            // GUI discovery is scheduled by asset/object events; explicit validation remains synchronous.
            if (!fresh && dirty && (UnityEngine.Application.isBatchMode || UnityEngine.Event.current == null)) Rebuild();
            var inventory = fresh ? ReadInventory() : (catalogs, roots, forbidden);

            var displayedCatalogs = inventory.Item1;
            var displayedRoots = inventory.Item2;
            if (displayedCatalogs.Length > 1) yield return new SettingsIssue(BuildTarget.NoTarget, true,
                $"Resources key '{UISettings.ResourceName}' is ambiguous. Keep exactly one UI settings asset:\n{string.Join("\n", displayedCatalogs.Select(identity => $"{identity.path} ({identity.name}, local ID {identity.localId})"))}",
                "Show catalogs", () => Selection.objects = displayedCatalogs.SelectMany(identity => AssetDatabase.LoadAllAssetsAtPath(identity.path).OfType<UISettings>()
                    .Where(asset => { AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out string _, out long id); return id == identity.localId; })).Cast<UnityEngine.Object>().Distinct().ToArray());
            if (displayedRoots.Length > 1) yield return new SettingsIssue(BuildTarget.NoTarget, true,
                $"Resources key '{UIRoot.PrefabResourceName}' is ambiguous. Keep only the package default at this key; assign project roots through UI settings:\n{string.Join("\n", displayedRoots)}",
                "Show roots", () => Selection.objects = displayedRoots.Select(AssetDatabase.LoadMainAssetAtPath).Where(asset => asset != null).ToArray());
            foreach (var path in inventory.Item3)
                yield return new SettingsIssue(BuildTarget.NoTarget, true, $"Package asset {path} must be outside Resources. Only RiseOnUIRoot.prefab is loaded by name.", "Show asset", () => {
                    var asset = AssetDatabase.LoadMainAssetAtPath(path);
                    if (asset == null) return;
                    Selection.activeObject = asset;
                    EditorGUIUtility.PingObject(asset);
                });
        }
    }
}