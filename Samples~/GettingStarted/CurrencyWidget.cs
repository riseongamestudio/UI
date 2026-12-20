using UnityEngine;
using UnityEngine.UI;

namespace RiseOn.UI.Samples {
    public sealed class CurrencyWidget : Widget {
        [SerializeField] private Text balance;

        private void OnEnable() {
            DemoWallet.Changed += Refresh;
            Refresh();
        }

        private void OnDisable() {
            DemoWallet.Changed -= Refresh;
        }

        private void Refresh() {
            balance.text = "Coins  " + DemoWallet.Coins;
            DemoWallet.ViewReads++;
        }

        public override void SetupEditor() {
            base.SetupEditor();
            balance = GetComponentInChildren<Text>(true);
        }
    }
}