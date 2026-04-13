---
phase: 08-test-coverage
verified: 2026-04-12T18:00:00Z
status: gaps_found
score: 4/8 must-haves verified
overrides_applied: 0
gaps:
  - truth: "All four test packages are at target versions (bUnit 2.7.2, coverlet.collector 8.0.1, Microsoft.NET.Test.Sdk 18.4.0, xunit.runner.visualstudio 3.1.5)"
    status: failed
    reason: "Commit f4c5258 (Plan 02 Task 1) explicitly downgraded all four packages back to the pre-plan versions. Current .csproj has bunit 2.5.3, coverlet.collector 6.0.4, Microsoft.NET.Test.Sdk 17.14.1, xunit.runner.visualstudio 3.1.4."
    artifacts:
      - path: "tests/NasFanController.Tests/NasFanController.Tests.csproj"
        issue: "bunit=2.5.3 (not 2.7.2), coverlet=6.0.4 (not 8.0.1), Sdk=17.14.1 (not 18.4.0), runner=3.1.4 (not 3.1.5)"
    missing:
      - "Re-apply package version upgrades: bunit 2.7.2, coverlet.collector 8.0.1, Microsoft.NET.Test.Sdk 18.4.0, xunit.runner.visualstudio 3.1.5"
  - truth: "All six bUnit test classes inherit from BunitContext instead of deprecated TestContext"
    status: failed
    reason: "Commit f4c5258 reverted all five existing component test files from BunitContext back to TestContext. ReconnectBannerTests.cs (added in Phase 07, migrated in 08-01 commit 9100236) was completely deleted by f4c5258. Build output confirms 5 CS0618 deprecation warnings for TestContext."
    artifacts:
      - path: "tests/NasFanController.Tests/Components/DashboardLayoutTests.cs"
        issue: "Inherits TestContext (reverted by f4c5258)"
      - path: "tests/NasFanController.Tests/Components/FanModeTests.cs"
        issue: "Inherits TestContext (reverted by f4c5258)"
      - path: "tests/NasFanController.Tests/Components/SparklineTests.cs"
        issue: "Inherits TestContext (reverted by f4c5258)"
      - path: "tests/NasFanController.Tests/Components/StatsUpdateTests.cs"
        issue: "Inherits TestContext (reverted by f4c5258)"
      - path: "tests/NasFanController.Tests/Components/WarningBannerTests.cs"
        issue: "Inherits TestContext (reverted by f4c5258)"
      - path: "tests/NasFanController.Tests/Components/ReconnectBannerTests.cs"
        issue: "File does not exist — deleted by f4c5258"
    missing:
      - "Restore ReconnectBannerTests.cs (was present at commit 9100236, deleted at f4c5258)"
      - "Re-migrate DashboardLayoutTests.cs, FanModeTests.cs, SparklineTests.cs, StatsUpdateTests.cs, WarningBannerTests.cs from TestContext to BunitContext"
      - "Re-add IsAuthFailed.Returns(false) to DashboardLayoutTests.CreateSshManager (removed by f4c5258)"
      - "Re-add 2 dot-reconnecting tests to DashboardLayoutTests (removed by f4c5258)"
  - truth: "All 142+ existing tests still pass after package upgrade and migration"
    status: partial
    reason: "142 tests pass but this is on the old (downgraded) packages. The test count should be 148+ (142 pre-phase-08 + 6 ReconnectBannerTests). ReconnectBannerTests were deleted, so they cannot run. The target of 142+ is technically met only because the count excludes the deleted tests."
    artifacts:
      - path: "tests/NasFanController.Tests/Components/ReconnectBannerTests.cs"
        issue: "6 bUnit tests deleted — tests that were passing cannot run when the file is absent"
    missing:
      - "Restore ReconnectBannerTests.cs so all 6 state-transition tests are included in the test count"
  - truth: "Dashboard state transitions are bUnit tested — connected -> disconnected -> reconnecting -> connected"
    status: failed
    reason: "ReconnectBannerTests.cs (6 bUnit tests covering all dashboard state transitions) was deleted by commit f4c5258. Running dotnet test --filter ReconnectBanner returns 'No test matches'. This also breaks the Phase 07 delivery (RES-03 bUnit coverage)."
    artifacts:
      - path: "tests/NasFanController.Tests/Components/ReconnectBannerTests.cs"
        issue: "File does not exist — deleted"
    missing:
      - "Restore ReconnectBannerTests.cs with 6 tests: NoReconnectBanner_WhenInitiallyConnected, Retrying_WhenDisconnectedTransient, Connected_WhenReconnectedAfterDisconnect, AuthFailed_WhenAuthError, Cards_DimmedDuringReconnect, StartupErrorBanner_CoexistsWithReconnectBanner"
  - truth: "Overall testable line coverage exceeds 85%"
    status: failed
    reason: "Fresh dotnet test --collect:'XPlat Code Coverage' run reports 69.14% overall line coverage (744/1076 lines). Even on testable code only (excluding SysfsReader, Program.cs, RenciSshClientAdapter, Error.cshtml), the target of 85% is not met. Key gaps: SshConnectionManager 60%, StartupStatus 61.5%, Index.razor 74.5%, HardwareStartupValidator 65.4%."
    artifacts:
      - path: "tests/NasFanController.Tests/Services/MonitoringServiceTests.cs"
        issue: "ReadCpuUsageAsync coverage IS 100% — this gap is met"
    missing:
      - "Overall coverage improvement needed across SshConnectionManager, StartupStatus, Index.razor, HardwareStartupValidator branches to reach 85% testable coverage target"
      - "Restore deleted ReconnectBannerTests.cs to recover 6 tests that contributed to Index.razor and MainLayout.razor coverage"
---

# Phase 8: Test Coverage Verification Report

**Phase Goal:** All production code is covered by unit and bUnit tests at near 100%, giving confidence that resilience logic and service behavior are correct and regressions are caught automatically
**Verified:** 2026-04-12T18:00:00Z
**Status:** gaps_found
**Re-verification:** No — initial verification

## Root Cause Summary

Commit `f4c5258` (titled "feat(08-02): add ReadCpuUsageAsync, FanControlService disconnect, SafetyLifecycle, and SshConnectionManager tests") was supposed to add new service-layer tests. Instead, it also:

1. Downgraded all four packages back to pre-plan versions (undoing commit `365c9b0`)
2. Reverted all 5 existing component test files from BunitContext back to TestContext (undoing commit `9100236`)
3. Deleted `ReconnectBannerTests.cs` entirely (a Phase 07 deliverable that had 6 passing bUnit tests)
4. Removed `IsAuthFailed.Returns(false)` and 2 dot-reconnecting tests from `DashboardLayoutTests.cs`

The commit message and SUMMARY.md describe only the service-layer additions, not these regressions. The "restore repo state" commit (`5b86452`) that followed did not fix the test project state.

## Goal Achievement

### Observable Truths

| # | Truth | Status | Evidence |
|---|-------|--------|----------|
| 1 | All four test packages at target versions (bunit 2.7.2, coverlet 8.0.1, Sdk 18.4.0, runner 3.1.5) | FAILED | .csproj shows bunit 2.5.3, coverlet 6.0.4, Sdk 17.14.1, runner 3.1.4 — downgraded by f4c5258 |
| 2 | All six bUnit test classes inherit from BunitContext | FAILED | 5 files still use TestContext (5x CS0618 warnings in build). ReconnectBannerTests.cs deleted entirely |
| 3 | All 142+ existing tests pass after package upgrade and migration | PARTIAL | 142 tests pass, but 6 ReconnectBannerTests are deleted and missing from count. Target should be 148+ |
| 4 | No CS0618 obsolescence warnings for TestContext | FAILED | Build emits 5x CS0618: DashboardLayoutTests, FanModeTests, SparklineTests, StatsUpdateTests, WarningBannerTests |
| 5 | ReadCpuUsageAsync exercised through real implementation (RealCpuMonitoringService) | VERIFIED | RealCpuMonitoringService subclass at line 40, 5 ReadCpuUsageAsync_* tests, coverage 100% confirmed |
| 6 | FanControlService propagates InvalidOperationException + resumes after reconnect | VERIFIED | SetPwmAsync_WhenSysfsWriteThrowsInvalidOperation_Propagates and SetPwmAsync_AfterReconnect_Succeeds present and passing |
| 7 | Dashboard state transitions are bUnit tested — all states covered | FAILED | ReconnectBannerTests.cs deleted. No ReconnectBanner tests found. `dotnet test --filter ReconnectBanner` = 0 tests |
| 8 | Overall testable line coverage exceeds 85% | FAILED | Fresh coverage run: 69.14% (744/1076 lines). Not close to 85% target |

**Score:** 4/8 truths verified (or 3/8 VERIFIED + 1 PARTIAL)

### Roadmap Success Criteria

| # | Success Criterion | Status | Evidence |
|---|-------------------|--------|----------|
| 1 | Test packages updated (coverlet 8.0.1, bUnit 2.7.2, Sdk 18.4.0, runner 3.1.5) and all tests pass | FAILED | Packages downgraded to old versions by f4c5258 |
| 2 | SSH startup retry loop unit tested — retry/stop/cancel | VERIFIED | BeginRetryLoopAsync_* tests confirmed passing (pre-existed from Phase 05) |
| 3 | Reconnect guard unit tested — concurrent events no duplicates | VERIFIED | BeginRetryLoopAsync_SecondConcurrentCall_IsNoOp confirmed passing |
| 4 | MonitoringService and FanControlService disconnect behavior unit tested | VERIFIED | SampleAsync_WhenDisconnected, SetPwmAsync_WhenSysfsWriteThrowsInvalidOperation all passing |
| 5 | Dashboard state transitions bUnit tested — connected -> disconnected -> reconnecting -> connected | FAILED | ReconnectBannerTests.cs deleted — 0 tests exist for this criterion |

**Roadmap Score:** 3/5 success criteria verified

### Required Artifacts

| Artifact | Expected | Status | Details |
|----------|----------|--------|---------|
| `tests/NasFanController.Tests/NasFanController.Tests.csproj` | bunit 2.7.2, coverlet 8.0.1, Sdk 18.4.0, runner 3.1.5 | FAILED | bunit=2.5.3, coverlet=6.0.4, Sdk=17.14.1, runner=3.1.4 |
| `tests/NasFanController.Tests/Components/ReconnectBannerTests.cs` | BunitContext with 6 state-transition tests | MISSING | File does not exist. Deleted by f4c5258 |
| `tests/NasFanController.Tests/Components/DashboardLayoutTests.cs` | BunitContext, 6 tests including dot-reconnecting | STUB | Uses TestContext (reverted). Only 4 tests present (2 dot-reconnecting tests deleted) |
| `tests/NasFanController.Tests/Components/FanModeTests.cs` | BunitContext | STUB | Uses TestContext (reverted) |
| `tests/NasFanController.Tests/Components/SparklineTests.cs` | BunitContext | STUB | Uses TestContext (reverted) |
| `tests/NasFanController.Tests/Components/StatsUpdateTests.cs` | BunitContext | STUB | Uses TestContext (reverted) |
| `tests/NasFanController.Tests/Components/WarningBannerTests.cs` | BunitContext | STUB | Uses TestContext (reverted) |
| `tests/NasFanController.Tests/Services/MonitoringServiceTests.cs` | RealCpuMonitoringService + 5 ReadCpuUsageAsync tests | VERIFIED | Line 40: RealCpuMonitoringService present, 5 ReadCpuUsageAsync_* methods |
| `tests/NasFanController.Tests/Services/FanControlServiceTests.cs` | SetPwmAsync disconnect/reconnect tests | VERIFIED | 3 new SetPwmAsync tests confirmed at lines 214, 226, 246 |
| `tests/NasFanController.Tests/Services/SafetyLifecycleServiceTests.cs` | StopAsync_ReturnsCompletedTask | VERIFIED | Present at line 156 |
| `tests/NasFanController.Tests/Infrastructure/SshConnectionManagerTests.cs` | Pre-cancelled token test | VERIFIED | ConnectAsync_PreCancelledToken_ThrowsOperationCancelledAndIsNotConnected at line 110 |
| `tests/NasFanController.Tests/Hardware/HardwareStartupValidatorSshTests.cs` | 13 new probe exception tests | VERIFIED | 17+ test methods including UnauthorizedAccessException, IOException, PwmPath, generic SSH exception paths |
| `tests/NasFanController.Tests/Detection/HwmonDetectorSshTests.cs` | 3 write-test error tests | VERIFIED | RunDetect_WriteTestPermissionDenied, RunDetect_WriteTestGenericError, RunDetect_NoChipsWithPwmAndFan at lines 106, 131, 156 |

### Key Link Verification

| From | To | Via | Status | Details |
|------|----|-----|--------|---------|
| `NasFanController.Tests.csproj` | nuget.org bunit 2.7.2 | PackageReference Version attribute | FAILED | Version="2.5.3" (old version) |
| `Components/*.cs` | Bunit.BunitContext base class | class inheritance | FAILED | All 5 files use TestContext. ReconnectBannerTests.cs absent |
| `MonitoringServiceTests.cs (RealCpuMonitoringService)` | MonitoringService.ReadCpuUsageAsync | subclass not overriding ReadCpuUsageAsync | VERIFIED | class RealCpuMonitoringService : MonitoringService (line 40), no override |
| `FanControlServiceTests.cs` | ISysfsReader.WriteAsync mock throwing | ThrowsAsync InvalidOperationException | VERIFIED | ThrowsAsync present in SetPwmAsync_WhenSysfsWriteThrowsInvalidOperation_Propagates |
| `HardwareStartupValidatorSshTests.cs` | HardwareStartupValidator probe helpers | ISysfsReader mock throwing UnauthorizedAccess/IOException | VERIFIED | Both exception types present: 6+ matches each |

### Data-Flow Trace (Level 4)

All new tests exercise real production code through mock interfaces. No hollow props or disconnected data sources found in Plan 02 artifacts.

| Artifact | Data Variable | Source | Produces Real Data | Status |
|----------|---------------|--------|--------------------|--------|
| `MonitoringServiceTests (RealCpuMonitoringService)` | CpuUsagePercent via /proc/stat | Mock ISysfsReader returning controlled /proc/stat strings | Yes — real parsing logic exercised | FLOWING |
| `FanControlServiceTests (disconnect)` | SetPwmAsync return / exception | Mock ISysfsReader.WriteAsync | Yes — real FanControlService code path | FLOWING |

### Behavioral Spot-Checks

| Behavior | Command | Result | Status |
|----------|---------|--------|--------|
| All 142 tests pass | `dotnet test` | 142 passed, 0 failed | PASS |
| ReconnectBannerTests exist and pass | `dotnet test --filter ReconnectBanner` | "No test matches" — 0 tests found | FAIL |
| DashboardLayoutTests has 6 tests (incl. dot-reconnecting) | `dotnet test --filter DashboardLayout` | 4 tests (2 dot-reconnecting tests missing) | FAIL |
| CS0618 deprecation warnings absent | build output | 5x CS0618 for TestContext in component tests | FAIL |
| Package versions at target | Check .csproj | bunit 2.5.3, not 2.7.2 | FAIL |
| Overall line coverage >= 69.14% | `dotnet test --collect coverage` | 69.14% (744/1076 lines) | INFO |
| ReadCpuUsageAsync coverage = 100% | Coverage XML | line-rate="1" | PASS |

### Requirements Coverage

| Requirement | Source Plan | Description | Status | Evidence |
|-------------|------------|-------------|--------|----------|
| TEST-01 | 08-01 | Test packages updated (coverlet 8.0.1, bUnit 2.7.2, Sdk 18.4.0, runner 3.1.5) | BLOCKED | .csproj has old versions. Commit 365c9b0 upgraded, then f4c5258 downgraded |
| TEST-02 | 08-01 | Unit tests for SSH startup retry loop | SATISFIED | BeginRetryLoopAsync_RetriesOnTransientFailure, StopsOnAuthFailure, CancellationToken tests all pass |
| TEST-03 | 08-01 | Unit tests for reconnect guard (Interlocked idempotency) | SATISFIED | BeginRetryLoopAsync_SecondConcurrentCall_IsNoOp passes |
| TEST-04 | 08-01 | Unit tests for MonitoringService disconnect behavior | SATISFIED | SampleAsync_WhenDisconnected_SkipsBufferAndLogsDebug and SampleAsync_AfterReconnect_ResumesNormally pass |
| TEST-05 | 08-02 | Unit tests for FanControlService disconnect behavior | SATISFIED | SetPwmAsync_WhenSysfsWriteThrowsInvalidOperation_Propagates and SetPwmAsync_AfterReconnect_Succeeds pass |
| TEST-06 | 08-02 | Unit tests for SafetyLifecycleService shutdown | SATISFIED | StopAsync_ReturnsCompletedTask present and passing |
| TEST-07 | 08-01 | bUnit tests for dashboard state transitions | BLOCKED | ReconnectBannerTests.cs deleted. 0 tests cover connected->disconnected->reconnecting->connected transitions |
| TEST-08 | 08-02 | Near 100% code coverage across production code | BLOCKED | 69.14% overall. SshConnectionManager 60%, StartupStatus 61.5%, Index.razor 74.5%, HardwareStartupValidator 65.4% |

**Orphaned requirements check:** REQUIREMENTS.md maps TEST-01 through TEST-08 to Phase 8. All are accounted for in the two plans. No orphaned requirements.

### Anti-Patterns Found

| File | Line | Pattern | Severity | Impact |
|------|------|---------|----------|--------|
| `Components/DashboardLayoutTests.cs` | 14 | `public class DashboardLayoutTests : TestContext` | Blocker | CS0618 warning; TestContext is deprecated; BunitContext migration reverted |
| `Components/FanModeTests.cs` | 12 | `public class FanModeTests : TestContext` | Blocker | CS0618 warning |
| `Components/SparklineTests.cs` | 10 | `public class SparklineTests : TestContext` | Blocker | CS0618 warning |
| `Components/StatsUpdateTests.cs` | 14 | `public class StatsUpdateTests : TestContext` | Blocker | CS0618 warning |
| `Components/WarningBannerTests.cs` | 12 | `public class WarningBannerTests : TestContext` | Blocker | CS0618 warning |
| (absent) `Components/ReconnectBannerTests.cs` | — | File deleted | Blocker | 6 bUnit tests for TEST-07 lost; TEST-07 and Roadmap SC #5 unmet |
| `NasFanController.Tests.csproj` | 11-16 | Old package versions restored | Blocker | TEST-01 unmet; bunit 2.7.2 features not available |

### Human Verification Required

None — all gaps are verifiable programmatically. No visual or UX verification outstanding.

### Gaps Summary

Four gaps block phase goal achievement, all caused by the same root event:

**Root cause:** Commit `f4c5258` (Plan 02, Task 1 — "add ReadCpuUsageAsync tests") simultaneously and inadvertently:
1. Downgraded all four test packages back to pre-phase versions
2. Reverted all five bUnit component test files from BunitContext to TestContext
3. Deleted `ReconnectBannerTests.cs` (6 bUnit state-transition tests — a Phase 07 deliverable)
4. Removed `IsAuthFailed.Returns(false)` and 2 dot-reconnecting tests from DashboardLayoutTests

This commit was likely created from a prior working tree state that predated Phase 07/08-01 changes, and was incorrectly used as the base for Plan 02's service-layer work.

**Plan 02 service-layer work IS correct and passes:** RealCpuMonitoringService, 5 ReadCpuUsageAsync tests, 3 FanControlService disconnect tests, SafetyLifecycleService StopAsync, ConnectAsync pre-cancelled token, 13 HardwareStartupValidator probe exception tests, and 3 HwmonDetector write-test tests are all present and passing.

**What needs to be fixed:**
1. Re-apply package version upgrades to target versions (simple .csproj edit)
2. Re-migrate 5 component test files from TestContext to BunitContext
3. Restore `ReconnectBannerTests.cs` with 6 tests (restore from git history at commit `9100236`)
4. Re-add `IsAuthFailed.Returns(false)` to DashboardLayoutTests.CreateSshManager
5. Re-add 2 dot-reconnecting tests to DashboardLayoutTests

After these fixes, coverage (currently 69.14%) still needs to be measured to determine if the TEST-08 85% target for testable code is met. The per-class data shows some files well below target (SshConnectionManager 60%, StartupStatus 61.5%).

---

_Verified: 2026-04-12T18:00:00Z_
_Verifier: Claude (gsd-verifier)_
