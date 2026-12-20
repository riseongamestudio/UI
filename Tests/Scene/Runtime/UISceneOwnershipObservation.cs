using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using RiseOn.Scene;

namespace RiseOn.UI.Scene.Tests {
    // Read existing UI owners only. Captures hold managed references, never SDK references.
    internal sealed class UISceneOwnershipObservation {
        internal UIRoot Root { get; }
        internal UIResources Catalog { get; }
        internal object Registration { get; }
        internal KeyValuePair<long, UIAssetLease[]>[] Groups { get; }
        internal KeyValuePair<long, UIGroupHandle[]>[] Pending { get; }
        internal KeyValuePair<ulong, UIGroupHandle[]>[] Scenes { get; }
        private readonly UIAssetLease[] exclusiveProbes;
        internal IEnumerable<UIAssetLease> Leases => Groups.SelectMany(row => row.Value);

        private UISceneOwnershipObservation() {
            Root = UIRoot.Available;
            Catalog = Root != null ? Root.Catalog : null;
            Registration = UISceneModule.Registration;
            Groups = Catalog?.SnapshotGroups() ?? Array.Empty<KeyValuePair<long, UIAssetLease[]>>();
            Pending = UISceneModule.SnapshotPending();
            Scenes = UISceneModule.SnapshotScenes();
            exclusiveProbes = Leases.Where(lease => lease.IsRetained && (lease.Prefab.GetComponent<UISceneFirstPreload>() != null || lease.Prefab.GetComponent<UISceneSecondPreload>() != null)).ToArray();
        }

        internal static UISceneOwnershipObservation Capture() => new();

        internal UISceneOwnershipObservation AssertOwners(int groups, int first, int second, int other = 0) {
            Assert.That(Catalog, Is.Not.Null, "A current UI catalog must exist.");
            Assert.That(Catalog.IsDisposed, Is.False);
            Assert.That(Groups.Length, Is.EqualTo(groups), "Actual UI group acquisitions, including duplicate owners of the same GUID.");
            var leases = Leases.ToArray();
            Assert.That(leases.Length, Is.EqualTo(first + second + other), "Actual UIAssetLease owners.");
            foreach (var lease in leases) {
                Assert.That(lease.IsReleased, Is.False);
                Assert.That(lease.IsHandleValid, Is.True);
                Assert.That(lease.IsRetained, Is.True, "The captured UI-owned handle must be valid, complete, successful and have a prefab.");
            }
            Assert.That(leases.Count(lease => lease.Prefab.GetComponent<UISceneFirstPreload>() != null), Is.EqualTo(first));
            Assert.That(leases.Count(lease => lease.Prefab.GetComponent<UISceneSecondPreload>() != null), Is.EqualTo(second));
            // Closed-catalog association rows are kept visible, but cannot be current owners.
            var associations = Pending.SelectMany(row => row.Value).Concat(Scenes.SelectMany(row => row.Value)).ToArray();
            foreach (var row in Groups) {
                Assert.That(associations.Count(handle => ReferenceEquals(handle.Resources, Catalog) && handle.Id == row.Key), Is.EqualTo(1), "Each real owner must have exactly one module association at this stable boundary.");
            }
            foreach (var handle in associations.Where(handle => ReferenceEquals(handle.Resources, Catalog)))
                Assert.That(Groups.Count(row => row.Key == handle.Id), Is.EqualTo(1), "A current-catalog association must name an actual owner.");
            TestContext.WriteLine($"UIOWN groups={Groups.Length} leases={leases.Length} first={first} second={second} other={other} pendingRows={Pending.Length} sceneRows={Scenes.Length}");
            return this;
        }

        internal UISceneOwnershipObservation AssertSettled(SceneHandle destination, int groups) {
            Assert.That(Pending, Is.Empty, "Completed operations must not retain pending UI associations.");
            var rows = Scenes.Where(row => row.Key == destination.Value).ToArray();
            Assert.That(rows.Length, Is.EqualTo(1), "The exact native destination must have one accepted association row.");
            Assert.That(rows[0].Value.Length, Is.EqualTo(groups));
            foreach (var handle in rows[0].Value) {
                Assert.That(handle.Resources, Is.SameAs(Catalog));
                Assert.That(Groups.Count(row => row.Key == handle.Id), Is.EqualTo(1));
            }
            return this;
        }

        internal void AssertPending(SceneContext context, int groups) {
            var rows = Pending.Where(row => row.Key == context.OperationId).ToArray();
            Assert.That(rows.Length, Is.EqualTo(1));
            Assert.That(rows[0].Value.Length, Is.EqualTo(groups));
            foreach (var handle in rows[0].Value) Assert.That(handle.Resources, Is.SameAs(Catalog));
        }

        internal void AssertSameOwners(UISceneOwnershipObservation previous) {
            Assert.That(Catalog, Is.SameAs(previous.Catalog));
            Assert.That(Groups.Length, Is.EqualTo(previous.Groups.Length));
            foreach (var row in previous.Groups) {
                var actual = Groups.Single(candidate => candidate.Key == row.Key).Value;
                Assert.That(actual.Length, Is.EqualTo(row.Value.Length));
                for (var i = 0; i < actual.Length; i++) Assert.That(actual[i], Is.SameAs(row.Value[i]), "Rollback must preserve exact lease identities.");
            }
        }

        internal void AssertReleased(bool exclusiveLastOwner = true) {
            Assert.That(Catalog.SnapshotGroups(), Is.Empty, "The captured catalog must have no group owners.");
            foreach (var lease in Leases) AssertReleasedLease(lease, exclusiveLastOwner);
        }

        internal void AssertProbeHandlesInvalid() {
            foreach (var lease in exclusiveProbes) AssertReleasedLease(lease, true);
        }

        internal void AssertRemovedOwnersReleased(UISceneOwnershipObservation remaining, bool exclusiveLastOwner = true) {
            foreach (var row in Groups) {
                if (ReferenceEquals(Catalog, remaining.Catalog) && remaining.Groups.Any(candidate => candidate.Key == row.Key)) continue;
                foreach (var lease in row.Value) AssertReleasedLease(lease, exclusiveLastOwner);
            }
        }

        private static void AssertReleasedLease(UIAssetLease lease, bool exclusiveLastOwner) {
            Assert.That(lease.IsReleased, Is.True, "The captured UI owner must explicitly release.");
            Assert.That(lease.IsRetained, Is.False);
            if (exclusiveLastOwner) Assert.That(lease.IsHandleValid, Is.False, "The exclusive fixture operation must invalidate after the last actual owner releases.");
        }
    }
}