---
phase: 02-services-and-data-layer
plan: "03"
subsystem: services, monitoring, background
tags: [monitoring, background-service, periodic-timer, proc-stat, circular-buffer, millidegrees, tdd, dotnet10, nsubstitute, internals-visible-to]

# Dependency graph
requires:
  - phase: 01-hardware-foundation
    provides: ISysfsReader, HardwareOptions, SysfsReader
  - phase: 02-services-and-data-layer
    plan: 01
    provides: CircularBuffer<SystemReading>, SystemReading record, xUnit test project
  - phase: 02-services-and-data-layer
    plan: 02
    provides: IFanControlService, FanControlService, SafetyLifecycleService
provides:
  - MonitoringService BackgroundService with PeriodicTimer(3s) polling loop
  - SampleAsync: temp/fan/PWM reads + millidegree-to-Celsius conversion + CPU delta usage
  - ReadCpuUsageAsync: /proc/stat delta method, protected virtual for testability
  - 10 unit tests covering sampling, conversion, resilience, and CPU usage
  - All Phase 2 services registered in Program.cs DI container
affects:
  - 03-blazor-dashboard (SignalR hub reads CircularBuffer<SystemReading> populated by MonitoringService)
  - Program.cs (all Phase 2 registrations now complete)

# Tech tracking
tech-stack:
  added:
    - InternalsVisibleTo("NasFanController.Tests") via AssemblyInfo.cs for testing internal methods
  patterns:
    - BackgroundService with PeriodicTimer(3s) and WaitForNextTickAsync — no Task.Delay loop
    - Protected virtual method (ReadCpuUsageAsync) for /proc/stat isolation in tests
    - Testable subclass pattern: TestableMonitoringService overrides ReadCpuUsageAsync
    - Whole-body try/catch in SampleAsync: log warning, skip sample, never crash
    - /proc/stat idle-delta CPU usage: (1 - deltaIdle/deltaTotal) * 100, clamped >= 0, rounded to 1dp
    - First-read returns 0.0 (no previous delta)

key-files:
  created:
    - src/NasFanController/Services/MonitoringService.cs
    - src/NasFanController/AssemblyInfo.cs
    - tests/NasFanController.Tests/Services/MonitoringServiceTests.cs
  modified:
    - src/NasFanController/Program.cs

key-decisions:
  - "MonitoringService uses PeriodicTimer(3s) not Task.Delay — cleaner cancellation semantics per research"
  - "SampleAsync is internal (not private) + InternalsVisibleTo to allow direct unit test calls without hosting overhead"
  - "ReadCpuUsageAsync is protected virtual — allows TestableMonitoringService to avoid /proc/stat (unavailable on Windows dev machines)"
  - "First /proc/stat read returns 0.0 — no previous delta available, storing state for next cycle"
  - "Whole SampleAsync body wrapped in try/catch(Exception) — warning logged, sample skipped, service continues"

patterns-established:
  - "Protected virtual method pattern for OS-specific I/O: enables test subclass without mocking the OS"
  - "InternalsVisibleTo in AssemblyInfo.cs for selective test access to internal methods"

requirements-completed: [DATA-02]

# Metrics
duration: 3min
completed: 2026-03-04
---

# Phase 2 Plan 3: Monitoring Service Summary

**MonitoringService BackgroundService with PeriodicTimer(3s) sampling CPU temp (millidegrees-to-Celsius), fan RPM, PWM, and /proc/stat CPU delta usage into CircularBuffer<SystemReading>, plus full Phase 2 DI wiring in Program.cs**

## Performance

- **Duration:** ~3 min
- **Started:** 2026-03-04T11:38:52Z
- **Completed:** 2026-03-04T11:42:00Z
- **Tasks:** 2
- **Files modified:** 4

## Accomplishments

- Implemented MonitoringService extending BackgroundService with PeriodicTimer(3s) loop and clean OperationCanceledException shutdown
- SampleAsync: reads temp/fan/PWM via ISysfsReader, converts millidegrees to Celsius (divide by 1000.0), creates SystemReading, calls buffer.Add()
- ReadCpuUsageAsync: protected virtual /proc/stat delta method (returns 0.0 on first read, rounds to 1 decimal, clamps >= 0)
- AssemblyInfo.cs with InternalsVisibleTo("NasFanController.Tests") — enables direct SampleAsync calls in tests
- TestableMonitoringService subclass in test project overrides ReadCpuUsageAsync for Windows-safe testing
- 10 unit tests: 7 happy-path + 2 resilience + 1 contract test — all green
- Program.cs wired with all 4 Phase 2 registrations: CircularBuffer singleton, IFanControlService, SafetyLifecycleService, MonitoringService
- Full 40-test suite passes (CircularBuffer + FanControl + SafetyLifecycle + MonitoringService)

## Task Commits

Each task was committed atomically:

1. **Task 1 (RED): Add failing MonitoringService tests** - `f5eb3a8` (test)
2. **Task 1 (GREEN): Implement MonitoringService** - `6ec22a0` (feat)
3. **Task 2: Register Phase 2 services in Program.cs** - `88125b5` (feat)

_TDD task produced two commits (RED -> GREEN) as expected._

## Files Created/Modified

- `src/NasFanController/Services/MonitoringService.cs` - BackgroundService with PeriodicTimer(3s), SampleAsync (internal), ReadCpuUsageAsync (protected virtual)
- `src/NasFanController/AssemblyInfo.cs` - InternalsVisibleTo("NasFanController.Tests") attribute
- `tests/NasFanController.Tests/Services/MonitoringServiceTests.cs` - 10 tests with TestableMonitoringService subclass overriding /proc/stat
- `src/NasFanController/Program.cs` - Phase 2 DI registrations: CircularBuffer, IFanControlService, SafetyLifecycleService, MonitoringService

## Decisions Made

- `PeriodicTimer(3s)` used instead of `Task.Delay` — cleaner cancellation semantics, preferred by .NET 10 research
- `SampleAsync` is `internal` (not `private`) + `InternalsVisibleTo` — allows tests to call it directly without spinning up a full hosted service
- `ReadCpuUsageAsync` is `protected virtual` — TestableMonitoringService in tests overrides it to avoid `/proc/stat` which is unavailable on Windows development machines
- First `/proc/stat` read returns `0.0` — no previous delta available; state is stored so second read produces a real percentage
- Entire `SampleAsync` body is wrapped in `try/catch(Exception)` — any hardware read failure logs a warning and skips the sample without crashing the service
- `LogDebug` for per-sample output — silent at default log level, consistent with the locked "silent monitoring" decision from research

## Deviations from Plan

### Auto-fixed Issues

**1. [Rule 2 - Missing Critical] Added AssemblyInfo.cs with InternalsVisibleTo**
- **Found during:** Task 1 GREEN (test compilation)
- **Issue:** Plan said "add InternalsVisibleTo" but didn't specify where — compiler error CS1061 showed tests couldn't access `internal SampleAsync`
- **Fix:** Created `src/NasFanController/AssemblyInfo.cs` with `[assembly: InternalsVisibleTo("NasFanController.Tests")]`
- **Files modified:** src/NasFanController/AssemblyInfo.cs (created)
- **Verification:** All 10 MonitoringService tests compile and pass
- **Committed in:** `6ec22a0` (part of GREEN task commit)

---

**Total deviations:** 1 auto-fixed (Rule 2 - missing critical infrastructure)
**Impact on plan:** The InternalsVisibleTo attribute was implied by the plan but not placed in a specific file. The fix was minimal and essential for testability. No scope creep.

## Issues Encountered

- Test file initially used `file` modifier on `TestableMonitoringService` — compiler error CS9051 (file-local type used in member signature of non-file-local type). Fixed immediately by changing to `internal`.

## User Setup Required

None - no external service configuration required.

## Next Phase Readiness

- `MonitoringService` registered as `AddHostedService<MonitoringService>()` — will start polling on application start
- `CircularBuffer<SystemReading>(100)` singleton registered — Phase 3 SignalR hub can inject it and call `GetAll()` for broadcast
- All Phase 2 services wired: CircularBuffer, IFanControlService, SafetyLifecycleService, MonitoringService
- No blockers for Phase 3 (Blazor Dashboard + SignalR)

---
*Phase: 02-services-and-data-layer*
*Completed: 2026-03-04*

## Self-Check: PASSED

All files exist and all commits verified:
- FOUND: src/NasFanController/Services/MonitoringService.cs
- FOUND: src/NasFanController/AssemblyInfo.cs
- FOUND: tests/NasFanController.Tests/Services/MonitoringServiceTests.cs
- FOUND: .planning/phases/02-services-and-data-layer/02-03-SUMMARY.md
- FOUND commit: f5eb3a8 (test: add failing tests for MonitoringService)
- FOUND commit: 6ec22a0 (feat: implement MonitoringService BackgroundService)
- FOUND commit: 88125b5 (feat: register all Phase 2 services in Program.cs)
