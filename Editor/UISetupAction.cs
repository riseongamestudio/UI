using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using RiseOn.Core.Editor;
using UnityEditor;
using UnityEditor.AddressableAssets.Settings;
using UnityEngine;

namespace RiseOn.UI.Editor {
    [Serializable] internal sealed class UICatalogInput {
        // Optional: omitted means publish/save the current authored catalog only.
        public GameObject prefab;
        public bool publishGroups = true;
        public bool publishFloatTextGroups = true;
    }

    internal sealed class UISetupAction : ICoreAction {
        internal const string Create = "ui.settings.create", Save = "ui.settings.save", Resources = "ui.resources.create";
        internal const string PreviewCatalog = "ui.catalog.preview", ApplyCatalog = "ui.catalog.apply";
        public ActionDescriptor Descriptor { get; }
        bool Catalog => Descriptor.id == PreviewCatalog || Descriptor.id == ApplyCatalog;

        internal UISetupAction(string id) {
            if (id is not (Create or Save or Resources or PreviewCatalog or ApplyCatalog)) throw new ArgumentException("Unknown UI setup action.");
            Descriptor = new ActionDescriptor {
                id = id, kind = id == PreviewCatalog ? ActionKind.Edit : ActionKind.Mutation, headless = true,
                requiresRequestId = id != PreviewCatalog,
                requiresRecompile = id == ApplyCatalog,
                description = id == Create ? "Create authored UI settings" : id == Save ? "Persist current authored UI settings and owned resource assets" : id == Resources ? "Create the official UI resource configuration or owned group" : id == PreviewCatalog ? "Preview UI catalog registration and identity publication" : "Register a UI prefab and publish current group identities",
                sideEffects = id == PreviewCatalog ? "None" : "Writes project assets/settings only at reviewed paths and explicitly listed SDK output subtrees, including Unity metadata; normal import/SDK caches remain in Library. Does not move foreign entries, refactor caller scripts, or open UI."
            };
        }
        string Parse(string json, out UICatalogInput input) {
            input = Catalog ? ActionInput.Parse<UICatalogInput>(json) : null;
            if (!Catalog) { ActionInput.Parse<EmptyActionInput>(json); return "{}"; }
            return ActionInput.Serialize(input);
        }
        public ActionPlan Preview(string inputJson) {
            var input = Parse(inputJson, out var catalog);
            var revision = Revision.Current();
            var authoring = AuthoringState();
            var edit = Prepare(catalog);
            var changes = edit.PreviewFiles();
            if (revision != Revision.Current() || authoring != AuthoringState()) throw new InvalidOperationException("UI authoring changed during preview. Preview again.");
            return new ActionPlan {
                actionId = Descriptor.id, inputJson = input, revision = revision, changes = changes,
                preparationJson = Evidence(input, authoring, edit, changes),
                requiresRecompile = Descriptor.id == ApplyCatalog && Publishes(changes),
                warnings = changes.Count == 0 ? Array.Empty<string>() : new[] { "Asset serialization has no predicted after-hash. writeTree explicitly authorizes new SDK-generated descendants; the current subtree bytes are bound to this preview. Execution returns actual file hashes." }
            };
        }
        public ActionResult Apply(ActionPlan plan, string expectedRevision) {
            if (plan == null || string.IsNullOrEmpty(expectedRevision) || expectedRevision != plan.revision || expectedRevision != Revision.Current()) return Error("stalePlan");
            if (plan.actionId != Descriptor.id) return Error("invalidInput");
            if (EditorApplication.isPlayingOrWillChangePlaymode && Descriptor.id != PreviewCatalog) return Error("unsupportedMode");
            try {
                var input = Parse(plan.inputJson, out var catalog);
                var authoring = AuthoringState();
                var edit = Prepare(catalog);
                var changes = edit.PreviewFiles();
                if (string.IsNullOrEmpty(plan.preparationJson) || expectedRevision != Revision.Current() || authoring != AuthoringState()
                    || plan.preparationJson != Evidence(input, authoring, edit, changes)
                    || plan.preparationJson != Evidence(input, authoring, edit, plan.changes)) return Error("stalePlan");
                if (Descriptor.id == PreviewCatalog) return new ActionResult { status = "previewed", changes = changes };
                if (!edit.HasChanges) return new ActionResult { status = "noOp" };
                var before = ReadFiles(changes);
                edit.Apply();
                var readback = ReadFiles(changes);
                // Keep only observed writes; no guessed Unity serialization hashes are returned.
                var actual = before.Keys.Union(readback.Keys).OrderBy(path => path, StringComparer.Ordinal)
                    .Select(path => new FileChange(path, before.GetValueOrDefault(path, ""), readback.GetValueOrDefault(path, ""), readback.ContainsKey(path) ? before.ContainsKey(path) ? "update" : "create" : "delete"))
                    .Where(change => change.beforeHash != change.afterHash).ToList();
                return new ActionResult { status = actual.Count == 0 ? "noOp" : "applied", changed = actual.Count > 0, changes = actual, requiresRecompile = Publishes(actual) };
            } catch (ArgumentException) { return Error("invalidInput"); }
            catch (InvalidOperationException) { return Error("needsInput"); }
            catch (IOException) { return Error("writeFailed"); }
            catch (UnauthorizedAccessException) { return Error("writeFailed"); }
        }
        UIEditPlan Prepare(UICatalogInput input) {
            var owner = Owner();
            if (Descriptor.id == Create) {
                if (owner != null) return new UIEditPlan("UI settings already exist");
                if (Directory.Exists(UISettingsProvider.AssetPath) || File.Exists(UISettingsProvider.AssetPath) || File.Exists(UISettingsProvider.AssetPath + ".meta")) throw new InvalidOperationException("UI settings path is occupied.");
                return UISettingsProvider.PlanCreateSettings() ?? throw new InvalidOperationException("UI settings creation cannot be planned.");
            }
            if (owner == null) throw new InvalidOperationException("Create UI settings first.");
            var edit = new UIEditPlan("Apply reviewed UI authoring");
            if (Descriptor.id == Resources) {
                if (UIAddressables.Settings == null) edit.Merge(UIAddressables.PlanConfiguration(owner) ?? throw new InvalidOperationException("The resource configuration path is occupied or invalid."));
                else if (UIAddressables.OwnedGroup(owner) == null) {
                    var group = UIAddressables.PlanGroup(owner, edit);
                    if (group == null) throw new InvalidOperationException("UI resource ownership is ambiguous.");
                    edit.Change(() => group.Apply());
                }
            } else if (Catalog) {
                if (input.prefab != null) {
                    var guid = AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(input.prefab));
                    var existing = owner.catalog.Where(element => element.guid == guid).ToArray();
                    if (existing.Length > 1) throw new InvalidOperationException("The UI element is registered more than once.");
                    if (existing.Length == 0) edit.Merge(UICatalogEditor.PlanAdd(owner, guid));
                    else {
                        var element = UICatalogEditor.Panel(guid);
                        if (element == null || existing[0].typeName != element.GetType().FullName || existing[0].assemblyName != element.GetType().Assembly.GetName().Name)
                            throw new InvalidOperationException("The existing catalog entry needs explicit type repair.");
                    }
                }
                if (input.publishGroups && !UIGroupsFile.IsCurrent(owner)) {
                    if (!UIGroupsFile.CanApply(owner)) throw new InvalidOperationException("UI group identities are invalid.");
                    edit.Files(UIGroupsFile.Path); edit.Change(() => UIGroupsFile.Apply(owner));
                }
                if (input.publishFloatTextGroups && !FloatTextGroupsFile.IsCurrent(owner)) {
                    if (!FloatTextGroupsFile.CanApply(owner)) throw new InvalidOperationException("FloatText group identities are invalid.");
                    edit.Files(FloatTextGroupsFile.Path); edit.Change(() => FloatTextGroupsFile.Apply(owner));
                }
            }
            var assets = SaveAssets(owner);
            if (edit.HasChanges || assets.Any(EditorUtility.IsDirty)) {
                edit.Touch(assets);
                edit.AfterCommit(() => UISettingsProvider.SaveDisplayedAssets(owner, true));
            }
            if (edit.Problem != null) throw new InvalidOperationException(edit.Problem);
            return edit;
        }
        static UISettings Owner() {
            var paths = AssetDatabase.FindAssets("t:UISettings").Select(AssetDatabase.GUIDToAssetPath)
                .Where(path => Path.GetFileNameWithoutExtension(path) == UISettings.ResourceName).ToArray();
            if (paths.Length > 1) throw new InvalidOperationException("Keep one UI settings owner before running headless actions.");
            var owner = UISettingsProvider.Find(fresh: true);
            if (owner != null && !AssetDatabase.GetAssetPath(owner).StartsWith("Assets/", StringComparison.Ordinal)) throw new InvalidOperationException("UI settings must be project owned.");
            return owner;
        }
        static UnityEngine.Object[] SaveAssets(UISettings owner) {
            var group = UIAddressables.OwnedGroup(owner);
            var assets = new UnityEngine.Object[] { owner, UIAddressables.Settings, group }.Concat(group == null ? Array.Empty<UnityEngine.Object>() : group.Schemas.Cast<UnityEngine.Object>()).Where(asset => asset != null).Distinct().ToArray();
            if (assets.Any(asset => !AssetDatabase.GetAssetPath(asset).StartsWith("Assets/", StringComparison.Ordinal)))
                throw new InvalidOperationException("Headless UI authoring requires project-owned persisted resource assets.");
            return assets;
        }
        internal static string AuthoringState() {
            var owner = Owner();
            return UIEditPlan.Hash(Encoding.UTF8.GetBytes(owner == null ? "absent" : string.Join("\n", SaveAssets(owner)
                .Select(asset => AssetDatabase.GetAssetPath(asset) + ":" + EditorJsonUtility.ToJson(asset)))));
        }
        string Evidence(string input, string authoring, UIEditPlan edit, List<FileChange> changes) => UIEditPlan.Hash(Encoding.UTF8.GetBytes(
            Descriptor.id + "\n" + input + "\n" + authoring + "\n" + edit.ReviewToken() + "\n" + (changes == null ? "invalid" : string.Join("\n", changes.Select(change => change == null ? "invalid" : change.path + ":" + change.beforeHash + ":" + change.afterHash + ":" + change.operation)))));
        static bool Publishes(IEnumerable<FileChange> changes) => changes.Any(change => change.path == UIGroupsFile.Path || change.path == FloatTextGroupsFile.Path);
        static Dictionary<string, string> ReadFiles(IEnumerable<FileChange> changes) {
            var paths = changes.SelectMany(change => change.operation == "writeTree" ? Directory.Exists(change.path) ? Directory.GetFiles(change.path, "*", SearchOption.AllDirectories) : Array.Empty<string>() : new[] { change.path });
            return paths.Select(path => path.Replace('\\', '/')).Distinct(StringComparer.OrdinalIgnoreCase).Where(File.Exists)
                .ToDictionary(path => path, path => UIEditPlan.Hash(File.ReadAllBytes(UIFilePath.ForIO(path))), StringComparer.OrdinalIgnoreCase);
        }
        static ActionResult Error(string code) => new() { status = code, errorCode = code, message = code == "stalePlan" ? "UI input, authoring or reviewed output state changed. Preview again." : code == "writeFailed" ? "UI authoring could not write the reviewed files. Check access and preview again." : "UI setup needs valid typed input and unambiguous authored assets outside Play mode. Review settings and preview again." };
    }
}