# RiseOn.UI

RiseOn.UI (`com.riseon.ui`, namespace `RiseOn.UI`) provides a uGUI screen stack for pages, popups, transitions, input blocking, Back dispatch, and Addressables preload groups.

## Contents
- [Requirements](#requirements)
- [Installation](#installation)
- [Overview](#overview)
- [Quick start](#quick-start)
- [Components](#components)
- [Change log](#change-log)
- [License](#license)

## Requirements

- Unity 6000.7.0f1 or newer
- Odin Inspector 4.1 from the Asset Store with the `ODIN_INSPECTOR_4_1` scripting define
- TextMesh Pro Essential Resources
- RiseOn Transition 2.0.2, Core 8.0.19, Core.UI 3.0.1, Serialization 5.0.13
- UniTask 2.5.11, LitMotion 2.0.2, Input System 1.19.0, Addressables 2.9.1

## Installation

Add the RiseOn registry and install `com.riseon.ui` from the Package Manager. The self-install manifest entry is:

<!-- riseon:self-install -->
```json
{
  "scopedRegistries": [
    {"name": "RiseOn", "url": "https://upm.riseongamestudio.com", "scopes": ["com.riseon"]}
  ],
  "dependencies": {"com.riseon.ui": "2.0.18"}
}
```
<!-- /riseon:self-install -->

For Git installation, use `https://github.com/riseongamestudio/UI.git#v2.0.18`. For a local checkout, select the package folder containing `package.json` or use `"com.riseon.ui": "file:../UI"` in the project manifest.

Odin Inspector is licensed software and must be imported into the project before opening Unity.

## Overview

`UISdk` creates and navigates page or popup instances. `UIRoot` owns the overlay canvases, input blocker, and stack. Settings are edited from Project Settings > RiseOn > UI. Apply validates the root prefab, panel catalog, groups, and Back action before a build.

## Quick start

```csharp
var popup = await UISdk.CreateAsync<ChoicePopup>(ct);
try
{
    var session = popup.Open();
    await session.Shown;
    var result = await session.Result;
}
finally
{
    popup.Dispose();
}
```

## Components

- `UISdk` creates panels, closes the stack, dispatches Back, and blocks input.
- `UIRoot` manages overlay layers and the active stack.
- `UISettingsProvider` configures catalog entries, groups, root prefab, and input.
- `UIGroupHandle` keeps a preload group alive until it is disposed.

## Change log

See [CHANGELOG.md](CHANGELOG.md).

## License

MIT. See [LICENSE.md](LICENSE.md).
