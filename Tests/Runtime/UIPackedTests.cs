using System.Collections;
using System.IO;
using System.Linq;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.AddressableAssets;
using UnityEngine.AddressableAssets.ResourceLocators;
using UnityEngine.ResourceManagement.ResourceProviders;
using UnityEngine.ResourceManagement.AsyncOperations;
using UnityEngine.TestTools;

namespace RiseOn.UI.Tests {
    public sealed class UIPackedTests {
        [UnityTest, Category("Packed"), Category("PackedOnly"), Timeout(int.MaxValue)]
        public IEnumerator BundledGroupsAndInstancesRetainTheirOwnTextureReferences() => UniTask.ToCoroutine(async () => {
            UITestLane.RequirePacked();
            var catalogPath = File.ReadAllText("Assets/IntegrationContent/catalog-path.txt");
            var previous = Addressables.ResourceLocators.ToArray();
            var catalog = Addressables.LoadContentCatalogAsync(catalogPath, false);
            StubPopup popup = null;
            UIGroupHandle group = default;
            try {
                await UniTask.WaitUntil(() => catalog.IsDone);
                Assert.That(catalog.Status, Is.EqualTo(AsyncOperationStatus.Succeeded), catalog.OperationException?.ToString());
                foreach (var locator in Addressables.ResourceLocators.ToArray()) if (locator != catalog.Result) Addressables.RemoveResourceLocator(locator);
                var settings = UISettings.Load();
                UIRoot.OverrideForTests(settings);
                var guid = settings.catalog.Single(entry => entry.typeName == typeof(StubPopup).FullName).guid;
                Assert.That(catalog.Result.Locate(guid, typeof(GameObject), out var locations), Is.True,
                    "Missing " + guid + " from " + catalog.Result.LocatorId + ": " + string.Join(", ", catalog.Result.Keys));
                Assert.That(locations.Select(location => (location.InternalId, location.ProviderId)).Distinct().Count(), Is.EqualTo(1));
                Assert.That(locations.All(location => location.ProviderId.StartsWith(typeof(BundledAssetProvider).FullName)), Is.True);
                group = await UISdk.LoadGroupAsync((UIGroup)8801);
                popup = await UISdk.CreateAsync<StubPopup>();
                var texture = popup.GetComponent<UnityEngine.UI.Image>().sprite.texture;
                var observer = Addressables.LoadAssetAsync<GameObject>(guid);
                await UniTask.WaitUntil(() => observer.IsDone);
                Addressables.Release(observer);
                await UniTask.NextFrame();
                group.Dispose();
                Assert.That(observer.IsValid(), Is.True, "The live instance must retain its own bundled prefab reference.");
                Assert.That(texture, Is.Not.Null);
                var color = texture.GetPixel(0, 0);
                Assert.That(color.b, Is.GreaterThan(.99f));
                Assert.That(color.r, Is.LessThan(.01f));
                popup.Open(instant: true);
                popup.Close(instant: true);
                Assert.That(observer.IsValid(), Is.True, "Closing a reusable panel must keep its texture reference.");
                popup.Dispose(); popup = null;
                Assert.That(observer.IsValid(), Is.False);
            } finally {
                popup?.Dispose();
                group.Dispose();
                if (catalog.Status is AsyncOperationStatus.Succeeded) Addressables.RemoveResourceLocator(catalog.Result);
                Addressables.Release(catalog);
                foreach (var locator in previous) Addressables.AddResourceLocator(locator);
            }
        });
    }
}