using System;
using RiseOn.Utils.UI;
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
            transDuration = duration;
            var child = new GameObject("TransitionBlocker", typeof(RectTransform), typeof(RaycastBlocker));
            child.transform.SetParent(transform, false);
            transBlocker = child.GetComponent<RaycastBlocker>();
        }
    }
}