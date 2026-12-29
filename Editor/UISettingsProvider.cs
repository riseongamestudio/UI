using System;

using System.Collections.Generic;

using System.IO;

using System.Linq;

using System.Runtime.CompilerServices;

using RiseOn.Core.Editor;

using RiseOn.Core.Editor.SearchWindow;

using Sirenix.OdinInspector;

using UnityEditor;

using UnityEditor.Build;

using UnityEditor.Build.Reporting;

using UnityEngine;

using UnityEngine.InputSystem;

using UnityEngine.UIElements;








namespace RiseOn.UI.Editor {

    internal static class UISettingsProvider {

        internal const string PagePath = "Project/RiseOn/UI";

        internal const string RootKey = "RiseOn.UI.Root";

        internal const string ElementsKey = "RiseOn.UI.Elements";

        internal const string GroupsKey = "RiseOn.UI.Groups";

        internal const string AssetPath = "Assets/RiseOn/UI/Resources/" + UISettings.ResourceName + ".asset";

        // SectionRows retains delegates; callbacks keep only IDs and resolve their current asset per invocation.

        private static readonly SectionRows elements = new();

        private static readonly SectionRows groups = new();

        private static readonly Dictionary<int, SectionRows> members = new();

        private static CodeRename.Plan renamePlan;

        private static Vector2 renameScroll;

        private static string renameRevision;

        private static string renameStamp;

        // Empty generated enums have no renameable member. Tests choose a real fixture symbol;

        // the button still builds and validates its preview through the production path.

        internal static Type RenameTarget { get; set; }

        internal static CodeRename.Plan RenamePreview => renamePlan;

        // Batchmode cannot interact with a native modal; window tests supply only its response.

        internal static Func<string, string, string, string, bool> RefactorConfirmation { get; set; }

        private static SerializedObject inputSettings;

        private static bool? expandInput;

        private static bool reloading;

        private static int pageEpoch;

        internal static int PageEpoch => pageEpoch;

        private static int nextIdentity;

        private sealed class GroupIdentity { internal int value; }

        // Weak keys do not keep a closed page's catalog or groups alive.

        private static readonly ConditionalWeakTable<UISettings.Group, GroupIdentity> identities = new();

        private static int Identity(UISettings.Group group) => identities.GetValue(group, _ => new GroupIdentity { value = ++nextIdentity }).value;



        internal static SerializedObject InputSettings => inputSettings;

        internal static bool ObservingInput { get; private set; }

        internal static event Action<string, Rect, bool> Drawn;

        internal static event Action<string, Rect, bool> GroupActionDrawn;



        internal static void Observe(string label, Rect rect) {

            if (Event.current.type is EventType.Repaint) Drawn?.Invoke(label, GUIUtility.GUIToScreenRect(rect), GUI.enabled);

        }



        [MenuItem("RiseOn/UI", priority = 1000)]

        internal static void Open() {

            SettingsService.OpenProjectSettings(PagePath);

        }



        [SettingsProvider]

        internal static SettingsProvider Create() {

            // Unity can deactivate a rebuilt provider before its first draw after a reload.

            var drawn = false;

            SettingsProvider provider = null;

            return provider = new SettingsProvider(PagePath, SettingsScope.Project) {

                guiHandler = _ => {

                    using var page = SettingsPage.Begin();

                    if (!drawn) UISettingsValidation.Activate(provider);

                    drawn = true;

                    Draw(Find());

                },

                activateHandler = (_, _) => UISettingsValidation.Activate(provider),

                deactivateHandler = () => {

                    UISettingsValidation.Deactivate(provider);

                    if (drawn) Deactivate(Find());

                    else ReleasePreview();

                    drawn = false;

                },

                keywords = new[] { "ui", "panel", "root", "elements", "groups", "input", "back", "FloatText", "scene", "preload" }

            };



            static void Deactivate(UISettings settings) {

                try {

                    // Utils owns pending settings saves during reload.

                    if (!reloading) {

                        FinishEditing();

                        Undo.FlushUndoRecordObjects();

                        SaveDisplayedAssets(settings, true);

                    }

                } finally { ReleasePreview(); }

            }

        }



        internal static UISettings Find(bool fresh = false) {

            // The exact path is immediate after creation, before the shared find cache's next projectChanged event.

            var exact = AssetDatabase.LoadAssetAtPath<UISettings>(AssetPath);

            if (exact != null) return exact;

            UISettings found = null;

            foreach (var path in fresh ? AssetDatabase.FindAssets("t:" + nameof(UISettings)).Select(AssetDatabase.GUIDToAssetPath) : AssetFindUtility.Paths("t:" + nameof(UISettings))) {

                if (Path.GetFileNameWithoutExtension(path) is not UISettings.ResourceName) continue;

                var candidate = AssetDatabase.LoadAssetAtPath<UISettings>(path);

                if (candidate == null) continue;

                if (found != null) return null;

                found = candidate;

            }

            return found;

        }



        internal static IEnumerable<SettingsIssue> Issues(UISettings settings) => Issues(settings, false);

        // AI collection omits the optional HUD delegate and cached scene-object usage scan.
        internal static IEnumerable<SettingsIssue> Issues(UISettings settings, bool readOnlyAI, bool forDraw = false) {

            foreach (var issue in UIPlatformRules.Issues()) yield return readOnlyAI ? UIIssueIdentity.Tag(issue, "platform.safe-area", "Android safe-area rendering is disabled. Enable Render outside safe area in Player settings.") : issue;

            foreach (var issue in UIResourceRules.Issues(fresh: readOnlyAI, forDraw: forDraw)) yield return readOnlyAI ? UIIssueIdentity.Tag(issue, "resources.invalid", "UI Resources identities conflict or a package asset is stored in Resources. Review UI resource ownership.") : issue;

            foreach (var issue in UISceneSettings.Issues(settings, !readOnlyAI, fresh: readOnlyAI)) yield return readOnlyAI ? UIIssueIdentity.Tag(issue, "scene-preload.invalid", "A Scene adapter version or scene preload mapping is invalid. Review Scene preloads in UI settings.") : issue;

            if (settings == null) {

                yield return UIIssueIdentity.TagIf(new SettingsIssue(BuildTarget.NoTarget, true, "The UI catalog is missing.", "Create UI settings", () => LoadOrCreate()), readOnlyAI, "catalog.missing", "The UI catalog is missing. Create UI settings.");

                yield break;

            }

            var settingsId = settings.GetEntityId();

            if (OutsideResources(settings) is { } path)

                yield return UIIssueIdentity.TagIf(new SettingsIssue(BuildTarget.NoTarget, true, $"{path} is outside Resources, so the game cannot load its UI catalog.", "Move it", () => MoveSettings(settingsId)), readOnlyAI, "catalog.location", "The UI catalog is outside Resources and cannot be loaded by the game. Move it through UI settings.");

            if (string.IsNullOrEmpty(settings.backAction?.name))

                yield return UIIssueIdentity.TagIf(new SettingsIssue(BuildTarget.NoTarget, true, "The Back input action has no name. Name it before editing Input or building.", "Name Back action", () => NameBack(settings)), readOnlyAI, "input.back-name", "The Back input action has no name. Name it before editing Input or building.");

            foreach (var issue in UIRootRules.Issues(settings)) yield return readOnlyAI ? UIIssueIdentity.Tag(issue, "root.invalid", "The UI root prefab or its canvas/layer hierarchy is invalid. Review the assigned root in UI settings.") : issue;

            foreach (var issue in UICatalogEditor.Issues(settings, fresh: readOnlyAI)) yield return readOnlyAI ? UIIssueIdentity.Tag(issue, "catalog.invalid", "A UI element prefab, runtime type, panel member, or widget declaration is invalid. Review Elements in UI settings.") : issue;

            foreach (var issue in UIAddressables.Issues(settings)) yield return readOnlyAI ? UIIssueIdentity.Tag(issue, "addressables.invalid", "UI resource configuration, owned group, schemas, or catalog entries need repair. Review resource ownership in UI settings.") : issue;

            foreach (var issue in UIGroupsFile.Issues(settings)) yield return readOnlyAI ? UIIssueIdentity.Tag(issue, "groups.invalid", "A UI group name, persistent number, or element membership is invalid. Review Groups in UI settings.") : issue;

            foreach (var issue in FloatTextGroupsFile.Issues(settings)) yield return readOnlyAI ? UIIssueIdentity.Tag(issue, "float-text.invalid", "A FloatText group identity, overlap, or gap is invalid. Review FloatText in UI settings.") : issue;

            if (!FloatTextGroupsFile.IsCurrent(settings)) yield return UIIssueIdentity.TagIf(new SettingsIssue(BuildTarget.NoTarget, true,

                "Apply FloatText changes before building.", "Edit FloatText", () => SessionState.SetBool(FloatTextSettings.Key, true)), readOnlyAI, "float-text.unapplied", "FloatText group identities have unapplied changes. Apply before building.");

            if (!readOnlyAI) foreach (var issue in UIGroupUsage.Issues(settings)) yield return readOnlyAI ? UIIssueIdentity.Tag(issue, "group-use.invalid", "A serialized UI group reference is invalid. Review UI group uses.") : issue;

            if (!UIGroupsFile.IsCurrent(settings)) yield return UIIssueIdentity.TagIf(new SettingsIssue(BuildTarget.NoTarget, true, "Apply UI group changes before building.", "Edit Groups", () => SessionState.SetBool(GroupsKey, true)), readOnlyAI, "groups.unapplied", "UI group identities have unapplied changes. Apply the group catalog before building.");



            static UISettings LoadOrCreate() {

                var found = Find();

                if (found != null) return found;

                if (AssetFindUtility.Paths("t:" + nameof(UISettings)).Count(path => Path.GetFileNameWithoutExtension(path) is UISettings.ResourceName) > 1) return null;

                if (File.Exists(AssetPath)) return null;

                var plan = PlanCreateSettings();

                if (plan == null) return null;

                plan.Apply();

                return AssetDatabase.LoadAssetAtPath<UISettings>(AssetPath);

            }



            static void MoveSettings(UnityEngine.EntityId settingsId) {

                var settings = EditorUtility.EntityIdToObject(settingsId) as UISettings;

                if (settings == null || AssetDatabase.LoadMainAssetAtPath(AssetPath) != null || File.Exists(AssetPath)) return;

                var source = AssetDatabase.GetAssetPath(settings);

                if (string.IsNullOrEmpty(source) || !File.Exists(source)) return;

                var plan = new UIEditPlan("Move UI settings");

                plan.Files(source, AssetPath);

                plan.Change(() => {

                    Directory.CreateDirectory(UIFilePath.ForIO(Path.GetDirectoryName(AssetPath)!));

                    AssetDatabase.Refresh();

                    var error = AssetDatabase.MoveAsset(source, AssetPath);

                    if (!string.IsNullOrEmpty(error)) throw new InvalidOperationException(error);

                });

                plan.Apply();

            }



            static string OutsideResources(UISettings settings) {

                var path = AssetDatabase.GetAssetPath(settings);

                if (string.IsNullOrEmpty(path)) return null;

                var parts = path.Split('/');

                if (parts.Any(part => part.Equals("Editor", StringComparison.OrdinalIgnoreCase)

                    || part.Equals("StreamingAssets", StringComparison.OrdinalIgnoreCase))) return path;

                var resources = path.LastIndexOf("/Resources/", StringComparison.OrdinalIgnoreCase);

                return resources < 0 || !Path.ChangeExtension(path.Substring(resources + "/Resources/".Length), null)

                    .Equals(UISettings.ResourceName, StringComparison.OrdinalIgnoreCase) ? path : null;

            }



            static void NameBack(UISettings settings) {

                if (settings == null || !string.IsNullOrEmpty(settings.backAction?.name)) return;

                UIEditPlan.Settings(settings, "Name Back action", () => {

                    if (settings.backAction == null) settings.backAction = new InputAction(name: "Back", type: InputActionType.Button, binding: "*/{Back}");

                    else settings.backAction.Rename("Back");

                }).Apply();

            }

        }



        internal static void Draw(UISettings settings) {

            ValidatePreview();

            if (settings == null) ReleasePreview();

            SettingsIssue.Draw(UISettingsValidation.ForDraw(settings));

            if (settings == null) { UISceneSettings.Draw(null); return; }

            SaveDisplayedAssets(settings, false);

            DrawApply(settings);

            DrawRoot(settings);

            DrawElements(settings);

            DrawGroups(settings);

            UISceneSettings.Draw(settings);

            using (var section = Section.Foldout("RiseOn.UI.Input", "Input", "The Back action is cloned for runtime; the settings action stays unchanged.", padded: string.IsNullOrEmpty(settings.backAction?.name), onFold: (open, alt) => { if (alt) expandInput = open; })) {

                Observe("Input", GUILayoutUtility.GetLastRect());

                // The Input System drawer names unnamed actions and rewrites their bindings merely on draw.

                if (section.Open) {

                    if (string.IsNullOrEmpty(settings.backAction?.name)) {

                        ReleaseInput();

                        EditorGUILayout.LabelField("Use Name Back action in Issues to edit the bindings.", EditorStyles.wordWrappedLabel);

                    } else {

                        if (inputSettings == null || inputSettings.targetObject != settings) {

                            ReleaseInput();

                            inputSettings = new SerializedObject(settings);

                            ObjectChangeEvents.changesPublished += InputChanged;

                            AssemblyReloadEvents.beforeAssemblyReload += BeforeReload;

                            EditorApplication.update += ValidatePreview;

                            ObservingInput = true;

                        }

                        inputSettings.Update();

                        using var action = inputSettings.FindProperty(nameof(UISettings.backAction));

                        if (expandInput is { } open) { action.isExpanded = open; expandInput = null; }

                        var rect = EditorGUILayout.GetControlRect(false, EditorGUI.GetPropertyHeight(action, true));

                        EditorGUI.PropertyField(rect, action, new GUIContent("Back"), true);

                        Observe("Back", rect);

                        if (inputSettings.hasModifiedProperties) {

                            ChangeInput(settings, inputSettings);

                        }

                    }

                } else if (inputSettings != null) {

                    try {

                        FinishEditing();

                        SaveDisplayedAssets(settings, true);

                    } finally { ReleaseInput(); }

                }

            }



            FloatTextSettings.Draw(settings);



            static void DrawApply(UISettings settings) {

                if (!UIGroupsFile.IsPending(settings)) return;

                var valid = UIGroupsFile.CanApply(settings);

                var problem = UIGroupsFile.RevertProblem();

                var actions = new List<(GUIContent, bool)>();

                if (valid) actions.Add((new GUIContent("Apply"), true));

                if (problem == null) actions.Add((new GUIContent("Revert", "Restore the published group identities"), true));

                const string PendingMessage = "UI groups have unapplied changes. Apply updates UIGroup. Revert restores published names and IDs. Use Preview renames to update scripts.";

                var picked = HelpBoxUtility.Draw(PendingMessage, MessageType.Warning, actions.ToArray());

                Observe(PendingMessage, GUILayoutUtility.GetLastRect());

                foreach (var action in actions) Observe(action.Item1.text, GUILayoutUtility.GetLastRect());

                ObserveGroupActions(PendingMessage, GUILayoutUtility.GetLastRect(), actions);

                if (picked >= 0) {

                    if (actions[picked].Item1.text is "Revert") UIGroupsFile.Revert(settings);

                    else UIGroupsFile.Apply(settings);

                    renamePlan = null;

                    GUIUtility.ExitGUI();

                }

                if (!valid) { renamePlan = null; return; }

                var renames = UIGroupsFile.Renames(settings);

                if (renames.Count is 0) return;



                if (GUILayout.Button("Preview renames")) {

                    renameStamp = UIGroupsFile.PreviewStamp(settings);

                    try {

                        EditorUtility.DisplayProgressBar("Preview UI group renames", "Fingerprinting project inputs", .05f);

                        renameRevision = UIGroupsFile.Revision(settings);

                        EditorUtility.DisplayProgressBar("Preview UI group renames", "Validating every script and resolving references", .25f);

                        renamePlan = CodeRename.Preview(RenameTarget ?? typeof(UIGroup), renames);

                        EditorUtility.DisplayProgressBar("Preview UI group renames", "Checking inputs and preparing preview", .9f);

                        if (renameRevision != UIGroupsFile.Revision(settings)) { renamePlan = null; throw new InvalidOperationException("UI group inputs changed during Preview. Preview again."); }

                        UIRefactorPreview.Prepare(renamePlan).MeasureWidth();

                    } finally { EditorUtility.ClearProgressBar(); }

                }

                Observe("Preview renames", GUILayoutUtility.GetLastRect());

                if (renamePlan == null) return;

                if (renameStamp != UIGroupsFile.PreviewStamp(settings)) { renamePlan = null; return; }

                DrawRefactorPreview(renamePlan, ref renameScroll);

                Observe("Refactor preview", GUILayoutUtility.GetLastRect());

                if (renamePlan.Paths.Count is 0) return;

                if (GUILayout.Button("Refactor") && (RefactorConfirmation ?? EditorUtility.DisplayDialog)("Refactor UI group references", $"Refactor {renamePlan.Paths.Count} files with {renamePlan.TotalReferences} references?", "Refactor", "Cancel")) {

                    try { UIGroupsFile.Refactor(settings, renamePlan, renameRevision); } finally { renamePlan = null; }

                    GUIUtility.ExitGUI();

                }

                Observe("Refactor", GUILayoutUtility.GetLastRect());



                // HelpBoxUtility reports its enclosing rect. Adapt that public layout to the page's

                // control observer without reaching into compiler-generated helpers in Utils.

                static void ObserveGroupActions(string message, Rect rect, List<(GUIContent Content, bool Enabled)> actions) {

                    if (GroupActionDrawn == null || Event.current.type is not EventType.Repaint || actions.Count is 0) return;

                    const float Gap = 4;

                    var box = EditorStyles.helpBox;

                    var height = EditorGUIUtility.singleLineHeight + 2;

                    var plain = new GUIStyle(box) {

                        fontSize = EditorStyles.label.fontSize,

                        padding = new RectOffset(box.padding.left + (int)EditorStyles.label.lineHeight + 2, box.padding.right, box.padding.top, box.padding.bottom)

                    };

                    var widths = actions.Select(action => Mathf.Max(HelpBoxUtility.ButtonWidth, Mathf.Ceil(GUI.skin.button.CalcSize(action.Content).x))).ToArray();

                    var beside = new GUIStyle(plain) { padding = new RectOffset(plain.padding.left, box.padding.right * 2 + (int)(widths.Sum() + Gap * (actions.Count - 1)), box.padding.top, box.padding.bottom), margin = new RectOffset() };

                    var under = new GUIStyle(plain) { padding = new RectOffset(plain.padding.left, box.padding.right, box.padding.top, box.padding.bottom * 2 + (int)height), margin = new RectOffset() };

                    var content = new GUIContent(message);

                    var columns = Mathf.Max(1, Mathf.FloorToInt((Mathf.Max(1, rect.width - box.padding.horizontal) + Gap) / (widths.Max() + Gap)));

                    var rows = Mathf.CeilToInt((float)actions.Count / columns);

                    var below = rows > 1 || under.CalcHeight(content, rect.width) < Mathf.Max(beside.CalcHeight(content, rect.width), height + box.padding.vertical);

                    var right = rect.xMax - box.padding.right;

                    for (var i = actions.Count - 1; i >= 0; i--) {

                        var width = Mathf.Max(0, (rect.width - box.padding.horizontal - (columns - 1) * Gap) / columns);

                        var place = below

                            ? new Rect(rect.x + box.padding.left + i % columns * (width + Gap), rect.yMax - box.padding.bottom - rows * height - (rows - 1) * Gap + i / columns * (height + Gap), width, height)

                            : new Rect(right - widths[i], rect.center.y - height / 2, widths[i], height);

                        GroupActionDrawn.Invoke(actions[i].Content.text, GUIUtility.GUIToScreenRect(PixelUtility.Snap(place)), GUI.enabled && actions[i].Enabled);

                        right = place.x - Gap;

                    }

                }

            }



            static void DrawRoot(UISettings settings) {

                var settingsId = settings.GetEntityId();

                using var section = Section.Foldout(RootKey, "Root", "The prefab the game builds its UI from; empty uses the built-in view. Edit it in Prefab Mode.");

                Observe("Root", GUILayoutUtility.GetLastRect());

                if (!section.Open) return;

                var line = EditorGUILayout.GetControlRect();

                var value = EditorGUI.PrefixLabel(line, new GUIContent("Custom Root View"));

                const float CreateWidth = 104;

                var button = new Rect(value.xMax - CreateWidth, value.y, CreateWidth, value.height);

                var field = Rect.MinMaxRect(value.x, value.y, Mathf.Max(value.x, button.x - Section.LabelGap), value.yMax);

                if (UIRootRules.PackPrefab != null && GUI.Button(button, "Create Variant")) {

                    UIRootVariantWindow.Open(settingsId);

                }

                ObjectField(field, settings.customRootView, UIRootRules.Missing(settings) ? "Missing (GameObject)" : "Built-in view", rect => PickRoot(rect, settingsId));

                Observe("Root prefab", field);

                var e = Event.current;

                if (field.Contains(e.mousePosition) && e.type is EventType.DragUpdated or EventType.DragPerform) {

                    var prefab = DragAndDrop.objectReferences.Length is 1 ? DragAndDrop.objectReferences[0] as GameObject : null;

                    var valid = UIRootRules.IsRoot(prefab);

                    DragAndDrop.visualMode = valid ? DragAndDropVisualMode.Link : DragAndDropVisualMode.Rejected;

                    if (valid && e.type is EventType.DragPerform) { DragAndDrop.AcceptDrag(); SetRoot(settings, prefab); }

                    e.Use();

                }



                static void PickRoot(Rect rect, UnityEngine.EntityId settingsId) {

                    var epoch = pageEpoch;

                    var current = EditorUtility.EntityIdToObject(settingsId) as UISettings;

                    if (current == null) return;

                    var choices = new List<SearchChoice<string>> { new("Built-in view", "") };

                    choices.AddRange(UIRootRules.Roots().Select(RootChoice));

                    ChoiceSearchWindow.Open(rect, "Root prefab", choices, (string guid) => {

                        if (epoch == pageEpoch) SelectRoot(settingsId, guid);

                    }, selected: AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(current.customRootView)));



                    static SearchChoice<string> RootChoice(string path) {

                        var guid = AssetDatabase.AssetPathToGUID(path);

                        return new SearchChoice<string>(path, guid, icon: () => AssetPreview.GetMiniThumbnail(AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid))));

                    }

                }

            }



            static void DrawElements(UISettings settings) {

                var settingsId = settings.GetEntityId();

                var epoch = pageEpoch;

                var rowGuids = settings.catalog.Select(entry => entry.guid).ToArray();

                using var section = Section.Foldout(ElementsKey, "Elements", "One prefab per panel, Hud, or Widget type. Elements are loaded on demand or through preload groups.", buttons: 1, padded: false, showArrow: settings.catalog.Count > 0);

                var canAdd = UISettingsValidation.CanAddElement(settings);

                using (new EditorGUI.DisabledScope(!canAdd)) {

                    if (section.Button(0, SdfIconType.Plus, "Add an element") && canAdd)

                        ChoiceSearchWindow.Open(section.Bar, "Add element", UICatalogEditor.Unregistered(settings), (string guid) => {

                            if (epoch == pageEpoch) AddElement(settingsId, guid);

                        });

                    Observe("Add element", section.ButtonRect(0));

                }

                if (!section.Open) return;

                elements.Draw(settings.catalog.Count, index => {

                    var current = EditorUtility.EntityIdToObject(settingsId) as UISettings;

                    if (epoch != pageEpoch || current == null || index < 0 || index >= current.catalog.Count) return;

                    var entry = current.catalog[index];

                    var panel = UICatalogEditor.Panel(entry.guid);

                    var rect = SectionRows.MarkFirstRow(EditorGUILayout.GetControlRect());

                    var value = EditorGUI.PrefixLabel(rect, new GUIContent(panel != null ? panel.GetType().Name : entry.typeName, entry.typeName));

                    ObjectField(value, panel != null ? panel.gameObject : null, "Missing prefab");

                }, "Use Add to register a panel prefab.", remove: index => {

                    ElementRemoval(settingsId, epoch, rowGuids)(index);

                }, removeTooltip: "Remove element", marksFirstRow: true);

            }



            static void DrawGroups(UISettings settings) {

                var settingsId = settings.GetEntityId();

                var epoch = pageEpoch;

                var identities = settings.groups.Select(Identity).ToArray();

                using var section = Section.Foldout(GroupsKey, "Groups", "Use case preload sets; an element can belong to several groups. Apply publishes names as UIGroup.", buttons: 1, padded: false,

                    onFold: (open, alt) => {

                        var current = EditorUtility.EntityIdToObject(settingsId) as UISettings;

                        if (alt && current != null) foreach (var group in current.groups) SessionState.SetBool(GroupKey(group), open);

                    }, showArrow: settings.groups.Count > 0);

                if (section.Button(0, SdfIconType.Plus, "Add a group")) {

                    AddGroup(settingsId);

                    SessionState.SetBool(GroupsKey, true);

                }

                if (!section.Open) return;

                groups.Draw(settings.groups.Count, index => {

                    var current = EditorUtility.EntityIdToObject(settingsId) as UISettings;

                    if (epoch == pageEpoch && current != null && index >= 0 && index < current.groups.Count) DrawGroup(current, current.groups[index]);

                }, "Add a group to preload a set of screens.", move: (from, to) => {

                    var current = EditorUtility.EntityIdToObject(settingsId) as UISettings;

                    if (epoch != pageEpoch || current == null || from < 0 || from >= current.groups.Count || to < 0 || to >= current.groups.Count

                        || from >= identities.Length || to >= identities.Length || Identity(current.groups[from]) != identities[from] || Identity(current.groups[to]) != identities[to]) return;

                    MoveGroup(settingsId, from, to);

                }, remove: index => {

                    var current = EditorUtility.EntityIdToObject(settingsId) as UISettings;

                    if (epoch != pageEpoch || current == null || index < 0 || index >= current.groups.Count || index >= identities.Length

                        || Identity(current.groups[index]) != identities[index]) return;

                    var group = current.groups[index];

                    var usages = UIGroupUsage.Find(group.number);

                    if (!EditorUtility.DisplayDialog("Remove UI group", $"Remove UIGroup.{group.name} ({group.number})? References must be updated manually.\n\n{(usages.Count is 0 ? "No source or serialized usages found." : string.Join("\n", usages))}", "Remove", "Keep")) return;

                    if (epoch != pageEpoch || current == null || index >= current.groups.Count || current.groups[index] != group) return;

                    RemoveGroup(settingsId, index);

                }, marksFirstRow: true);



                static void DrawGroup(UISettings settings, UISettings.Group group) {

                    var settingsId = settings.GetEntityId();

                    var number = group.number;

                    var epoch = pageEpoch;

                    var identity = Identity(group);

                    var rect = SectionRows.MarkFirstRow(EditorGUILayout.GetControlRect());

                    UIGroupDuplication.Draw(rect, settings, group);

                    const float Arrow = 14;

                    var arrow = new Rect(rect.x, rect.y, Arrow, rect.height);

                    var open = SessionState.GetBool(GroupKey(group), true);

                    // An empty membership has no disclosure control; the picker and item actions stay available.

                    var nextOpen = group.elementGuids.Count == 0 || EditorGUI.Foldout(arrow, open, GUIContent.none, true);

                    SessionState.SetBool(GroupKey(group), nextOpen);

                    var column = Mathf.Min(rect.xMax, rect.x + EditorGUIUtility.labelWidth + Section.LabelGap);

                    var name = Rect.MinMaxRect(arrow.xMax, rect.y, Mathf.Max(arrow.xMax, column - Section.LabelGap), rect.yMax);

                    EditorGUI.BeginChangeCheck();

                    var next = EditorGUI.DelayedTextField(name, group.name ?? "");

                    if (EditorGUI.EndChangeCheck()) {

                        RenameGroup(settingsId, settings.groups.IndexOf(group), next.Trim());

                    }

                    var choice = Rect.MinMaxRect(column, rect.y, rect.xMax, rect.yMax);

                    var countLabel = new GUIContent($"{group.elementGuids.Count} {(group.elementGuids.Count is 1 ? "element" : "elements")}");

                    var unique = ResolveGroup(settingsId, number) != null;

                    if (!unique) {

                        var numberRect = EditorGUILayout.GetControlRect();

                        EditorGUI.BeginChangeCheck();

                        var nextNumber = EditorGUI.DelayedIntField(numberRect, "Number", number);

                        if (EditorGUI.EndChangeCheck()) ChangeGroupNumber(settingsId, settings.groups.IndexOf(group), nextNumber);

                        Observe("Group number: " + group.name, numberRect);

                    }

                    using var readOnly = new EditorGUI.DisabledScope(!unique);

                    if (!unique || settings.catalog.Count is 0) GUI.Label(choice, countLabel, Section.CutLabel);

                    else if (EditorGUI.DropdownButton(choice, countLabel, FocusType.Keyboard)) {

                        ChoiceSearchWindow.OpenToggles(choice, "Group elements", settings.catalog.Select(element => new SearchChoice<string>(element.typeName ?? element.guid, element.guid)),

                            guid => {

                                return CurrentGroup(settingsId, number, epoch, identity)?.elementGuids.Contains(guid) is true;

                            }, (string guid) => {

                                if (CurrentGroup(settingsId, number, epoch, identity) != null) ToggleMember(settingsId, number, guid);

                            });

                    }

                    Observe($"{group.elementGuids.Count} {(group.elementGuids.Count is 1 ? "element" : "elements")}", choice);

                    DrawItemActions(settings, number, false);

                    if (Section.BeginFade(GroupKey(group), nextOpen)) {

                        if (!unique) {

                            // Ambiguous numbers have no editable identity. Draw each group's actual data immediately.

                            foreach (var guid in group.elementGuids) DrawMember(guid);

                        } else {

                            if (!members.TryGetValue(number, out var rows)) members.Add(number, rows = new SectionRows());

                            rows.Draw(group.elementGuids.Count, index => {

                                var member = CurrentGroup(settingsId, number, epoch, identity);

                                if (member == null || index < 0 || index >= member.elementGuids.Count) return;

                                DrawMember(member.elementGuids[index]);

                            }, "Choose elements to preload.", remove: MemberRemoval(settingsId, number, epoch, identity, group.elementGuids.ToArray()), marksFirstRow: true);

                        }

                    }

                    Section.EndFade();



                    static void DrawMember(string guid) {

                        var panel = UICatalogEditor.Panel(guid);

                        var rect = SectionRows.MarkFirstRow(EditorGUILayout.GetControlRect());

                        rect.xMin += Section.Indent;

                        ObjectField(rect, panel != null ? panel.gameObject : null, "Missing element: " + guid);

                    }

                }

            }



            static string GroupKey(UISettings.Group group) {

                return $"RiseOn.UI.Group.{group.number}";

            }

        }



        internal static Action<int> ElementRemoval(UnityEngine.EntityId settingsId) {

            var settings = EditorUtility.EntityIdToObject(settingsId) as UISettings;

            return ElementRemoval(settingsId, pageEpoch, settings != null ? settings.catalog.Select(entry => entry.guid).ToArray() : Array.Empty<string>());

        }



        internal static void DrawItemActions(UISettings settings, int number, bool floatText) {

            if (floatText ? FloatTextGroupsFile.IsCurrent(settings, number) : UIGroupsFile.IsCurrent(settings, number)) return;

            var problem = floatText ? FloatTextGroupsFile.RevertProblem() : UIGroupsFile.RevertProblem();

            var invalid = !(floatText ? FloatTextGroupsFile.CanApply(settings, number) : UIGroupsFile.CanApply(settings, number));

            using var row = new EditorGUILayout.HorizontalScope();

            using (new EditorGUI.DisabledScope(problem != null || invalid)) {

                if (GUILayout.Button(new GUIContent("Apply group", problem ?? "Publish only this group's number and name"))) {

                    if (floatText) FloatTextGroupsFile.Apply(settings, number);

                    else UIGroupsFile.Apply(settings, number);

                    GUIUtility.ExitGUI();

                }

                Observe($"Apply group: {number}", GUILayoutUtility.GetLastRect());

            }

            using (new EditorGUI.DisabledScope(problem != null)) {

                if (GUILayout.Button(new GUIContent("Revert group", problem ?? "Restore only this group's published identity"))) {

                    if (floatText) FloatTextGroupsFile.Revert(settings, number);

                    else UIGroupsFile.Revert(settings, number);

                    GUIUtility.ExitGUI();

                }

            }

        }



        private static Action<int> ElementRemoval(UnityEngine.EntityId settingsId, int epoch, string[] guids) {

            return index => {

                var settings = EditorUtility.EntityIdToObject(settingsId) as UISettings;

                if (epoch != pageEpoch || settings == null || index < 0 || index >= guids.Length || index >= settings.catalog.Count || settings.catalog[index].guid != guids[index]) return;

                RemoveElement(settingsId, index);

            };

        }



        internal static UISettings.Group CurrentGroup(UnityEngine.EntityId settingsId, int number, int epoch, int identity) {

            var group = ResolveGroup(settingsId, number);

            return epoch == pageEpoch && group != null && Identity(group) == identity ? group : null;

        }



        internal static Action<int> MemberRemoval(UnityEngine.EntityId settingsId, int number) {

            var group = ResolveGroup(settingsId, number);

            return group == null ? _ => { } : MemberRemoval(settingsId, number, pageEpoch, Identity(group), group.elementGuids.ToArray());

        }



        private static Action<int> MemberRemoval(UnityEngine.EntityId settingsId, int number, int epoch, int identity, string[] guids) {

            return index => {

                var group = CurrentGroup(settingsId, number, epoch, identity);

                if (group == null || index < 0 || index >= guids.Length || index >= group.elementGuids.Count || group.elementGuids[index] != guids[index]) return;

                RemoveMember(settingsId, number, index);

            };

        }



        internal static void AddElement(UnityEngine.EntityId settingsId, string guid) {

            var settings = EditorUtility.EntityIdToObject(settingsId) as UISettings;

            if (settings == null || UIAddressables.Settings == null || UICatalogEditor.Panel(guid) == null) return;

            var panel = UICatalogEditor.Panel(guid);

            if (!UICatalogEditor.InPlayer(panel.GetType()) || settings.catalog.Any(element => element.guid == guid

                || UICatalogEditor.Panel(element.guid)?.GetType() == panel.GetType())) return;

            UICatalogEditor.Add(settings, guid);

        }



        internal static void RemoveElement(UnityEngine.EntityId settingsId, int index) {

            var settings = EditorUtility.EntityIdToObject(settingsId) as UISettings;

            if (settings == null || index < 0 || index >= settings.catalog.Count) return;

            UICatalogEditor.Remove(settings, index);

        }



        internal static void DrawRefactorPreview(CodeRename.Plan plan, ref Vector2 scroll) {

            UIRefactorPreview.Prepare(plan).Draw(ref scroll);

        }





        internal static UIEditPlan PlanCreateSettings() {

            if (File.Exists(AssetPath) || File.Exists(AssetPath + ".meta")) return null;

            var plan = new UIEditPlan("Create UI settings");

            plan.Files(AssetPath);

            plan.Change(() => {

                Directory.CreateDirectory(UIFilePath.ForIO(Path.GetDirectoryName(AssetPath)!));

                AssetDatabase.Refresh();

                var settings = ScriptableObject.CreateInstance<UISettings>();

                AssetDatabase.CreateAsset(settings, AssetPath);

                UIEditPlan.Created(settings, "Create UI settings");

                AssetDatabase.SaveAssetIfDirty(settings);

            });

            return plan;

        }



        internal static void ChangeInput(UISettings settings, SerializedObject input) {

            if (settings == null || input == null || input.targetObject != settings || !input.hasModifiedProperties) return;

            var plan = new UIEditPlan("Change UI input");

            plan.Touch(settings);

            plan.Change(() => {

                input.ApplyModifiedPropertiesWithoutUndo();

                EditorUtility.SetDirty(settings);

                UIEditPlan.Request(settings);

            });

            plan.Apply();

        }



        // Keep transient Plan closures in their own scope: SectionRows retains the draw callbacks' display class.

        internal static void AddGroup(UnityEngine.EntityId settingsId) {

            var settings = EditorUtility.EntityIdToObject(settingsId) as UISettings;

            if (settings == null) return;

            var name = "NewGroup";

            for (var i = 2; settings.groups.Any(group => group.name == name); i++) name = "NewGroup" + i;

            var added = new UISettings.Group { number = settings.NewGroupNumber(), name = name };

            UIEditPlan.Settings(settings, "Add UI group", () => settings.groups.Add(added)).Apply();

        }



        internal static void RenameGroup(UnityEngine.EntityId settingsId, int index, string name) {

            var settings = EditorUtility.EntityIdToObject(settingsId) as UISettings;

            if (settings == null || index < 0 || index >= settings.groups.Count || settings.groups[index].name == name) return;

            UIEditPlan.Settings(settings, "Rename UI group", () => settings.groups[index].name = name).Apply();

        }



        internal static void MoveGroup(UnityEngine.EntityId settingsId, int from, int to) {

            var settings = EditorUtility.EntityIdToObject(settingsId) as UISettings;

            if (settings == null || from == to || from < 0 || from >= settings.groups.Count || to < 0 || to >= settings.groups.Count) return;

            UIEditPlan.Settings(settings, "Reorder UI groups", () => {

                var group = settings.groups[from];

                settings.groups.RemoveAt(from);

                settings.groups.Insert(to, group);

            }).Apply();

        }



        // The header's list index remains unambiguous even when member numbers are duplicated.

        internal static void RemoveGroup(UnityEngine.EntityId settingsId, int index) {

            var settings = EditorUtility.EntityIdToObject(settingsId) as UISettings;

            if (settings == null || index < 0 || index >= settings.groups.Count) return;

            UIEditPlan.Settings(settings, "Remove UI group", () => {

                members.Remove(settings.groups[index].number);

                settings.groups.RemoveAt(index);

            }).Apply();

        }



        internal static void ChangeGroupNumber(UnityEngine.EntityId settingsId, int index, int number) {

            var settings = EditorUtility.EntityIdToObject(settingsId) as UISettings;

            if (settings == null || index < 0 || index >= settings.groups.Count || number <= 0

                || settings.groups.Where((group, row) => row != index).Any(group => group.number == number)) return;

            UIEditPlan.Settings(settings, "Change UI group number", () => {

                members.Remove(settings.groups[index].number);

                settings.groups[index].number = number;

            }).Apply();

        }



        internal static UISettings.Group ResolveGroup(UnityEngine.EntityId settingsId, int number) {

            var settings = EditorUtility.EntityIdToObject(settingsId) as UISettings;

            if (settings == null) return null;

            UISettings.Group found = null;

            foreach (var group in settings.groups) {

                if (group.number != number) continue;

                if (found != null) return null;

                found = group;

            }

            return found;

        }



        internal static void ToggleMember(UnityEngine.EntityId settingsId, int number, string guid) {

            var settings = EditorUtility.EntityIdToObject(settingsId) as UISettings;

            var group = ResolveGroup(settingsId, number);

            if (settings == null || group == null || settings.catalog.Count(element => element.guid == guid) is not 1

                || UICatalogEditor.Panel(guid) == null || group.elementGuids.Count(member => member == guid) > 1) return;

            UIEditPlan.Settings(settings, "Change UI group elements", () => {

                if (!group.elementGuids.Remove(guid)) group.elementGuids.Add(guid);

            }).Apply();

        }



        internal static void RemoveMember(UnityEngine.EntityId settingsId, int number, int index) {

            var settings = EditorUtility.EntityIdToObject(settingsId) as UISettings;

            var group = ResolveGroup(settingsId, number);

            if (settings == null || group == null || index < 0 || index >= group.elementGuids.Count) return;

            UIEditPlan.Settings(settings, "Remove UI group member", () => {

                group.elementGuids.RemoveAt(index);

            }).Apply();

        }



        internal static void CreateRootVariant(UnityEngine.EntityId settingsId, string path) {

            var settings = EditorUtility.EntityIdToObject(settingsId) as UISettings;

            if (settings == null) return;

            var variant = UIRootRules.PlanVariant(path);

            if (variant == null) return;

            var plan = UIEditPlan.Settings(settings, "Create and assign UI root variant", () => settings.customRootView = variant.prefab);

            plan.Files(path);

            plan.Create(variant.Apply);

            plan.Apply();

        }



        internal static void SelectRoot(UnityEngine.EntityId settingsId, string guid) {

            var settings = EditorUtility.EntityIdToObject(settingsId) as UISettings;

            if (settings == null || guid == null) return;

            var prefab = guid.Length is 0 ? null : AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(guid));

            if (guid.Length > 0 && !UIRootRules.IsRoot(prefab)) return;

            SetRoot(settings, prefab);

        }



        private static void SetRoot(UISettings settings, GameObject prefab) {

            if (settings == null) return;

            if (prefab != null && !UIRootRules.IsRoot(prefab)) throw new InvalidOperationException("Choose a prefab whose root object has a UIRoot component.");

            UIEditPlan.Settings(settings, "Change UI root", () => settings.customRootView = prefab).Apply();

        }



        internal static void ObjectField(Rect rect, UnityEngine.Object asset, string empty, Action<Rect> pick = null) {

            var picker = pick == null ? default : new Rect(rect.xMax - Section.ButtonWidth, rect.y, Section.ButtonWidth, rect.height);

            var body = pick == null ? rect : Rect.MinMaxRect(rect.x, rect.y, Mathf.Max(rect.x, picker.x), rect.yMax);

            var content = asset != null ? EditorGUIUtility.ObjectContent(asset, asset.GetType()) : new GUIContent(empty);

            GUI.Label(rect, GUIContent.none, EditorStyles.objectField);

            GUI.Label(body, content, Section.CutLabel);

            Observe(content.text, body);

            if (pick != null && Section.IconButton(picker, SdfIconType.Search, "Choose")) pick(rect);

            var e = Event.current;

            if (asset != null && e.type is EventType.MouseDown && e.button is 0 && body.Contains(e.mousePosition)) {

                if (e.clickCount > 1) AssetDatabase.OpenAsset(asset);

                else EditorGUIUtility.PingObject(asset);

                e.Use();

            }

        }



        // Re-resolve the page's current objects at each draw/close; never retain an asset save registry.

        internal static void SaveDisplayedAssets(UISettings settings, bool force) {

            if (settings == null) return;

            Save(settings, force);

            var config = UIAddressables.Settings;

            // Native Undo clears the SDK's serialized hash cache. Rebuild it only at the page's save boundary,

            // so an unrelated Undo writes identical config bytes. Plan must never evaluate this getter.

            if (config != null && EditorUtility.IsDirty(config)) _ = config.currentHash;

            Save(config, force);

            var group = force ? UIAddressables.OwnedGroup(settings) : UISettingsValidation.OwnedGroupForDraw(settings);

            Save(group, force);

            if (group != null) foreach (var schema in group.Schemas) Save(schema, force);



            static void Save(UnityEngine.Object asset, bool force) {

                if (asset == null) return;

                if (force) AssetDatabase.SaveAssetIfDirty(asset);

                else UIEditPlan.Request(asset);

            }

        }



        private static void InputChanged(ref ObjectChangeEventStream stream) {

            ValidatePreview();

        }



        private static void ValidatePreview() {

            if (inputSettings != null && inputSettings.targetObject == null) ReleasePreview();

        }



        private static void BeforeReload() {

            reloading = true;

            ReleasePreview();

        }



        internal static void ReleasePreview() {

            try { ReleaseInput(); } finally { pageEpoch++; members.Clear(); renamePlan = null; renameRevision = null; FloatTextSettings.Release(); UISceneSettings.Release(); }

        }



        /// <summary>Commits the text being typed anywhere in the focused window before the page saves, so a delayed field is not lost when the page closes.</summary>

        private static void FinishEditing() {

            var focused = EditorWindow.focusedWindow?.rootVisualElement?.panel?.focusController?.focusedElement as VisualElement;

            var text = focused as TextElement ?? focused?.Query<TextElement>().Where(element => element.selection.isSelectable && !((ITextEdition)element).isReadOnly).First();

            if (text != null && text.selection.isSelectable && !((ITextEdition)text).isReadOnly) EditorWindow.focusedWindow.rootVisualElement.panel.focusController.focusedElement.Blur();

            if (!EditorGUIUtility.editingTextField) return;

            // A nested OnGUI dispatch corrupts the caller's layout stack. A fold click has already moved focus.

            if (Event.current != null) GUI.FocusControl(null);

            else {

                EditorWindow.focusedWindow?.SendEvent(Event.KeyboardEvent("return"));

                GUIUtility.keyboardControl = 0;

                EditorWindow.focusedWindow?.SendEvent(new Event { type = EventType.Layout });

            }

            EditorGUIUtility.editingTextField = false;

        }



        private static void ReleaseInput() {

            ObjectChangeEvents.changesPublished -= InputChanged;

            AssemblyReloadEvents.beforeAssemblyReload -= BeforeReload;

            EditorApplication.update -= ValidatePreview;

            ObservingInput = false;

            try { inputSettings?.Dispose(); } finally { inputSettings = null; expandInput = null; }

        }

    }



    [CustomEditor(typeof(UISettings))]

    internal sealed class UISettingsInspector : SettingsAssetInspector {

        protected override string PagePath => UISettingsProvider.PagePath;

    }



    internal sealed class UIBuildCheck : IPreprocessBuildWithReport {

        public int callbackOrder => int.MinValue;



        public void OnPreprocessBuild(BuildReport report) {

            Validate(UISettingsProvider.Find(), report.summary.platform);

        }



        internal static void Validate(UISettings settings, BuildTarget target) {

            UISceneSettings.InvalidateScenes();

            UIResourceRules.Invalidate();

            UIResourceRules.Rebuild();

            UIGroupUsage.Invalidate();

            UIGroupUsage.Rebuild();

            Validate(UISettingsProvider.Issues(settings), target);

        }



        internal static void Validate(IEnumerable<SettingsIssue> all, BuildTarget target) {

            var issues = all.Where(issue => issue.Concerns(target)).ToList();

            foreach (var warning in issues.Where(issue => !issue.Blocking && !issue.IsInfo)) Debug.LogWarning("UI: " + warning.Message);

            var errors = issues.Where(issue => issue.Blocking).Select(issue => issue.Message).ToList();

            if (errors.Count > 0) throw new BuildFailedException("UI: fix Project Settings > RiseOn > UI before building:\n- " + string.Join("\n- ", errors));

        }

    }

}