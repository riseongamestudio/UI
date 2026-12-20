using System;
using NUnit.Framework;
using UnityEngine;
using RiseOn.Core.UI;

namespace RiseOn.UI.Tests {
    public sealed class UIVisibilityPolicyTests {
        [NUnit.Framework.Timeout(int.MaxValue)]
        [Test] public void DefaultHiddenSurfaceRemainsInteractiveAndDisposalRestoresItsVisuals() {
            var go = new GameObject("default-visibility");
            var group = go.AddComponent<CanvasGroup>();
            group.alpha = .75f;
            IDisposable registration = null;
            try {
                registration = UIVisibilityPolicy.Register("default." + Guid.NewGuid().ToString("N"), group);
                UIVisibilityPolicy.SetHidden(true);
                Assert.That(group.alpha, Is.Zero);
                Assert.That(group.interactable, Is.True);
                Assert.That(group.blocksRaycasts, Is.True);
                registration.Dispose(); registration = null;
                Assert.That(group.alpha, Is.EqualTo(.75f));
                Assert.That(group.interactable, Is.True);
                Assert.That(group.blocksRaycasts, Is.True);
            } finally {
                UIVisibilityPolicy.SetHidden(false); registration?.Dispose();
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
        [Test]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public void PoliciesApplyIndependentlyAndRestoreOriginalCanvasState() {
            var shownObject = new GameObject("visibility-show");
            var hiddenObject = new GameObject("visibility-hide");
            var interactiveObject = new GameObject("visibility-interactive");
            var shown = shownObject.AddComponent<CanvasGroup>();
            var hidden = hiddenObject.AddComponent<CanvasGroup>();
            var interactive = interactiveObject.AddComponent<CanvasGroup>();
            shown.alpha = .7f; shown.interactable = false; shown.blocksRaycasts = true;
            hidden.alpha = .8f; hidden.interactable = true; hidden.blocksRaycasts = true;
            interactive.alpha = .6f; interactive.interactable = false; interactive.blocksRaycasts = false;
            var suffix = Guid.NewGuid().ToString("N");
            IDisposable a = null, b = null, c = null;
            try {
                a = UIVisibilityPolicy.Register("test.show." + suffix, shown, UIVisibilityMode.Show);
                b = UIVisibilityPolicy.Register("test.hide." + suffix, hidden, UIVisibilityMode.Hide);
                c = UIVisibilityPolicy.Register("test.interactive." + suffix, interactive, UIVisibilityMode.HideAndInteractable);
                UIVisibilityPolicy.SetHidden(true);
                Assert.That(shown.alpha, Is.EqualTo(.7f));
                Assert.That(shown.interactable, Is.False);
                Assert.That(shown.blocksRaycasts, Is.True);
                Assert.That(hidden.alpha, Is.Zero);
                Assert.That(hidden.interactable, Is.False);
                Assert.That(hidden.blocksRaycasts, Is.False);
                Assert.That(interactive.alpha, Is.Zero);
                Assert.That(interactive.interactable, Is.False, "Hiding must not enable a control that was already disabled.");
                Assert.That(interactive.blocksRaycasts, Is.False);
                UIVisibilityPolicy.SetHidden(false);
                Assert.That((shown.alpha, shown.interactable, shown.blocksRaycasts), Is.EqualTo((.7f, false, true)));
                Assert.That((hidden.alpha, hidden.interactable, hidden.blocksRaycasts), Is.EqualTo((.8f, true, true)));
                Assert.That((interactive.alpha, interactive.interactable, interactive.blocksRaycasts), Is.EqualTo((.6f, false, false)));
            } finally {
                UIVisibilityPolicy.SetHidden(false);
                a?.Dispose(); b?.Dispose(); c?.Dispose();
                UnityEngine.Object.DestroyImmediate(shownObject);
                UnityEngine.Object.DestroyImmediate(hiddenObject);
                UnityEngine.Object.DestroyImmediate(interactiveObject);
            }
        }

        [Test]
        [NUnit.Framework.Timeout(int.MaxValue)]
        public void ModeCanChangeWhileHiddenAndDuplicateIdsAreRejected() {
            var go = new GameObject("visibility-mode");
            var group = go.AddComponent<CanvasGroup>();
            var id = "test.mode." + Guid.NewGuid().ToString("N");
            IDisposable registration = null;
            try {
                registration = UIVisibilityPolicy.Register(id, group);
                Assert.Throws<InvalidOperationException>(() => UIVisibilityPolicy.Register(id, group));
                UIVisibilityPolicy.SetHidden(true);
                UIVisibilityPolicy.SetMode(id, UIVisibilityMode.Show);
                Assert.That(group.alpha, Is.EqualTo(1));
                Assert.That(group.interactable, Is.True);
                Assert.That(group.blocksRaycasts, Is.True);
                UIVisibilityPolicy.SetMode(id, UIVisibilityMode.Hide);
                Assert.That(group.alpha, Is.Zero);
                Assert.That(group.interactable, Is.False);
                Assert.That(group.blocksRaycasts, Is.False);
            } finally {
                UIVisibilityPolicy.SetHidden(false);
                registration?.Dispose();
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}