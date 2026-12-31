# Changelog

All notable changes to `com.riseon.ui` are recorded here.

## [4.1.3] - 2027-01-01

- Player builds with the debug tools keep the bridge that hides the game's UI. Nothing refers to its assembly, so the build stripped it and the switch had no effect on a device.

## [4.1.2] - 2026-12-29

- Fixed: Unity stopped for seconds after each object you moved, each save, import and script compile, because the package searched the whole project for uses of UI groups. It now searches only while its settings page is open, a little at a time, and reads again only the files that changed. Builds and removals still check everything.
- A UI group inside a serialized object that refers back to its parent is now found.

## [4.1.1] - 2026-12-25

- The README shows how to build a screen that follows its data with R3 (Model - View - Presenter).

## [4.1.0] - 2026-12-25

- Added the dependency `com.riseon.addressable`. Its boot step starts Addressables before the first screen loads and tells the player when that fails.

## [4.0.3] - 2026-12-23

- The Scene module works with Scene 5 and Scene 6.
- UI Settings follows the Scene module itself instead of a version list of its own, so the two can no longer disagree.

## [4.0.1] - 2026-12-23

- Fixed: with Scene 5 installed, UI Settings reported an unsupported Scene version, blocked the build and hid the scene preloads.

## [4.0.0] - 2026-12-23

- **Breaking:** the settings field "Root > Prefab" is now "Custom Root View" (`customRootView`); assign it again. Empty shows "Built-in view".
- **Breaking:** the `ct` parameters are named `token`.
- The Scene module, its sample and its tests use the UniTask and `Result<SceneHandle, SceneCode>` API of RiseOn Scene.

## [3.0.1] - 2026-12-20

- Add typed headless creation, settings persistence, resource preparation and catalog preview/generation through the official UI transactions.
- Bind serialized previews to typed input, unsaved authoring and the complete reviewed file/subtree footprint; return observed file hashes after synchronous persistence.
- Preserve no-op requests and foreign Addressables entries without modal UI or unrelated saves.
- Require Core 8.0.21 for stable action plans across JSON transport.

## [3.0.0] - 2026-12-20

- Add reusable HUD/Widget ownership, Toast/BusyIndicator sessions, FloatText, preload publication, optional Scene/Debug modules, authoring workflows, and Getting Started samples.
- Extend catalog resource leases to every supported UI element while preserving shipped resource ownership and GUIDs.
- Replace panel-only creation with the current element/session APIs; this is a breaking API release without compatibility aliases.
- Add ownership analyzers, code fixes, editor/runtime/packed acceptance coverage, and explicit TextEffect/uGUI dependencies on Unity 6000.7.0f1 with Odin Inspector 4.1.
- Build the source generator with Unity 6000.7.0f1's DotNetSdk Roslyn compiler path.
- Pin the reusable RiseOn tooling workflows to f1e29294282e631523e2fdf76ae2eb377dcba9ce.

## [2.0.18] - 2026-12-19

- Fix Unity 6.7 scene handle tracking by using the scene handle raw data type.

## [2.0.17] - 2026-12-19

- Use the corrected Unity 6.7 tooling workflow fingerprint.

## [2.0.16] - 2026-12-19

- Align the release workflow with the verified Unity 6.7 tooling fingerprint.

## [2.0.15] - 2026-12-19

- Use the served Core UI package and the Unity 6.7 tooling contract.

## [2.0.14] - 2026-12-19

- Pin the UI package to the Unity 6.7 uGUI 2.0.0 registry dependency.

## [2.0.13] - 2026-12-19

- Use Core UI 3.0.3 with the Unity 6.7 dependency closure.

## [2.0.12] - 2026-12-19

- Align the Core UI dependency with the Unity 6.7 registry closure.

## [2.0.11] - 2026-12-19

- Fix Unity 6.7 editor API usage for prefab checks, serialized object references and scene handles.

## [2.0.9] - 2026-12-18

- Release registry-valid package metadata and matching self-install instructions.

## [2.0.8] - 2026-12-18

- Publish the English contribution guide and keep the Odin Inspector 4.1 gate explicit.

## [2.0.7] - 2026-12-18

- Release with the exclusive `ODIN_INSPECTOR_4_1` gate and current UPM validation.

## [2.0.6] - 2026-12-18

- Publish registry-valid metadata for the current UI package.

## [2.0.5] - 2026-12-18

- Publish validated English package documentation.

## [2.0.4] - 2026-12-18

- Pin the reviewed UPM tooling and retain the Odin 4.1 gate.

## [2.0.3] - 2026-12-18

- Release the exclusive `ODIN_INSPECTOR_4_1` gate using the reviewed UPM tooling.

## [2.0.2] - 2026-12-18

- Normalize the Odin Inspector 4.1 symbol gate across source and tests.
