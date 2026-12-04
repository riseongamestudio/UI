using System;

namespace RiseOn.UI {
    public readonly struct Unit : IEquatable<Unit> {
        public static readonly Unit Default = default;

        public bool Equals(Unit other) {
            return true;
        }

        public override bool Equals(object obj) {
            return obj?.GetType() == typeof(Unit);
        }

        public override int GetHashCode() {
            return 0;
        }

        public static bool operator ==(Unit left, Unit right) {
            return true;
        }

        public static bool operator !=(Unit left, Unit right) {
            return false;
        }

        public override string ToString() {
            return "()";
        }
    }
}