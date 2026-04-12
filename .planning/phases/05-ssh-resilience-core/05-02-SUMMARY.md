---
phase: 05-ssh-resilience-core
plan: "02"
subsystem: ssh-resilience
tags: [ssh, resilience, retry-loop, startup-validator, unit-tests, nsubstitute]
dependency_graph:
  requires: [ISshConnectionManager.BeginRetryLoopAsync, ISshConnectionManager.ConnectionStateChanged, StartupStatus.ClearError]
  provides: [HardwareStartupValidator.retry-flow, HardwareStartupValidator.OnSshConnectionStateChanged, unit-test-coverage-RES-01-RES-02-RES-06]
  affects: [HardwareStartupValidator, SshConnectionManager, SshConnectionManagerTests, HardwareStartupValidatorSshTests, StartupStatusTests]
tech_stack:
  added: []
  patterns: [fire-and-forget-retry, event-subscription-self-unsubscribe, queue-based-fake-behavior, NSubstitute-Raise-Event]
key_files:
  created:
    - tests/NasFanController.Tests/Services/StartupStatusTests.cs
  modified:
    - src/NasFanController/Hardware/HardwareStartupValidator.cs
    - src/NasFanController/Infrastructure/SshConnectionManager.cs
    - tests/NasFanController.Tests/Infrastructure/SshConnectionManagerTests.cs
    - tests/NasFanController.Tests/Hardware/HardwareStartupValidatorSshTests.cs
decisions:
  - "Use _lifetime.ApplicationStopping (not startup CancellationToken) for retry loop — startup token is short-lived, retry must run for app lifetime"
  - "OnSshConnectionStateChanged self-unsubscribes after clearing error — prevents memory leak and double-clear on repeated reconnects"
  - "RetryDelay exposed as internal property on SshConnectionManager — avoids test-specific constructor overloads and keeps production code clean"
  - "FakeSshClientAdapter extended with queue-based EnqueueConnectBehavior — FIFO failure injection is explicit and composable"
  - "Fixed OnErrorOccurred_SetsIsConnectedFalse test — now enqueues a failure to keep retry loop parked in delay; verifies ConnectionStateChanged(false) fires"
  - "NSubstitute Raise.Event<EventHandler<bool>>(sender, args) used for bool-typed event — Raise.EventWith<T> requires EventArgs subclass"
metrics:
  duration_minutes: 10
  completed_date: "2026-04-12"
  tasks_completed: 2
  tasks_total: 2
  files_modified: 5
requirements: [RES-01, RES-02, RES-06]
---

# Phase 05 Plan 02: HardwareStartupValidator Retry Wiring and Unit Tests Summary

**One-liner:** HardwareStartupValidator now fires a fire-and-forget BeginRetryLoopAsync on transient SSH failures and subscribes to ConnectionStateChanged to self-clear StartupStatus on reconnect, covered by 11 new unit tests (129 total, all green).

## What Was Built

**Task 1 — HardwareStartupValidator retry wiring:**
- `SocketException` catch block now calls `_ssh.ConnectionStateChanged += OnSshConnectionStateChanged` and `_ = _ssh.BeginRetryLoopAsync(_lifetime.ApplicationStopping)` instead of just returning
- Generic `Exception` catch block receives the same treatment
- `SshAuthenticationException` catch block unchanged — auth failures remain permanent (T-05-03 mitigation preserved)
- `OnSshConnectionStateChanged` private handler added: calls `_startupStatus.ClearError()` and self-unsubscribes when `connected == true`, logs reconnect

**Task 2 — Unit tests and SshConnectionManager.RetryDelay:**
- `SshConnectionManager.RetryDelay` internal property added (default 60s, overridable in tests) — replaces hardcoded `TimeSpan.FromSeconds(60)` in `BeginRetryLoopAsync`
- `FakeSshClientAdapter.EnqueueConnectBehavior(Exception?)` added — queue-based FIFO failure injection for `Connect()` calls
- 6 new `SshConnectionManagerTests`: retry on transient failure, stop on auth failure, `ConnectionStateChanged(true)` on reconnect, `ConnectionStateChanged(false)` on auth failure, Interlocked guard (concurrent no-op), CancellationToken exit
- 2 new `StartupStatusTests`: `ClearError` resets `HasError`, `ClearError` resets `ErrorTitle`/`ErrorDetail`
- 3 new `HardwareStartupValidatorSshTests`: `SocketException` fires `BeginRetryLoopAsync` with `ApplicationStopping` token, `SocketException` subscribes to `ConnectionStateChanged` and clears error on reconnect, `SshAuthenticationException` does NOT call `BeginRetryLoopAsync`
- Existing `OnErrorOccurred_SetsIsConnectedFalse` test updated — now accounts for retry loop auto-reconnect behavior; verifies `ConnectionStateChanged(false)` fires and `IsConnected` is false while retry is parked

## Commits

| Task | Commit | Description |
|------|--------|-------------|
| 1 | e16cfc6 | feat(05-02): wire HardwareStartupValidator to fire retry loop on transient SSH failure |
| 2 | a4cc649 | feat(05-02): add unit tests for retry loop, Interlocked guard, auth failure, ClearError, and startup flow |

## Verification Results

- `dotnet build src/NasFanController/` — 0 errors, 1 pre-existing warning (unrelated `_isApplying` field)
- `dotnet test tests/NasFanController.Tests/` — 129/129 passed, 0 failed (118 existing + 11 new)

## Threat Model Coverage

| Threat | Mitigation Applied |
|--------|--------------------|
| T-05-01 DoS (concurrent loops) | Interlocked guard verified by `BeginRetryLoopAsync_SecondConcurrentCall_IsNoOp` test |
| T-05-01 DoS (shutdown hang) | CancellationToken verified by `BeginRetryLoopAsync_CancellationToken_ExitsLoop` test |
| T-05-03 EoP (auth retry) | Auth failure path verified by `StartAsync_WhenSshAuthFailed_DoesNotCallBeginRetryLoopAsync` — no retry |

## Deviations from Plan

### Auto-fixed Issues

**1. [Rule 1 - Bug] Fixed OnErrorOccurred_SetsIsConnectedFalse test broken by Wave 1 retry loop**
- **Found during:** Task 2 test run
- **Issue:** Existing test asserted `IsConnected == false` 50ms after `SimulateError`. Wave 1 added `BeginRetryLoopAsync` to `OnErrorOccurred`, which immediately retried and succeeded (no failures queued), setting `IsConnected = true` — making the assertion fail.
- **Fix:** Enqueued a `SocketException` before `SimulateError` so retry loop parks in the delay. Renamed test to `OnErrorOccurred_SetsIsConnectedFalse_AndFiresConnectionStateChangedFalse`. Added assertion that `ConnectionStateChanged(false)` fires.
- **Files modified:** `tests/NasFanController.Tests/Infrastructure/SshConnectionManagerTests.cs`
- **Commit:** a4cc649

**2. [Rule 1 - Bug] Fixed NSubstitute Raise.EventWith<bool> compile error**
- **Found during:** Task 2 test build
- **Issue:** `Raise.EventWith<bool>(true)` fails to compile — NSubstitute requires `TEventArgs : EventArgs` for `Raise.EventWith<T>`. `bool` does not inherit `EventArgs`.
- **Fix:** Used `Raise.Event<EventHandler<bool>>(this, true)` which works for any delegate type.
- **Files modified:** `tests/NasFanController.Tests/Hardware/HardwareStartupValidatorSshTests.cs`
- **Commit:** a4cc649

**3. [Rule 1 - Bug] Fixed BeginRetryLoopAsync_CancellationToken_ExitsLoop — single queued failure exhausted before cancel fired**
- **Found during:** Task 2 test run
- **Issue:** Only one `SocketException` was enqueued. With 10ms delay, after the first failure+delay the second connect attempt had empty queue and succeeded immediately, setting `IsConnected = true` before the 80ms cancel fired.
- **Fix:** Enqueued 20 failures so the loop keeps failing until the CancellationToken cancels at 80ms.
- **Files modified:** `tests/NasFanController.Tests/Infrastructure/SshConnectionManagerTests.cs`
- **Commit:** a4cc649

## Known Stubs

None.

## Threat Flags

None — no new network endpoints, auth paths, or schema changes introduced.

## Self-Check: PASSED
