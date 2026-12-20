using System;
using System.Collections.Generic;
using RiseOn.Serialization;
using Sirenix.OdinInspector;
using Sirenix.Serialization;
using UnityEngine;

namespace RiseOn.UI.Tests {
    public sealed class OdinUsageAsset : SerializedScriptableObject {
        [Serializable]
        public sealed class Values {
            public FloatTextGroup Group;
            public FloatTextStyle Style;
            public SerType<Widget> Widget;
            public SerType<IPanel> Panel;
            public List<Values> Children = new();
        }
        [Serializable]
        public sealed class ComputedValues : System.Collections.IEnumerable {
            [NonSerialized] public int Enumerations;
            public System.Collections.IEnumerator GetEnumerator() {
                Enumerations++;
                yield return new Values { Group = (FloatTextGroup)9473 };
            }
        }
        [OdinSerialize, HideInInspector] public Dictionary<string, Values> Data = new();
        [OdinSerialize, HideInInspector] public object Collection;
        public SerType<StubWidget> concreteWidget;
        [OdinSerialize, HideInInspector] public Dictionary<string, SerType<StubWidget>> ConcreteWidgets = new();
        [NonSerialized] public FloatTextGroup Unsaved;
    }
}