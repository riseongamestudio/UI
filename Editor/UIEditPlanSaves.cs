using System;
using System.Collections.Generic;
using System.Linq;
using UnityEditor;

namespace RiseOn.UI.Editor {
    /// <summary>Limits synchronous SDK SaveAssets calls to the active edit's declared outputs.</summary>
    internal sealed class UIEditPlanSaves : AssetModificationProcessor {
        private static Scope current;

        internal sealed class Scope : IDisposable {
            private readonly Scope parent;
            private readonly HashSet<string> files;
            private readonly string[] trees;
            private readonly HashSet<string> existing;

            internal Scope(IEnumerable<string> files, IEnumerable<string> trees, IEnumerable<string> existing) {
                this.files = files.Select(path => path.Replace('\\', '/')).ToHashSet(StringComparer.OrdinalIgnoreCase);
                this.trees = trees.Select(path => path.Replace('\\', '/').TrimEnd('/') + "/").ToArray();
                this.existing = existing.Select(path => path.Replace('\\', '/')).ToHashSet(StringComparer.OrdinalIgnoreCase);
                parent = current;
                current = this;
            }

            internal bool Allows(string path) {
                path = path.Replace('\\', '/');
                return (files.Contains(path) || !existing.Contains(path) && trees.Any(tree => path.StartsWith(tree, StringComparison.OrdinalIgnoreCase)))
                    && (parent == null || parent.Allows(path));
            }

            public void Dispose() {
                if (current != this) throw new InvalidOperationException("SDK save scopes must close in order.");
                current = parent;
            }
        }

        private static string[] OnWillSaveAssets(string[] paths) {
            return current == null ? paths : paths.Where(current.Allows).ToArray();
        }
    }
}