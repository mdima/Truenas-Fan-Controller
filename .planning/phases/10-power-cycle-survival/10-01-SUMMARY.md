# Phase 10 — Non-Fatal Probe Failures & Power-Cycle Survival (Summary)

**Status:** ✅ Complete
**Requirements:** RES-07, RES-08, RES-09 — all met
**Commit:** `5c6d8c2`

## What changed

**RES-07 — reconnect re-asserts manual mode + re-validates** (`HardwareStartupValidator.cs`):
- The step-2 probing logic is extracted into `EnsureHardwareReadyAsync(ct)` (never throws;
  records to `StartupStatus`; `ClearError()` on success).
- `StartAsync` subscribes to `ConnectionStateChanged` **once, permanently** (no longer
  only in the failure branches, no longer unsubscribing after first success).
- `OnSshConnectionStateChanged` now re-runs `EnsureHardwareReadyAsync` on every
  `connected == true`, so a QNAP power cycle re-enables manual mode (`pwm_enable=1`) and
  re-validates hwmon paths without a container restart. A path that vanished due to hwmon
  renumbering is reported (tolerated), not crashed on.

**RES-08 — half-open SSH detection** (`SshConnectionManager.cs`, `ISshClientAdapter`,
`RenciSshClientAdapter`):
- New `SetCommandTimeout` on the adapter; `RenciSshClientAdapter` applies it per command
  via `CreateCommand` + `CommandTimeout`.
- `SshConnectionManager` sets a 15s command timeout on connect and catches
  `SshOperationTimeoutException` in `RunCommandAsync`: marks the connection lost
  (`HandleConnectionLost`), fires `ConnectionStateChanged(false)`, starts the reconnect
  loop, and surfaces `InvalidOperationException` — instead of blocking the shared command
  semaphore on a dead socket.

**RES-09 — repeated failures surfaced** (`MonitoringService.cs`,
`DashboardNotificationService.cs`, `Index.razor`, `site.css`):
- `DashboardNotificationService` gains `OnSamplingHealthChanged` / `NotifySamplingHealth`.
- `MonitoringService` tracks consecutive sample failures (threshold 3) and surfaces a
  distinct "sampling degraded" state once past threshold; clears it on recovery or when
  SSH disconnects (the reconnect banner then owns the state).
- `Index.razor` renders a `sampling-degraded-banner` driven by that signal.

## Verification

- 12 new tests: reconnect re-validation + renumbering + disconnect-no-reprobe
  (`HardwareStartupValidatorSshTests`), command-timeout + timeout-set
  (`SshConnectionManagerTests`), consecutive-failure/recovery/disconnect
  (`MonitoringServiceTests`), and 3 bUnit banner tests (`SamplingDegradedBannerTests`).
- Full suite: **169 passing**, build clean.

## Notes / follow-ups

- Scope held to "tolerate & report" hwmon renumbering (per plan); active auto-remapping
  by chip name remains deferred (HWDET-01, future).
- `ComputeBackoffDelays` dead-code question is deferred to Phase 11 (TEST-11) as planned.
- Real end-to-end confirmation is a QNAP power cycle on the user's hardware.
