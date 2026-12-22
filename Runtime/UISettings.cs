using Sirenix.OdinInspector;
using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using RiseOn.Serialization;
using UnityEngine.InputSystem;

namespace RiseOn.UI {
    /// <summary>The project catalog, preload groups, root variant, and Back action.</summary>
    [HideMonoScript]
    internal sealed class UISettings : ScriptableObject {
        internal const string ResourceName = "RiseOnUISettings";

        [Serializable]
        internal sealed class Element {
            [SerializeField] internal string guid;
            [SerializeField] internal string typeName;
            [SerializeField] internal string assemblyName;
        }

        [Serializable]
        internal sealed class Group {
            [SerializeField] internal int number;
            [SerializeField] internal string name;
            [SerializeField] internal List<string> elementGuids = new();
        }

        [Serializable]
        internal sealed class FloatTextGroupDefinition {
            [SerializeField] internal int number;
            [SerializeField] internal string name;
            [SerializeField] internal FloatTextOverlap overlap;
            [SerializeField, MinValue(0)] internal float gap;
        }

        [SerializeField] internal List<FloatTextGroupDefinition> floatTextGroups = new();

        [Serializable]
        internal sealed class ScenePreload {
            [SerializeField] internal string sceneGuid;
            [SerializeField] internal SerType<Hud> hud;
            [SerializeField] internal List<UIGroup> groups = new();
        }

        [SerializeField] internal string resourceGroupGuid;
        [SerializeField] internal GameObject customRootView;
        [SerializeField] internal List<Element> catalog = new();
        [SerializeField] internal List<Group> groups = new();
        [SerializeField] internal List<ScenePreload> scenePreloads = new();
        [SerializeField] internal InputAction backAction = new(name: "Back", type: InputActionType.Button, binding: "*/{Back}");

        // Only the PlayMode regression harness registers scene templates through this nonserialized hook.
        [NonSerialized] internal readonly List<UIElement> testPrefabs = new();

        internal int NewGroupNumber() {
            while (true) {
                var number = BitConverter.ToInt32(Guid.NewGuid().ToByteArray(), 0) & int.MaxValue;
                if (number > 0 && groups.All(group => group.number != number)) return number;
            }
        }

        internal static UISettings Load() {
            var assets = Resources.LoadAll<UISettings>(ResourceName);
            if (assets.Length > 1) throw new InvalidOperationException($"Resources key '{ResourceName}' has more than one UI settings asset. Keep exactly one before initializing UISdk.");
            return assets.Length is 1 ? assets[0] : CreateInstance<UISettings>();
        }
    }
}