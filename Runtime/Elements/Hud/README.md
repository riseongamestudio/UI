# HUD

[Package overview](../../../README.md)

`UISdk.ShowHud<THud>(HudSwitch.Sequential)` displays the package-owned HUD below panels and returns a session. Repeating the current type shares its session. Sequential waits for the old HUD to hide; Simultaneous overlaps both transitions; Instant applies immediately. Only the newest request in a burst survives. A load error preserves the old HUD and faults the new request's Shown.

`HideHud()` keeps the instance and lease for reuse; callers do not Dispose HUDs. A Page changes IsCovered and invokes OnCoveredChanged; a Popup does not cover the HUD. When the stack is empty, Back reaches the HUD's OnBack.

HUDs read project state directly and declare Widgets with registered SerType values. Only the Top edge of the sample content container uses SafeArea. With the Scene module, the HUD has its own UI lease and is not destroyed merely because a scene/group preload is released. None in the mapping leaves the current HUD unchanged.
