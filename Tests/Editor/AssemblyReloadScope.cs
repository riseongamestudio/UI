using System;
using UnityEditor;

namespace RiseOn.UI.Editor.Tests {
    internal sealed class AssemblyReloadScope : IDisposable {
        private bool disposed;

        internal AssemblyReloadScope() => EditorApplication.LockReloadAssemblies();

        public void Dispose() {
            if (disposed) return;
            disposed = true;
            EditorApplication.UnlockReloadAssemblies();
        }
    }
}