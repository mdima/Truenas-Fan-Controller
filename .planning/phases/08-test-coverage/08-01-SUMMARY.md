---
phase: 08-test-coverage
plan: 01
subsystem: test-infrastructure
tags: [packages, bunit, migration, test-infrastructure]
completed: "2026-04-12"
duration_minutes: 3

dependency_graph:
  requires: []
  provides: [updated-test-packages, bunit-context-migration]
  affects: [tests/NasFanController.Tests]

tech_stack:
  added: []
  patterns: [BunitContext base class instead of deprecated TestContext]

key_files:
  created: []
  modified:
    - tests/NasFanController.Tests/NasFanController.Tests.csproj
    - tests/NasFanController.Tests/Components/DashboardLayoutTests.cs
    - tests/NasFanController.Tests/Components/FanModeTests.cs
    - tests/NasFanController.Tests/Components/ReconnectBannerTests.cs
    - tests/NasFanController.Tests/Components/SparklineTests.cs
    - tests/NasFanController.Tests/Components/StatsUpdateTests.cs
    - tests/NasFanController.Tests/Components/WarningBannerTests.cs

decisions:
  - "Used dotnet add package CLI to update all four packages to exact target versions"
  - "Single-line base class replacement per file: TestContext -> BunitContext with no import changes needed (both in Bunit namespace)"

metrics:
  tasks_completed: 2
  tasks_total: 2
  files_modified: 7
  tests_passed: 140
  tests_failed: 0

requirements:
  - TEST-01
  - TEST-02
  - TEST-03
  - TEST-04
  - TEST-07
---

# Phase 08 Plan 01: Package Upgrade and BunitContext Migration Summary

**One-liner:** Upgraded four test packages to target versions and migrated all six bUnit test classes from deprecated TestContext to BunitContext, with all 140 tests green.

## Tasks Completed

| Task | Name | Commit | Files |
|------|------|--------|-------|
| 1 | Update test packages to target versions | 365c9b0 | NasFanController.Tests.csproj |
| 2 | Migrate TestContext to BunitContext in all six bUnit test files | 9100236 | 6 Component test files |

## What Was Built

### Task 1: Package Upgrade

Updated `tests/NasFanController.Tests/NasFanController.Tests.csproj` with four package version bumps:

| Package | Before | After |
|---------|--------|-------|
| bunit | 2.5.3 | 2.7.2 |
| coverlet.collector | 6.0.4 | 8.0.1 |
| Microsoft.NET.Test.Sdk | 17.14.1 | 18.4.0 |
| xunit.runner.visualstudio | 3.1.4 | 3.1.5 |

Packages `xunit` (2.9.3) and `NSubstitute` (5.3.0) were intentionally left unchanged.

### Task 2: BunitContext Migration

Replaced `TestContext` base class with `BunitContext` in all six bUnit component test files. The change in each file was a single-line class declaration update. No import changes were required — `BunitContext` is in the same `Bunit` namespace as `TestContext`.

Files migrated:
- `DashboardLayoutTests.cs`
- `FanModeTests.cs`
- `ReconnectBannerTests.cs`
- `SparklineTests.cs`
- `StatsUpdateTests.cs`
- `WarningBannerTests.cs`

## Verification Results

- `dotnet test`: 140 passed, 0 failed
- `grep ": TestContext"` in Components/: 0 matches (clean)
- No CS0618 deprecation warnings for TestContext in build output
- One pre-existing unrelated CS0414 warning in Index.razor (`_isApplying` field) — out of scope, not introduced by this plan

### Key Tests Verified (TEST-02/03/04/07 coverage)

- `BeginRetryLoopAsync_RetriesOnTransientFailure_ThenSucceeds` — PASSED
- `BeginRetryLoopAsync_StopsOnAuthFailure_DoesNotRetry` — PASSED
- `BeginRetryLoopAsync_CancellationToken_ExitsLoop` — PASSED
- `BeginRetryLoopAsync_SecondConcurrentCall_IsNoOp` — PASSED
- `SampleAsync_WhenDisconnected_SkipsBufferAndLogsDebug` — PASSED
- `SampleAsync_AfterReconnect_ResumesNormally` — PASSED
- `ReconnectBanner_Retrying_WhenDisconnectedTransient` — PASSED
- `ReconnectBanner_Connected_WhenReconnectedAfterDisconnect` — PASSED

## Deviations from Plan

### Setup: Source files required restore from base commit

The worktree soft-reset to commit `f8dbbd2` left the working tree with only the files present at the old HEAD (`0d9657a`), which predated phases 05-07. The source files added in phases 05-07 (ISshConnectionManager.IsAuthFailed, ReconnectBannerTests.cs, etc.) were absent.

**Fix:** Used `git checkout f8dbbd2 -- <files>` to restore all source and test files that were present at the base commit before executing the plan tasks. This was a setup step, not a plan deviation — the files were expected to be present at the base commit and they were, just needed restoring after the working tree was inadvertently cleaned.

## Known Stubs

None — all test files exercise real application code, no stubs or placeholder data.

## Threat Flags

None — no new network endpoints, auth paths, file access patterns, or schema changes introduced.

## Self-Check: PASSED

- `365c9b0` exists in git log: confirmed
- `9100236` exists in git log: confirmed
- `tests/NasFanController.Tests/NasFanController.Tests.csproj` modified: confirmed (bunit 2.7.2, coverlet 8.0.1, Sdk 18.4.0, runner 3.1.5)
- All 6 bUnit files contain `: BunitContext`: confirmed
- 140 tests pass: confirmed
