using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using RiseOn.UI.Editor;
using RiseOn.Core.Editor;
using RiseOn.Core.UI;
using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using UnityEngine.TestTools;
using Object = UnityEngine.Object;

namespace RiseOn.UI.Editor.Tests {
    /// <summary>What the page reports about a root prefab asset: blocking problems with its references, and the layer order that only warns.</summary>
    public sealed partial class UISettingsTests {
        private static readonly Dictionary<string, (Action<UIRoot> Clear, Action<UIRoot, UIRoot> Adopt)> rootFields = new() {
            [nameof(UIRoot.floatTextLow)] = (root => root.floatTextLow = null, (root, other) => root.floatTextLow = other.floatTextLow),
            [nameof(UIRoot.hud)] = (root => root.hud = null, (root, other) => root.hud = other.hud),
            [nameof(UIRoot.panel)] = (root => root.panel = null, (root, other) => root.panel = other.panel),
            [nameof(UIRoot.toast)] = (root => root.toast = null, (root, other) => root.toast = other.toast),
            [nameof(UIRoot.busyIndicator)] = (root => root.busyIndicator = null, (root, other) => root.busyIndicator = other.busyIndicator),
            [nameof(UIRoot.floatTextHigh)] = (root => root.floatTextHigh = null, (root, other) => root.floatTextHigh = other.floatTextHigh),
            [nameof(UIRoot.raycastBlocker)] = (root => root.raycastBlocker = null, (root, other) => root.raycastBlocker = other.raycastBlocker)
        };

        public static IEnumerable<string> RootFieldNames => rootFields.Keys;

        // A prefab of its own, copied from the package root and changed before it is saved: no variant, no link to the package.
        private GameObject RootAsset(string name, Action<UIRoot> change = null) {
            var copy = Object.Instantiate(UIRootRules.PackPrefab);
            if (UnityEditor.PrefabUtility.IsPartOfPrefabInstance(copy)) UnityEditor.PrefabUtility.UnpackPrefabInstance(copy, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            try {
                change?.Invoke(copy.GetComponent<UIRoot>());
                return UnityEditor.PrefabUtility.SaveAsPrefabAsset(copy, $"{folder}/{name}.prefab");
            } finally { Object.DestroyImmediate(copy); }
        }

        private SettingsIssue Single(GameObject root) {
            settings.customRootView = root;
            return UIRootRules.Issues(settings).Single();
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void PackageRootHasNoIssuesAndItsLayersAscendFromOneHundred() {
            Assert.That(UIRootRules.Issues(settings), Is.Empty);
            var layers = UIRootRules.PackPrefab.GetComponent<UIRoot>().Layers();
            Assert.That(layers.Select(layer => layer.Canvas.sortingOrder), Is.EqualTo(new[] { 100, 200, 300, 400, 500, 600, 700 }));
            Assert.That(layers.All(layer => layer.Canvas.overrideSorting && layer.Canvas.sortingLayerID is 0), Is.True);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void EmptyLayerFieldBlocksTheBuildAndNamesTheField([ValueSource(nameof(RootFieldNames))] string field) {
            var issue = Single(RootAsset("Empty", ui => rootFields[field].Clear(ui)));
            Assert.That(issue.Blocking, Is.True);
            Assert.That(issue.Message, Is.EqualTo($"UIRoot.{field} is not set."));
            Assert.That(issue.FixLabel, Is.EqualTo("Open Prefab"));
            Assert.That(Assert.Throws<BuildFailedException>(() => UIBuildCheck.Validate(UIRootRules.Issues(settings), BuildTarget.Android)).Message, Does.Contain($"UIRoot.{field} is not set."));
            Assert.That(UISettingsProvider.Issues(settings).Any(other => other.Message == issue.Message), Is.True, "The page lists the root's issues with its own.");
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void ReferenceOutsideTheRootBlocksTheBuildAndNamesTheField([ValueSource(nameof(RootFieldNames))] string field) {
            var package = UIRootRules.PackPrefab.GetComponent<UIRoot>();
            var issue = Single(RootAsset("Outside", ui => rootFields[field].Adopt(ui, package)));
            Assert.That(issue.Blocking, Is.True);
            Assert.That(issue.Message, Is.EqualTo($"UIRoot.{field} points outside the root."));
            Assert.Throws<BuildFailedException>(() => UIBuildCheck.Validate(UIRootRules.Issues(settings), BuildTarget.Android));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void RaycastBlockerWithoutOwnCanvasBlocksTheBuild() {
            var issue = Single(RootAsset("Misplaced", ui => {
                var other = new GameObject("OtherRaycastBlocker", typeof(RectTransform), typeof(RaycastBlocker));
                other.transform.SetParent(ui.panel.transform, false);
                ui.raycastBlocker = other.GetComponent<RaycastBlocker>();
            }));
            Assert.That(issue.Blocking, Is.True);
            Assert.That(issue.FixLabel, Is.EqualTo("Open Prefab"));
            Assert.That(issue.Message, Is.EqualTo("UIRoot.raycastBlocker has no Canvas on its own GameObject."));
            Assert.Throws<BuildFailedException>(() => UIBuildCheck.Validate(UIRootRules.Issues(settings), BuildTarget.Android));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void RootWithoutUIRootBlocksTheBuild() {
            var root = RootAsset("Bare", ui => Object.DestroyImmediate(ui));
            Assert.That(UIRootRules.IsRoot(root), Is.False);
            var issue = Single(root);
            Assert.That(issue.Blocking, Is.True);
            Assert.That(issue.Message, Does.EndWith("has no UIRoot component."));
            Assert.Throws<BuildFailedException>(() => UIBuildCheck.Validate(UIRootRules.Issues(settings), BuildTarget.Android));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void PrefabThatIsNoVariantIsAcceptedWhenItsReferencesAreValid() {
            var root = RootAsset("Own");
            var path = AssetDatabase.GetAssetPath(root);
            Assert.That(UnityEditor.PrefabUtility.IsPartOfVariantPrefab(root), Is.False, "A copy, not a variant.");
            Assert.That(UIRootRules.IsRoot(root), Is.True);
            Assert.That(UIRootRules.Roots(), Does.Contain(path));
            Assert.That(UIRootRules.IsRoot(AssetDatabase.LoadAssetAtPath<GameObject>(folder + "/Panel.prefab")), Is.False);
            Assert.That(UIRootRules.Roots(), Does.Not.Contain(folder + "/Panel.prefab"));
            settings.customRootView = null;
            UISettingsProvider.SelectRoot(settings.GetEntityId(), AssetDatabase.AssetPathToGUID(path));
            Assert.That(settings.customRootView, Is.SameAs(root));
            Assert.That(UIRootRules.Issues(settings), Is.Empty);
            UISettingsProvider.SelectRoot(settings.GetEntityId(), AssetDatabase.AssetPathToGUID(folder + "/Panel.prefab"));
            Assert.That(settings.customRootView, Is.SameAs(root), "A prefab without UIRoot is not a root.");
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void LayersOutOfOrderOnlyWarnAndNeverStopTheBuild([Values("swapped", "tie", "no-override")] string kind) {
            var issue = Single(RootAsset("Unordered", ui => {
                if (kind is "swapped") (ui.hud.sortingOrder, ui.panel.sortingOrder) = (ui.panel.sortingOrder, ui.hud.sortingOrder);
                else if (kind is "tie") ui.toast.sortingOrder = ui.panel.sortingOrder;
                else ui.busyIndicator.overrideSorting = false;
            }));
            Assert.That(issue.Blocking, Is.False);
            Assert.That(issue.IsInfo, Is.False);
            Assert.That(issue.FixLabel, Is.EqualTo("Open Prefab"));
            Assert.That(issue.Message, Does.Contain(kind is "swapped" ? "Out of order: panel." : kind is "tie" ? "Out of order: toast." : "Out of order: busyIndicator."));
            Assert.That(issue.Message, Does.Contain("the raycastBlocker layer under panel cannot block page input during transitions"));
            Assert.DoesNotThrow(() => UIBuildCheck.Validate(UIRootRules.Issues(settings), BuildTarget.Android));
        }

        [UnityTest, Category("Gui"), Timeout(int.MaxValue)]
        public IEnumerator RootFieldTakesAnyRootPrefabByDragAndDropAndRejectsOthers() {
            RiseOn.UI.Tests.UITestLane.RequireGraphics();
            var window = ScriptableObject.CreateInstance<UISettingsDrawProbe>();
            AssetDatabase.CreateAsset(settings, folder + "/Settings.asset");
            var root = RootAsset("Dropped");
            var panel = AssetDatabase.LoadAssetAtPath<GameObject>(folder + "/Panel.prefab");
            try {
                window.settings = settings;
                window.position = new Rect(10000, 10000, 700, 1200);
                SessionState.SetBool(UISettingsProvider.RootKey, true);
                window.Show();
                yield return UISettingsDrawProbe.EditorUpdate();
                Draw(window);
                var field = window.controls["Built-in view"].Rect;
                var point = field.center + window.contentOffset;
                Assert.That(Drop(window, point, EventType.DragUpdated, panel), Is.EqualTo(DragAndDropVisualMode.Rejected));
                Assert.That(Drop(window, point, EventType.DragPerform, panel), Is.EqualTo(DragAndDropVisualMode.Rejected));
                Assert.That(settings.customRootView, Is.Null);
                Assert.That(Drop(window, point, EventType.DragUpdated, root), Is.EqualTo(DragAndDropVisualMode.Link));
                Drop(window, point, EventType.DragPerform, root);
                Assert.That(settings.customRootView, Is.SameAs(root));
            } finally { window.Close(); }

            static void Draw(UISettingsDrawProbe window) {
                window.Draw();
                Assert.That(window.failure, Is.Null);
            }

            static DragAndDropVisualMode Drop(UISettingsDrawProbe window, Vector2 point, EventType type, Object dragged) {
                DragAndDrop.PrepareStartDrag();
                DragAndDrop.objectReferences = new[] { dragged };
                window.SendEvent(new Event { type = type, mousePosition = point });
                return DragAndDrop.visualMode;
            }
        }
    }
}