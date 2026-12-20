# RiseOn UI

`com.riseon.ui` manages Page/Popup, HUD, shared Widget, Toast, BusyIndicator, and FloatText for uGUI. The repository root contains one package; Scene is an optional module within it.

## Contents

- [Requirements](#requirements)
- [Installation](#installation)
- [Overview](#overview)
- [Quick start](#quick-start)
- [Components](#components)
- [Change log](#change-log)
- [License](#license)

## Requirements

Use Unity 6000.7.0f1 and import **Window > TextMeshPro > Import TMP Essential Resources**. The project creates its own EventSystem and Input System UI Input Module; the UI root does not create them.

| Dependency | How to provide it | Purpose |
|---|---|---|
| Odin Inspector | Manual Asset Store installation; license required | Inspector and authoring tools; every UI assembly is gated by `ODIN_INSPECTOR_4_1` |
| UniTask 2.5.11 | Automatic through package.json/OpenUPM | Asynchronous element and session creation |
| LitMotion 2.0.2 | Automatic through package.json/OpenUPM | Transition clock independent of timeScale |
| TextEffect 1.0.14 | Automatic through package.json | Text styling, motion, playback and glyph effects |
| Transition 2.0.3 | Automatic through package.json | Assigned Show and Supplied Cover/Swap/FloatText |
| Serialization 5.0.13 | Automatic through package.json | Widget types, panel buttons, and HUD choices |
| Core 8.0.19 | Automatic through package.json/RiseOn registry | Settings, search, and script refactoring |
| Core UI 3.0.5 | Automatic through package.json/RiseOn registry | RaycastBlocker and layout helpers; `UnityEngine.UI.SafeArea` comes from uGUI 2.7.0 |
| uGUI 2.7.0 | Automatic through package.json/Unity registry | Canvas, controls, and TMP |
| Input System 6.7.0 | Automatic through package.json/Unity registry | Back and the project's input module |
| Addressables 4.2.0 | Automatic through package.json/Unity registry | Catalog, preloads, and per-instance resources |
| Scene 4.x | Separate optional installation | Scene module; UI does not add Scene to its dependency closure |

Use the exact dependency versions declared in package.json. Scene and Debug modules activate only when their optional packages are installed. Build the source generator with Unity 6000.7.0f1's DotNetSdk Roslyn compiler; reusable tooling workflows remain pinned to f1e29294282e631523e2fdf76ae2eb377dcba9ce.

## Installation

Add the registries and package to `Packages/manifest.json`:

<!-- riseon:self-install -->
```json
{
  "scopedRegistries": [
    { "name": "RiseOn", "url": "https://upm.riseongamestudio.com", "scopes": ["com.riseon", "com.google.firebase", "appsflyer-unity-plugin"] },
    { "name": "OpenUPM", "url": "https://package.openupm.com", "scopes": ["com.cysharp", "com.annulusgames", "com.google"] }
  ],
  "dependencies": { "com.riseon.ui": "3.0.0" }
}
```
<!-- /riseon:self-install -->

For Git installation, use **Add package from git URL** with `https://github.com/riseongamestudio/UI.git`. For local installation use `"com.riseon.ui": "file:D:/path/to/UI"`. Both still need dependency registries. There is no separate `com.riseon.ui.scene` package.

## Overview

`UISdk` is the runtime API. The Overlay root initializes before the first scene and persists through scene changes. Project catalog settings live at `Assets/RiseOn/UI/Resources/RiseOnUISettings.asset`. Element prefabs stay outside Resources and are managed by Addressables.

Callers own the results of `CreateAsync`, `CreateToastAsync`, and `CreateBusyIndicatorAsync` and must Dispose them. Close/Hide retain instances for reuse; await `session.Hidden` before Dispose to let animation finish. HUD and Widget belong to the package. Every clone retains an independent resource lease, even after its preload group is released.

## Quick start

1. Open **Project Settings > RiseOn > UI** or **RiseOn/UI**. Create settings and resource configuration through Issues actions.
2. Create a prefab with exactly one root Page, Popup, Hud, Widget, Toast, or BusyIndicator. Use SetupEditor, then **Elements > Add**. Each concrete type has one catalog prefab.
3. Leave Root empty for the default, or **Create Variant** and customize it. Put SafeArea on interactive content; backgrounds/dim cover the viewport. On Android enable **Player > Resolution and Presentation > Render outside safe area**.
4. Declare Widgets on Page/HUD with registered SerType values. Add preload groups and **Apply** when needed; group numeric identities remain stable.
5. Import **Getting Started** from Package Manager for prefabs, FloatText style, and sample scenes. Follow the [sample README](Samples~/GettingStarted/README.md) to register through the package workflow before Play.

The following example uses the imported and registered sample `ResultPopup`:

```csharp
using Cysharp.Threading.Tasks;
using RiseOn.UI;
using RiseOn.UI.Samples;

public static class PopupExample {
    public static async UniTask<bool> OpenAsync() {
        using var popup = await UISdk.CreateAsync<ResultPopup>();
        var session = popup.Open();
        var accepted = await session.Result;
        await session.Hidden;
        return accepted;
    }
}
```

## Components

| Component | Read for |
|---|---|
| [Root](Runtime/README.md) | Layers, prefab variants, and shared transitions |
| [Panels and buttons](Runtime/Elements/Panels/README.md) | Stack, results, Back, and ownership |
| [HUD](Runtime/Elements/Hud/README.md) | HUD switching and covering |
| [Widget](Runtime/Elements/Widgets/README.md) | Data sources, sharing, and stack placement |
| [Toast](Runtime/Elements/Toasts/README.md) | Queue, gestures, and expiry |
| [BusyIndicator](Runtime/Elements/BusyIndicators/README.md) | Input blocking, delay, minimum display, and swap |
| [FloatText](Runtime/FloatText/README.md) | Style, position, pooling, and groups |
| [Settings](Editor/README.md) | Issues, catalog, and Apply/Revert |
| [Groups](Runtime/Groups/README.md) | Preload leases and identity |
| [Scene](Modules/Scene/README.md) | Optional configuration and exact scene-instance lifetime |
| [Analyzers](Generator~/README.md) | Ownership diagnostics and configuration |
| [Getting Started](Samples~/GettingStarted/README.md) | Package Manager prefab/demo import |

## Change log

See [CHANGELOG](CHANGELOG.md).

## License

[MIT - RiseOn Game Studio](LICENSE.md).
