using System;
using UnityEngine;

namespace RiseOn.UI.Editor.Tests {
    public sealed class UsageGraphAsset : ScriptableObject {
        [Serializable]
        public sealed class Node {
            public UIGroup Group;
            [SerializeReference] public Node Next;
        }
        [SerializeReference] public Node Graph;
        public string Text;
    }
}