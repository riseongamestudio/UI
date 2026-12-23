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

| Dependency | Installation | Purpose |
|---|---|---|
| Unity 6000.7.0f1 or newer | Unity Hub | Editor and builds |
| [Odin Inspector](https://odininspector.com) 4.1 | By hand from the Asset Store, before this package | Inspector and authoring tools |
| `com.cysharp.unitask` | Automatic, OpenUPM registry | Async API |
| `com.annulusgames.lit-motion` | Automatic, OpenUPM registry | Animation |
| `com.riseon.transition` | Automatic, RiseOn registry | Show, cover, swap and float text effects |
| `com.riseon.core` | Automatic, RiseOn registry | Settings, search, script refactoring |
| `com.riseon.core.ui` | Automatic, RiseOn registry | RaycastBlocker and layout helpers |
| `com.riseon.serialization` | Automatic, RiseOn registry | Widget types, panel buttons, HUD choices |
| `com.unity.inputsystem` | Automatic, Unity registry | Back button and input module |
| `com.unity.addressables` | Automatic, Unity registry | Catalog, preloads and instance assets |
| `com.unity.ugui` | Automatic, Unity registry | Canvas, controls and TMP |
| `com.riseon.texteffect` | Automatic, RiseOn registry | Text styles and glyph effects |
| `com.riseon.scene` | Optional, add it yourself | Turns on the Scene module |
| `com.riseon.debug` | Optional, add it yourself | Turns on the Debug module |

Import **Window > TextMeshPro > Import TMP Essential Resources**. The project provides its own EventSystem and Input System UI Input Module.

## Installation

Install Odin Inspector first. Then add this to `Packages/manifest.json`. Keep the registries and packages the project already has.

<!-- riseon:self-install -->
```json
{
  "scopedRegistries": [
    { "name": "RiseOn", "url": "https://upm.riseongamestudio.com", "scopes": ["com.riseon"] },
    { "name": "OpenUPM", "url": "https://package.openupm.com", "scopes": ["com.cysharp", "com.annulusgames"] }
  ],
  "dependencies": {
    "com.riseon.ui": "4.0.2"
  }
}
```
<!-- /riseon:self-install -->

Git: in Package Manager, choose **Add package from git URL** and enter `https://github.com/riseongamestudio/UI.git`. Keep the registries above: the dependencies come from them.

Local: set the dependency to a `file:` path, `"com.riseon.ui": "file:D:/path/to/UI"`. Keep the registries above: the dependencies come from them.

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
