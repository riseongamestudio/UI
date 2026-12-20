using System;
using System.Threading;
using Cysharp.Threading.Tasks;
using RiseOn.Core.UI;
using UnityEngine;

namespace RiseOn.UI.Tests {
    public sealed class TestPopup : Popup<int> {
        public int OpenCount { get; private set; }
        public int CloseCount { get; private set; }
        public int BackCount { get; private set; }
        public CancellationToken CapturedToken { get; private set; }
        public CancellationToken CloseToken { get; private set; }
        public UniTaskCompletionSource BackGate { get; set; }
        public Action Closed { get; set; }
        public Action Opened { get; set; }
        public Action<float> Transitioned { get; set; }
        public Action Hidden { get; set; }
        public int PrefabMarker;
        public static Action Creating;

        protected override void Awake() {
            base.Awake();
            Creating?.Invoke();
        }
        public override int DismissResult => -1;

        public void Configure(float duration) {
            transDuration = duration;
            transition.Source = RiseOn.Transition.TransitionSource.Custom;
            var child = new GameObject("TransitionBlocker", typeof(RectTransform), typeof(RaycastBlocker));
            child.transform.SetParent(transform, false);
            transBlocker = child.GetComponent<RaycastBlocker>();
        }

        protected override void OnOpen() {
            OpenCount++;
            CapturedToken = OpenToken;
            Opened?.Invoke();
        }

        protected override void OnClose() {
            CloseToken = OpenToken;
            if (!CapturedToken.IsCancellationRequested) throw new InvalidOperationException("OpenToken was not canceled before OnClose.");
            CloseCount++;
            Closed?.Invoke();
        }

        protected override void OnTransition(float t) {
            Transitioned?.Invoke(t);
            base.OnTransition(t);
        }

        protected override void OnHidden() {
            Hidden?.Invoke();
            base.OnHidden();
        }

        protected override async UniTask OnBackAsync(bool isAlone) {
            BackCount++;
            if (BackGate is not null) await BackGate.Task;
            await base.OnBackAsync(isAlone);
        }
    }
}