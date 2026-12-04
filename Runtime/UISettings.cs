using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace RiseOn.UI {
    /// <summary>Registers element prefabs, an optional root prefab, and the Back input action.</summary>
    internal sealed class UISettings : ScriptableObject {
        internal const string ResourceName = "RiseOnUISettings";

        [SerializeField] internal GameObject rootPrefab;
        [SerializeField] internal List<UIElement> elements = new();
        [SerializeField] internal InputAction backAction = new(type: InputActionType.Button, binding: "*/{Back}");

        internal static UISettings Load() {
            var asset = Resources.Load<UISettings>(ResourceName);
            return asset ? asset : CreateInstance<UISettings>();
        }
    }
}