using System;
using UnityEngine;

namespace RiseOn.UI.Samples {
    public static class DemoWallet {
        public static int Coins { get; private set; }
        public static int ViewReads { get; internal set; }
        public static event Action Changed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void Reset() {
            Coins = 100;
            ViewReads = 0;
            Changed = null;
        }

        public static void Add(int amount) {
            Coins += amount;
            Changed?.Invoke();
        }
    }
}