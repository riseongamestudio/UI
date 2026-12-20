using System;
using RiseOn.Core.UI;
using UnityEngine;

namespace RiseOn.UI.Tests {
    public sealed class TestPage : Page {
        public Action Opened { get; set; }
        public Action Hidden { get; set; }

        protected override void OnOpen() {
            Opened?.Invoke();
        }

        protected override void OnHidden() {
            Hidden?.Invoke();
            base.OnHidden();
        }

        public void Configure(float duration) {
            coverTransition = new RiseOn.Transition.SuppliedTransition<IPanel> {
                Asset = UnityEditor.AssetDatabase.LoadAssetAtPath<RiseOn.Transition.TransitionPriorityList>("Packages/com.riseon.ui/Runtime/Transitions/UI Page Cover.asset")
            };
            transDuration = duration;
            transition.Source = RiseOn.Transition.TransitionSource.Custom;
            var child = new GameObject("TransitionBlocker", typeof(RectTransform), typeof(RaycastBlocker));
            child.transform.SetParent(transform, false);
            transBlocker = child.GetComponent<RaycastBlocker>();
        }
    }
}