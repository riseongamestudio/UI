using System;
using RiseOn.Transition;
using UnityEditor;
using UnityEngine;

namespace RiseOn.UI.Editor {
    /// <summary>Assigns serialized package references when authoring elements.</summary>
    [InitializeOnLoad]
    internal static class UITransitionAssets {
        internal const string Folder = "Packages/com.riseon.ui/Runtime/Transitions/";

        static UITransitionAssets() {
            UIElement.setupTransition = element => {
                using var serialized = new SerializedObject(element);
                using var transition = serialized.FindProperty(nameof(UIElement.transition));
                var field = (AssignedTransition)transition.boxedValue;
                var changed = false;
                if (element.Cover is { Source: TransitionSource.Asset, Asset: null } cover) {
                    cover.Asset = Load("Page Cover");
                    using var property = serialized.FindProperty(nameof(Page<Unit>.coverTransition));
                    property.boxedValue = cover;
                    changed = true;
                }
                if (field.Source is TransitionSource.Asset && field.Asset == null) {
                    var name = element switch {
                        IPage => "Page Show",
                        IPopup => "Popup Show",
                        Hud => "Hud Show",
                        Widget => "Widget Show",
                        Toast => "Toast Show",
                        BusyIndicator => "BusyIndicator Fade",
                        _ => null
                    };
                    if (name != null) {
                        field.Asset = Load(name) as TransitionSingle;
                        transition.boxedValue = field;
                        changed = true;
                    }
                }
                if (changed) serialized.ApplyModifiedPropertiesWithoutUndo();
            };
            BusyIndicatorLayer.setupTransitions = layer => {
                Assign(layer.fade, "BusyIndicator Fade");
                Assign(layer.slideIn, "BusyIndicator Slide In");
                Assign(layer.slideOut, "BusyIndicator Slide Out");
                Assign(layer.scale, "BusyIndicator Scale");
            };
            FloatTextStyle.editorDefaults = () => {
                var settings = UISettingsProvider.Find();
                var prefab = settings != null ? UIRootRules.Source(settings) : UIRootRules.PackPrefab;
                return prefab != null ? prefab.GetComponent<UIRoot>() : null;
            };

            static void Assign(SuppliedTransition<UIElement> field, string name) {
                if (field.Source is TransitionSource.Asset && field.Asset == null) field.Asset = Load(name);
            }
        }

        internal static TransitionAsset Load(string name) => AssetDatabase.LoadAssetAtPath<TransitionAsset>(Folder + "UI " + name + ".asset");
    }
}