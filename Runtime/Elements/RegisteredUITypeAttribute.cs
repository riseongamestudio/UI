using System;
using RiseOn.Serialization;

namespace RiseOn.UI {
    /// <summary>Uses the standard SerType drawer with the current UI catalog as its policy.</summary>
    internal sealed class RegisteredUITypeAttribute : ReferenceTypePolicyAttribute {
        internal static Func<Type, bool> isRegistered;

        public RegisteredUITypeAttribute(Type contract) : base(contract) { }

        public override bool Allows(Type type) {
            return type is not null && ReferenceType.IsAssignableFrom(type) && (isRegistered?.Invoke(type) ?? false);
        }
    }
}