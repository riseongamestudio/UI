using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Security.Cryptography;
using UnityEditor.Compilation;
using UnityEditor.PackageManager;
using PackageInfo = UnityEditor.PackageManager.PackageInfo;
using RiseOn.Core.Editor;
using UnityEditor;
using UnityEngine;

namespace RiseOn.UI.Editor {
    /// <summary>Explicit Apply/Revert and symbol refactoring, following the IAP catalog workflow.</summary>
    [InitializeOnLoad]
    internal static class UIGroupsFile {
        private static int inputEpoch;
        internal static long HashedFiles { get; private set; }
        static UIGroupsFile() {
            EditorApplication.projectChanged += () => inputEpoch++;
            CompilationPipeline.compilationStarted += _ => inputEpoch++;
        }
        internal static string PreviewStamp(UISettings settings) => inputEpoch + "\0" + JsonUtility.ToJson(settings);
        internal const string Path = "Assets/RiseOn/UI/Generated/Groups.RiseOnUIGenerator.additionalfile";
        internal static IEnumerable<SettingsIssue> Issues(UISettings settings) => Issues(settings, settings.groups);

        private static IEnumerable<SettingsIssue> Issues(UISettings settings, IEnumerable<UISettings.Group> groups, bool runtime = true) {
            var names = new HashSet<string>();
            var numbers = new HashSet<int>();
            foreach (var group in groups) {
                if (!UIGroupNames.Valid(group.name))
                    yield return Issue($"Group '{group.name}' must be a C# identifier (letters, digits, '_'; start with a letter or '_'; no keywords, UIGroup, or value__).");
                if (!names.Add(group.name ?? "")) yield return Issue($"Group name '{group.name}' is listed more than once.");
                if (group.number <= 0) yield return new SettingsIssue(BuildTarget.NoTarget, true, $"Group '{group.name}' has no persistent number.", "Assign numbers", () => AssignNumbers(settings));
                else if (!numbers.Add(group.number)) yield return Issue($"Groups share number {group.number}. Remove and re-add the group that serialized references do not mean.");
                if (!runtime) continue;
                var members = new HashSet<string>();
                foreach (var guid in group.elementGuids) {
                    if (!settings.catalog.Any(element => element.guid == guid)) yield return Issue($"Group '{group.name}' refers to unregistered element {guid}. Remove that member or register its prefab again.");
                    if (!members.Add(guid)) yield return Issue($"Group '{group.name}' lists element {guid} more than once.");
                }
            }

            static void AssignNumbers(UISettings settings) {
                if (settings == null) return;
                var used = settings.groups.Where(group => group.number > 0).Select(group => group.number).ToHashSet();
                if (used.Count != settings.groups.Count(group => group.number > 0)) return;
                var updates = new List<(UISettings.Group Group, int Number)>();
                foreach (var group in settings.groups.Where(group => group.number <= 0)) {
                    var number = settings.NewGroupNumber();
                    while (!used.Add(number)) number = settings.NewGroupNumber();
                    updates.Add((group, number));
                }
                if (updates.Count is 0) return;
                UIEditPlan.Settings(settings, "Assign UI group numbers", () => {
                    foreach (var update in updates) update.Group.number = update.Number;
                }).Apply();
            }

            static SettingsIssue Issue(string message) {
                return new SettingsIssue(BuildTarget.NoTarget, true, message, "Edit Groups", () => SessionState.SetBool(UISettingsProvider.GroupsKey, true));
            }
        }

        internal static string Text(UISettings settings) {
            var text = new StringBuilder();
            foreach (var group in settings.groups.OrderBy(group => group.number)) text.Append($"{group.number} {group.name}\n");
            return text.ToString();
        }

        private static string FileText() {
            return File.Exists(Path) ? File.ReadAllText(UIFilePath.ForIO(Path)) : "";
        }

        internal static bool IsCurrent(UISettings settings) => UIGroupPublication.IsCurrent(Path, settings.groups.Select(group => (group.number, group.name)), false);
        internal static bool IsCurrent(UISettings settings, int number) => UIGroupPublication.IsCurrent(Path, settings.groups.Select(group => (group.number, group.name)), false, number);
        internal static bool IsPending(UISettings settings) => !IsCurrent(settings);

        internal static bool CanApply(UISettings settings, int? number = null) {
            if (settings == null || number.HasValue && RevertProblem() != null) return false;
            return !Issues(settings, Output(settings, number), false).Any();
        }

        private static List<UISettings.Group> Output(UISettings settings, int? number) {
            return UIGroupPublication.Output(Path, settings.groups.Select(group => (group.number, group.name)), false, number)
                .Select(group => new UISettings.Group { number = group.Number, name = group.Name }).ToList();
        }

        internal static void Apply(UISettings settings, int? number = null) {
            if (settings == null) return;
            var groups = Output(settings, number);
            if (Issues(settings, groups, false).Any()) throw new InvalidOperationException("Fix the identity issues in the selected output before applying.");
            var text = string.Concat(groups.OrderBy(group => group.number).Select(group => $"{group.number} {group.name}\n"));
            var plan = new UIEditPlan("Apply UI group identities");
            plan.Files(Path);
            plan.Change(() => {
                Directory.CreateDirectory(UIFilePath.ForIO(System.IO.Path.GetDirectoryName(Path)!));
                File.WriteAllText(UIFilePath.ForIO(Path), text, new UTF8Encoding(false));
                AssetDatabase.Refresh();
            });
            plan.Apply();
        }

        internal static string RevertProblem() => UIGroupPublication.RevertProblem(Path, false);

        internal static void Revert(UISettings settings, int? number = null) {
            if (settings == null) return;
            var published = UIGroupPublication.Read(Path, false);
            var restored = new List<UISettings.Group>();
            foreach (var identity in published) {
                var group = settings.groups.SingleOrDefault(item => item.number == identity.Number)
                    ?? new UISettings.Group { number = identity.Number };
                restored.Add(group);
            }
            UIEditPlan.Settings(settings, "Revert UI group identities", () => {
                if (number is { } selected) {
                    var identity = published.SingleOrDefault(item => item.Number == selected);
                    var current = settings.groups.SingleOrDefault(item => item.number == selected);
                    if (identity.Name == null) { if (current != null) settings.groups.Remove(current); }
                    else {
                        current ??= new UISettings.Group { number = selected };
                        current.name = identity.Name;
                        if (!settings.groups.Contains(current)) settings.groups.Add(current);
                    }
                } else {
                    for (var i = 0; i < published.Count; ++i) restored[i].name = published[i].Name;
                    settings.groups = restored;
                }
            }).Apply();
        }

        internal static List<(string From, string To)> Renames(UISettings settings) {
            var old = new Dictionary<int, string>();
            foreach (var line in FileText().Split('\n')) {
                var parts = line.Trim().Split(' ');
                if (parts.Length is 2 && int.TryParse(parts[0], out var number)) old[number] = parts[1];
            }
            return settings.groups.Where(group => old.TryGetValue(group.number, out var name) && name != group.name)
                .Select(group => (old[group.number], group.name)).ToList();
        }

        internal static string Revision(UISettings settings) {
            using var hash = SHA256.Create();
            var inputs = new StringBuilder(FileText() + "\0" + JsonUtility.ToJson(settings));
            var assemblies = CompilationPipeline.GetAssemblies(AssembliesType.Editor).Concat(CompilationPipeline.GetAssemblies(AssembliesType.Player)).OrderBy(assembly => assembly.name).ToArray();
            var packages = PackageInfo.GetAllRegisteredPackages();
            var roots = new List<string> { "Assets" };
            roots.AddRange(packages.Where(package => package.source is PackageSource.Embedded or PackageSource.Local).Select(package => package.resolvedPath));
            var files = roots.Where(Directory.Exists).SelectMany(root => Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
                .Where(path => System.IO.Path.GetExtension(path) is ".cs" or ".asmdef" or ".asmref")
                .Concat(packages.Select(package => package.resolvedPath).Where(Directory.Exists)
                    .SelectMany(root => Directory.EnumerateFiles(root, "*.asm*", SearchOption.AllDirectories)).Where(path => System.IO.Path.GetExtension(path) is ".asmdef" or ".asmref"))
                .Concat(assemblies.SelectMany(assembly => assembly.sourceFiles)).Select(System.IO.Path.GetFullPath).Distinct().OrderBy(path => path, StringComparer.Ordinal);
            var referenceHashes = new Dictionary<string, string>();
            foreach (var assembly in assemblies) {
                inputs.Append('\0').Append(assembly.name).Append('\0').AppendJoin(";", assembly.defines);
                // A source can move between assemblies without changing the union of source paths or bytes.
                foreach (var source in assembly.sourceFiles.Select(System.IO.Path.GetFullPath).OrderBy(path => path, StringComparer.Ordinal))
                    inputs.Append('\0').Append(source).Append(':').Append(Digest(source, hash, referenceHashes));
                var definition = CompilationPipeline.GetAssemblyDefinitionFilePathFromAssemblyName(assembly.name);
                if (!string.IsNullOrEmpty(definition)) inputs.Append('\0').Append(definition).Append(':').Append(Digest(definition, hash, referenceHashes));
                foreach (var reference in assembly.allReferences.OrderBy(path => path, StringComparer.Ordinal)) {
                    inputs.Append('\0').Append(reference);
                    inputs.Append(':').Append(Digest(reference, hash, referenceHashes));
                }
            }
            foreach (var file in files) {
                inputs.Append('\0').Append(file).Append(':').Append(Digest(file, hash, referenceHashes));
            }
            return Convert.ToBase64String(hash.ComputeHash(Encoding.UTF8.GetBytes(inputs.ToString())));

            static string Digest(string path, SHA256 hash, Dictionary<string, string> referenceHashes) {
                var physical = path;
                if (path.StartsWith("Packages/", StringComparison.Ordinal) && PackageInfo.FindForAssetPath(path) is { } package)
                    physical = System.IO.Path.Combine(package.resolvedPath, path.Substring(package.assetPath.Length + 1));
                physical = System.IO.Path.GetFullPath(physical);
                if (!referenceHashes.TryGetValue(physical, out var digest)) {
                    HashedFiles++;
                    var file = UIFilePath.ForIO(physical);
                    digest = File.Exists(file) ? Convert.ToBase64String(hash.ComputeHash(File.ReadAllBytes(file))) : "missing";
                    referenceHashes.Add(physical, digest);
                }
                return digest;
            }
        }

        internal static void Refactor(UISettings settings, CodeRename.Plan plan, string revision) {
            try {
                EditorUtility.DisplayProgressBar("Refactor UI group references", "Checking the preview is current, then applying references", .1f);
                if (settings == null) throw new InvalidOperationException("The UI settings are missing.");
                if (revision != Revision(settings) || !IsPending(settings) || !CanApply(settings)) throw new InvalidOperationException("UI group preview is stale. Preview the refactor again.");
                if (plan == null) throw new InvalidOperationException("The UI group preview is missing. Preview the refactor again.");
                var edit = new UIEditPlan("Refactor UI group references");
                edit.Files(plan.Paths.ToArray());
                edit.Change(() => CodeRename.Apply(plan));
                edit.Apply();
            } finally { EditorUtility.ClearProgressBar(); }
        }
    }
}