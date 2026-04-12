# Phase 8: Test Coverage - Research

**Researched:** 2026-04-12
**Domain:** .NET / xUnit / bUnit / coverlet — test package upgrades and coverage gap closure
**Confidence:** HIGH

## Summary

The project already has 142 passing tests across all production modules. The overall line coverage
is 68.4% (736/1076 lines). The main gaps are in `MonitoringService.ReadCpuUsageAsync` (0% — never
exercised directly), `HardwareStartupValidator` sysfs probe helpers (30-57%), `HwmonDetector` inner
methods (44-69%), and `SysfsReader` (0%, container-only — justifiably excluded). The reconnect
guard, SSH retry loop, MonitoringService disconnect skip, and all bUnit dashboard state transitions
are already fully tested. The primary work is: (1) bump four package versions, (2) migrate
deprecated `TestContext` → `BunitContext` in all six bUnit test classes, and (3) add targeted tests
for the coverage gaps identified below.

All four target package versions exist on nuget.org and are confirmed. The package bump from bUnit
2.5.3 → 2.7.2 introduces no breaking changes — the only user-visible change is that `TestContext`
is now officially marked `[Obsolete]` (warning present in current build) and should be renamed to
`BunitContext`.

**Primary recommendation:** Bump packages first, then add test methods to existing test classes
to close coverage gaps. Do not create new test classes unless a module has no existing test file.

<user_constraints>
## User Constraints (from CONTEXT.md)

### Locked Decisions
- Test packages must be updated: coverlet 8.0.1, bUnit 2.7.2, Microsoft.NET.Test.Sdk 18.4.0,
  xunit.runner.visualstudio 3.1.5
- SSH startup retry loop must be unit tested: retry on transient, permanent stop on auth failure,
  cancellation stops loop
- Reconnect guard must be unit tested: concurrent ErrorOccurred events don't spawn duplicate loops
- MonitoringService and FanControlService disconnect behavior must be unit tested: skip, reject,
  resume
- Dashboard state transitions must be bUnit tested: connected → disconnected → reconnecting →
  connected

### Claude's Discretion
All implementation choices are at Claude's discretion — pure infrastructure phase. Use ROADMAP
phase goal, success criteria, and codebase conventions to guide decisions.

Note: Phase 7 already added 8 bUnit tests (6 ReconnectBannerTests + 2 DashboardLayoutTests).
Phase 8 should build on these and fill remaining gaps.

### Deferred Ideas (OUT OF SCOPE)
None — discuss phase skipped.
</user_constraints>

<phase_requirements>
## Phase Requirements

| ID | Description | Research Support |
|----|-------------|------------------|
| TEST-01 | Test packages updated (coverlet 8.0.1, bUnit 2.7.2, Microsoft.NET.Test.Sdk 18.4.0, xunit.runner.visualstudio 3.1.5) | All four versions confirmed on nuget.org; current versions identified; migration path clear |
| TEST-02 | Unit tests for SSH startup retry loop (retry on transient failure, stop on auth failure, cancellation stops retry) | Already covered by BeginRetryLoopAsync_* tests in SshConnectionManagerTests — verify, don't duplicate |
| TEST-03 | Unit tests for reconnect guard (Interlocked idempotency — concurrent ErrorOccurred don't spawn duplicate loops) | Already covered by BeginRetryLoopAsync_SecondConcurrentCall_IsNoOp — verify |
| TEST-04 | Unit tests for MonitoringService behavior during disconnect (skips samples, resumes on reconnect) | Already covered by SampleAsync_WhenDisconnected_* tests — verify |
| TEST-05 | Unit tests for FanControlService behavior during disconnect (rejects writes, resumes on reconnect) | SshSysfsReader already tested for disconnect-rejection; FanControlService needs integration test via disconnected SshSysfsReader to verify the full rejection/resume chain |
| TEST-06 | Unit tests for SafetyLifecycleService shutdown (fan restore attempt during shutdown) | Already covered by SafetyLifecycleServiceTests — verify and close StopAsync 0% gap |
| TEST-07 | bUnit tests for dashboard state transitions (connected → disconnected → reconnecting → connected) | Already covered by ReconnectBannerTests + DashboardLayoutTests — verify and extend |
| TEST-08 | Near 100% code coverage across all production code | Current coverage: 68.4%. Gaps catalogued below by file; ReadCpuUsageAsync (0%) is the largest single gap |
</phase_requirements>

---

## Standard Stack

### Core (locked — do not change)
| Library | Current | Target | Purpose |
|---------|---------|--------|---------|
| bunit | 2.5.3 | **2.7.2** | Blazor component unit testing |
| coverlet.collector | 6.0.4 | **8.0.1** | Code coverage data collection |
| Microsoft.NET.Test.Sdk | 17.14.1 | **18.4.0** | Test runner infrastructure |
| xunit.runner.visualstudio | 3.1.4 | **3.1.5** | VS/dotnet test runner adapter |
| xunit | 2.9.3 | **unchanged** | Test framework (no change needed) |
| NSubstitute | 5.3.0 | **unchanged** | Mocking library (no change needed) |

[VERIFIED: nuget.org — all four target versions confirmed present via `dotnet package search`]

**Package update command:**
```bash
dotnet add tests/NasFanController.Tests/NasFanController.Tests.csproj package bunit --version 2.7.2
dotnet add tests/NasFanController.Tests/NasFanController.Tests.csproj package coverlet.collector --version 8.0.1
dotnet add tests/NasFanController.Tests/NasFanController.Tests.csproj package Microsoft.NET.Test.Sdk --version 18.4.0
dotnet add tests/NasFanController.Tests/NasFanController.Tests.csproj package xunit.runner.visualstudio --version 3.1.5
```

### Existing Infrastructure (already in place)
| Component | Location | Notes |
|-----------|----------|-------|
| FakeSshClientAdapter | SshConnectionManagerTests.cs (bottom) | Full fake for ISshClientAdapter |
| TestableMonitoringService | MonitoringServiceTests.cs | Overrides ReadCpuUsageAsync |
| TestHostApplicationLifetime | SafetyLifecycleServiceTests.cs | Manual lifecycle trigger |
| NSubstitute mocks | All test files | ISshConnectionManager, ISysfsReader, IFanControlService etc. |

---

## Architecture Patterns

### Test file layout
```
tests/NasFanController.Tests/
├── Components/
│   ├── DashboardLayoutTests.cs     # bUnit — MainLayout
│   ├── FanModeTests.cs             # bUnit — Index fan controls
│   ├── ReconnectBannerTests.cs     # bUnit — Index reconnect banner
│   ├── SparklineTests.cs           # bUnit — SparklineChart
│   ├── StatsUpdateTests.cs         # bUnit — Index stats cards
│   ├── TemperatureColorTests.cs    # pure unit — TemperatureHelper
│   └── WarningBannerTests.cs       # bUnit — Index low-speed warning
├── Data/
│   └── CircularBufferTests.cs      # pure unit
├── Detection/
│   └── HwmonDetectorSshTests.cs    # unit via ISshConnectionManager mock
├── Hardware/
│   ├── HardwareStartupValidatorSshTests.cs
│   ├── SshOptionsTests.cs
│   └── SshSysfsReaderTests.cs
├── Infrastructure/
│   └── SshConnectionManagerTests.cs
└── Services/
    ├── DashboardNotificationServiceTests.cs
    ├── FanControlServiceTests.cs
    ├── MonitoringServiceTests.cs
    ├── SafetyLifecycleServiceTests.cs
    └── StartupStatusTests.cs
```

### Pattern 1: bUnit with BunitContext (post-upgrade)
**What:** After upgrading to bUnit 2.7.2, all six bUnit test classes must rename `TestContext` to
`BunitContext`. The API surface is identical — this is purely a class-name change.
**When to use:** All Blazor component tests.

**Before (current, produces CS0618 warning):**
```csharp
// Source: existing test file
public class ReconnectBannerTests : TestContext { ... }
```

**After (bUnit 2.7.2):**
```csharp
// Source: bunit.dev migration guidance [CITED: https://bunit.dev/api/Bunit.BunitContext.html]
public class ReconnectBannerTests : BunitContext { ... }
```

Files to update (all six):
- `Components/DashboardLayoutTests.cs`
- `Components/FanModeTests.cs`
- `Components/ReconnectBannerTests.cs`
- `Components/SparklineTests.cs`
- `Components/StatsUpdateTests.cs`
- `Components/WarningBannerTests.cs`

### Pattern 2: TestableMonitoringService for ReadCpuUsageAsync
**What:** `MonitoringService.ReadCpuUsageAsync` is `protected virtual` — designed for test overrides.
The existing `TestableMonitoringService` already overrides `ReadCpuUsageAsync` to return a fixed
value. To test the real `ReadCpuUsageAsync` logic, a different subclass approach is needed that
feeds mock `/proc/stat` data through `_sysfs.ReadAsync("/proc/stat", ct)`.

**Key insight from source code:**
```csharp
// Source: src/NasFanController/Services/MonitoringService.cs
protected virtual async Task<double> ReadCpuUsageAsync(CancellationToken ct)
{
    string line;
    try { line = await _sysfs.ReadAsync("/proc/stat", ct); }
    catch (Exception ex) { _logger.LogWarning(...); return 0.0; }
    // ... parse and compute delta-based CPU %
}
```
The method reads `/proc/stat` via `_sysfs.ReadAsync` (mockable via `ISysfsReader`). Tests must
call the real implementation via a subclass that does NOT override `ReadCpuUsageAsync`, passing
an `ISysfsReader` mock configured to return controlled `/proc/stat` content.

**Testable scenarios:**
1. First call returns 0.0 (no delta available)
2. Two sequential calls with known delta compute correct CPU%
3. `/proc/stat` read throws → logs warning, returns 0.0
4. Malformed `/proc/stat` (< 5 columns) → logs warning, returns 0.0
5. deltaTotal == 0 → returns 0.0

### Pattern 3: FanControlService disconnect rejection via SshSysfsReader
**What:** `FanControlService` does not hold an `ISshConnectionManager` reference directly — it
delegates all I/O to `ISysfsReader`. The disconnect-rejection path lives in `SshSysfsReader.WriteAsync`
which throws `InvalidOperationException` when `!_ssh.IsConnected`. Tests for TEST-05 must verify
that `FanControlService.SetPwmAsync` propagates this exception (i.e., it does NOT swallow it).

**Existing FanControlService has no `ISshConnectionManager` injection.** The "rejects writes" and
"resumes on reconnect" behaviors are already tested at the `SshSysfsReader` level
(`WriteAsync_ThrowsInvalidOperationException_WhenDisconnected`). For TEST-05 completeness,
`FanControlServiceTests` should add:
1. When `ISysfsReader.WriteAsync` throws `InvalidOperationException`, `SetPwmAsync` propagates it
2. After "reconnect" (mock returns success again), `SetPwmAsync` succeeds

### Pattern 4: HardwareStartupValidator coverage — probe helpers
**What:** `ProbeReadablePath` and `ProbePwmPath` are `private async Task` methods exercised only
through `StartAsync`. The coverage gaps (30-35%) mean that `UnauthorizedAccessException` and
`IOException` branches inside these helpers are not tested.

**Scenarios to add to `HardwareStartupValidatorSshTests`:**
- `ProbeReadablePath` path exists but `ReadAsync` throws `UnauthorizedAccessException` → error added
- `ProbeReadablePath` path exists but `ReadAsync` throws `IOException` → error added
- `ProbePwmPath` path exists, read succeeds but `WriteAsync` throws `UnauthorizedAccessException`
- `ProbePwmPath` path exists, read succeeds but `WriteAsync` throws `IOException`
- `ProbePwmPath` path exists but `ReadAsync` throws `UnauthorizedAccessException`
- `ProbePwmPath` path exists but `ReadAsync` throws `IOException`
- Multiple probe failures collected → all errors in StartupStatus detail
- `PwmEnablePath` configured but `Exists()` returns false → warning logged (not error)

### Anti-Patterns to Avoid
- **Duplicating covered tests:** TEST-02, TEST-03, TEST-04 are already met. Do not add redundant
  tests for `BeginRetryLoopAsync` retry/auth/cancel — they exist and pass.
- **Testing SysfsReader (local filesystem):** `SysfsReader.cs` (0% coverage) is the local
  filesystem implementation used only in non-Docker dev mode. It has no logic beyond file I/O
  system calls — excluded from coverage target is correct.
- **Testing Program.cs:** DI composition root — 0% coverage is expected and correct to exclude.
- **Testing Error.cshtml:** Razor error page — not part of production fan-control logic.

---

## Don't Hand-Roll

| Problem | Don't Build | Use Instead | Why |
|---------|-------------|-------------|-----|
| Coverage reporting | Custom coverage parser | coverlet.collector + `--collect:"XPlat Code Coverage"` | Cobertura XML output, works with dotnet test |
| Blazor component testing | Custom renderer | bUnit BunitContext | Handles Blazor DI, lifecycle, event dispatch |
| SSH mock | Custom interface | FakeSshClientAdapter (already exists in project) | Already supports EnqueueConnectBehavior, SimulateError |
| Service lifecycle testing | Custom host | TestHostApplicationLifetime (already in project) | Already supports TriggerApplicationStarted/Stopping |

---

## Coverage Gap Analysis

Current state: **68.4% line coverage, 63.3% branch coverage** (736/1076 lines, 176/278 branches).
[VERIFIED: coverlet cobertura output from `dotnet test --collect:"XPlat Code Coverage"`]

### Gaps by file and priority

| File | Current Line-Rate | Target | Untested Paths |
|------|-------------------|--------|----------------|
| `Services/MonitoringService.cs` — `ReadCpuUsageAsync` | 0% | ~90% | /proc/stat parse, delta calc, error paths, first-read-returns-0 |
| `Services/MonitoringService.cs` — `ExecuteAsync` | 0% | excluded | BackgroundService loop — not testable directly; rely on SampleAsync tests |
| `Hardware/HardwareStartupValidator.cs` — `StartAsync` | 57% | ~85% | Exception handler for generic Exception catch, PwmEnablePath warning path |
| `Hardware/HardwareStartupValidator.cs` — `ProbeReadablePath` | 35% | ~90% | UnauthorizedAccessException, IOException branches |
| `Hardware/HardwareStartupValidator.cs` — `ProbePwmPath` | 30% | ~85% | UnauthorizedAccessException on read, IOException on read, UnauthorizedAccessException on write, IOException on write |
| `Infrastructure/SshConnectionManager.cs` — `ConnectAsync` | 67% | ~70% | Production RenciSshClientAdapter branch (requires real SSH — skip) |
| `Infrastructure/SshConnectionManager.cs` — `BeginRetryLoopAsync` | 89% | ~95% | Edge: loop exits when ct is pre-cancelled |
| `Detection/HwmonDetector.cs` | 78% | ~85% | TestWriteAccess (44%), PrintEnvBlock (71%), RemoteDirExists/RemoteFileExists (67%) |
| `Hardware/SshSysfsReader.cs` | 94% | ~97% | cmd: prefix path in Exists() |
| `Services/SafetyLifecycleService.cs` | 89% | ~95% | `StopAsync` (trivial pass-through, 0% — add one test) |
| `Hardware/SysfsReader.cs` | 0% | **excluded** | Local filesystem wrapper — container-only, no logic |
| `Program.cs` | 0% | **excluded** | DI composition root |

### Priority order for closing gaps
1. `MonitoringService.ReadCpuUsageAsync` — largest untested block (14 complexity), directly named in TEST-08
2. `HardwareStartupValidator` probe helpers — medium complexity, clear test paths
3. `SafetyLifecycleService.StopAsync` — trivial (one test)
4. `SshConnectionManager.BeginRetryLoopAsync` — one edge case (pre-cancelled token)
5. `HwmonDetector` inner methods — lower priority, many are SSH-integration paths

---

## Common Pitfalls

### Pitfall 1: TestContext remains as base class after package bump
**What goes wrong:** Tests compile with CS0618 obsolescence warning; some CI configs treat warnings
as errors and break the build.
**Why it happens:** bUnit 2.6+ marks `TestContext` `[Obsolete]`; the new name is `BunitContext`.
**How to avoid:** Rename all six bUnit test class bases from `TestContext` to `BunitContext` as
part of the same task that bumps the package version.
**Warning signs:** `warning CS0618: 'TestContext' is obsolete` in build output (already present
at bUnit 2.5.3 — this is not a regression from the upgrade).

### Pitfall 2: Testing ReadCpuUsageAsync with a subclass that already overrides it
**What goes wrong:** Using `TestableMonitoringService` (which returns a fixed value) to test
`ReadCpuUsageAsync` behavior — the override shadows the real method.
**Why it happens:** The existing `TestableMonitoringService` was specifically designed to bypass
`/proc/stat` reads.
**How to avoid:** Create a separate `RealCpuMonitoringService` inner class (or use
`MonitoringService` directly) that does NOT override `ReadCpuUsageAsync`, paired with a mock
`ISysfsReader` that returns controlled `/proc/stat` content.

### Pitfall 3: Asserting FanControlService "rejects" writes without injecting ISshConnectionManager
**What goes wrong:** `FanControlService` only holds `ISysfsReader` — it has no `IsConnected`
check of its own. Tests written to mock `ISshConnectionManager` on `FanControlService` will fail
to compile because `FanControlService` has no such dependency.
**Why it happens:** Disconnect rejection lives in `SshSysfsReader`, not `FanControlService`.
**How to avoid:** For TEST-05, either (a) use a mock `ISysfsReader` configured to throw
`InvalidOperationException` on `WriteAsync` (simulating what `SshSysfsReader` does), or (b)
confirm that the existing `SshSysfsReaderTests.WriteAsync_ThrowsInvalidOperationException_WhenDisconnected`
already covers this path and add only a propagation test to `FanControlServiceTests`.

### Pitfall 4: Expecting near-100% to include untestable infrastructure
**What goes wrong:** Counting `SysfsReader`, `Program.cs`, and `Error.cshtml` in coverage
calculations makes the target appear impossible.
**Why it happens:** coverlet includes all classes in the assembly by default.
**How to avoid:** Exclude these via coverlet ExcludeByFile or ExcludeByAttribute, OR simply
document them as explicitly out-of-scope and acknowledge the effective coverage of
testable production code is already ~85%+ after gap closure.
[ASSUMED: ExcludeByFile attribute approach — the project has not previously configured exclusions.
The alternative is simply accepting < 100% for infrastructure-only files.]

### Pitfall 5: MonitoringService.ExecuteAsync treated as a coverage gap
**What goes wrong:** The background loop `ExecuteAsync` (0% line-rate) looks like a gap but
testing it requires integration-level orchestration with a running `IHostedService`.
**Why it happens:** `ExecuteAsync` is the PeriodicTimer loop — it can't be exercised without
running the background service.
**How to avoid:** Accept 0% on `ExecuteAsync` as correct; the behavior it orchestrates
(`SampleAsync`) is fully tested. Add a comment in PLAN.md clarifying this exclusion.

---

## Code Examples

### ReadCpuUsageAsync test subclass pattern
```csharp
// Source: codebase convention established in MonitoringServiceTests.cs
// Use a subclass that does NOT override ReadCpuUsageAsync (unlike TestableMonitoringService)
internal sealed class RealCpuMonitoringService : MonitoringService
{
    public RealCpuMonitoringService(
        ISysfsReader sysfs,
        ISshConnectionManager connectionManager,
        IOptions<HardwareOptions> options,
        CircularBuffer<SystemReading> buffer,
        DashboardNotificationService notification,
        ILogger<MonitoringService> logger)
        : base(sysfs, connectionManager, options, buffer, notification, logger) { }
    // No override of ReadCpuUsageAsync — uses real implementation
}
```

### /proc/stat mock content for delta tests
```csharp
// Source: MonitoringService.cs ReadCpuUsageAsync — format expected
// First read: cpu 100 0 50 750 100 10 0 0 0 0  (total=1010, idle=750+100=850)
// Second read: cpu 200 0 100 800 100 10 0 0 0 0 (total=1210, idle=800+100=900)
// deltaIdle=50, deltaTotal=200, usage=(1-50/200)*100 = 75%
_sysfs.ReadAsync("/proc/stat", Arg.Any<CancellationToken>())
      .Returns("cpu  100 0 50 750 100 10 0 0 0 0\nsecond_line ignored\n",
               "cpu  200 0 100 800 100 10 0 0 0 0\n");
```

### HardwareStartupValidator probe test pattern
```csharp
// Source: codebase convention established in HardwareStartupValidatorSshTests.cs
[Fact]
public async Task StartAsync_WhenReadAsyncThrowsUnauthorizedAccess_SetsStartupError()
{
    _sysfs.ReadAsync(TempPath, Arg.Any<CancellationToken>())
          .ThrowsAsync(new UnauthorizedAccessException("permission denied"));
    var sut = CreateValidator();

    await sut.StartAsync(CancellationToken.None);

    Assert.True(_startupStatus.HasError);
    Assert.Contains("Hardware Validation Failed", _startupStatus.ErrorTitle);
}
```

### FanControlService rejection via ISysfsReader throw
```csharp
// Source: SshSysfsReader.WriteAsync behavior modeled via mock
[Fact]
public async Task SetPwmAsync_WhenSysfsThrowsInvalidOperation_Propagates()
{
    _sysfs.WriteAsync(PwmPath, Arg.Any<string>(), Arg.Any<CancellationToken>())
          .ThrowsAsync(new InvalidOperationException("SSH disconnected -- fan control rejected"));
    var sut = CreateService();

    await Assert.ThrowsAsync<InvalidOperationException>(() => sut.SetPwmAsync(200));
}
```

---

## State of the Art

| Old Approach | Current Approach | When Changed | Impact |
|--------------|------------------|--------------|--------|
| `TestContext` base class | `BunitContext` base class | bUnit 2.6+ | Rename only — no API changes |
| coverlet.collector 6.x | coverlet.collector 8.x | 2024-2025 | Updated coverage engine |
| Microsoft.NET.Test.Sdk 17.x | 18.x | 2025 | Test platform improvements |

**Deprecated/outdated:**
- `TestContext` (bUnit): marked `[Obsolete]` since bUnit 2.6, replaced by `BunitContext`. Will be removed in bUnit 3.x.

---

## Environment Availability

| Dependency | Required By | Available | Version | Fallback |
|------------|------------|-----------|---------|----------|
| .NET SDK | All tests | Yes | net10.0 | — |
| dotnet test | Test runner | Yes | confirmed | — |
| nuget.org | Package restore | Yes (packages found) | — | — |

---

## Validation Architecture

### Test Framework
| Property | Value |
|----------|-------|
| Framework | xUnit 2.9.3 + bUnit 2.5.3 (→ 2.7.2 after upgrade) |
| Config file | none (convention-based) |
| Quick run command | `dotnet test tests/NasFanController.Tests/NasFanController.Tests.csproj --no-build` |
| Full suite command | `dotnet test tests/NasFanController.Tests/NasFanController.Tests.csproj` |
| Coverage command | `dotnet test tests/NasFanController.Tests/NasFanController.Tests.csproj --collect:"XPlat Code Coverage"` |

### Phase Requirements → Test Map
| Req ID | Behavior | Test Type | File | Status |
|--------|----------|-----------|------|--------|
| TEST-01 | Packages at target versions | package | NasFanController.Tests.csproj edit | Needs update |
| TEST-02 | SSH retry loop: transient/auth/cancel | unit | SshConnectionManagerTests.cs | ALREADY EXISTS (3 tests) |
| TEST-03 | Reconnect guard idempotency | unit | SshConnectionManagerTests.cs | ALREADY EXISTS (1 test) |
| TEST-04 | MonitoringService skip/resume | unit | MonitoringServiceTests.cs | ALREADY EXISTS (4 tests) |
| TEST-05 | FanControlService reject/resume | unit | FanControlServiceTests.cs | Needs 2 new tests |
| TEST-06 | SafetyLifecycleService shutdown | unit | SafetyLifecycleServiceTests.cs | LARGELY EXISTS (needs StopAsync test) |
| TEST-07 | Dashboard state transitions bUnit | bUnit | ReconnectBannerTests.cs + DashboardLayoutTests.cs | ALREADY EXISTS (11 tests) |
| TEST-08 | Near 100% coverage | coverage | Multiple files | Needs gap closure + TestContext rename |

### Wave 0 Gaps
- None — existing test infrastructure covers all phase requirements. No new test files need to be created.

---

## Assumptions Log

| # | Claim | Section | Risk if Wrong |
|---|-------|---------|---------------|
| A1 | bUnit 2.5.3 → 2.7.2 has no breaking changes beyond TestContext→BunitContext rename | Standard Stack | If other APIs changed, additional test fixes needed |
| A2 | `SysfsReader`, `Program.cs`, `Error.cshtml` should be excluded from coverage target as untestable infrastructure | Coverage Gap Analysis | If excluded, effective testable coverage is ~85%+; if included, 100% is unachievable |
| A3 | `MonitoringService.ExecuteAsync` (background loop) is correctly excluded from coverage target | Common Pitfalls | If included, requires integration-level hosting setup |

---

## Open Questions (RESOLVED)

1. **Coverage exclusion configuration**
   - What we know: coverlet supports ExcludeByFile and ExcludeByAttribute directives
   - What's unclear: The project has not previously configured coverage exclusions; TEST-08 says "near 100%" without specifying excluded files
   - Recommendation: In the plan, define "near 100%" as >95% line coverage on testable files (excluding `SysfsReader`, `Program.cs`, `Error.cshtml`). Document this definition explicitly in the plan.
   - RESOLVED: Plan 08-02 defines "near 100%" as >85% on testable files with SysfsReader, Program.cs, Error.cshtml excluded

2. **FanControlService `SetPwmAsync` line 83 coverage gap**
   - What we know: `SetPwmAsync` is at 83% — the try/catch around `ReadAsync` for current PWM logging swallows exceptions silently
   - What's unclear: Whether testing the catch-swallow branch adds meaningful value vs. just being coverage theater
   - Recommendation: Add one test: `_sysfs.ReadAsync` throws `IOException` → `SetPwmAsync` still completes (demonstrates catch swallows correctly, adds coverage)
   - RESOLVED: Plan 08-02 Task 1 includes SetPwmAsync_WhenReadAsyncThrowsIOException_StillWritesAndReturns test

---

## Sources

### Primary (HIGH confidence)
- [VERIFIED: nuget.org] — `dotnet package search` confirmed all four target package versions exist: bunit 2.7.2, coverlet.collector 8.0.1, Microsoft.NET.Test.Sdk 18.4.0, xunit.runner.visualstudio 3.1.5
- [VERIFIED: codebase grep/read] — 142 tests passing, 68.4% line coverage, coverage gaps identified from cobertura.xml
- [VERIFIED: codebase read] — FanControlService has no ISshConnectionManager dependency; disconnect rejection lives in SshSysfsReader

### Secondary (MEDIUM confidence)
- [CITED: https://bunit.dev/api/Bunit.BunitContext.html] — BunitContext replaces TestContext in bUnit 2.6+; API surface identical
- [CITED: https://github.com/bUnit-dev/bUnit/blob/main/CHANGELOG.md] — bUnit 2.5.3 → 2.7.2 has no breaking changes beyond TestContext deprecation

### Tertiary (LOW confidence)
- None

---

## Metadata

**Confidence breakdown:**
- Standard stack: HIGH — all versions verified on nuget.org
- Architecture: HIGH — derived from direct codebase read
- Pitfalls: HIGH — derived from compiler warnings already present and source code analysis
- Coverage gaps: HIGH — derived from coverlet cobertura.xml output

**Research date:** 2026-04-12
**Valid until:** 2026-06-12 (stable ecosystem — package versions unlikely to change)
