using System;

using System.Collections.Generic;

using System.Linq;

using RiseOn.Core.Editor;

using UnityEditor;

using UnityEditor.SceneManagement;

using UnityEngine;



namespace RiseOn.UI.Editor {

    internal static class UIRootRules {

        private const string PackPrefabPath = "Packages/com.riseon.ui/Runtime/Resources/RiseOnUIRoot.prefab";



        internal static GameObject PackPrefab => AssetDatabase.LoadAssetAtPath<GameObject>(PackPrefabPath);



        /// <summary>A prefab asset whose root object holds a <see cref="UIRoot"/>, a variant of the package root or not.</summary>

        internal static bool IsRoot(GameObject prefab) {

            return prefab != null && UnityEditor.PrefabUtility.IsPartOfPrefabAsset(prefab) && prefab.transform.parent == null && prefab.GetComponent<UIRoot>() != null;

        }



        /// <summary>The paths of every prefab asset that can be the root.</summary>

        internal static IEnumerable<string> Roots() {

            return AssetFindUtility.Paths("t:Prefab").Where(path => IsRoot(AssetDatabase.LoadAssetAtPath<GameObject>(path)));

        }



        internal static bool Missing(UISettings settings) {

            if (settings == null) return true;

            if (settings.customRootView != null) return false;

            using var asset = new SerializedObject(settings);

            using var property = asset.FindProperty(nameof(UISettings.customRootView));


            return property.objectReferenceEntityIdValue != default;


        }



        internal static GameObject Source(UISettings settings) {

            return Missing(settings) ? null : settings.customRootView != null ? settings.customRootView : PackPrefab;

        }



        internal static void Open(UISettings settings) {

            var asset = Source(settings);

            if (asset == null) return;

            AssetDatabase.OpenAsset(asset);

        }



        internal static IEnumerable<SettingsIssue> Issues(UISettings settings) {

            var root = Source(settings);

            if (root == null) {

                yield return new SettingsIssue(BuildTarget.NoTarget, true, Missing(settings) ? "The assigned root prefab is missing. Choose a root prefab again." : "The package UI root prefab is missing. Reinstall com.riseon.ui.");

                yield break;

            }

            foreach (var problem in UIRoot.Problems(root)) yield return Blocking(settings, problem);

            var ui = root.GetComponent<UIRoot>();

            if (ui != null) {

                var layers = ui.Layers();

                foreach (var (name, canvas) in layers) {

                    if (canvas == null || !canvas.transform.IsChildOf(root.transform)) continue;

                    for (var ancestor = canvas.transform; ancestor != null; ancestor = ancestor.parent) {

                        if (ancestor.gameObject.activeSelf) continue;

                        yield return Blocking(settings, $"UI layer {name} has inactive object '{ancestor.name}' in its hierarchy. Keep every UI layer and its ancestors active.");

                        break;

                    }

                }

                if (layers.All(layer => layer.Canvas != null && layer.Canvas.transform.IsChildOf(root.transform)) && OutOfOrder(layers) is { Count: > 0 } late)

                    yield return new SettingsIssue(BuildTarget.NoTarget, false,

                        $"The UI layers do not render in the designed order, bottom to top: {string.Join(", ", layers.Select(layer => layer.Name))}. Out of order: {string.Join(", ", late)}. "

                        + "A layer needs its own Canvas with Override Sorting and a sorting order above the layer before it; a layer under one it should cover cannot cover it, for example the raycastBlocker layer under panel cannot block page input during transitions.",

                        "Open Prefab", () => Open(settings));

            }

            var rootCanvas = root.GetComponent<Canvas>();

            // Validate the saved setting even when a camera canvas currently falls back to Overlay.

            var mode = (RenderMode)(-1);

            if (rootCanvas != null) {

                using var serialized = new SerializedObject(rootCanvas);

                using var property = serialized.FindProperty("m_RenderMode");

                mode = (RenderMode)property.intValue;

            }

            if (rootCanvas == null || mode is not RenderMode.ScreenSpaceOverlay)

                yield return Blocking(settings, "The root Canvas must use Screen Space - Overlay.");



            static SettingsIssue Blocking(UISettings settings, string message) {

                return new SettingsIssue(BuildTarget.NoTarget, true, message, "Open Prefab", () => Open(settings));

            }



            // The layers that do not sort strictly above the one before them, a layer without Override Sorting among them.

            // Unity does not define the order of two canvases with the same sorting, so a tie counts as out of order.

            static List<string> OutOfOrder((string Name, Canvas Canvas)[] layers) {

                var late = new List<string>();

                (int Layer, int Order)? below = null;

                foreach (var (name, canvas) in layers) {

                    var key = (Layer: SortingLayer.GetLayerValueFromID(canvas.sortingLayerID), Order: canvas.sortingOrder);

                    var above = below is null || key.Layer > below.Value.Layer || key.Layer == below.Value.Layer && key.Order > below.Value.Order;

                    if (!canvas.overrideSorting || !above) late.Add(name);

                    else below = key;

                }

                return late;

            }

        }



        internal sealed class VariantPlan {

            internal string path;

            internal GameObject source;

            internal GameObject prefab;



            internal void Apply() {

                var scene = EditorSceneManager.NewPreviewScene();

                GameObject instance = null;

                try {

                    instance = (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(source, scene);

                    prefab = UnityEditor.PrefabUtility.SaveAsPrefabAsset(instance, path);

                    // Overlay Canvas drives scene instances, including their default root overrides.

                    // Normalize the asset itself so every root transform value inherits from the source.

                    var modifications = new List<PropertyModification>(UnityEditor.PrefabUtility.GetPropertyModifications(prefab));

                    modifications.RemoveAll(modification => modification.target == source.transform);

                    UnityEditor.PrefabUtility.SetPropertyModifications(prefab, modifications.ToArray());

                    UnityEditor.PrefabUtility.SavePrefabAsset(prefab);

                    // Complete normalization before callers retain the persistent asset's identity.

                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport | ImportAssetOptions.ForceUpdate);

                    prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);

                    UIEditPlan.Created(prefab, "Create UI root variant");

                } finally {

                    if (instance != null) UnityEngine.Object.DestroyImmediate(instance);

                    EditorSceneManager.ClosePreviewScene(scene);

                }

            }

        }



        internal static VariantPlan PlanVariant(string path) {

            if (!string.IsNullOrEmpty(path) && (System.IO.File.Exists(path) || System.IO.File.Exists(path + ".meta")))

                throw new InvalidOperationException($"The variant path '{path}' is already occupied, possibly by a file left by native Undo. Choose an unused path.");

            if (string.IsNullOrEmpty(path) || !path.StartsWith("Assets/", StringComparison.Ordinal)

                || path.Contains("..", StringComparison.Ordinal) || System.IO.Path.GetExtension(path) is not ".prefab"

                || !AssetDatabase.IsValidFolder(System.IO.Path.GetDirectoryName(path)?.Replace('\\', '/'))

                || System.IO.File.Exists(path) || AssetDatabase.LoadMainAssetAtPath(path) != null || PackPrefab == null) return null;

            return new VariantPlan { path = path, source = PackPrefab };

        }



        internal static GameObject CreateVariant(string path) {

            var variant = PlanVariant(path);

            if (variant == null) return null;

            var plan = new UIEditPlan("Create UI root variant");

            plan.Files(path);

            plan.Create(variant.Apply);

            plan.Apply();

            return variant.prefab;

        }

    }

}