# Root

[Package overview](../README.md)

The root is an Overlay Canvas created before the first scene. The project supplies its EventSystem and input module. Use **Root > Create Variant** in UI settings to customize a project prefab instead of editing the package prefab. The root and every layer must be active. Invalid layer references or a non-Overlay Canvas block builds; at runtime, a non-Overlay Canvas logs an error and continues with the selected root. Fallback applies only when the root structure or references are invalid.

| Bottom-to-top order | Default sorting order | GraphicRaycaster |
|---|---:|---|
| floatTextLow | 100 | No |
| hud | 200 | Yes |
| panel | 300 | Yes |
| toast | 400 | Yes |
| busyIndicator | 500 | Yes |
| raycastBlocker | 600 | Yes |
| floatTextHigh | 700 | No |

Each layer has its own Canvas with Override Sorting. A project Canvas at order 350 sits between panel and toast. The root holds layers by reference, so objects can be renamed or added; reordering raises a warning because it may change input and covering.

The root owns Toast safe-area/clear-all behavior, BusyIndicator dim/swap behavior, and FloatText transition defaults. `RiseOnUIRoot.prefab` is the only package Resources asset loaded by name. The sample root variant inherits all seven layers.

UI uses only the Transition **Asset | Custom** field forms. UIElement has Assigned Show and Duration; Show runs forward, Hide runs backward, and reversal continues from the current progress. Page Cover, BusyIndicator swap, and FloatText phases are Supplied. Timing belongs to the element or style. Each instance owns a run and releases it when hidden or destroyed.

Duplicate a transition asset into the project and assign it on a prefab variant. `Runtime/Transitions` contains Page slide, Popup fade/pop, Page cover fade/30%-left shift, HUD/Widget scale, Toast slide, BusyIndicator Fade/Slide/Scale, and FloatText Fade/Hold. `UISdk.InstantTransitions` applies endpoints immediately. There is no global animation theme or key.

`UnityEngine.UI.SafeArea` from uGUI belongs on full-screen content containers: the Page button area, Popup frame, and only the Top edge of HUD/Widget content. Backgrounds and dim surfaces stay outside the safe container. The Toast layer already handles safe area; do not inset the Toast prefab again.
