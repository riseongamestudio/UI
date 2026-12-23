# Toast

[Package overview](../../../README.md)

The caller creates through `CreateToastAsync<T>()`, assigns content, and calls `Show(onTap, token)`. SimpleToast has an optional Icon, Title, and Body limited to two lines. Sessions expose Shown, Hidden, and Result: Tapped, Swiped, TimedOut, Expired, Dropped, or Canceled. Hide ends presentation but retains the clone; Dispose finishes immediately and releases its lease.

FIFO supports one active banner at the top of safe area, two previews, and up to five queued requests. Overflow drops the oldest queued request; waiting beyond 30 seconds yields Expired. Default display lasts five seconds after entrance; Display Seconds = 0 waits for interaction. Holding a pointer or blocking input pauses the active timer. Input blocking delays the next banner but does not pause queue expiry.

Tap closes and calls its callback exactly once after hide. Swipe left, right, or up dismisses. Cancellation and Hide return Canceled. Repeated Show during the same presentation, including exit, returns the same session. ClearToasts clears the queue even while input is blocked. Only the banner strip receives pointer events. The root ToastLayer already handles safe area; do not add SafeArea to the sample Toast.

The Clear all control follows the visible stack bounds after motion updates, including banners with different heights. Its layout is measured again when the safe-area container resizes; this does not restart preview transitions.
