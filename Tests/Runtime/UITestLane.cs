using System;
using System.Collections;
using NUnit.Framework;
using UnityEditor.AddressableAssets;
using UnityEditor.AddressableAssets.Build.DataBuilders;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;
using UnityEngine.Rendering;

namespace RiseOn.UI.Tests {
    internal static class UITestLane {
        internal static void RequireGraphics(string lane = "GUI Editor") {
            if (Application.isBatchMode || SystemInfo.graphicsDeviceType is GraphicsDeviceType.Null)
                Assert.Ignore(lane + " lane: requires an interactive Editor with real graphics.");
        }

        internal static IEnumerator Gui(Func<IEnumerator> test) {
            RequireGraphics();
            return test();
        }

        internal static AddressableAssetSettings RequireAssetDatabase() {
            var config = AddressableAssetSettingsDefaultObject.Settings;
            if (config?.ActivePlayModeDataBuilder is not BuildScriptFastMode)
                Assert.Ignore("Asset Database lane: select Use Asset Database before entering Play Mode.");
            return config;
        }

        internal static void RequirePacked() {
            if (AddressableAssetSettingsDefaultObject.Settings?.ActivePlayModeDataBuilder is not BuildScriptPackedPlayMode
                || !PersistedSettingsFixture.IsActive("Packed"))
                Assert.Ignore("Packed lane: build the UI packed test content and select Use Existing Build before entering Play Mode.");
        }
    }
}