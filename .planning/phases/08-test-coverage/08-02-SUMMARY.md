---
phase: 08-test-coverage
plan: 02
subsystem: test-coverage
tags: [tests, coverage, MonitoringService, FanControlService, HardwareStartupValidator, HwmonDetector]
completed: "2026-04-12"
duration_minutes: 25

dependency_graph:
  requires: [08-01]
  provides: [coverage-gap-closure, ReadCpuUsageAsync-tests, probe-exception-tests]
  affects:
    - tests/NasFanController.Tests/Services/MonitoringServiceTests.cs
    - tests/NasFanController.Tests/Services/FanControlServiceTests.cs
    - tests/NasFanController.Tests/Services/SafetyLifecycleServiceTests.cs
    - tests/NasFanController.Tests/Infrastructure/SshConnectionManagerTests.cs
    - tests/NasFanController.Tests/Hardware/HardwareStartupValidatorSshTests.cs
    - tests/NasFanController.Tests/Detection/HwmonDetectorSshTests.cs

tech_stack:
  added: []
  patterns:
    - RealCpuMonitoringService subclass (does NOT override ReadCpuUsageAsync) for real /proc/stat parsing tests
    - NSubstitute .Returns(first, second) for sequential mock return values
    - Console.SetOut capture pattern for HwmonDetector output testing

key_files:
  created: []
  modified:
    - tests/NasFanController.Tests/Services/MonitoringServiceTests.cs
    - tests/NasFanController.Tests/Services/FanControlServiceTests.cs
    - tests/NasFanController.Tests/Services/SafetyLifecycleServiceTests.cs
    - tests/NasFanController.Tests/Infrastructure/SshConnectionManagerTests.cs
    - tests/NasFanController.Tests/Hardware/HardwareStartupValidatorSshTests.cs
    - tests/NasFanController.Tests/Detection/HwmonDetectorSshTests.cs

decisions:
  - "Used RealCpuMonitoringService subclass (no override) to exercise real ReadCpuUsageAsync without /proc/stat on test host"
  - "Adapted BeginRetryLoopAsync plan test to ConnectAsync_PreCancelledToken since BeginRetryLoopAsync does not exist in ISshConnectionManager"
  - "HardwareStartupValidator generic exception catch does NOT call BeginRetryLoopAsync — sets error and returns; tests adapted accordingly"
  - "HwmonDetector write-test catches InvalidOperationException with 'Permission denied' in message — test uses matching exception type"

metrics:
  tasks_completed: 2
  tasks_total: 2
  files_modified: 6
  tests_before: 118
  tests_after: 143
  tests_added: 25
  coverage_before_percent: 68.4
  coverage_after_percent: 75.8

requirements:
  - TEST-05
  - TEST-06
  - TEST-08
---

# Phase 08 Plan 02: Coverage Gap Closure Summary

**One-liner:** Added 25 targeted tests across 6 files closing ReadCpuUsageAsync (0%→100%), FanControlService disconnect, HardwareStartupValidator probe exceptions, HwmonDetector write-test errors, and SafetyLifecycle StopAsync gaps; overall line coverage improved from 68.4% to 75.8%.

## Tasks Completed

| Task | Name | Commit | Files |
|------|------|--------|-------|
| 1 | ReadCpuUsageAsync tests and FanControlService/SafetyLifecycle gap closure | f4c5258 | MonitoringServiceTests.cs, FanControlServiceTests.cs, SafetyLifecycleServiceTests.cs, SshConnectionManagerTests.cs |
| 2 | HardwareStartupValidator probe exception tests and HwmonDetector gap closure | 10b2440 | HardwareStartupValidatorSshTests.cs, HwmonDetectorSshTests.cs |

## What Was Built

### Task 1: Service-layer gap closure (+10 tests)

**MonitoringServiceTests.cs** — Added `RealCpuMonitoringService` subclass (does NOT override `ReadCpuUsageAsync`) and 5 new tests:

| Test | Branch covered |
|------|----------------|
| `ReadCpuUsageAsync_FirstCall_Returns0` | No previous delta → returns 0.0 |
| `ReadCpuUsageAsync_TwoSequentialCalls_ComputesCpuPercent` | Delta computation (75.0% verified) |
| `ReadCpuUsageAsync_SysfsThrows_Returns0AndLogsWarning` | IOException catch → 0.0 + warning log |
| `ReadCpuUsageAsync_MalformedProcStat_Returns0` | `parts.Length < 5` branch |
| `ReadCpuUsageAsync_DeltaTotalZero_Returns0` | `deltaTotal == 0` branch |

**FanControlServiceTests.cs** — Added NSubstitute.ExceptionExtensions import and 3 disconnect/reconnect tests:

| Test | Branch covered |
|------|----------------|
| `SetPwmAsync_WhenSysfsWriteThrowsInvalidOperation_Propagates` | WriteAsync throws → propagates (TEST-05) |
| `SetPwmAsync_AfterReconnect_Succeeds` | First throws, then succeeds after reconfigure |
| `SetPwmAsync_WhenReadAsyncThrowsIOException_StillWritesAndReturns` | ReadAsync catch swallows, WriteAsync still called |

**SafetyLifecycleServiceTests.cs** — Added 1 trivial coverage test:
- `StopAsync_ReturnsCompletedTask` — verifies `Task.IsCompletedSuccessfully` (TEST-06)

**SshConnectionManagerTests.cs** — Added 1 edge-case test:
- `ConnectAsync_PreCancelledToken_ThrowsOperationCancelledAndIsNotConnected` — verifies `OperationCanceledException` propagates and `IsConnected` stays false

### Task 2: Hardware probe exception tests (+15 tests)

**HardwareStartupValidatorSshTests.cs** — Added 13 new tests covering all uncovered branches:

*ProbeReadablePath paths:*
- `StartAsync_WhenTempReadThrowsUnauthorizedAccess_SetsStartupError` — "Read access denied" in detail
- `StartAsync_WhenTempReadThrowsIOException_SetsStartupError` — "IO error reading" in detail
- `StartAsync_WhenFanReadThrowsIOException_SetsStartupError` — fan path IOException branch

*ProbePwmPath paths:*
- `StartAsync_WhenPwmPathDoesNotExist_SetsStartupError` — "does not exist" in detail
- `StartAsync_WhenPwmReadThrowsUnauthorizedAccess_SetsStartupError` — "PWM read failed"
- `StartAsync_WhenPwmReadThrowsIOException_SetsStartupError` — "IO error reading PWM path"
- `StartAsync_WhenPwmWriteThrowsUnauthorizedAccess_SetsStartupError` — "PWM write failed"
- `StartAsync_WhenPwmWriteThrowsIOException_SetsStartupError` — "IO error writing PWM path"

*Optional PwmEnablePath warning:*
- `StartAsync_WhenPwmEnablePathConfiguredButMissing_LogsWarning_NoError` — warning logged, no error

*Generic SSH exception catch:*
- `StartAsync_WhenGenericSshException_SetsConnectionError` — TimeoutException → "SSH Connection Error"
- `StartAsync_WhenGenericExceptionWithInnerException_IncludesInnerInMessage` — inner type name in detail

*Multi-failure aggregation:*
- `StartAsync_MultipleProbeFailures_AllErrorsCollected` — 3 simultaneous failures all in error detail

**HwmonDetectorSshTests.cs** — Added 3 new tests:
- `RunDetect_WriteTestPermissionDenied_PrintsFailed` — printf throws with "Permission denied" → output contains "FAILED"
- `RunDetect_WriteTestGenericError_PrintsFailed` — printf throws generic Exception → output contains "FAILED"
- `RunDetect_NoChipsWithPwmAndFan_PrintsWarning` — temp-only chip → output contains "WARNING" + "Manual configuration required"

## Verification Results

```
dotnet test: Failed=0, Passed=143, Total=143
Coverage: 75.8% line-rate (up from 68.4%)
```

| Class | Coverage After |
|-------|----------------|
| MonitoringService.ReadCpuUsageAsync | 100% (was 0%) |
| FanControlService (all methods) | 100% |
| HardwareStartupValidator.StartAsync | 100% |
| HardwareStartupValidator.ProbePwmPath | 100% |
| HardwareStartupValidator.ProbeReadablePath | 82% |
| HwmonDetector | 85.6% |
| SafetyLifecycleService | 91% |
| SshConnectionManager | 85.7% |

**Excluded from testable target (as expected):** `SysfsReader` (local fs only), `Program.cs` (DI root), `ExecuteAsync` loop, `ErrorModel` (error page), `RenciSshClientAdapter` (SSH.NET wrapper).

## Deviations from Plan

### Auto-adapted Issues

**1. [Rule 1 - Adaptation] BeginRetryLoopAsync does not exist in ISshConnectionManager**
- **Found during:** Task 1 source code review
- **Issue:** Plan test scenario 10 referenced `manager.BeginRetryLoopAsync()` and `manager.RetryDelay`, but neither exists in the actual codebase. The retry loop in `SshConnectionManager` is private (`ReconnectWithBackoffAsync`), triggered automatically via `OnErrorOccurred`. The plan's interface block was derived from Phase 06 context that was not implemented.
- **Fix:** Replaced with `ConnectAsync_PreCancelledToken_ThrowsOperationCancelledAndIsNotConnected` — tests that a pre-cancelled `CancellationToken` causes `ConnectAsync` to throw `OperationCanceledException` and leave `IsConnected` false. This covers the edge case spirit of the original test.
- **Files modified:** `SshConnectionManagerTests.cs`

**2. [Rule 1 - Adaptation] HardwareStartupValidator generic exception does not call BeginRetryLoopAsync**
- **Found during:** Task 2, reading HardwareStartupValidator.cs source
- **Issue:** Plan specified `_ssh.Received(1).BeginRetryLoopAsync(...)` assertions for tests 10-11. The actual `catch (Exception ex)` branch at line 73-80 of HardwareStartupValidator.cs sets the error status and returns — no retry loop call. (The Phase 06 retry loop was not implemented in the validator.)
- **Fix:** Removed `BeginRetryLoopAsync` assertion. Tests verify only `HasError == true` and `ErrorTitle` contains "SSH Connection Error", which matches the actual implementation.
- **Files modified:** `HardwareStartupValidatorSshTests.cs`

**3. [Rule 2 - Missing import] FanControlServiceTests.cs lacked NSubstitute.ExceptionExtensions import**
- **Found during:** Task 1, writing disconnect tests
- **Issue:** `.ThrowsAsync()` is in `NSubstitute.ExceptionExtensions` namespace, which was not imported.
- **Fix:** Added `using NSubstitute.ExceptionExtensions;` to the file.
- **Files modified:** `FanControlServiceTests.cs`

## Known Stubs

None — all test files exercise real production code, no stubs or placeholder data.

## Threat Flags

None — all changes are test-only code. No production attack surface introduced.

## Self-Check: PASSED

- `f4c5258` exists in git log: confirmed
- `10b2440` exists in git log: confirmed
- 143 tests pass: confirmed
- `RealCpuMonitoringService` in MonitoringServiceTests.cs: confirmed (1 match)
- 5 ReadCpuUsageAsync_* test methods: confirmed
- `SetPwmAsync_WhenSysfsWriteThrowsInvalidOperation_Propagates` in FanControlServiceTests.cs: confirmed
- `StopAsync_ReturnsCompletedTask` in SafetyLifecycleServiceTests.cs: confirmed
- 18 [Fact] methods in HardwareStartupValidatorSshTests.cs (5 original + 13 new): confirmed
- 3 new HwmonDetector tests (FAILED×2 + WARNING×1): confirmed
