using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using RiseOn.Core.Editor;
using UnityEditor;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RiseOn.UI.Editor {
    /// <summary>A short-lived, fully resolved edit.<br/>
    /// Plan must not change serialized asset data, files outside Library, dirty state, Undo, or save requests.<br/>
    /// SDK memory caches, derived files in Library, and the SDK's one-time Addressables settings migration are allowed.<br/>
    /// Apply rolls back objects and captured files on failure; file edits never enter native Undo history.</summary>
    internal sealed class UIEditPlan {
        private readonly List<Object> objects = new();
        private readonly List<Action> creations = new();
        private readonly List<Action> changes = new();
        private readonly List<Action> committed = new();
        private readonly Dictionary<string, byte[]> files = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, bool> directories = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> trees = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> existingTreeFiles = new(StringComparer.OrdinalIgnoreCase);
        private readonly string name;
        private bool guardsGlobalSaves;

        // All pack Record/Request calls pass these seams, including records with no serialized diff.
        internal static int RecordCount { get; private set; }
        internal static int RequestCount { get; private set; }
        internal static Func<UIEditPlan, bool> BeforeApply { get; set; }
        internal static Action<Object> snapshotting;
        internal static Action<string> capturingFile;
        internal string Problem { get; private set; }

        internal static void ResetCounts() { RecordCount = 0; RequestCount = 0; }
        internal static void Record(Object asset, string name) { RecordCount++; Undo.RecordObject(asset, name); }
        internal static void RecordComplete(Object[] assets, string name) { RecordCount++; Undo.RegisterCompleteObjectUndo(assets, name); }
        internal static void Created(Object asset, string name) { RecordCount++; Undo.RegisterCreatedObjectUndo(asset, name); }
        internal static void Request(Object asset) { RequestCount++; DeferredSave.Request(asset); }

        internal bool Reject(string reason) { Problem = reason; return false; }
        internal UIEditPlan(string name) {
            this.name = name;
        }

        internal bool HasChanges => creations.Count > 0 || changes.Count > 0 || committed.Count > 0;
        // CLI plans serialize evidence only. Never retain a live transaction across requests.
        internal List<FileChange> PreviewFiles() {
            if (!HasChanges) return new List<FileChange>();
            return files.Select(file => new FileChange(file.Key, Hash(file.Value), "", "write"))
                .Concat(trees.Select(tree => new FileChange(tree, TreeHash(tree), "", "writeTree")))
                .OrderBy(change => change.path, StringComparer.Ordinal).ThenBy(change => change.operation, StringComparer.Ordinal).ToList();
        }
        internal string ReviewToken() => Hash(Encoding.UTF8.GetBytes(
            string.Join("\n", objects.Where(asset => asset != null).Select(asset => AssetDatabase.GetAssetPath(asset) + ":" + EditorJsonUtility.ToJson(asset))) + "\n" +
            string.Join("\n", PreviewFiles().Select(file => file.path + ":" + file.beforeHash + ":" + file.operation))));
        internal void Merge(UIEditPlan other) {
            if (other == null) return;
            if (other.Problem != null) throw new InvalidOperationException(other.Problem);
            Touch(other.objects.ToArray());
            foreach (var file in other.files) files.TryAdd(file.Key, file.Value);
            foreach (var directory in other.directories) directories.TryAdd(directory.Key, directory.Value);
            trees.UnionWith(other.trees); existingTreeFiles.UnionWith(other.existingTreeFiles);
            creations.AddRange(other.creations); changes.AddRange(other.changes); committed.AddRange(other.committed);
            guardsGlobalSaves |= other.guardsGlobalSaves;
        }
        internal static string TreeHash(string path) => Hash(Encoding.UTF8.GetBytes(!Directory.Exists(path) ? "absent" : string.Join("\n",
            Directory.GetFiles(path, "*", SearchOption.AllDirectories).OrderBy(file => file, StringComparer.Ordinal)
                .Select(file => file.Replace('\\', '/') + ":" + Hash(File.ReadAllBytes(UIFilePath.ForIO(file)))))));
        internal static string Hash(byte[] bytes) {
            if (bytes == null) return "";
            using var hash = SHA256.Create();
            return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        // SDK creation/schema operations can call SaveAssets; restrict them to the declared footprint.
        internal void GuardGlobalSaves() {
            if (guardsGlobalSaves) return;
            guardsGlobalSaves = true;
        }

        internal void Touch(params Object[] assets) {
            foreach (var asset in assets.Where(asset => asset != null)) {
                if (objects.Contains(asset)) continue;
                objects.Add(asset);
                var path = AssetDatabase.GetAssetPath(asset);
                if (!string.IsNullOrEmpty(path)) Files(path);
            }
        }

        internal void Create(Action creation) { creations.Add(creation); }
        internal void Change(Action change) { changes.Add(change); }
        // Persistence follows native Undo's dirty marking, while still inside rollback/save scopes.
        internal void AfterCommit(Action save) { committed.Add(save); }

        internal void Files(params string[] paths) {
            foreach (var original in paths.Where(path => !string.IsNullOrEmpty(path))) {
                var path = original.Replace('\\', '/');
                Capture(path);
                Capture(path + ".meta");
                for (var parent = Path.GetDirectoryName(path); !string.IsNullOrEmpty(parent); parent = Path.GetDirectoryName(parent)) {
                    var normalized = parent.Replace('\\', '/');
                    directories.TryAdd(normalized, Directory.Exists(normalized));
                    Capture(normalized + ".meta");
                }
            }
        }

        // Inventory existing names so SDK creation may save new outputs without reading or saving unrelated files.
        internal void Tree(string path) {
            path = path.Replace('\\', '/');
            if (!trees.Add(path)) return;
            directories.TryAdd(path, Directory.Exists(path));
            Files(path);
            if (!Directory.Exists(path)) return;
            foreach (var directory in Directory.GetDirectories(path, "*", SearchOption.AllDirectories)) directories.TryAdd(directory.Replace('\\', '/'), true);
            foreach (var file in Directory.GetFiles(path, "*", SearchOption.AllDirectories)) existingTreeFiles.Add(file.Replace('\\', '/'));
        }

        private void Capture(string path) {
            path = path.Replace('\\', '/');
            if (!files.ContainsKey(path)) {
                capturingFile?.Invoke(path);
                files.Add(path, File.Exists(path) ? File.ReadAllBytes(UIFilePath.ForIO(path)) : null);
            }
        }

        internal void Apply() {
            if (Problem != null) throw new InvalidOperationException(Problem);
            if (BeforeApply?.Invoke(this) is false) return;
            var targets = objects.Distinct().ToArray();
            // Native Undo notifies SDK listeners, which can dirty other loaded assets even on rollback.
            var dirty = targets.ToDictionary(asset => asset, EditorUtility.IsDirty);
            // Addressables marks its settings dirty on every native Undo notification, even an unrelated rollback.
            // Capture only that listener's dirty flags; never snapshot unrelated serialized objects or files.
            var undoObservers = Resources.FindObjectsOfTypeAll<AddressableAssetSettings>()
                .Where(EditorUtility.IsPersistent).ToDictionary(asset => asset, EditorUtility.IsDirty);
            using var saveScope = guardsGlobalSaves ? new UIEditPlanSaves.Scope(files.Keys, trees, existingTreeFiles) : null;
            var snapshots = new Dictionary<Object, SerializedObject>();
            try {
                foreach (var asset in dirty.Keys) {
                    snapshotting?.Invoke(asset);
                    snapshots.Add(asset, new SerializedObject(asset));
                }
            } catch {
                foreach (var snapshot in snapshots.Values) snapshot.Dispose();
                throw;
            }
            Undo.IncrementCurrentGroup();
            var undo = Undo.GetCurrentGroup();
            Undo.SetCurrentGroupName(name);
            try {
                // Native Redo must recreate assets before deserializing references to them.
                foreach (var creation in creations) creation();
                if (targets.Length > 0) RecordComplete(targets, name);
                foreach (var change in changes) change();
                Undo.FlushUndoRecordObjects();
                Undo.CollapseUndoOperations(undo);
                foreach (var save in committed) save();
            } catch {
                Undo.FlushUndoRecordObjects();
                Undo.RevertAllDownToGroup(undo);
                RestoreFiles(files, directories, trees, existingTreeFiles);
                // Import and SDK Undo listeners can overwrite unsaved values or serialized hash fields.
                // Keep each original serialized stream frozen until rollback is fully imported.
                foreach (var snapshot in snapshots.Where(snapshot => snapshot.Key != null)) {
                    using var restored = new SerializedObject(snapshot.Key);
                    using var property = snapshot.Value.GetIterator();
                    var enter = true;
                    while (property.Next(enter)) {
                        using var current = restored.FindProperty(property.propertyPath);
                        if (current?.contentHash != property.contentHash) restored.CopyFromSerializedProperty(property);
                        enter = false;
                    }
                    if (restored.hasModifiedProperties) restored.ApplyModifiedPropertiesWithoutUndo();
                }
                foreach (var target in dirty.Where(target => target.Key != null)) {
                    if (target.Value) EditorUtility.SetDirty(target.Key);
                    else EditorUtility.ClearDirty(target.Key);
                }
                foreach (var observer in undoObservers.Where(observer => observer.Key != null && !dirty.ContainsKey(observer.Key))) {
                    if (EditorUtility.IsDirty(observer.Key) == observer.Value) continue;
                    if (observer.Value) EditorUtility.SetDirty(observer.Key);
                    else EditorUtility.ClearDirty(observer.Key);
                }
                throw;
            } finally {
                // Bytes and resolved assets belong only to this invocation, never an Undo receipt or registry.
                foreach (var snapshot in snapshots.Values) snapshot.Dispose();
                files.Clear();
                directories.Clear();
                trees.Clear();
                existingTreeFiles.Clear();
                objects.Clear();
                creations.Clear();
                changes.Clear();
                committed.Clear();
                Undo.IncrementCurrentGroup();
                UISettingsValidation.Invalidate();
            }

            static void RestoreFiles(Dictionary<string, byte[]> files, Dictionary<string, bool> directories, HashSet<string> trees, HashSet<string> existingTreeFiles) {
                var refresh = false;
                foreach (var tree in trees.Where(Directory.Exists)) {
                    foreach (var directory in Directory.GetDirectories(tree, "*", SearchOption.AllDirectories)) directories.TryAdd(directory.Replace('\\', '/'), false);
                    foreach (var path in Directory.GetFiles(tree, "*", SearchOption.AllDirectories)) {
                        var normalized = path.Replace('\\', '/');
                        if (!existingTreeFiles.Contains(normalized)) files.TryAdd(normalized, null);
                    }
                }
                foreach (var file in files) {
                    if (file.Value == null) {
                        if (!File.Exists(file.Key)) continue;
                        File.Delete(UIFilePath.ForIO(file.Key));
                    } else {
                        // In particular, do not try to rewrite an unchanged file held with FileShare.Read.
                        if (File.Exists(file.Key) && File.ReadAllBytes(UIFilePath.ForIO(file.Key)).SequenceEqual(file.Value)) continue;
                        Directory.CreateDirectory(UIFilePath.ForIO(Path.GetDirectoryName(file.Key)!));
                        File.WriteAllBytes(UIFilePath.ForIO(file.Key), file.Value);
                    }
                    refresh |= !Path.GetFullPath(file.Key).StartsWith(Path.GetFullPath("Library") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
                }
                foreach (var directory in directories.Where(pair => !pair.Value).OrderByDescending(pair => pair.Key.Length)) {
                    if (Directory.Exists(directory.Key) && !Directory.EnumerateFileSystemEntries(directory.Key).Any()) Directory.Delete(UIFilePath.ForIO(directory.Key));
                }
                // Undo creation leaves physical shells behind, even when LoadMainAssetAtPath returns null.
                if (refresh) AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            }
        }

        internal static UIEditPlan Settings(UISettings settings, string name, Action change) {
            if (settings == null) return null;
            var plan = new UIEditPlan(name);
            plan.Touch(settings);
            plan.Change(() => {
                change();
                EditorUtility.SetDirty(settings);
                Request(settings);
            });
            return plan;
        }
    }
}