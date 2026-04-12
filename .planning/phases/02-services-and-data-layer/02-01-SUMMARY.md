---
phase: 02-services-and-data-layer
plan: "01"
subsystem: testing, data
tags: [xunit, dotnet10, circular-buffer, ring-buffer, thread-safe, data-layer]

# Dependency graph
requires:
  - phase: 01-hardware-foundation
    provides: NasFanController main project (net10.0), ISysfsReader, HardwareOptions
provides:
  - xUnit test project (net10.0) referencing main NasFanController project
  - SystemReading sealed record with 5 fields (Timestamp, CpuTempCelsius, CpuUsagePercent, FanRpm, PwmValue)
  - CircularBuffer<T> fixed-capacity array ring buffer with thread-safe lock synchronization
  - 12 unit tests covering all CircularBuffer behaviors
affects:
  - 02-services-and-data-layer (plans 02, 03 — MonitoringService writes to buffer, FanControlService tests)
  - 03-blazor-dashboard (SignalR hub reads from CircularBuffer<SystemReading>)

# Tech tracking
tech-stack:
  added:
    - xUnit 2.9.3 (test framework)
    - Microsoft.NET.Test.Sdk 17.14.1
    - xunit.runner.visualstudio 3.1.4
    - coverlet.collector 6.0.4
  patterns:
    - Array-backed ring buffer with lock synchronization for thread-safe single-writer/multi-reader
    - TDD red-green cycle for data structure implementation
    - GlobalUsings.cs for shared test namespace imports

key-files:
  created:
    - tests/NasFanController.Tests/NasFanController.Tests.csproj
    - tests/NasFanController.Tests/GlobalUsings.cs
    - src/NasFanController/Data/SystemReading.cs
    - src/NasFanController/Data/CircularBuffer.cs
    - tests/NasFanController.Tests/Data/CircularBufferTests.cs
  modified: []

key-decisions:
  - "CircularBuffer uses simple lock (not ReaderWriterLockSlim) — sufficient for 100 slots at 3s intervals"
  - "GetAll() returns Array.Empty<T>() for empty buffer (not new T[0])"
  - "Capacity property is lock-free (immutable array length); Count acquires lock"
  - "xunit template successfully used --framework net10.0 flag (unlike blazorserver in Phase 1)"

patterns-established:
  - "Pattern: CircularBuffer<T> ring buffer — _head tracks next write, _count tracks valid entries, oldest = (_head - _count + len) % len"
  - "Pattern: TDD in .NET — write failing tests first (RED compile-fail), then implement (GREEN all pass)"
  - "Pattern: GlobalUsings.cs in test project for common namespace imports"

requirements-completed: [DATA-01]

# Metrics
duration: 3min
completed: 2026-03-04
---

# Phase 2 Plan 1: Data Layer Foundation Summary

**xUnit test project with SystemReading record and thread-safe CircularBuffer<T> ring buffer using lock-protected array, 12 tests all green**

## Performance

- **Duration:** ~3 min
- **Started:** 2026-03-04T11:29:12Z
- **Completed:** 2026-03-04T11:31:21Z
- **Tasks:** 2
- **Files modified:** 5

## Accomplishments

- Created xUnit test project targeting net10.0 with project reference to NasFanController main project
- Created SystemReading sealed record with all 5 required fields (Timestamp, CpuTempCelsius, CpuUsagePercent, FanRpm, PwmValue)
- Implemented CircularBuffer<T> using array-backed ring buffer with lock synchronization (Pattern 3 from research)
- All 12 CircularBuffer unit tests pass: capacity enforcement, overflow discard, insertion order, snapshot isolation

## Task Commits

Each task was committed atomically:

1. **Task 1: Create xUnit test project and SystemReading record** - `21a65be` (feat)
2. **Task 2: TDD RED - failing CircularBuffer tests** - `c8d14a5` (test)
3. **Task 2: TDD GREEN - CircularBuffer implementation** - `d92bc0f` (feat)

_Note: TDD task produced two commits (test RED → feat GREEN) as expected._

## Files Created/Modified

- `tests/NasFanController.Tests/NasFanController.Tests.csproj` - xUnit test project targeting net10.0, references NasFanController
- `tests/NasFanController.Tests/GlobalUsings.cs` - Global using directives for Xunit and NasFanController.Data
- `src/NasFanController/Data/SystemReading.cs` - Sealed record with Timestamp, CpuTempCelsius, CpuUsagePercent, FanRpm, PwmValue
- `src/NasFanController/Data/CircularBuffer.cs` - Fixed-capacity array ring buffer with lock, Add/GetAll/Count/Capacity
- `tests/NasFanController.Tests/Data/CircularBufferTests.cs` - 12 unit tests covering all buffer behaviors

## Decisions Made

- Used `lock` for thread safety rather than `ReaderWriterLockSlim` — sufficient at 100 slots / 3s polling rate, avoids Dispose complexity
- `Capacity` property is lock-free (reads immutable `_buffer.Length`); `Count` acquires lock (reads mutable `_count`)
- `GetAll()` returns `Array.Empty<T>()` for empty buffer (not `new T[0]`) per plan refactor guidance
- `xunit` template accepted `--framework net10.0` flag on this machine (unlike `blazorserver` in Phase 1 which required manual patching)

## Deviations from Plan

None - plan executed exactly as written.

## Issues Encountered

None.

## User Setup Required

None - no external service configuration required.

## Next Phase Readiness

- Test project ready for all Phase 2 plans (02-02, 02-03) to add their test files
- `CircularBuffer<SystemReading>` can now be registered as a singleton in Program.cs (Phase 2 Plan 2/3)
- `SystemReading` record ready for MonitoringService to construct and write into buffer
- No blockers for proceeding to Plan 02-02 (FanControlService) or Plan 02-03 (MonitoringService)

---
*Phase: 02-services-and-data-layer*
*Completed: 2026-03-04*

## Self-Check: PASSED

All files exist and all commits verified:
- FOUND: tests/NasFanController.Tests/NasFanController.Tests.csproj
- FOUND: tests/NasFanController.Tests/GlobalUsings.cs
- FOUND: src/NasFanController/Data/SystemReading.cs
- FOUND: src/NasFanController/Data/CircularBuffer.cs
- FOUND: tests/NasFanController.Tests/Data/CircularBufferTests.cs
- FOUND: .planning/phases/02-services-and-data-layer/02-01-SUMMARY.md
- FOUND commit: 21a65be (feat: create xUnit test project and SystemReading record)
- FOUND commit: c8d14a5 (test: add failing CircularBuffer tests)
- FOUND commit: d92bc0f (feat: implement CircularBuffer ring buffer)
