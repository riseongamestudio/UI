# BusyIndicator

[Package overview](../../../README.md)

The caller creates an instance with `CreateBusyIndicatorAsync<T>()`, then calls Show. Input blocks immediately; visuals wait 0.5 seconds and remain for at least 0.5 seconds after entrance finishes. Hide releases input immediately, before minimum display/exit finishes, and keeps the instance. Dispose cuts presentation off and releases its lease. Repeated Show shares the request; Show after Hide reacquires input.

Current content stays until its owner releases it; the newest held request is selected next without repeating the delay. The root owns dim color, swap duration, and Fade Through, Slide Up, Scale Pop, Cross Fade, or None selection. Swap coordinates two Supplied runs; the first entrance and final exit use the element's Assigned Show.

SimpleBusyIndicator contains only a spinner, without a private dim. The root dim fills the viewport; do not inset it into safe area. Back is swallowed while the input lease exists. Keep the session and await Hidden before Dispose when minimum display and exit should finish.
