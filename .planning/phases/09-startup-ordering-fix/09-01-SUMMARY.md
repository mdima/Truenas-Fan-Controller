# Phase 9 — Startup-Ordering Fix (Summary)

**Status:** ✅ Complete
**Requirements:** STARTUP-01, STARTUP-02, STARTUP-03 — all met
**Commit:** `2dbf65c`

## What changed

`src/NasFanController/Hardware/HardwareStartupValidator.cs`:
- **STARTUP-01** — New `EnsureManualMode` step runs *before* the PWM write-back probe.
  When `PwmEnablePath` is configured and present it writes `pwm_enable=1`; otherwise it
  logs a clear warning and continues. This removes the ordering dependency on
  `SafetyLifecycleService`'s `ApplicationStarted` hook (which fires after `StartAsync`).
- **STARTUP-02** — `ProbeReadablePath` and `ProbePwmPath` now also catch
  `InvalidOperationException` (the type the SSH transport throws on a non-zero command
  exit / disconnect). The step-2 body is wrapped in an outer `catch (Exception)`
  backstop, so no hardware fault can escape `StartAsync` and crash the host. Failures are
  recorded to `StartupStatus` and shown in the dashboard; the container stays up.
- **STARTUP-03** — A PWM write rejected as "busy" produces an actionable message naming
  the automatic-mode cause and the remedy (`Hardware__PwmEnablePath`, `--detect`).

## Verification

- 7 new tests in `HardwareStartupValidatorSshTests.cs`, including:
  - **D2**: manual-mode write is issued before the PWM probe write (call-order assertion)
  - **D1**: an `InvalidOperationException` (EBUSY) from `WriteAsync` sets `HasError` and
    `StartAsync` completes without throwing (non-fatal)
  - Command-failure paths for temp read, PWM read, PWM write (busy + non-busy), and a
    failed manual-mode write
- Full suite: **157 passing** (150 prior + 7), build clean.

## Notes / follow-ups

- Real end-to-end confirmation is deployment on the QNAP (container should stay up and,
  if the fan is in auto mode with no `PwmEnablePath`, show the actionable error instead
  of crash-looping). Unit tests cover the logic; hardware validation is the user's deploy.
- Deferred to Phase 10 (as planned): extracting a shared `EnsureHardwareReadyAsync` and
  re-running it on SSH reconnect, plus the SSH command timeout. Phase 9 fixes cold start
  only; a mid-run power cycle is Phase 10's scope.
