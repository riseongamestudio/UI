using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RiseOn.Utils.Editor;
using UnityEditor;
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
        private readonly Dictionary<string, byte[]> files = new(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, bool> directories = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> trees = new(StringComparer.OrdinalIgnoreCase);
        private readonly string name;

        // All pack Record/Request calls pass these seams, including records with no serialized diff.
        internal static int RecordCount { get; private set; }
        internal static int RequestCount { get; private set; }
        internal static Func<UIEditPlan, bool> BeforeApply { get; set; }
        internal string Problem { get; private set; }

        internal static void ResetCounts() { RecordCount = 0; RequestCount = 0; }
        internal static void Record(Object asset, string name) { RecordCount++; Undo.RecordObject(asset, name); }
        internal static void RecordComplete(Object[] assets, string name) { RecordCount++; Undo.RegisterCompleteObjectUndo(assets, name); }
        internal static void Created(Object asset, string name) { RecordCount++; Undo.RegisterCreatedObjectUndo(asset, name); }
        internal static void Request(Object asset) { RequestCount++; DeferredSave.Request(asset); }

        internal bool Reject(string reason) { Problem = reason; return false; }
        internal UIEditPlan(string name) {
            this.name = name;
            // SDK creation can flush any loaded persistent asset through SaveAssets, even outside its output folder.
            // These disk snapshots are transient and planning only reads bytes.
            foreach (var asset in LoadedAssets())
                Files(AssetDatabase.GetAssetPath(asset));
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

        internal void Files(params string[] paths) {
            foreach (var path in paths.Where(path => !string.IsNullOrEmpty(path))) {
                Capture(path);
                Capture(path + ".meta");
                for (var parent = Path.GetDirectoryName(path); !string.IsNullOrEmpty(parent); parent = Path.GetDirectoryName(parent)) {
                    directories.TryAdd(parent, Directory.Exists(parent));
                    Capture(parent + ".meta");
                }
            }
        }

        // SDK creation can choose several paths. Capture the declared output tree, including absent files.
        internal void Tree(string path) {
            trees.Add(path);
            directories.TryAdd(path, Directory.Exists(path));
            Files(path);
            if (!Directory.Exists(path)) return;
            foreach (var directory in Directory.GetDirectories(path, "*", SearchOption.AllDirectories)) directories.TryAdd(directory, true);
            foreach (var file in Directory.GetFiles(path, "*", SearchOption.AllDirectories)) Capture(file);
        }

        private static IEnumerable<Object> LoadedAssets() {
            // SaveAssets also flushes dirty prefab components and other persistent native objects.
            return Resources.FindObjectsOfTypeAll<Object>().Where(asset => EditorUtility.IsPersistent(asset)
                && (asset is ScriptableObject || EditorUtility.IsDirty(asset)));
        }

        private void Capture(string path) {
            if (!files.ContainsKey(path)) files.Add(path, File.Exists(path) ? File.ReadAllBytes(path) : null);
        }

        internal void Apply() {
            if (Problem != null) throw new InvalidOperationException(Problem);
            if (BeforeApply?.Invoke(this) is false) return;
            var targets = objects.Distinct().ToArray();
            // Native Undo notifies SDK listeners, which can dirty other loaded assets even on rollback.
            var dirty = LoadedAssets().Cast<Object>()
                .Concat(targets).Distinct().ToDictionary(asset => asset, EditorUtility.IsDirty);
            var snapshots = dirty.Keys.ToDictionary(asset => asset, asset => new SerializedObject(asset));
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
            } catch {
                Undo.FlushUndoRecordObjects();
                Undo.RevertAllDownToGroup(undo);
                RestoreFiles(files, directories, trees);
                // Import and SDK Undo listeners can overwrite unsaved values or serialized hash fields.
                // Keep each original serialized stream frozen until rollback is fully imported.
                foreach (var snapshot in snapshots.Where(snapshot => snapshot.Key != null)) {
                    using var restored = new SerializedObject(snapshot.Key);
                    var property = snapshot.Value.GetIterator();
                    var enter = true;
                    while (property.Next(enter)) {
                        if (restored.FindProperty(property.propertyPath)?.contentHash != property.contentHash) restored.CopyFromSerializedProperty(property);
                        enter = false;
                    }
                    if (restored.hasModifiedProperties) restored.ApplyModifiedPropertiesWithoutUndo();
                }
                foreach (var target in dirty.Where(target => target.Key != null)) {
                    if (target.Value) EditorUtility.SetDirty(target.Key);
                    else EditorUtility.ClearDirty(target.Key);
                }
                throw;
            } finally {
                // Bytes and resolved assets belong only to this invocation, never an Undo receipt or registry.
                foreach (var snapshot in snapshots.Values) snapshot.Dispose();
                files.Clear();
                directories.Clear();
                trees.Clear();
                objects.Clear();
                creations.Clear();
                changes.Clear();
                Undo.IncrementCurrentGroup();
            }

            static void RestoreFiles(Dictionary<string, byte[]> files, Dictionary<string, bool> directories, HashSet<string> trees) {
                var refresh = false;
                foreach (var tree in trees.Where(Directory.Exists)) {
                    foreach (var directory in Directory.GetDirectories(tree, "*", SearchOption.AllDirectories)) directories.TryAdd(directory, false);
                    foreach (var path in Directory.GetFiles(tree, "*", SearchOption.AllDirectories)) files.TryAdd(path, null);
                }
                foreach (var file in files) {
                    if (file.Value == null) {
                        if (!File.Exists(file.Key)) continue;
                        File.Delete(file.Key);
                    } else {
                        // In particular, do not try to rewrite an unchanged file held with FileShare.Read.
                        if (File.Exists(file.Key) && File.ReadAllBytes(file.Key).SequenceEqual(file.Value)) continue;
                        Directory.CreateDirectory(Path.GetDirectoryName(file.Key)!);
                        File.WriteAllBytes(file.Key, file.Value);
                    }
                    refresh |= !Path.GetFullPath(file.Key).StartsWith(Path.GetFullPath("Library") + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
                }
                foreach (var directory in directories.Where(pair => !pair.Value).OrderByDescending(pair => pair.Key.Length)) {
                    if (Directory.Exists(directory.Key) && !Directory.EnumerateFileSystemEntries(directory.Key).Any()) Directory.Delete(directory.Key);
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