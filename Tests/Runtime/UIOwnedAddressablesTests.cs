using System;
using System.Collections;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using RiseOn.Serialization;
using RiseOn.UI.Editor;
using UnityEditor;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace RiseOn.UI.Tests {
    public sealed partial class UIAddressablesTests {
        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator HudCanceledFromAwakeReleasesTheUnreturnedCloneAndLease() => UniTask.ToCoroutine(async () => {
            var hudGuid = RegisterOwned<TestHud>();
            var otherGuid = RegisterOwned<OtherHud>();
            UISession final = null;
            try {
                RebuildOwnedCatalog();
                TestHud.Creating = () => final = UISdk.ShowHud<OtherHud>();
                var canceled = UISdk.ShowHud<TestHud>();
                Assert.That(await canceled.Shown, Is.False);
                Assert.That(await canceled.Hidden, Is.False);
                Assert.That(final, Is.Not.Null);
                Assert.That(await final.Shown, Is.True);
                await UniTask.NextFrame();
                Assert.That(UIRoot.Current.GetComponentInChildren<TestHud>(true), Is.Null);
                Assert.That((await BorrowHandleAsync(hudGuid)).IsValid(), Is.False);
            } finally {
                TestHud.Creating = null;
                UIAddressables.Remove(settings, hudGuid);
                UIAddressables.Remove(settings, otherGuid);
            }
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator HudLeaseSurvivesHideAndReleasesOnlyAfterReplacementIsHidden() => UniTask.ToCoroutine(async () => {
            var hudGuid = RegisterOwned<TestHud>();
            var otherGuid = RegisterOwned<OtherHud>();
            try {
                RebuildOwnedCatalog();
                var shown = UISdk.ShowHud<TestHud>();
                Assert.That(await shown.Shown, Is.True);
                var instance = UIRoot.Current.GetComponentInChildren<TestHud>(true);
                var borrowed = await BorrowHandleAsync(hudGuid);
                Assert.That(borrowed.IsValid(), Is.True);
                UISdk.HideHud(true);
                Assert.That(await shown.Hidden, Is.True);
                Assert.That(borrowed.IsValid(), Is.True);
                var reopened = UISdk.ShowHud<TestHud>();
                await reopened.Shown;
                UISdk.InstantTransitions = false;
                var next = UISdk.ShowHud<OtherHud>();
                await UniTask.WaitUntil(() => ((IUIElement)instance).State is UIElementState.Hiding);
                Assert.That(borrowed.IsValid(), Is.True);
                await next.Shown;
                Assert.That(await reopened.Hidden, Is.True);
                Assert.That(borrowed.IsValid(), Is.False);
                await UniTask.NextFrame();
                Assert.That(instance == null, Is.True);
            } finally {
                UIAddressables.Remove(settings, hudGuid);
                UIAddressables.Remove(settings, otherGuid);
            }
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator SupersededHudLoadRollsBackItsCloneAndLeaseBeforeFinalRequest() => UniTask.ToCoroutine(async () => {
            var hudGuid = RegisterOwned<TestHud>();
            var otherGuid = RegisterOwned<OtherHud>();
            try {
                RebuildOwnedCatalog();
                var canceled = UISdk.ShowHud<TestHud>();
                var final = UISdk.ShowHud<OtherHud>();
                Assert.That(await canceled.Shown, Is.False);
                Assert.That(await canceled.Hidden, Is.False);
                Assert.That(await final.Shown, Is.True);
                await UniTask.NextFrame();
                Assert.That(UIRoot.Current.GetComponentInChildren<TestHud>(true), Is.Null);
                var borrowed = await BorrowHandleAsync(hudGuid);
                Assert.That(borrowed.IsValid(), Is.False);
            } finally {
                UIAddressables.Remove(settings, hudGuid);
                UIAddressables.Remove(settings, otherGuid);
            }
        });

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator WidgetUsesInstanceLeaseAfterGroupReleaseUntilLastHudIsReplaced() => UniTask.ToCoroutine(async () => {
            var widgetGuid = RegisterOwned<TestWidget>();
            var hudGuid = RegisterOwned<TestHud>(typeof(TestWidget));
            var otherGuid = RegisterOwned<OtherHud>();
            try {
                settings.groups.Add(new UISettings.Group { number = GroupNumber + 2, name = "Owned", elementGuids = new() { widgetGuid, hudGuid } });
                RebuildOwnedCatalog();
                var group = await UISdk.LoadGroupAsync((UIGroup)(GroupNumber + 2));
                await UISdk.ShowHud<TestHud>().Shown;
                var borrowed = await BorrowHandleAsync(widgetGuid);
                group.Dispose();
                Assert.That(borrowed.IsValid(), Is.True);
                var instance = UIRoot.Current.GetComponentInChildren<TestWidget>(true);
                Assert.That(instance.gameObject.activeSelf, Is.True);
                await UISdk.ShowHud<OtherHud>().Shown;
                await UniTask.NextFrame();
                Assert.That(instance == null, Is.True);
                Assert.That(borrowed.IsValid(), Is.False);
            } finally {
                UIAddressables.Remove(settings, hudGuid);
                UIAddressables.Remove(settings, widgetGuid);
                UIAddressables.Remove(settings, otherGuid);
            }
        });

        private string RegisterOwned<T>(Type widget = null) where T : UIElement {
            var go = new GameObject(typeof(T).Name, typeof(RectTransform), typeof(CanvasGroup));
            go.SetActive(false);
            try {
                var element = go.AddComponent<T>();
                element.SetupEditor();
                if (widget is not null) element.widgets.Add(new SerType<Widget>(widget));
                var asset = UnityEditor.PrefabUtility.SaveAsPrefabAsset(go, folder + "/" + typeof(T).Name + ".prefab");
                var assetGuid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(asset));
                UIAddressables.Register(settings, assetGuid);
                settings.catalog.Add(new UISettings.Element { guid = assetGuid, typeName = typeof(T).FullName, assemblyName = typeof(T).Assembly.GetName().Name });
                return assetGuid;
            } finally { Object.Destroy(go); }
        }

        private void RebuildOwnedCatalog() {
            UIRoot.OverrideForTests(settings);
            UISdk.InstantTransitions = true;
        }
    }
}