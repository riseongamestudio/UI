using UnityEditor;
using UnityEditor.AddressableAssets.Settings;
using System.Linq;
using System.Runtime.CompilerServices;
using RiseOn.Core.Editor;
using UnityEngine;
using UnityEditor.Build.Profile;

namespace RiseOn.UI.Editor {
    /// <summary>All automatic entry points only inspect; repairs are explicit settings actions.</summary>
    [InitializeOnLoad]
    internal sealed class UISettingsValidation : AssetPostprocessor {
        private sealed class Result {
            internal int version = -1;
            internal SettingsIssue[] issues;
            internal bool? canAddElement;
            internal AddressableAssetGroup ownedGroup;
        }
        private static readonly ConditionalWeakTable<UISettings, Result> displayed = new();
        private static readonly Result missing = new();
        private static EditorBuildSettings globalScenes;
        private static Object sceneOwner;
        private static int sceneRevision;
        private static int version;

        static UISettingsValidation() {
            RegisteredUITypeAttribute.isRegistered = type => {
                var settings = UISettingsProvider.Find();
                return settings != null && settings.catalog.Any(entry => UICatalogEditor.Panel(entry.guid)?.GetType() == type);
            };
            AddressableAssetSettings.OnModificationGlobal += Modified;
            if (!UnityEngine.Application.isBatchMode) EditorApplication.delayCall += Refresh;
            Undo.undoRedoPerformed += InvalidateScenes;
            EditorBuildSettings.sceneListChanged += InvalidateScenes;
            ObjectChangeEvents.changesPublished += Changed;
            EditorApplication.projectChanged += Invalidate;
        }

        internal static SettingsIssue[] ForDraw(UISettings settings) {
            CheckSceneRevision();
            return Displayed(settings).issues;
        }

        internal static bool CanAddElement(UISettings settings) {
            var result = Displayed(settings);
            return result.canAddElement ??= UIAddressables.Settings != null && UICatalogEditor.Unregistered(settings).Any();
        }

        internal static AddressableAssetGroup OwnedGroupForDraw(UISettings settings) {
            return Displayed(settings).ownedGroup;
        }

        private static Result Displayed(UISettings settings) {
            var result = settings == null ? missing : displayed.GetValue(settings, _ => new Result());
            if (result.version != version) {
                result.issues = UISettingsProvider.Issues(settings).ToArray();
                result.canAddElement = null;
                result.ownedGroup = UIAddressables.OwnedGroup(settings);
                result.version = version;
            }
            return result;
        }

        private static void CheckSceneRevision() {
            if (!UISceneSettings.Available) return;
            var profile = BuildProfile.GetActiveBuildProfile();
            Object owner = profile != null && profile.overrideGlobalScenes ? profile : null;
            if (owner == null) {
                // Setting globalScenes updates the native settings object without raising sceneListChanged.
                // Its revision is constant to read, even when the effective scene list is large.
                if (globalScenes == null) globalScenes = Resources.FindObjectsOfTypeAll<EditorBuildSettings>().FirstOrDefault();
                owner = globalScenes;
            }
            var revision = owner != null ? EditorUtility.GetDirtyCount(owner) : 0;
            if (sceneOwner == owner && sceneRevision == revision) return;
            sceneOwner = owner;
            sceneRevision = revision;
            InvalidateScenes();
        }

        internal static void Invalidate() {
            version++;
        }

        private static void InvalidateScenes() {
            UISceneSettings.InvalidateScenes();
            Invalidate();
        }

        private static void Changed(ref ObjectChangeEventStream changes) {
            for (var i = 0; i < changes.length; ++i) {
                if (changes.GetEventType(i) is not ObjectChangeKind.ChangeAssetObjectProperties) continue;
                changes.GetChangeAssetObjectPropertiesEvent(i, out var change);
                var target = EditorUtility.EntityIdToObject(change.entityId);
                if (target is BuildProfile or EditorBuildSettings) InvalidateScenes();
                else if (target is UISettings or AddressableAssetSettings or AddressableAssetGroup or AddressableAssetGroupSchema) Invalidate();
            }
        }

        private static void Modified(AddressableAssetSettings settings, AddressableAssetSettings.ModificationEvent change, object data) {
            Invalidate();
            EditorApplication.delayCall -= Refresh;
            if (!Application.isBatchMode) EditorApplication.delayCall += Refresh;
        }

        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] previous) {
            InvalidateScenes();
            UIGroupUsage.Invalidate();
            UIResourceRules.Invalidate();
            EditorApplication.delayCall -= Refresh;
            if (!UnityEngine.Application.isBatchMode) EditorApplication.delayCall += Refresh;
        }

        internal static void Refresh() {
            UIResourceRules.Rebuild();
            UIGroupUsage.Rebuild();
            Invalidate();
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }
    }
}