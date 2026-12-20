using System;
using RiseOn.Core.UI;
using UnityEngine;

namespace RiseOn.UI.Scene.Tests {
    public sealed class UISceneTestPopup : Popup<int> {
        internal int backCount;
        internal Action hidden;
        public override int DismissResult => -1;

        public void Configure() {
            transDuration = .5f;
            var blocker = new GameObject("TransitionBlocker", typeof(RectTransform), typeof(RaycastBlocker));
            blocker.transform.SetParent(transform, false);
            transBlocker = blocker.GetComponent<RaycastBlocker>();
            SetupEditor();
        }

        protected override void OnHidden() { hidden?.Invoke(); }

        protected override Cysharp.Threading.Tasks.UniTask OnBackAsync(bool isAlone) {
            backCount++;
            return base.OnBackAsync(isAlone);
        }
    }
}