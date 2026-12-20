using System.Collections;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace RiseOn.UI.Tests {
    [Category("Packed"), Category("PackedOnly")]
    public sealed class NotificationPackedTests {
        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator PackedPrefabsRetainAnimationsAndSupportRepeatedOwnedSessions() => UniTask.ToCoroutine(async () => {
            UITestLane.RequirePacked();
            var settings = ScriptableObject.CreateInstance<UISettings>();
            UIRoot.OverrideForTests(settings);
            UISdk.InstantTransitions = false;
            var toastAsset = Addressables.LoadAssetAsync<GameObject>("phase5a.toast");
            var indicatorAsset = Addressables.LoadAssetAsync<GameObject>("phase5a.indicator");
            SimpleToast toast = null;
            SimpleBusyIndicator indicator = null;
            try {
                await toastAsset.ToUniTask();
                await indicatorAsset.ToUniTask();
                var locations = Addressables.LoadResourceLocationsAsync("phase5a.toast");
                try {
                    await locations.ToUniTask();
                    Assert.That(locations.Result.Count, Is.EqualTo(1));
                    Assert.That(locations.Result[0].Dependencies, Is.Not.Empty, "Packed assets must depend on a bundle.");
                } finally { Addressables.Release(locations); }
                toast = UIRoot.Current.CreateNotification(toastAsset.Result.GetComponent<SimpleToast>());
                indicator = UIRoot.Current.CreateNotification(indicatorAsset.Result.GetComponent<SimpleBusyIndicator>());
                toast.Title = "Packed notification";
                toast.Body = "First line\nSecond line\nThird line is clipped";
                var first = toast.Show();
                Assert.That(await first.Shown, Is.True);
                toast.Hide();
                Assert.That(await first.Hidden, Is.True);
                var second = toast.Show();
                Assert.That(await second.Shown, Is.True);
                var busy = indicator.Show();
                Assert.That(UISdk.IsInputBlocked, Is.True);
                Assert.That(await busy.Shown, Is.True);
                indicator.Hide();
                Assert.That(UISdk.IsInputBlocked, Is.False);
                Assert.That(await busy.Hidden, Is.True);
                var shortRequest = indicator.Show();
                indicator.Hide();
                Assert.That(await shortRequest.Shown, Is.False);
                Assert.That(await shortRequest.Hidden, Is.True);
                toast.Dispose();
                Assert.That(await second.Hidden, Is.False);
                indicator.Dispose();
                await UniTask.NextFrame();
                Assert.That(toast == null, Is.True);
                Assert.That(indicator == null, Is.True);
            } finally {
                if (toast != null) toast.Dispose();
                if (indicator != null) indicator.Dispose();
                Addressables.Release(toastAsset);
                Addressables.Release(indicatorAsset);
                Object.Destroy(UIRoot.Current.gameObject);
                Object.Destroy(settings);
                await UniTask.NextFrame();
            }
            Assert.That(toastAsset.IsValid(), Is.False);
            Assert.That(indicatorAsset.IsValid(), Is.False);
        });
    }
}