using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;

namespace RiseOn.UI {
    /// <summary>The project catalog, preload groups, root variant, and Back action.</summary>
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

        [SerializeField] internal string resourceGroupGuid;
        [SerializeField] internal GameObject rootPrefab;
        [SerializeField] internal List<Element> catalog = new();
        [SerializeField] internal List<Group> groups = new();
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
            var asset = Resources.Load<UISettings>(ResourceName);
            return asset ? asset : CreateInstance<UISettings>();
        }
    }
}