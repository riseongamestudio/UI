# Widget

[Package overview](../../../README.md)

Panels/HUDs declare registered `SerType<Widget>` values in their prefabs. The package retains one instance per type while a live owner declares it; do not create Widgets directly. The catalog rejects prefabs with a child UIElement or multiple root UIElements.

Visible Widgets are collected from the top panel down to the highest Page. Without a Page, the HUD also participates. A Widget is a sibling above its highest visible owner: opening a Popup raises it immediately; closing lowers it after Hidden. The shared instance preserves its transition progress. Widgets receive neither Back nor covering and do not block the entire screen while animating.

Widgets subscribe directly to project data and unsubscribe with their lifetime. The sample CurrencyWidget reads DemoWallet on enable and Changed; Page/HUD retain only SerType, demonstrating preservation through stripping. Content insets only the Top edge; Widgets do not aggregate or own currency state.
