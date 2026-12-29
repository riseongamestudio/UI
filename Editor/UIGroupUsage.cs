using System;
using System.Collections;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Linq;
using RiseOn.Serialization;
using RiseOn.Core.Editor;
using Sirenix.OdinInspector;
using Sirenix.OdinInspector.Editor;
using Sirenix.Serialization;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;


namespace RiseOn.UI.Editor {
    [InitializeOnLoad]
    internal static class UIGroupUsage {
        internal sealed class Use {
            internal Type kind;
            internal int number;
            internal Type element;
            internal string path;
            internal UnityEngine.EntityId owner;
            internal string propertyPath;
        }
        // Only identities and descriptions are cached. Never retain project assets or PropertyTrees.
        private static List<Use> uses = new();
        private static readonly string[] groupNames = Enum.GetNames(typeof(UIGroup));
        private static readonly string[] floatTextNames = Enum.GetNames(typeof(FloatTextGroup));
        private static bool publish;
        private static int revision;
        private sealed class Validation {
            internal int revision = -1;
            internal string settings;
            internal SettingsIssue[] issues;
        }
        private static readonly ConditionalWeakTable<UISettings, Validation> validations = new();
        internal static int ValidatedUses { get; private set; }
        internal static Action<string> inspecting;
        internal static Action<SerializedProperty> propertyVisited;
        internal static int PropertyTreeCount { get; private set; }
        private static readonly Dictionary<string, (Hash128 hash, List<Use> uses)> files = new();
        private static readonly HashSet<GUID> edited = new();
        private static List<Use> liveUses = new();
        private static IEnumerator inventory;
        private static IEnumerator scenes;
        private static bool inventoryDirty = true;
        private static bool scenesDirty = true;

        static UIGroupUsage() {
            EditorApplication.projectChanged += Invalidate;
            Undo.undoRedoPerformed += Invalidate;
            ObjectChangeEvents.changesPublished += Changed;
            EditorSceneManager.sceneOpened += (_, _) => Invalidate();
            EditorSceneManager.sceneClosed += _ => Invalidate();
            PrefabStage.prefabStageOpened += _ => Invalidate();
            PrefabStage.prefabStageClosing += _ => Invalidate();
        }

        internal static void Invalidate() {
            inventory = null;
            inventoryDirty = true;
            InvalidateScenes();
        }

        private static void InvalidateScenes() {
            scenes = null;
            scenesDirty = true;
            UISettingsValidation.Schedule();
        }

        private static void Changed(ref ObjectChangeEventStream changes) {
            for (var i = 0; i < changes.length; ++i) {
                switch (changes.GetEventType(i)) {
                    case ObjectChangeKind.ChangeGameObjectOrComponentProperties:
                        changes.GetChangeGameObjectOrComponentPropertiesEvent(i, out var property);
                        if (!UISettingsValidation.Open || EditorUtility.EntityIdToObject(property.entityId) is MonoBehaviour) InvalidateScenes();
                        break;
                    case ObjectChangeKind.ChangeAssetObjectProperties:
                        changes.GetChangeAssetObjectPropertiesEvent(i, out var asset);
                        // Unsaved edits do not change the dependency hash.
                        edited.Add(asset.guid);
                        UISettingsValidation.Schedule();
                        break;
                    case ObjectChangeKind.CreateAssetObject:
                    case ObjectChangeKind.DestroyAssetObject:
                        Invalidate();
                        break;
                    default:
                        InvalidateScenes();
                        break;
                }
            }
        }

        internal static SortedSet<string> Find(int number) => FindEnum(typeof(UIGroup), number, Enum.GetName(typeof(UIGroup), number));
        internal static SortedSet<string> FindFloatText(int number, string name) => FindEnum(typeof(FloatTextGroup), number, Enum.GetName(typeof(FloatTextGroup), number) ?? name);

        private static SortedSet<string> FindEnum(Type kind, int number, string name) {
            Rebuild();
            var result = new SortedSet<string>(uses.Where(use => use.kind == kind && use.number == number).Select(use => use.path), StringComparer.Ordinal);
            if (name != null) foreach (var path in CodeRename.Preview(kind, new[] { (name, "__RiseOnRemoved_" + number) }).Paths) result.Add(path);
            return result;
        }

        internal static SortedSet<string> FindElement(UISettings settings, UISettings.Element element) {
            Rebuild();
            var types = UnityEditor.TypeCache.GetTypesDerivedFrom<UIElement>().Where(type => type.FullName == element.typeName
                && type.Assembly.GetName().Name == element.assemblyName).ToHashSet();
            if (UICatalogEditor.Panel(element.guid) is { } prefab) types.Add(prefab.GetType());
            var result = new SortedSet<string>(uses.Where(use => use.element != null && types.Contains(use.element)).Select(use => use.path), StringComparer.Ordinal);
            foreach (var group in settings.groups.Where(group => group.elementGuids.Contains(element.guid))) result.Add($"Preload group {group.name} ({group.number})");
            return result;
        }

        internal static IEnumerable<SettingsIssue> Issues(UISettings settings) {
            var serialized = JsonUtility.ToJson(settings);
            var validation = validations.GetValue(settings, _ => new Validation());
            if (validation.revision != revision || validation.settings != serialized) {
                var groups = settings.groups.Select(group => group.number).ToHashSet();
                var floatText = settings.floatTextGroups.Select(group => group.number).ToHashSet();
                var elements = settings.catalog.Select(element => UICatalogEditor.Panel(element.guid)?.GetType()).ToHashSet();
                var issues = new List<SettingsIssue>();
                foreach (var use in uses) {
                    ValidatedUses++;
                    if (use.kind == typeof(UIGroup) && use.number != 0 && !groups.Contains(use.number))
                        issues.Add(Issue($"{use.path}: UIGroup {use.number} is not registered."));
                    if (use.kind == typeof(FloatTextGroup) && use.number != 0 && !floatText.Contains(use.number))
                        issues.Add(Issue($"{use.path}: FloatTextGroup {use.number} is not registered."));
                    if (use.element != null && !elements.Contains(use.element))
                        issues.Add(Issue($"{use.path}: element type {use.element.FullName} is not registered."));
                }
                validation.issues = issues.ToArray();
                validation.revision = revision;
                validation.settings = serialized;
            }
            return validation.issues;

            static SettingsIssue Issue(string message) => new(BuildTarget.NoTarget, true, message, "Open UI settings", UISettingsProvider.Open);
        }

        // Builds and destructive actions cannot wait for the next editor change notification.
        internal static void Rebuild() {
            files.Clear();
            edited.Clear();
            Invalidate();
            while (Step()) { }
        }

        internal static bool Step() {
            if (inventoryDirty) {
                inventory ??= ScanFiles();
                // An iterator that threw reports its end next time. Start over instead of publishing half a scan.
                try { if (inventory.MoveNext()) return true; } catch { inventory = null; throw; }
                inventory = null;
                inventoryDirty = false;
                publish = true;
                return true;
            }
            if (edited.Count != 0) {
                var guid = edited.First();
                edited.Remove(guid);
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (files.Remove(path)) {
                    ReadFile(path);
                    publish = true;
                }
                return true;
            }
            if (scenesDirty) {
                scenes ??= ScanScenes();
                try { if (scenes.MoveNext()) return true; } catch { scenes = null; throw; }
                scenes = null;
                scenesDirty = false;
                publish = true;
            }
            if (publish) {
                var unique = new HashSet<(EntityId Owner, string Property, Type Kind)>();
                uses = liveUses.Concat(files.Values.SelectMany(file => file.uses))
                    .Where(use => unique.Add((use.owner, use.propertyPath, use.kind ?? typeof(ISerType)))).ToList();
                revision++;
                publish = false;
                UISettingsValidation.Invalidate();
            }
            return false;
        }

        private static IEnumerable<(Scene scene, string path)> Loaded() {
            for (var i = 0; i < SceneManager.sceneCount; ++i) {
                var scene = SceneManager.GetSceneAt(i);
                if (scene.isLoaded) yield return (scene, scene.path);
            }
            var stage = PrefabStageUtility.GetCurrentPrefabStage();
            if (stage != null) yield return (stage.scene, stage.assetPath);
        }

        private static IEnumerator ScanScenes() {
            var found = new List<Use>();
            foreach (var (scene, path) in Loaded()) {
                InspectScene(scene, path, found);
                yield return null;
            }
            liveUses = found;
        }

        private static IEnumerator ScanFiles() {
            var loaded = Loaded().Select(item => item.path).ToHashSet();
            var remaining = new HashSet<string>(files.Keys);
            foreach (var guid in AssetDatabase.FindAssets("t:Prefab t:ScriptableObject t:Scene")) {
                yield return null;
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (loaded.Contains(path)) continue;
                remaining.Remove(path);
                ReadFile(path);
            }
            foreach (var path in remaining) files.Remove(path);
        }

        private static void ReadFile(string path) {
            var hash = AssetDatabase.GetAssetDependencyHash(path);
            if (files.TryGetValue(path, out var cached) && cached.hash == hash) return;
            var found = new List<Use>();
            if (path.EndsWith(".unity", StringComparison.OrdinalIgnoreCase)) {
                var scene = EditorSceneManager.OpenPreviewScene(path);
                try { InspectScene(scene, path, found); } finally { EditorSceneManager.ClosePreviewScene(scene); }
            } else {
                foreach (var asset in AssetDatabase.LoadAllAssetsAtPath(path)) Inspect(asset, path, found);
            }
            files[path] = (hash, found);
        }

        private static void InspectScene(Scene scene, string path, List<Use> found) {
            if (string.IsNullOrEmpty(path)) path = $"Unsaved scene {scene.name} ({scene.handle})";
            foreach (var root in scene.GetRootGameObjects()) Inspect(root, path, found);
        }

        internal static void Inspect(Object asset, string path, List<Use> found) {
            if (asset == null) return;
            if (asset is GameObject gameObject) {
                foreach (var component in gameObject.GetComponentsInChildren<Component>(true)) Inspect(component, path, found);
                return;
            }
            if (asset is not (MonoBehaviour or ScriptableObject or ISupportsPrefabSerialization
                or SerializedUnityObject or SerializedBehaviour or SerializedComponent)) return;
            inspecting?.Invoke("START " + asset.GetType().FullName + " " + path);
            using var serialized = new SerializedObject(asset);
            var owner = asset.GetEntityId();
            var prefix = $"{path}: {asset.name}.";
            PropertyTree tree = null;
            using var property = serialized.GetIterator();
            var managed = new HashSet<long>();
            var enter = true;
            try {
                while (property.Next(enter)) {
                    // Strings and native scalar compounds cannot contain UI identities. Managed graphs can cycle.
                    enter = property.propertyType is SerializedPropertyType.Generic
                        || property.propertyType is SerializedPropertyType.ManagedReference && managed.Add(property.managedReferenceId);
                    propertyVisited?.Invoke(property);
                    var possibleEnum = property.propertyType is SerializedPropertyType.Enum
                        && (property.enumNames.SequenceEqual(groupNames) || property.enumNames.SequenceEqual(floatTextNames));
                    if (!possibleEnum && !property.type.StartsWith(nameof(SerType), StringComparison.Ordinal)) continue;
                    if (tree == null) { PropertyTreeCount++; tree = PropertyTree.Create(asset); }
                    var entry = tree.GetPropertyAtUnityPath(property.propertyPath)?.ValueEntry;
                    var kind = entry?.TypeOfValue;
                    var memberPath = property.propertyPath;
                    // Odin can omit a nested member when its managed parent references an ancestor.
                    if (kind is null && possibleEnum && managed.Count != 0 && memberPath.LastIndexOf('.') is var dot && dot > 0) {
                        using var parent = serialized.FindProperty(memberPath[..dot]);
                        if (parent?.propertyType is SerializedPropertyType.ManagedReference) {
                            const System.Reflection.BindingFlags Fields = System.Reflection.BindingFlags.Instance
                                | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic;
                            kind = parent.managedReferenceValue?.GetType().GetField(property.name, Fields)?.FieldType;
                        }
                    }
                    if (kind == typeof(UIGroup) || kind == typeof(FloatTextGroup)) {
                        found.Add(new Use { kind = kind, number = property.intValue, owner = owner,
                            propertyPath = memberPath.Replace(".Array.data[", "["), path = prefix + memberPath });
                        continue;
                    }
                    if (ResolveElement(entry?.WeakSmartValue) is { } type) found.Add(new Use { element = type, owner = owner,
                        propertyPath = memberPath.Replace(".Array.data[", "["), path = prefix + memberPath });
                }
            } finally { tree?.Dispose(); }
            if (asset is SerializedScriptableObject or SerializedMonoBehaviour or SerializedStateMachineBehaviour
                or SerializedBehaviour or SerializedComponent or SerializedUnityObject or ISupportsPrefabSerialization) InspectOdin(asset, owner, prefix, found);
            inspecting?.Invoke("END " + asset.GetType().FullName + " " + path);

            static Type ResolveElement(object identity) {
                return identity is ISerType { Type: { } type } && typeof(UIElement).IsAssignableFrom(type) ? type : null;
            }

            static void InspectOdin(Object asset, UnityEngine.EntityId owner, string prefix, List<Use> found) {
                var overrides = asset as IOverridesSerializationPolicy;
                var policy = overrides?.SerializationPolicy ?? SerializationPolicies.Unity;
                var unityFields = overrides?.OdinSerializesUnityFields ?? false;
                var visited = new HashSet<object>(ReferenceIdentity.instance);
                var pending = new Stack<(object Value, string Path)>();
                // Inspector visibility does not define persisted data. Use Odin's serialization policy.
                foreach (var member in FormatterUtilities.GetSerializableMembers(asset.GetType(), policy)) {
                    if (!UnitySerializationUtility.OdinWillSerialize(member, unityFields, policy)) continue;
                    pending.Push((FormatterUtilities.GetMemberValue(member, asset), member.Name));
                }
                while (pending.Count > 0) {
                    var (value, location) = pending.Pop();
                    if (value == null) continue;
                    var kind = value.GetType();
                    if (kind == typeof(UIGroup) || kind == typeof(FloatTextGroup)) {
                        found.Add(new Use { kind = kind, number = Convert.ToInt32(value), owner = owner, propertyPath = location, path = prefix + location });
                        continue;
                    }
                    if (value is ISerType) {
                        if (ResolveElement(value) is { } element) found.Add(new Use { element = element, owner = owner, propertyPath = location, path = prefix + location });
                        continue;
                    }
                    // Unity references have their own indexed owners. Do not inspect engine internals.
                    if (value is Object or string or Type || kind.IsPrimitive || kind.IsEnum) continue;
                    if (!kind.IsValueType && !visited.Add(value)) continue;
                    if (value is IDictionary dictionary) {
                        var index = 0;
                        foreach (DictionaryEntry entry in dictionary) {
                            pending.Push((entry.Key, $"{location}[{index}].Key"));
                            pending.Push((entry.Value, $"{location}[{index++}].Value"));
                        }
                    } else if (value is Array array) {
                        if (array.Length is 0) continue;
                        var coordinate = new int[array.Rank];
                        var first = new int[array.Rank];
                        var last = new int[array.Rank];
                        for (var d = 0; d < array.Rank; ++d) {
                            coordinate[d] = first[d] = array.GetLowerBound(d);
                            last[d] = array.GetUpperBound(d);
                        }
                        foreach (var item in array) {
                            pending.Push((item, $"{location}[{string.Join(",", coordinate)}]"));
                            for (var d = coordinate.Length - 1; d >= 0; --d) {
                                if (coordinate[d] < last[d]) { coordinate[d]++; break; }
                                coordinate[d] = first[d];
                            }
                        }
                    } else if (value is IList list) {
                        for (var i = 0; i < list.Count; ++i) pending.Push((list[i], $"{location}[{i}]"));
                    } else if (value is IEnumerable collection && IsElementCollection(kind, policy)) {
                        var index = 0;
                        foreach (var item in collection) pending.Push((item, $"{location}[{index++}]"));
                    } else foreach (var member in FormatterUtilities.GetSerializableMembers(kind, policy))
                        pending.Push((FormatterUtilities.GetMemberValue(member, value), $"{location}.{member.Name}"));
                }

                static bool IsElementCollection(Type type, ISerializationPolicy policy) {
                    // Odin's collection formatters persist elements, not policy-visible implementation fields.
                    // An arbitrary IEnumerable can expose computed, nonserialized data; never enumerate it.
                    var formatter = FormatterLocator.GetFormatter(type, policy).GetType();
                    if (!formatter.IsGenericType) return false;
                    var definition = formatter.GetGenericTypeDefinition();
                    return definition == typeof(HashSetFormatter<>) || definition == typeof(QueueFormatter<,>)
                        || definition == typeof(StackFormatter<,>) || definition == typeof(GenericCollectionFormatter<,>);
                }
            }
        }

        private sealed class ReferenceIdentity : IEqualityComparer<object> {
            internal static readonly ReferenceIdentity instance = new();
            public new bool Equals(object left, object right) => ReferenceEquals(left, right);
            public int GetHashCode(object value) => RuntimeHelpers.GetHashCode(value);
        }
    }
}