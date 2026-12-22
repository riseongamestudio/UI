using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using Cysharp.Threading.Tasks;
using NUnit.Framework;
using RiseOn.Core.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.TestTools;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace RiseOn.UI.Tests {
    /// <summary>The root prefab holds its layers by reference: what the runtime accepts, and what each layer's Canvas does for rays and drawing.</summary>
    public sealed class UIRootTests {
        private const string Marker = "GameMarker";

        private static readonly Dictionary<string, (Action<UIRoot> Clear, Action<UIRoot, UIRoot> Adopt)> fields = new() {
            [nameof(UIRoot.floatTextLow)] = (root => root.floatTextLow = null, (root, other) => root.floatTextLow = other.floatTextLow),
            [nameof(UIRoot.hud)] = (root => root.hud = null, (root, other) => root.hud = other.hud),
            [nameof(UIRoot.panel)] = (root => root.panel = null, (root, other) => root.panel = other.panel),
            [nameof(UIRoot.toast)] = (root => root.toast = null, (root, other) => root.toast = other.toast),
            [nameof(UIRoot.busyIndicator)] = (root => root.busyIndicator = null, (root, other) => root.busyIndicator = other.busyIndicator),
            [nameof(UIRoot.floatTextHigh)] = (root => root.floatTextHigh = null, (root, other) => root.floatTextHigh = other.floatTextHigh),
            [nameof(UIRoot.raycastBlocker)] = (root => root.raycastBlocker = null, (root, other) => root.raycastBlocker = other.raycastBlocker)
        };

        public static IEnumerable<string> FieldNames => fields.Keys;

        private readonly List<Object> created = new();
        private PointerEventData pointer;
        private UISettings settings;
        private GameObject popupPrefab;

        [UnitySetUp]
        public IEnumerator SetUp() {
            settings = ScriptableObject.CreateInstance<UISettings>();
            popupPrefab = new GameObject("PopupTemplate", typeof(RectTransform), typeof(CanvasGroup));
            popupPrefab.SetActive(false);
            var popup = popupPrefab.AddComponent<TestPopup>();
            popup.Configure(.08f);
            settings.testPrefabs.Add(popup);
            UIRoot.OverrideForTests(settings);
            UISdk.InstantTransitions = true;
            yield return null;
        }

        [UnityTearDown]
        public IEnumerator TearDown() {
            UISdk.CloseAll(instant: true);
            Object.Destroy(UIRoot.Current.gameObject);
            foreach (var item in created) if (item != null) Object.Destroy(item);
            created.Clear();
            Object.Destroy(popupPrefab);
            settings.backAction.Dispose();
            settings.customRootView = null;
            Object.Destroy(settings);
            yield return null;
        }

        // A game's root: the package root with one marker child, which only the game's root has.
        private GameObject GameRoot(string name) {
            var root = Object.Instantiate(Resources.Load<GameObject>(UIRoot.PrefabResourceName));
            root.name = name;
            new GameObject(Marker, typeof(RectTransform)).transform.SetParent(root.transform, false);
            created.Add(root);
            return root;
        }

        private static bool IsGameRoot => UIRoot.Current.transform.Find(Marker) != null;

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void SceneSnapshotIsReadOnlyAndDoesNotTrackLaterAuthoringChanges() {
            const string SceneGuid = "aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
            settings.scenePreloads.Add(new UISettings.ScenePreload { sceneGuid = SceneGuid, groups = new() { (UIGroup)741 } });
            UIRoot.OverrideForTests(settings);
            settings.scenePreloads[0].groups.Clear();
            settings.scenePreloads.Clear();
            var snapshot = UISdk.SceneGroups;
            Assert.That(snapshot[SceneGuid], Is.EqualTo(new[] { (UIGroup)741 }));
            Assert.Throws<NotSupportedException>(() => ((IList<UIGroup>)snapshot[SceneGuid]).Clear());
            Assert.Throws<NotSupportedException>(() => ((IDictionary<string, IReadOnlyList<UIGroup>>)snapshot).Clear());
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void InvalidOptionalSceneRowsDoNotPreventCoreInitialization() {
            settings.scenePreloads.Add(new UISettings.ScenePreload { sceneGuid = "invalid" });
            Assert.DoesNotThrow(() => UIRoot.OverrideForTests(settings));
            Assert.Throws<InvalidOperationException>(() => _ = UISdk.SceneGroups);
            Assert.That(UISdk.IsInputBlocked, Is.False);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase(RenderMode.WorldSpace)]
        [TestCase(RenderMode.ScreenSpaceCamera)]
        public void NonOverlayRootLogsAndKeepsTheChosenPrefab(RenderMode mode) {
            var root = GameRoot("GameRoot");
            root.GetComponent<Canvas>().renderMode = mode;
            if (mode is RenderMode.ScreenSpaceCamera) {
                var camera = new GameObject("Root camera", typeof(Camera));
                created.Add(camera);
                root.GetComponent<Canvas>().worldCamera = camera.GetComponent<Camera>();
            }
            settings.customRootView = root;
            LogAssert.Expect(LogType.Error, "RiseOn.UI supports only a Screen Space - Overlay root Canvas.");
            UIRoot.OverrideForTests(settings);
            Assert.That(IsGameRoot, Is.True, "The documented behavior keeps a structurally valid chosen root.");
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void PackageRootIsOverlayWithAnOrderedCanvasPerLayer() {
            var prefab = Resources.Load<GameObject>(UIRoot.PrefabResourceName);
            Assert.That(UIRoot.Problems(prefab), Is.Empty);
            Assert.That(prefab.GetComponent<Canvas>().renderMode, Is.EqualTo(RenderMode.ScreenSpaceOverlay));
            Assert.That(prefab.GetComponent<CanvasScaler>(), Is.Not.Null);
            Assert.That(prefab.GetComponent<GraphicRaycaster>(), Is.Null);
            var layers = prefab.GetComponent<UIRoot>().Layers();
            Assert.That(layers.Select(layer => layer.Name), Is.EqualTo(new[] { "floatTextLow", "hud", "panel", "toast", "busyIndicator", "raycastBlocker", "floatTextHigh" }));
            for (var i = 0; i < layers.Length; i++) {
                var canvas = layers[i].Canvas;
                Assert.That(canvas.overrideSorting, Is.True, layers[i].Name);
                Assert.That(canvas.sortingLayerID, Is.Zero, layers[i].Name);
                Assert.That(canvas.sortingOrder, Is.EqualTo((i + 1) * 100), layers[i].Name);
                Assert.That(canvas.GetComponent<GraphicRaycaster>() != null, Is.EqualTo(i is not (0 or 6)), layers[i].Name);
                var rect = (RectTransform)canvas.transform;
                Assert.That(rect.anchorMin, Is.EqualTo(Vector2.zero), layers[i].Name);
                Assert.That(rect.anchorMax, Is.EqualTo(Vector2.one), layers[i].Name);
                Assert.That(rect.offsetMin, Is.EqualTo(Vector2.zero), layers[i].Name);
                Assert.That(rect.offsetMax, Is.EqualTo(Vector2.zero), layers[i].Name);
            }
            var ui = prefab.GetComponent<UIRoot>();
            Assert.That(ui.raycastBlocker.GetComponent<Canvas>(), Is.SameAs(layers[5].Canvas));
            Assert.That(UIRoot.Current.GetComponentInChildren<EventSystem>(), Is.Null);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void EmptyLayerFieldUsesThePackageRootAndNamesTheField([ValueSource(nameof(FieldNames))] string field) {
            var root = GameRoot("GameRoot");
            fields[field].Clear(root.GetComponent<UIRoot>());
            settings.customRootView = root;
            LogAssert.Expect(LogType.Error, $"UI root GameRoot is invalid: UIRoot.{field} is not set.");
            UIRoot.OverrideForTests(settings);
            Assert.That(IsGameRoot, Is.False);
            Assert.That(UIRoot.Problems(UIRoot.Current.gameObject), Is.Empty);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void ReferenceOutsideTheRootUsesThePackageRootAndNamesTheField([ValueSource(nameof(FieldNames))] string field) {
            var root = GameRoot("GameRoot");
            fields[field].Adopt(root.GetComponent<UIRoot>(), GameRoot("OtherRoot").GetComponent<UIRoot>());
            settings.customRootView = root;
            LogAssert.Expect(LogType.Error, $"UI root GameRoot is invalid: UIRoot.{field} points outside the root.");
            UIRoot.OverrideForTests(settings);
            Assert.That(IsGameRoot, Is.False);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void RaycastBlockerWithoutOwnCanvasUsesThePackageRoot() {
            var root = GameRoot("GameRoot");
            var ui = root.GetComponent<UIRoot>();
            var other = new GameObject("OtherRaycastBlocker", typeof(RectTransform), typeof(RaycastBlocker));
            other.transform.SetParent(ui.panel.transform, false);
            ui.raycastBlocker = other.GetComponent<RaycastBlocker>();
            settings.customRootView = root;
            LogAssert.Expect(LogType.Error, "UI root GameRoot is invalid: UIRoot.raycastBlocker has no Canvas on its own GameObject.");
            UIRoot.OverrideForTests(settings);
            Assert.That(IsGameRoot, Is.False);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void RootWithoutUIRootUsesThePackageRootWithoutAddingOne() {
            var root = GameRoot("GameRoot");
            Object.DestroyImmediate(root.GetComponent<UIRoot>());
            settings.customRootView = root;
            LogAssert.Expect(LogType.Error, "UI root GameRoot is invalid: The root object GameRoot has no UIRoot component.");
            UIRoot.OverrideForTests(settings);
            Assert.That(IsGameRoot, Is.False);
            Assert.That(root.GetComponent<UIRoot>(), Is.Null);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void GamePrefabThatIsNoVariantIsUsedWithoutAnError() {
            var root = GameRoot("GameRoot");
            settings.customRootView = root;
            UIRoot.OverrideForTests(settings);
            Assert.That(IsGameRoot, Is.True);
            Assert.That(UIRoot.Current.panel.transform.IsChildOf(UIRoot.Current.transform), Is.True);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void LayerOrderIsNotCheckedAtRuntime([Values("swapped", "tie", "no-override")] string kind) {
            var root = GameRoot("GameRoot");
            var ui = root.GetComponent<UIRoot>();
            if (kind is "swapped") (ui.hud.sortingOrder, ui.panel.sortingOrder) = (ui.panel.sortingOrder, ui.hud.sortingOrder);
            else if (kind is "tie") ui.toast.sortingOrder = ui.panel.sortingOrder;
            else ui.busyIndicator.overrideSorting = false;
            settings.customRootView = root;
            UIRoot.OverrideForTests(settings);
            Assert.That(IsGameRoot, Is.True);
            Assert.That(UIRoot.Current.hud.sortingOrder, Is.EqualTo(ui.hud.sortingOrder));
            Assert.That(UIRoot.Current.busyIndicator.overrideSorting, Is.EqualTo(ui.busyIndicator.overrideSorting));
        }

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator RaycastBlockerDecidesWhetherAPanelButtonReceivesAClick([Values(true, false)] bool blocked) {
            return UniTask.ToCoroutine(async () => {
                var panel = await UISdk.CreateAsync<TestPopup>();
                panel.Open(true);
                var clicks = 0;
                var button = Button(panel.transform, () => clicks++);
                await UniTask.NextFrame();
                using var block = blocked ? UISdk.BlockInput() : default;
                var hits = Raycast(button.GetComponent<RectTransform>());
                Assert.That(hits[0], Is.SameAs(blocked ? UIRoot.Current.raycastBlocker.gameObject : button.gameObject));
                Click(this, hits);
                Assert.That(clicks, Is.EqualTo(blocked ? 0 : 1));
                panel.Dispose();
            });

            static void Click(UIRootTests @this, List<GameObject> hits) {
                if (hits.Count > 0) ExecuteEvents.ExecuteHierarchy(hits[0], @this.pointer, ExecuteEvents.pointerClickHandler);
            }
        }

        [UnityTest]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator GameCanvasBetweenPanelAndToastTakesRaysBetweenThem() => UniTask.ToCoroutine(async () => {
            var panel = await UISdk.CreateAsync<TestPopup>();
            panel.Open(true);
            var button = Button(panel.transform, () => { });
            var game = GameCanvas(350);
            var gameImage = Cover(game.transform, Color.green, 0, 1);
            var toastImage = Cover(UIRoot.Current.toast.transform, Color.blue, 0, 1);
            await UniTask.NextFrame();
            var hits = Raycast(button.GetComponent<RectTransform>());
            Assert.That(hits.Take(3), Is.EqualTo(new[] { toastImage.gameObject, gameImage.gameObject, button.gameObject }));
            panel.Dispose();
        });

        [UnityTest, Category("Gui")]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public IEnumerator GameCanvasBetweenPanelAndToastDrawsBetweenThem() {
            UITestLane.RequireGraphics("GPU GUI");
            // The thirds of the screen: only the panel, the panel under the game, and the panel under the game under the toast.
            var images = new[] {
                Cover(UIRoot.Current.panel.transform, Color.red, 0, 1),
                Cover(GameCanvas(350).transform, Color.green, 0, 2f / 3),
                Cover(UIRoot.Current.toast.transform, Color.blue, 0, 1f / 3)
            };
            // Game view uses a cyan placeholder while a shader variant compiles asynchronously.
            Canvas.ForceUpdateCanvases();
            foreach (var image in images) UnityEditor.ShaderUtil.CompilePass(image.materialForRendering, 0, forceSync: true);
            yield return null;
            yield return new WaitForEndOfFrame();
            var shot = ScreenCapture.CaptureScreenshotAsTexture();
            try {
                Color At(float x) => shot.GetPixel((int)(shot.width * x), shot.height / 2);
                Assert.That(At(1f / 6), Is.EqualTo(Color.blue).Using(new ColorNear()), "the toast layer draws above the game canvas");
                Assert.That(At(.5f), Is.EqualTo(Color.green).Using(new ColorNear()), "the game canvas draws above the panel layer");
                Assert.That(At(5f / 6), Is.EqualTo(Color.red).Using(new ColorNear()), "the panel layer draws where nothing is above it");
            } finally { Object.Destroy(shot); }
        }

        private sealed class ColorNear : IEqualityComparer<Color> {
            public bool Equals(Color a, Color b) => Mathf.Abs(a.r - b.r) < .05f && Mathf.Abs(a.g - b.g) < .05f && Mathf.Abs(a.b - b.b) < .05f;
            public int GetHashCode(Color color) => color.GetHashCode();
        }

        private Canvas GameCanvas(int order) {
            var game = new GameObject("GameCanvas", typeof(Canvas), typeof(GraphicRaycaster)).GetComponent<Canvas>();
            game.renderMode = RenderMode.ScreenSpaceOverlay;
            game.sortingOrder = order;
            created.Add(game.gameObject);
            return game;
        }

        // An image over the horizontal range of its parent, between the two fractions of the screen's width.
        private static Image Cover(Transform parent, Color color, float from, float to) {
            var image = new GameObject("Cover", typeof(RectTransform), typeof(Image)).GetComponent<Image>();
            image.color = color;
            var rect = image.rectTransform;
            rect.SetParent(parent, false);
            rect.anchorMin = new Vector2(from, 0);
            rect.anchorMax = new Vector2(to, 1);
            rect.offsetMin = rect.offsetMax = Vector2.zero;
            return image;
        }

        private static Button Button(Transform parent, Action onClick) {
            var image = Cover(parent, Color.white, .25f, .75f);
            var button = image.gameObject.AddComponent<Button>();
            button.targetGraphic = image;
            button.onClick.AddListener(() => onClick());
            return button;
        }

        // What the real EventSystem finds under the middle of a rectangle, topmost first.
        private List<GameObject> Raycast(RectTransform rect) {
            var system = new GameObject("EventSystem", typeof(EventSystem)).GetComponent<EventSystem>();
            created.Add(system.gameObject);
            var data = new PointerEventData(system) { position = RectTransformUtility.WorldToScreenPoint(null, rect.TransformPoint(rect.rect.center)) };
            var results = new List<RaycastResult>();
            system.RaycastAll(data, results);
            pointer = data;
            return results.Select(result => result.gameObject).ToList();
        }
    }
}