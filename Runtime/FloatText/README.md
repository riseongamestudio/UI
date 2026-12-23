# FloatText

[Package overview](../../README.md)

`ShowFloatText(text, position, style, layer, group, owner)` returns a Cancel/Completion handle; Completion supports multiple awaiters. `ClearFloatTexts` clears one or both layers. TMP objects are pooled separately for Low/High and do not receive raycasts.

Positions are Screen(point), Anchor(rect, normalized), World(point, camera), and Follow(target, camera, offset). Projection updates every tick; loss of the target, camera, or anchor completes the request. Styles hold font, size, color, offset/curve, show/hold/hide Supplied fields, durations, and an optional group. Each request copies its style and fills missing transitions from root defaults; Inspector drawing never writes those defaults into the asset. Timing still belongs to the style. Queue requests accumulate lifetime only after starting; waiting and Gap are excluded.

Groups support Free (overlap), Replace (replace the same group/owner request), and Queue (wait for Completion, then Gap). The call's group overrides the style group. Owner separates lanes by reference, even after an Object is destroyed. UI does not add numbers or concatenate text.

**Apply** generates `FloatTextGroup` with stable numeric identity and None = 0, independently of UIGroup. Add Group in the picker restores the numeric selection after compilation if the field has not changed. Preview/Refactor/Apply/Revert use the preload-group contract.

Pass nested markup directly to the UI API. For example, `UISdk.ShowFloatText("<wave>Gain <shake>100</shake> coins</wave>", position, style)` uses the same queue and layers as a plain message. Ordinary TMP tags survive parsing.

`RiseOn.UI.FloatTextStyle` adds the group to `TextEffectStyle`. UI owns label pooling, placement and queueing. TextEffect plays the phases, evaluates motion and animates glyphs. For a custom effect, implement `RiseOn.TextEffect.ITextEffect.Apply(TMP_Text, float)` and `Reset(TMP_Text)`. State belongs to each TMP object and is released by Reset, including when the object is destroyed outside the service. Warm ticks allocate no managed memory per frame; creation, phase changes, and callbacks have separate costs.

## Preparing a HUD

Call `UISdk.PrewarmFloatTexts(2, FloatTextLayer.High)` once the root is ready. This reserves idle label objects for that layer. Parsing, shaping, first font use and creation of each request may still allocate.

```csharp
using RiseOn.UI;
using TMPro;
using UnityEngine;

public sealed class PraiseText  {
    public static void Praise(TMP_Text source, Color tint, RectTransform over, string message) {
        var style = new FloatTextStyle {
            font = source.font, fontMaterial = source.fontSharedMaterial,
            fontSize = 54, color = Color.white, useGradient = true,
            gradient = new VertexGradient(Color.white, Color.white, tint, tint),
            offset = Vector2.up * 110, showDuration = .25f, holdDuration = .8f,
            hideDuration = .45f, clampToLayer = true, edgePadding = 24
        };
        var handle = UISdk.ShowFloatText(message,
            FloatTextPosition.Anchor(over, new Vector2(.5f, 1f)), style, FloatTextLayer.High);
    }
}
```

Use `FloatTextPosition.World(worldPoint, camera)` for a world point. Pass a translated string to the API. Call `handle.Cancel(true)` when its owner stops displaying it. The clamp uses the label's preferred size in layer coordinates and centers an oversized label on the affected axis.

## Shaped labels

Prepare presentation data at startup with `await LocalizationSdk.PreparePresentationAsync()`. Capture the authored `TmpPresentationRoot` and the locale for the request. The presenter runs after the base font and material have been assigned and only when a queued message becomes visible.

```csharp
using RiseOn.Localization;
using RiseOn.UI;

public sealed class LocalizedFloatText  {
    // Needs com.riseon.localization; root is the prepared TMP root serialized next to your label.
    public static void UseLocale(FloatTextStyle style, TmpPresentationRoot root, string locale) {
        style.present = (label, logical) => {
            var lease = LocalizationSdk.CreateTmpPresentation(label, root);
            try {
                lease.SetText(logical, TextPresentationOptions.ForLocale(locale, richText: true));
                return lease;
            } catch {
                lease.Dispose();
                throw;
            }
        };
    }
}
```

The presenter owns the text assignment. It keeps the logical string in TMP and preprocesses the display form. Its pre-render callback must restore each glyph's logical UTF-16 index and length before the effect callback. A glyph crossing a tag boundary participates when its source range intersects the span. UI releases the presentation before the label returns to the pool. Set rich text only for trusted markup.
## Synchronized lines

Use one request for praise and a delayed combo. A second Replace request in the same group would cancel the first. Set the line styles' total durations to 1.25 and 1.10 seconds respectively to end both at the same time.

```csharp
using RiseOn.UI;
using UnityEngine;

public sealed class ComboText  {
    public static void Combo(string praise, string combo, FloatTextStyle praiseStyle, FloatTextStyle comboStyle,
        RectTransform over, FloatTextGroup group, Object owner) {
        UISdk.PrewarmFloatTexts(2, FloatTextLayer.High);
        var lines = new[] {
            new FloatTextLine(praise, Vector2.up * 28, 0, praiseStyle),
            new FloatTextLine(combo, Vector2.down * 28, .15f, comboStyle)
        };
        var handle = UISdk.ShowFloatTextBlock(lines, FloatTextPosition.Anchor(over, new Vector2(.5f, 1f)), praiseStyle,
            FloatTextLayer.High, group, owner);
    }
}
```

The block style supplies the default group and edge padding. Each line uses its own complete style or inherits the block style when omitted. Supply the presenter on every overridden style that needs shaping. The block measures all lines and acquires their presentation leases together when it leaves the queue. Delay controls visibility and animation start. One handle cancels all lines. The group gap begins after the last line finishes. UI fits the block uniformly within the safe area and leaves each label's alpha and scale under transition control.
