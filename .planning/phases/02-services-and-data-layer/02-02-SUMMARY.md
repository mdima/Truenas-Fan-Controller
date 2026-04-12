---
phase: 02-services-and-data-layer
plan: "02"
subsystem: services, fan-control, safety
tags: [fan-control, safety, lifecycle, pwm, clamp, tdd, dotnet10, nsubstitute]

# Dependency graph
requires:
  - phase: 01-hardware-foundation
    provides: ISysfsReader, HardwareOptions
  - phase: 02-services-and-data-layer
    plan: 01
    provides: xUnit test project, NSubstitute added
provides:
  - IFanControlService interface (SetPwmAsync, GetCurrentPwmAsync)
  - FanControlService with PWM floor/ceiling clamp and change logging
  - SafetyLifecycleService IHostedService with startup/shutdown hooks
  - 16 unit tests covering all PWM clamp, logging, and lifecycle behaviors
affects:
  - 02-services-and-data-layer (plan 03 — MonitoringService injects IFanControlService)
  - 03-blazor-dashboard (Blazor components call IFanControlService via DI)
  - Program.cs (must register FanControlService and SafetyLifecycleService)

# Tech tracking
tech-stack:
  added:
    - NSubstitute 5.3.0 (mocking framework for unit tests)
  patterns:
    - IHostedService (not BackgroundService) for lifecycle-only services with no loop
    - .GetAwaiter().GetResult() in CancellationToken.Register callbacks to avoid async void pitfall
    - Math.Clamp for PWM floor/ceiling enforcement
    - Best-effort shutdown: catch exception, log error, never rethrow in ApplicationStopping handler
    - TestHostApplicationLifetime test double using CancellationTokenSource for lifecycle event simulation

key-files:
  created:
    - src/NasFanController/Services/IFanControlService.cs
    - src/NasFanController/Services/FanControlService.cs
    - src/NasFanController/Services/SafetyLifecycleService.cs
    - tests/NasFanController.Tests/Services/FanControlServiceTests.cs
    - tests/NasFanController.Tests/Services/SafetyLifecycleServiceTests.cs
  modified:
    - tests/NasFanController.Tests/NasFanController.Tests.csproj (added NSubstitute 5.3.0)

key-decisions:
  - "PWM floor=30 and ceiling=255 are hardcoded constants (PwmFloor/PwmCeiling) — not configurable per locked decision"
  - "SafetyLifecycleService uses IHostedService not BackgroundService — no loop, lifecycle callbacks only"
  - ".GetAwaiter().GetResult() used in Register() callbacks — async lambda in Register is async void (dangerous)"
  - "Shutdown write failure is best-effort: log LogError but never rethrow from ApplicationStopping handler"
  - "NSubstitute 5.3.0 added to test project for ISysfsReader and ILogger mocking"

# Metrics
duration: 2min
completed: 2026-03-04
---

# Phase 2 Plan 2: Fan Control and Safety Lifecycle Services Summary

**FanControlService with Math.Clamp [30,255] PWM enforcement and Information-level change logging, plus SafetyLifecycleService writing pwm1_enable=1/2 on startup/shutdown via .GetAwaiter().GetResult() callbacks, all covered by 16 NSubstitute-backed unit tests**

## Performance

- **Duration:** ~2 min
- **Started:** 2026-03-04T11:33:57Z
- **Completed:** 2026-03-04T11:36:28Z
- **Tasks:** 2
- **Files modified:** 6

## Accomplishments

- Created IFanControlService interface with SetPwmAsync (returns clamped value) and GetCurrentPwmAsync
- Implemented FanControlService: Math.Clamp to [30,255], Debug log for clamped values, Information log for every change with old/new values, reads current value from sysfs for logging
- Implemented SafetyLifecycleService: IHostedService (no loop), writes "1" on ApplicationStarted and "2" on ApplicationStopping, uses .GetAwaiter().GetResult() to avoid async void pitfall, null PwmEnablePath logs warning and skips, shutdown write failure logs error and does not rethrow
- Added NSubstitute 5.3.0 to test project for mocking ISysfsReader and ILogger
- All 16 new unit tests pass; all 30 filtered tests (FanControl + SafetyLifecycle) pass

## Task Commits

Each task was committed atomically:

1. **Task 1: TDD RED - FanControlService failing tests** - `0238570` (test)
2. **Task 1: TDD GREEN - FanControlService implementation** - `a558537` (feat)
3. **Task 2: TDD RED - SafetyLifecycleService failing tests** - `73c5aa2` (test)
4. **Task 2: TDD GREEN - SafetyLifecycleService implementation** - `3f7f457` (feat)

_TDD tasks each produced two commits (RED → GREEN) as expected._

## Files Created/Modified

- `src/NasFanController/Services/IFanControlService.cs` - Interface with SetPwmAsync (returns clamped int) and GetCurrentPwmAsync
- `src/NasFanController/Services/FanControlService.cs` - Sealed class: Math.Clamp [30,255], reads current for logging, logs Debug on clamp, logs Information on change, writes to PwmPath
- `src/NasFanController/Services/SafetyLifecycleService.cs` - IHostedService: registers ApplicationStarted/ApplicationStopping callbacks, writes "1"/"2" to PwmEnablePath, null guard with warning, error handling on shutdown
- `tests/NasFanController.Tests/Services/FanControlServiceTests.cs` - 8 tests: normal value, floor clamp, zero clamp, ceiling clamp, exact boundaries, Information log, Debug log, GetCurrentPwmAsync
- `tests/NasFanController.Tests/Services/SafetyLifecycleServiceTests.cs` - 8 tests: startup writes "1", stopping writes "2", null skips write (startup+stopping), null logs warning, stopping exception logs error + no propagation, startup Information log, stopping Information log; TestHostApplicationLifetime inner class
- `tests/NasFanController.Tests/NasFanController.Tests.csproj` - Added NSubstitute 5.3.0 PackageReference

## Decisions Made

- `PwmFloor = 30` and `PwmCeiling = 255` are hardcoded constants per the locked decision from the research phase — not configurable via options
- `SafetyLifecycleService` implements `IHostedService` rather than `BackgroundService` because there is no background loop — only lifecycle event registration in `StartAsync`
- `.GetAwaiter().GetResult()` is used inside `CancellationToken.Register()` callbacks because the delegate signature is `Action` (not `Func<Task>`), and using `async void` would cause unhandled exceptions to crash the process (Pitfall 1 from 02-RESEARCH.md)
- Shutdown write failure is "best-effort": `LogError` is called but the exception is never rethrown from `OnApplicationStopping` — the fan hardware will default to automatic mode after a power cycle regardless
- `NSubstitute 5.3.0` was chosen (already recommended in the plan) and accepted by the net10.0 test project without issues

## Deviations from Plan

None - plan executed exactly as written.

## Issues Encountered

None.

## User Setup Required

None - no external service configuration required.

## Next Phase Readiness

- `IFanControlService` and `FanControlService` ready for injection into MonitoringService (Plan 02-03)
- `SafetyLifecycleService` ready for registration as `AddHostedService<SafetyLifecycleService>()` in Program.cs
- `FanControlService` ready for registration as `AddScoped<IFanControlService, FanControlService>()` in Program.cs
- No blockers for proceeding to Plan 02-03 (MonitoringService)

---
*Phase: 02-services-and-data-layer*
*Completed: 2026-03-04*

## Self-Check: PASSED

All files exist and all commits verified:
- FOUND: src/NasFanController/Services/IFanControlService.cs
- FOUND: src/NasFanController/Services/FanControlService.cs
- FOUND: src/NasFanController/Services/SafetyLifecycleService.cs
- FOUND: tests/NasFanController.Tests/Services/FanControlServiceTests.cs
- FOUND: tests/NasFanController.Tests/Services/SafetyLifecycleServiceTests.cs
- FOUND: .planning/phases/02-services-and-data-layer/02-02-SUMMARY.md
- FOUND commit: 0238570 (test: add failing tests for FanControlService)
- FOUND commit: a558537 (feat: implement FanControlService)
- FOUND commit: 73c5aa2 (test: add failing tests for SafetyLifecycleService)
- FOUND commit: 3f7f457 (feat: implement SafetyLifecycleService)
