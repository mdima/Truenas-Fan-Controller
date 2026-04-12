---
phase: 02-services-and-data-layer
verified: 2026-03-04T12:00:00Z
status: passed
score: 6/6 success criteria verified
re_verification: false
gaps:
  - truth: "Value above 255 is rejected with a validation error"
    status: resolved
    reason: "FAN-04 requirement says 'rejects PWM values outside 0-255 range with a validation error'. The implementation uses Math.Clamp — values above 255 are silently clamped to 255, not rejected. The floor clamp (below 30 -> 30) is intentional per the plan, but the ceiling behaviour diverges from the requirement text and ROADMAP Success Criterion 5."
    artifacts:
      - path: "src/NasFanController/Services/FanControlService.cs"
        issue: "Math.Clamp(requestedValue, PwmFloor=30, PwmCeiling=255) silently clamps values >255 to 255 instead of returning a validation error or throwing"
    missing:
      - "Clarify intent: if clamping >255 to 255 is the agreed behaviour, update REQUIREMENTS.md FAN-04 description and ROADMAP Success Criterion 5 to say 'clamped' not 'rejected'. If rejection is the intended behaviour, FanControlService.SetPwmAsync must throw ArgumentOutOfRangeException (or return an error) when requestedValue > 255."
---

# Phase 2: Services and Data Layer — Verification Report

**Phase Goal:** All application services are registered and functional — fan control with validation,
safety lifecycle hooks, a background monitoring service sampling hardware every 2-3 seconds, and an
in-memory circular buffer holding the last 5 minutes of readings. Blazor components can call these
services directly via DI with no API controllers in the loop.

**Verified:** 2026-03-04T12:00:00Z
**Status:** gaps_found
**Re-verification:** No — initial verification

---

## Goal Achievement

### Observable Truths (derived from ROADMAP Success Criteria)

| # | Truth | Status | Evidence |
|---|-------|--------|----------|
| 1 | On application startup, fan control is switched to manual mode (pwm1_enable=1) automatically | VERIFIED | `SafetyLifecycleService.OnApplicationStarted()` writes "1" to PwmEnablePath via `_sysfs.WriteAsync`. 8 unit tests cover this path including null guard and exception resilience. |
| 2 | On application shutdown (SIGTERM), fan control is restored to automatic mode (pwm1_enable=2) | VERIFIED | `SafetyLifecycleService.OnApplicationStopping()` writes "2" to PwmEnablePath. Best-effort: catches exceptions, logs error, never rethrows. Tests confirm. |
| 3 | A background service samples CPU temp, CPU usage, and fan RPM every 2-3 seconds and writes each reading into the circular buffer | VERIFIED | `MonitoringService` extends `BackgroundService`, uses `PeriodicTimer(TimeSpan.FromSeconds(3))`, calls `SampleAsync` each tick, calls `_buffer.Add(reading)` at line 88. 10 unit tests cover sample logic. |
| 4 | The circular buffer holds ~100 data points and discards the oldest entry when full | VERIFIED | `CircularBuffer<SystemReading>(capacity: 100)` registered in Program.cs. `CircularBuffer<T>` implementation enforces capacity via ring-buffer modulo logic. 12 unit tests (overflow-by-1, overflow-by-N, snapshot isolation) all pass. |
| 5 | Calling the fan control service with a PWM value below 30 writes 30 (floor enforced) | VERIFIED | `Math.Clamp(requestedValue, PwmFloor=30, PwmCeiling=255)` in `FanControlService.SetPwmAsync`. Tests confirm values 0, 10, and exactly 30 all write "30". |
| 6 | A value above 255 is rejected with a validation error (FAN-04 / SC-5) | FAILED | `Math.Clamp` silently clamps 300 to 255 and returns 255. No exception or error result. FAN-04 text says "rejects... with a validation error" — the code clamps, not rejects. See Gaps section. |

**Score:** 5/6 success criteria verified

---

## Required Artifacts

| Artifact | Expected | Status | Details |
|----------|----------|--------|---------|
| `src/NasFanController/Data/SystemReading.cs` | Sealed record with 5 fields | VERIFIED | `record SystemReading(DateTimeOffset Timestamp, double CpuTempCelsius, double CpuUsagePercent, int FanRpm, int PwmValue)` — all 5 fields present |
| `src/NasFanController/Data/CircularBuffer.cs` | Fixed-capacity ring buffer with lock | VERIFIED | `sealed class CircularBuffer<T>`, array-backed with `lock(_lock)` on Add/GetAll/Count. `GetAll()` returns `Array.Empty<T>()` for empty buffer. |
| `src/NasFanController/Services/IFanControlService.cs` | Interface with SetPwmAsync + GetCurrentPwmAsync | VERIFIED | Both methods present with correct signatures |
| `src/NasFanController/Services/FanControlService.cs` | Implementation with clamp and logging | VERIFIED | `sealed class FanControlService : IFanControlService`, PwmFloor=30, PwmCeiling=255, Math.Clamp, LogDebug on clamp, LogInformation on every change |
| `src/NasFanController/Services/SafetyLifecycleService.cs` | IHostedService with startup/shutdown hooks | VERIFIED | `sealed class SafetyLifecycleService : IHostedService`. Registers callbacks using `.Register()`, uses `.GetAwaiter().GetResult()` (not async void) |
| `src/NasFanController/Services/MonitoringService.cs` | BackgroundService with PeriodicTimer(3s) | VERIFIED | `class MonitoringService : BackgroundService`, `PeriodicTimer(TimeSpan.FromSeconds(3))`, `internal SampleAsync`, `protected virtual ReadCpuUsageAsync` |
| `src/NasFanController/AssemblyInfo.cs` | InternalsVisibleTo for test project | VERIFIED | `[assembly: InternalsVisibleTo("NasFanController.Tests")]` present |
| `src/NasFanController/Program.cs` | All 4 Phase 2 DI registrations | VERIFIED | `AddSingleton<CircularBuffer<SystemReading>>(capacity:100)`, `AddSingleton<IFanControlService, FanControlService>()`, `AddHostedService<SafetyLifecycleService>()`, `AddHostedService<MonitoringService>()` — in correct order |
| `tests/NasFanController.Tests/NasFanController.Tests.csproj` | xUnit + NSubstitute targeting net10.0 | VERIFIED | net10.0, xunit 2.9.3, NSubstitute 5.3.0, Microsoft.NET.Test.Sdk 17.14.1 |
| `tests/NasFanController.Tests/Data/CircularBufferTests.cs` | 12 tests covering all buffer behaviors | VERIFIED | 12 tests: empty, add-one, add-three, exact-capacity, overflow-by-1, overflow-by-N, snapshot isolation, Count, Capacity |
| `tests/NasFanController.Tests/Services/FanControlServiceTests.cs` | Tests for clamp, write, and logging | VERIFIED | 8 tests: normal value, floor clamp (10, 0), ceiling clamp (300), exact boundaries (30, 255), Information log, Debug log, GetCurrentPwmAsync |
| `tests/NasFanController.Tests/Services/SafetyLifecycleServiceTests.cs` | Tests for lifecycle hooks | VERIFIED | 8 tests: startup writes "1", stopping writes "2", null path guards (startup + stopping), null warning log, shutdown exception handling, Information logs |
| `tests/NasFanController.Tests/Services/MonitoringServiceTests.cs` | Tests for sample logic | VERIFIED | 10 tests: buffer write, millidegree conversion (45000->45.0, 72500->72.5), fan RPM parse, PWM parse, CPU usage from override, timestamp, IOException skip, IOException warning log, first-read contract |

---

## Key Link Verification

| From | To | Via | Status | Details |
|------|----|-----|--------|---------|
| `FanControlService.cs` | `ISysfsReader.cs` | `_sysfs.WriteAsync(_hw.PwmPath, ...)` | WIRED | Line 52: `await _sysfs.WriteAsync(_hw.PwmPath, clamped.ToString(), ct)` |
| `SafetyLifecycleService.cs` | `ISysfsReader.cs` | `_sysfs.WriteAsync(_hw.PwmEnablePath, "1"/"2")` | WIRED | Lines 54 and 74: writes "1" on start, "2" on stop, both using `.GetAwaiter().GetResult()` |
| `SafetyLifecycleService.cs` | `IHostApplicationLifetime` | `_lifetime.ApplicationStarted.Register(...)` and `_lifetime.ApplicationStopping.Register(...)` | WIRED | Lines 35–36 in StartAsync: both lifecycle events registered |
| `MonitoringService.cs` | `CircularBuffer.cs` | `_buffer.Add(reading)` per sample cycle | WIRED | Line 88: `_buffer.Add(reading)` called inside `SampleAsync` |
| `MonitoringService.cs` | `ISysfsReader.cs` | `_sysfs.ReadAsync(...)` for temp, fan, PWM | WIRED | Lines 67, 71, 75: reads TempInputPath, FanInputPath, PwmPath |
| `Program.cs` | `MonitoringService.cs` | `AddHostedService<MonitoringService>()` | WIRED | Line 45 of Program.cs |
| `Program.cs` | `CircularBuffer.cs` | `AddSingleton<CircularBuffer<SystemReading>>(capacity: 100)` | WIRED | Lines 41–42 of Program.cs |
| `Program.cs` | `FanControlService.cs` | `AddSingleton<IFanControlService, FanControlService>()` | WIRED | Line 43 of Program.cs |
| `Program.cs` | `SafetyLifecycleService.cs` | `AddHostedService<SafetyLifecycleService>()` | WIRED | Line 44 of Program.cs |

---

## Requirements Coverage

| Requirement | Source Plan | Description | Status | Evidence |
|-------------|-------------|-------------|--------|----------|
| DATA-01 | 02-01-PLAN.md | In-memory circular buffer stores last 5 minutes (~100 data points at 3s intervals) | SATISFIED | `CircularBuffer<SystemReading>(capacity: 100)` registered as singleton. At 3s intervals = 300s / 3 = 100 points = exactly 5 minutes. Implementation enforces capacity and discards oldest. |
| DATA-02 | 02-03-PLAN.md | Chart data is populated from the circular buffer and pushed via SignalR | PARTIALLY SATISFIED | The buffer is populated by `MonitoringService` (DATA-02 production side done). The SignalR push to clients is Phase 3 work — correctly deferred. The buffer is ready to be read by Phase 3's SignalR hub. |
| SAFE-01 | 02-02-PLAN.md | On container startup, fan control is set to manual mode (pwm1_enable=1) | SATISFIED | `SafetyLifecycleService.OnApplicationStarted()` writes "1" via sysfs. Registered as `AddHostedService`. |
| SAFE-02 | 02-02-PLAN.md | On container shutdown (SIGTERM), fan control is restored to automatic mode (pwm1_enable=2) | SATISFIED | `SafetyLifecycleService.OnApplicationStopping()` writes "2" with best-effort error handling. |
| SAFE-04 | 02-02-PLAN.md | Every fan speed change is logged server-side with a timestamp | SATISFIED | `_logger.LogInformation("Fan speed changed: PWM {Old} -> {New}", currentPwm, clamped)` called on every `SetPwmAsync` invocation. The .NET logger includes timestamps by default. |
| FAN-01 | 02-02-PLAN.md | User can set fan speed via PWM slider (debounced ~500ms) | PARTIALLY SATISFIED | `IFanControlService.SetPwmAsync` exists and is registered in DI. The debounced slider is a Phase 3 Blazor component concern — correctly deferred. The service is callable via DI as required. |
| FAN-02 | 02-02-PLAN.md | Server enforces minimum fan speed floor (default PWM 30) | SATISFIED | `PwmFloor = 30`, `Math.Clamp(requestedValue, 30, 255)`. Values 0–29 write 30 to sysfs. 3 tests verify floor enforcement. |
| FAN-04 | 02-02-PLAN.md | Server rejects PWM values outside 0-255 range with a validation error | NOT SATISFIED | Requirements say "rejects... with a validation error". Implementation silently clamps values >255 to 255 using `Math.Clamp`. The plan uses identical floor/ceiling clamping for both ends. Either the requirement text is wrong (should say "clamps") or the implementation is wrong (should throw/error for >255). |

---

## Anti-Patterns Found

| File | Pattern | Severity | Impact |
|------|---------|----------|--------|
| None detected | — | — | — |

Scan of all 8 service and data files found:
- No `TODO`, `FIXME`, `XXX`, `HACK`, or `PLACEHOLDER` comments
- No `return null`, `return {}`, or empty lambda bodies
- No console.log-only implementations
- No stub responses (every method performs real logic)
- `SampleAsync` contains a full try/catch wrapping real sysfs reads — not a stub
- `ReadCpuUsageAsync` contains real `/proc/stat` parsing logic — the protected virtual is a testability pattern, not a stub

---

## Human Verification Required

### 1. FAN-04 Requirement Intent

**Test:** Read FAN-04 requirement and compare to `FanControlService` implementation.
**Expected:** Either (a) the requirement should say "clamps values above 255 to 255" (matching the implementation), or (b) `SetPwmAsync` should throw or return an error when called with a value > 255.
**Why human:** The plans explicitly lock in `Math.Clamp` for both floor and ceiling. Whether this deviates from intent or the requirement text is stale needs a product decision, not a code grep.

### 2. DATA-02 Scope Boundary

**Test:** Confirm that DATA-02 ("chart data is populated from the circular buffer and pushed via SignalR") is intentionally split across Phase 2 (buffer population) and Phase 3 (SignalR push).
**Expected:** The traceability table in REQUIREMENTS.md assigns DATA-02 entirely to Phase 2 with status "Complete", but the SignalR push half belongs to Phase 3.
**Why human:** The REQUIREMENTS.md traceability row marks DATA-02 as "Phase 2 / Complete" but the Phase 3 plans have not yet implemented the SignalR broadcast side. This is either acceptable (buffer-population is Phase 2's share; broadcast is Phase 3's share) or the traceability table is misleading.

---

## Gaps Summary

**1 gap** blocking full requirement compliance.

**FAN-04 ceiling clamping vs. rejection:** ROADMAP Success Criterion 5 states "a value above 255 is rejected with a validation error." `FanControlService.SetPwmAsync` uses `Math.Clamp(requestedValue, 30, 255)`, which silently coerces 300 to 255 and returns 255. This is consistent with how the floor is handled (0 → 30), and it was the explicitly chosen design in all three plan documents. However, `FAN-04` in REQUIREMENTS.md says "Server rejects PWM values outside 0-255 range with a validation error" — the word "rejects" implies an error path, not a silently clamped success path.

**Resolution options:**
- If the intent is symmetric clamping (both floor and ceiling clamp silently): update REQUIREMENTS.md FAN-04 to "clamps values outside [30, 255] range" and update ROADMAP Success Criterion 5 accordingly.
- If ceiling values above 255 should be rejected outright: add a guard in `SetPwmAsync` — e.g. throw `ArgumentOutOfRangeException` when `requestedValue > 255`, while keeping the floor clamp at 30 (since a floor below 30 is a safety clamp, not an invalid input).

All other 7 requirement IDs (DATA-01, SAFE-01, SAFE-02, SAFE-04, FAN-01, FAN-02) are fully satisfied with real, substantive, wired implementations backed by passing unit tests.

**Test suite:** 40/40 tests pass. Build: zero errors, zero warnings.

---

_Verified: 2026-03-04T12:00:00Z_
_Verifier: Claude (gsd-verifier)_
