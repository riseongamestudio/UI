using System;
using System.Linq;
using LitMotion;
using NUnit.Framework;
using RiseOn.Transition;
using RiseOn.UI.Editor;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace RiseOn.UI.Editor.Tests {
    public sealed class UITransitionAssetTests {
        private const string Assets = "Packages/com.riseon.ui/Runtime/Transitions/";
        private string folder;
        private GameObject instance;
        private GameObject outsider;

        [SetUp]
        public void SetUp() {
            folder = "Assets/UITransitionTests_" + Guid.NewGuid().ToString("N");
            AssetDatabase.CreateFolder("Assets", System.IO.Path.GetFileName(folder));
        }

        [TearDown]
        public void TearDown() {
            if (instance != null) Object.DestroyImmediate(instance);
            if (outsider != null) Object.DestroyImmediate(outsider);
            AssetDatabase.DeleteAsset(folder);
            Undo.ClearAll();
        }

        private static GameObject Prefab(string kind) => AssetDatabase.LoadAssetAtPath<GameObject>($"Packages/com.riseon.ui/Runtime/Elements/Panels/{kind}/{kind}.prefab");

        private static AssignedTransition Show(UIElement element) {
            using var serialized = new SerializedObject(element);
            using var propertyHandle1 = serialized.FindProperty(nameof(UIElement.transition));
            return (AssignedTransition)propertyHandle1.boxedValue;
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase("Page", typeof(IPage))]
        [TestCase("Popup", typeof(IPopup))]
        public void DefaultPrefabReferencesTypedSingleAndAssignsItself(string kind, Type targetType) {
            var element = Prefab(kind).GetComponent<UIElement>();
            var show = Show(element);
            Assert.That(show.Source, Is.EqualTo(TransitionSource.Asset));
            Assert.That(show.Target, Is.SameAs(element));
            Assert.That(show.Asset, Is.SameAs(AssetDatabase.LoadAssetAtPath<TransitionSingle>(Assets + "UI " + kind + " Show.asset")));
            Assert.That(show.Asset.TargetType, Is.EqualTo(targetType));
            var panel = (IPanel)element;
            Assert.That(panel.Backdrop.transform.name, Is.EqualTo("Backdrop"));
            Assert.That(panel.Content.name, Is.EqualTo("Content"));
            Assert.That(PanelMembers.Issues(element), Is.Empty);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void DefaultCoverIsPriorityListWithOneInlinePanelItem() {
            var list = AssetDatabase.LoadAssetAtPath<TransitionPriorityList>(Assets + "UI Page Cover.asset");
            Assert.That(list.TargetType, Is.EqualTo(typeof(IPanel)));
            Assert.That(list.Priority.Items.Count, Is.EqualTo(1));
            Assert.That(list.Priority.Items[0].Source, Is.EqualTo(TransitionItemSource.Inline));
            Assert.That(list.Priority.Items[0].TargetType, Is.EqualTo(typeof(IPanel)));
            using var serialized = new SerializedObject(Prefab("Page").GetComponent<UIElement>());
            using var propertyHandle2 = serialized.FindProperty(nameof(Page<Unit>.coverTransition));
            Assert.That(((SuppliedTransition<IPanel>)propertyHandle2.boxedValue).Asset, Is.SameAs(list));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void UnassignedMembersUseRootAndAssignedMembersUseChildren() {
            instance = Object.Instantiate(Prefab("Popup"));
            var element = instance.GetComponent<UIElement>();
            var panel = (IPanel)element;
            Assert.That(panel.Content, Is.Not.SameAs(element.RectTF));
            using var serialized = new SerializedObject(element);
            using var propertyHandle3 = serialized.FindProperty(nameof(Panel<Unit>.backdrop));
            propertyHandle3.objectReferenceValue = null;
            using var propertyHandle4 = serialized.FindProperty(nameof(Panel<Unit>.content));
            propertyHandle4.objectReferenceValue = null;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            Assert.That(panel.Backdrop, Is.SameAs(panel.Group));
            Assert.That(panel.Content, Is.SameAs(panel.RectTF));
            Assert.That(PanelMembers.Issues(element), Is.Empty);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [TestCase("backdrop")]
        [TestCase("content")]
        public void OutsideMemberIsBlockingAndRootRepairSupportsUndo(string field) {
            instance = Object.Instantiate(Prefab("Popup"));
            var element = instance.GetComponent<UIElement>();
            outsider = new GameObject("Outside", typeof(RectTransform), typeof(CanvasGroup));
            using var serialized = new SerializedObject(element);
            using var propertyHandle5 = serialized.FindProperty(field);
            propertyHandle5.objectReferenceValue = field is "backdrop" ? outsider.GetComponent<CanvasGroup>() : outsider.GetComponent<RectTransform>();
            serialized.ApplyModifiedPropertiesWithoutUndo();
            var issue = PanelMembers.Issues(element).Single();
            Assert.That(issue.Blocking, Is.True);
            Assert.That(issue.Message, Does.Contain(ObjectNames.NicifyVariableName(field)));
            PanelMembers.Clear(element, field);
            Assert.That(PanelMembers.Issues(element), Is.Empty);
            Undo.PerformUndo();
            Assert.That(PanelMembers.Issues(element).Count(), Is.EqualTo(1));
            Undo.PerformRedo();
            Assert.That(PanelMembers.Issues(element), Is.Empty);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void ExplicitRootMembersAreValid() {
            instance = Object.Instantiate(Prefab("Popup"));
            var element = instance.GetComponent<UIElement>();
            using var serialized = new SerializedObject(element);
            using var propertyHandle6 = serialized.FindProperty(nameof(Panel<Unit>.backdrop));
            propertyHandle6.objectReferenceValue = instance.GetComponent<CanvasGroup>();
            using var propertyHandle7 = serialized.FindProperty(nameof(Panel<Unit>.content));
            propertyHandle7.objectReferenceValue = instance.GetComponent<RectTransform>();
            serialized.ApplyModifiedPropertiesWithoutUndo();
            Assert.That(PanelMembers.Issues(element), Is.Empty);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void CatalogBuildValidationRejectsOutsideMemberAndOffersRepair() {
            instance = (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(Prefab("Popup"));
            var element = instance.GetComponent<UIElement>();
            using (var serialized = new SerializedObject(element)) {
                using var propertyHandle8 = serialized.FindProperty(nameof(Panel<Unit>.content));
                propertyHandle8.objectReferenceValue = Prefab("Page").GetComponent<RectTransform>();
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
            var path = folder + "/Invalid Popup.prefab";
            var variant = UnityEditor.PrefabUtility.SaveAsPrefabAsset(instance, path);
            var settings = ScriptableObject.CreateInstance<UISettings>();
            try {
                var type = variant.GetComponent<UIElement>().GetType();
                settings.catalog.Add(new UISettings.Element { guid = AssetDatabase.AssetPathToGUID(path), typeName = type.FullName, assemblyName = type.Assembly.GetName().Name });
                var issues = UICatalogEditor.Issues(settings).ToArray();
                Assert.That(issues.Any(issue => issue.Blocking && issue.Message.Contains("Content must be the panel root")), Is.True);
                Assert.Throws<UnityEditor.Build.BuildFailedException>(() => UIBuildCheck.Validate(issues, BuildTarget.StandaloneWindows64));
                issues.Single(issue => issue.FixLabel is "Use panel root").Fix();
                Assert.That(PanelMembers.Issues(variant.GetComponent<UIElement>()), Is.Empty);
            } finally { Object.DestroyImmediate(settings); }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test]
        public void PrefabVariantRunsGameAssetAndBaseKeepsPackageAsset() {
            var basePrefab = Prefab("Popup");
            var packageAsset = Show(basePrefab.GetComponent<UIElement>()).Asset;
            Assert.That(AssetDatabase.CopyAsset(AssetDatabase.GetAssetPath(packageAsset), folder + "/Game Show.asset"), Is.True);
            var gameAsset = AssetDatabase.LoadAssetAtPath<TransitionSingle>(folder + "/Game Show.asset");
            var fade = new TransitionUnboundTarget<IPopup>();
            fade.Branch(static p => p.Group).Add(static g => g.alpha,
                new MultiplicationModifier<CanvasGroup, float>(new ConstantSource<float>(0f), Ease.Linear));
            gameAsset.Set(fade);
            EditorUtility.SetDirty(gameAsset);
            instance = (GameObject)UnityEditor.PrefabUtility.InstantiatePrefab(basePrefab);
            var element = instance.GetComponent<UIElement>();
            using (var serialized = new SerializedObject(element)) {
                using var propertyHandle9 = serialized.FindProperty(nameof(UIElement.transition));
                var field = (AssignedTransition)propertyHandle9.boxedValue;
                field.Asset = gameAsset;
                using var propertyHandle10 = serialized.FindProperty(nameof(UIElement.transition));
                propertyHandle10.boxedValue = field;
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
            UnityEditor.PrefabUtility.RecordPrefabInstancePropertyModifications(element);
            var variant = UnityEditor.PrefabUtility.SaveAsPrefabAsset(instance, folder + "/Game Popup.prefab");
            Assert.That(UnityEditor.PrefabUtility.GetPrefabAssetType(variant), Is.EqualTo(PrefabAssetType.Variant));
            Object.DestroyImmediate(instance);
            instance = Object.Instantiate(variant);
            element = instance.GetComponent<UIElement>();
            Assert.That(Show(element).Asset, Is.SameAs(gameAsset));
            using (var run = Show(element).Begin(element)) {
                run.Apply(.25f);
                Assert.That(((IPanel)element).Group.alpha, Is.EqualTo(.25f).Within(.001f));
                Assert.That(((IPanel)element).Content.localScale, Is.EqualTo(Vector3.one));
            }
            Assert.That(Show(basePrefab.GetComponent<UIElement>()).Asset, Is.SameAs(packageAsset));
            Assert.That(((IPanel)basePrefab.GetComponent<UIElement>()).Group.alpha, Is.EqualTo(1f));
        }
    }
}