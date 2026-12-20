# Project Settings > RiseOn > UI

[Package overview](../README.md)

Issues validate configuration; every repair is explicit. Drawing never repairs assets automatically. Create settings and resource configuration before adding Elements. Root selects a prefab or Create Variant. Elements require exactly one root UIElement and one prefab per concrete type; the type picker and build validation share the same catalog.

UI manages a dedicated Addressables PackTogether group. Add/Remove preserve project entries: an existing entry in a game group is reported and moves only after an explicit Move action. A group with a matching name is never silently adopted. Missing scripts, duplicate types, Resources prefabs, and ambiguous schema/ownership are reported. Samples register through Add like project prefabs; import never runs an installer automatically.

Groups and FloatText Groups have Apply/Revert for published number/name identities. Applying or reverting one group preserves other groups' pending renames. Members, Overlap, and Gap are runtime settings data: changes take effect directly, support Undo, and need no Apply. Revert preserves runtime data for surviving groups; use Undo for runtime edits or group deletion. Preview renames checks every script through the compiler. Layout/Repaint use an asset/script-event-invalidated cache rather than hashing the project.

Apply writes only `Assets/RiseOn/UI/Generated/Groups.RiseOnUIGenerator.additionalfile` or `FloatTextGroups.RiseOnUIGenerator.additionalfile`, with one `number name` per line. These are the sole published inputs used by the generator and IsCurrent; no Library receipt/baseline or other versioned file is involved. Revert reads identities from the additionalfile. A fresh checkout or deleted Library creates no pending changes when identities match. File generation and script refactoring cannot be undone with Ctrl+Z; undoing settings may leave a pending name. Preview keeps compiler artifacts in Library. Refactor checks the revision again before writing; changed scripts require a new Preview.

The Back InputAction is cloned at runtime; the settings action is never mutated by runtime code. Android with Render outside safe area disabled gets an Open Player settings warning; the tool never enables it automatically. Build validation rejects blocking issues for the actual target; warnings do not block builds.

The Scene section lives on this page. Without Scene, data remains visible but disabled and Install is available. UI draws its own scene choices; HUD choices use the optional Editor bridge. See [Scene](../Modules/Scene/README.md).
