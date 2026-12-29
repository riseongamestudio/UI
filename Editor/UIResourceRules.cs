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
                if (!UISettingsValidation.Open) { Invalidate(); return; }
                changes.GetChangeAssetObjectPropertiesEvent(i, out var change);
                // Scene objects, selection and Editor windows do not change Resources identities.
                if (EditorUtility.EntityIdToObject(change.entityId) is UISettings) {
                    Invalidate();
                    return;
                }
            }
        }
        private static IEnumerator<bool> scan;

        internal static void Invalidate() {
            dirty = true;
            scan = null;
            UISettingsValidation.Schedule();
        }

        internal static bool Step() {
            if (!dirty) return false;
            scan ??= ReadInventory(result => {
                (catalogs, roots, forbidden) = result;
                dirty = false;
                scan = null;
                UISettingsValidation.Invalidate();
            });
            try { return scan.MoveNext(); } catch { scan = null; throw; }
        }

        internal static void Rebuild() {
            while (Step()) { }
        }

        private static (CatalogIdentity[], string[], string[]) Fresh() {
            (CatalogIdentity[], string[], string[]) inventory = default;
            using var reader = ReadInventory(result => inventory = result);
            while (reader.MoveNext()) { }
            return inventory;
        }

        private static IEnumerator<bool> ReadInventory(Action<(CatalogIdentity[], string[], string[])> publish) {
            InventoryScans++;
            var currentCatalogs = new List<CatalogIdentity>();
            var currentRoots = new List<string>();
            var currentForbidden = new List<string>();
            foreach (var guid in AssetDatabase.FindAssets("t:" + nameof(UISettings))) {
                yield return true;
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (!HasKey(path, UISettings.ResourceName)) continue;
                foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path).OfType<UISettings>()) {
                    AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out string _, out long localId);
                    currentCatalogs.Add(new CatalogIdentity { path = path, name = asset.name, localId = localId });
                }
            }
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab")) {
                yield return true;
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (HasKey(path, UIRoot.PrefabResourceName)) currentRoots.Add(path);
            }
            foreach (var guid in AssetDatabase.FindAssets("", new[] { "Packages/com.riseon.ui" })) {
                yield return true;
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (IsForbidden(path) && !AssetDatabase.IsValidFolder(path)) currentForbidden.Add(path);
            }
            publish((currentCatalogs.OrderBy(identity => identity.path, StringComparer.Ordinal).ThenBy(identity => identity.name, StringComparer.Ordinal).ToArray(),
                currentRoots.OrderBy(path => path, StringComparer.Ordinal).ToArray(), currentForbidden.ToArray()));

            static bool HasKey(string path, string key) {
                var parts = path.Split('/');
                if (parts.Any(part => part.Equals("Editor", StringComparison.OrdinalIgnoreCase) || part.Equals("StreamingAssets", StringComparison.OrdinalIgnoreCase))) return false;
                var resources = path.LastIndexOf("/Resources/", StringComparison.OrdinalIgnoreCase);
                return resources >= 0 && System.IO.Path.ChangeExtension(path.Substring(resources + "/Resources/".Length), null).Equals(key, StringComparison.OrdinalIgnoreCase);
            }
        }

        internal static IEnumerable<SettingsIssue> Issues(bool fresh = false, bool forDraw = false) {
            // GUI discovery is scheduled by asset/object events; explicit validation remains synchronous.
            if (!fresh && !forDraw && dirty) Rebuild();
            var inventory = fresh ? Fresh() : (catalogs, roots, forbidden);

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