using System;
using UnityEngine;

namespace RiseOn.UI.Scene.Tests {
    public sealed class UISceneActivationProbe : MonoBehaviour {
        internal static Action activated;
        private void Awake() { activated?.Invoke(); }
    }
}