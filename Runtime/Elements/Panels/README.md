# Panels

[Package overview](../../../README.md)

Derive from `Page`, `Popup`, or their TResult generic forms. Create through `UISdk.CreateAsync<T>()`; the caller disposes when finished. `Open()` returns Shown, Hidden, and Result session milestones. Result completes at logical Close; Hidden completes after hiding. Interrupted milestones return false. `DismissResult` supplies the result for Back, a Close without an explicit result, or Dispose. Do not reopen a panel from its own closing callback.

`OpenToken` is canceled before OnClose and replaced on every open. Close/Hide retain the clone and lease for reuse; Dispose is idempotent and cuts animation off immediately. Cleanup continues even when callbacks throw. Await Hidden before Dispose to see the complete exit.

The stack exposes `Top`, `IsOpen<T>()`, and `CloseAll(until, instant)`. CloseAll closes a top-down snapshot while keeping until open, and returns false if until is absent. Page covers panels below it; Popup does not create covering. A lone Page does not close itself on Back.

The Back InputAction and `BackAsync()` share one path. An input lease, transition, or pending Back swallows repeated requests. `BlockInput()` returns an idempotent handle; input opens only after every handle is released. Observe it through `IsInputBlocked` and `InputBlockedChanged`.

Add `OpenPanelButton` beside a uGUI Button and select a registered panel SerType. It creates/opens the panel, awaits Hidden, then disposes; repeated clicks and blocked input are ignored. Destroying the button cancels pending Create and disposes its retained clone. `BackButton` calls BackAsync.

`IPanel` exposes Group, RectTF, Backdrop, and Content for transitions. Empty Backdrop/Content use the panel root; references outside its hierarchy produce an issue with a repair button. Add `[TransitionMember]` to subclass properties to author transitions against extra members.
