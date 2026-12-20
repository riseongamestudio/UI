using System;
using System.Collections;
using NUnit.Framework;
using RiseOn.Core.UI;
using UnityEngine;
using UnityEngine.TestTools;

namespace RiseOn.UI.Tests {
    public sealed class UIVisibilityMaskTests {
        private GameObject root, child;
        private CanvasGroup mask, owner;
        private IDisposable registration;
        private string id;

        [SetUp] public void SetUp() {
            UIVisibilityPolicy.SetHidden(false);
            root = new GameObject("visibility-policy-mask");
            child = new GameObject("visibility-owner");
            child.transform.SetParent(root.transform, false);
            mask = root.AddComponent<CanvasGroup>(); owner = child.AddComponent<CanvasGroup>();
            id = "mask-test." + Guid.NewGuid().ToString("N");
        }
        [TearDown] public void TearDown() {
            UIVisibilityPolicy.SetHidden(false); registration?.Dispose();
            UnityEngine.Object.DestroyImmediate(root);
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [UnityTest] public IEnumerator AnimatedAndReusedOwnerCannotOverwriteTheSeparateMask() {
            owner.alpha = .75f;
            registration = UIVisibilityPolicy.RegisterWithMask(id, owner, mask);
            UIVisibilityPolicy.SetHidden(true);
            foreach (var alpha in new[] { .4f, 1f, 0f, .2f }) {
                owner.alpha = alpha;
                yield return null;
                UIVisibilityPolicy.SetHidden(true);
                Assert.That(mask.alpha, Is.Zero);
                Assert.That(owner.alpha, Is.EqualTo(alpha));
            }
            UIVisibilityPolicy.SetHidden(false);
            Assert.That(owner.alpha, Is.EqualTo(.2f));
            Assert.That(mask.alpha, Is.EqualTo(1));
            Assert.That(child.transform.parent, Is.SameAs(root.transform), "Registration must not reparent.");
        }

        [TestCase(UIVisibilityMode.Hide, false)]
        [TestCase(UIVisibilityMode.Hide, true)]
        [TestCase(UIVisibilityMode.HideAndInteractable, false)]
        [TestCase(UIVisibilityMode.HideAndInteractable, true)]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public void OwnerZeroAndDisabledStateSurviveRestoreOrDisposal(UIVisibilityMode mode, bool dispose) {
            owner.alpha = .75f;
            registration = UIVisibilityPolicy.RegisterWithMask(id, owner, mask, mode);
            UIVisibilityPolicy.SetHidden(true);
            owner.alpha = 0; owner.interactable = false; owner.blocksRaycasts = false;
            UIVisibilityPolicy.SetMode(id, UIVisibilityMode.HideAndInteractable);
            if (dispose) { registration.Dispose(); registration = null; }
            else UIVisibilityPolicy.SetHidden(false);
            Assert.That(owner.alpha, Is.Zero);
            Assert.That(owner.interactable, Is.False);
            Assert.That(owner.blocksRaycasts, Is.False);
            Assert.That(mask.alpha, Is.EqualTo(1));
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test] public void NestedShowIsLocalAndDoesNotOverrideAncestorMask() {
            registration = UIVisibilityPolicy.RegisterWithMask(id, owner, mask);
            var grandchild = new GameObject("visibility-shown-descendant");
            grandchild.transform.SetParent(child.transform, false);
            var shown = grandchild.AddComponent<CanvasGroup>();
            using (UIVisibilityPolicy.Register(id + ".shown", shown, UIVisibilityMode.Show)) {
                UIVisibilityPolicy.SetHidden(true);
                Assert.That(mask.alpha, Is.Zero);
                Assert.That(shown.alpha, Is.EqualTo(1), "Show restores only the local gate; ancestor remains hidden.");
            }
        }

        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test] public void UnsupportedMaskPathsFailBeforeOwnershipIsTaken() {
            Assert.Throws<ArgumentException>(() => UIVisibilityPolicy.RegisterWithMask(id, owner, owner));
            Assert.Throws<ArgumentException>(() => UIVisibilityPolicy.RegisterWithMask(id, mask, owner));
            owner.ignoreParentGroups = true;
            Assert.Throws<ArgumentException>(() => UIVisibilityPolicy.RegisterWithMask(id, owner, mask));
            owner.ignoreParentGroups = false;
            registration = UIVisibilityPolicy.RegisterWithMask(id, owner, mask);
            Assert.That(mask.alpha, Is.EqualTo(1));
        }
    }
}