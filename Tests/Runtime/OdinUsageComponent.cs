using System.Collections.Generic;
using Sirenix.OdinInspector;
using Sirenix.Serialization;
using UnityEngine;

namespace RiseOn.UI.Tests {
    public sealed class OdinUsageComponent : SerializedMonoBehaviour {
        public UIGroup Group;
        [OdinSerialize, HideInInspector] public Dictionary<string, OdinUsageAsset.Values> Data = new();
    }
}