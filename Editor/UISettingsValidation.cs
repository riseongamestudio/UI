using UnityEditor;
using UnityEditor.AddressableAssets.Settings;

namespace RiseOn.UI.Editor {
    /// <summary>All automatic entry points only inspect; repairs are explicit settings actions.</summary>
    [InitializeOnLoad]
    internal sealed class UISettingsValidation : AssetPostprocessor {
        static UISettingsValidation() {
            AddressableAssetSettings.OnModificationGlobal += Modified;
            EditorApplication.delayCall += Refresh;
            Undo.undoRedoPerformed += Refresh;
        }

        private static void Modified(AddressableAssetSettings settings, AddressableAssetSettings.ModificationEvent change, object data) {
            EditorApplication.delayCall -= Refresh;
            EditorApplication.delayCall += Refresh;
        }

        private static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] previous) {
            EditorApplication.delayCall -= Refresh;
            EditorApplication.delayCall += Refresh;
        }

        internal static void Refresh() {
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }
    }
}