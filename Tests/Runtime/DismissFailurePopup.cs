using System;
using System.Threading;
using RiseOn.Core.UI;
using UnityEngine;

namespace RiseOn.UI.Tests {
    public sealed class DismissFailurePopup : Popup<int> {
        public bool ThrowOnDismiss { get; set; }
        public bool FailAfterClose { get; set; }
        public int DismissReads { get; private set; }
        public CancellationToken CapturedToken { get; private set; }
        public int CloseCount { get; private set; }
        public Action Opened { get; set; }
        public Action Closed { get; set; }
        public InvalidOperationException DismissError { get; } = new("Dismissal context is unavailable.");

        public override int DismissResult {
            get {
                DismissReads++;
                if (ThrowOnDismiss) throw DismissError;
                return -1;
            }
        }

        public void Configure() {
            transDuration = .08f;
            transition.Source = RiseOn.Transition.TransitionSource.Custom;
            var blocker = new GameObject("TransitionBlocker", typeof(RectTransform), typeof(RaycastBlocker));
            blocker.transform.SetParent(transform, false);
            transBlocker = blocker.GetComponent<RaycastBlocker>();
        }

        protected override void OnOpen() {
            CapturedToken = OpenToken;
            Opened?.Invoke();
        }

        protected override void OnClose() {
            CloseCount++;
            if (FailAfterClose) ThrowOnDismiss = true;
            Closed?.Invoke();
        }
    }
}