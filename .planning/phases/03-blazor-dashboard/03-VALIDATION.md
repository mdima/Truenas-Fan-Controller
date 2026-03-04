---
phase: 3
slug: blazor-dashboard
status: draft
nyquist_compliant: true
wave_0_complete: true
created: 2026-03-04
---

# Phase 3 — Validation Strategy

> Per-phase validation contract for feedback sampling during execution.

---

## Test Infrastructure

| Property | Value |
|----------|-------|
| **Framework** | xUnit 2.9.3 + bUnit 2.5.3 |
| **Config file** | none — xunit runner discovery |
| **Quick run command** | `dotnet test tests/NasFanController.Tests/ --filter "Category=Unit" -x` |
| **Full suite command** | `dotnet test tests/NasFanController.Tests/` |
| **Estimated runtime** | ~10 seconds |

---

## Sampling Rate

- **After every task commit:** Run `dotnet test tests/NasFanController.Tests/ --filter "Category=Unit" -x`
- **After every plan wave:** Run `dotnet test tests/NasFanController.Tests/`
- **Before `/gsd:verify-work`:** Full suite must be green
- **Max feedback latency:** 10 seconds

---

## Per-Task Verification Map

| Task ID | Plan | Wave | Requirement | Test Type | Automated Command | File Exists | Status |
|---------|------|------|-------------|-----------|-------------------|-------------|--------|
| 03-01-00 | 01 | 1 | (Wave 0) | infra | `dotnet build tests/NasFanController.Tests/` | W0 creates all | ⬜ pending |
| 03-01-01 | 01 | 1 | UI-04 | unit | `dotnet test --filter "FullyQualifiedName~FanControlService OR FullyQualifiedName~DashboardNotification"` | 03-01-T1 creates | ⬜ pending |
| 03-01-02 | 01 | 1 | UI-01, UI-02, MON-02 | unit (bUnit) | `dotnet test --filter "FullyQualifiedName~DashboardLayoutTests OR FullyQualifiedName~TemperatureColorTests"` | 03-01-T2 fills stubs | ⬜ pending |
| 03-02-01 | 02 | 2 | MON-05, MON-06, MON-07 | unit (bUnit) | `dotnet test --filter "FullyQualifiedName~SparklineTests"` | 03-02-T1 fills stubs | ⬜ pending |
| 03-02-02 | 02 | 2 | MON-01, MON-03, MON-04 | unit (bUnit) | `dotnet test --filter "FullyQualifiedName~StatsUpdateTests"` | 03-02-T2 fills stubs | ⬜ pending |
| 03-03-01 | 03 | 3 | FAN-03, SAFE-03 | unit (bUnit) | `dotnet test --filter "FullyQualifiedName~WarningBannerTests OR FullyQualifiedName~FanModeTests"` | 03-03-T1 fills stubs | ⬜ pending |

*Status: ⬜ pending · ✅ green · ❌ red · ⚠️ flaky*

---

## Wave 0 Requirements

- [x] `dotnet add tests/NasFanController.Tests/NasFanController.Tests.csproj package bunit --version 2.5.3` — install bUnit (Plan 03-01, Task 0)
- [x] `tests/NasFanController.Tests/Components/DashboardLayoutTests.cs` — stubs for UI-01, UI-02, UI-03 (Plan 03-01, Task 0)
- [x] `tests/NasFanController.Tests/Components/TemperatureColorTests.cs` — stubs for MON-02 (Plan 03-01, Task 0)
- [x] `tests/NasFanController.Tests/Services/DashboardNotificationServiceTests.cs` — stubs for UI-04 (Plan 03-01, Task 1 creates directly)
- [x] `tests/NasFanController.Tests/Components/StatsUpdateTests.cs` — stubs for MON-01, MON-03, MON-04 (Plan 03-01, Task 0)
- [x] `tests/NasFanController.Tests/Components/WarningBannerTests.cs` — stubs for FAN-03 (Plan 03-01, Task 0)
- [x] `tests/NasFanController.Tests/Components/FanModeTests.cs` — stubs for SAFE-03 (Plan 03-01, Task 0)
- [x] `tests/NasFanController.Tests/Components/SparklineTests.cs` — stubs for MON-05, MON-06, MON-07 (Plan 03-01, Task 0)

---

## Nyquist Sampling Continuity

No 3 consecutive tasks share only `dotnet build` as verify:

| Sequence | Task | Verify Command | Has Behavioral Test |
|----------|------|----------------|---------------------|
| 1 | 03-01-T0 | `dotnet build tests/` | N/A (infra) |
| 2 | 03-01-T1 | `dotnet test --filter DashboardNotification OR FanControlService` | YES |
| 3 | 03-01-T2 | `dotnet test --filter DashboardLayoutTests OR TemperatureColorTests` | YES |
| 4 | 03-02-T1 | `dotnet test --filter SparklineTests` | YES |
| 5 | 03-02-T2 | `dotnet test --filter StatsUpdateTests` | YES |
| 6 | 03-03-T1 | `dotnet test --filter WarningBannerTests OR FanModeTests` | YES |
| 7 | 03-03-T2 | checkpoint:human-verify | N/A (manual) |

Continuity check: PASS — no consecutive tasks without behavioral automated tests.

---

## Manual-Only Verifications

| Behavior | Requirement | Why Manual | Test Instructions |
|----------|-------------|------------|-------------------|
| Real-time sparkline scrolling | MON-05/06/07 | Visual SVG rendering in browser | Open dashboard, observe sparklines scrolling for 30s |
| Mobile responsive layout | UI-02 | Browser viewport testing | Open dashboard at 375px width, verify single-column stacking |
| Dark theme visual appearance | UI-01 | Subjective visual verification | Compare with TrueNAS SCALE screenshot |
| Slider drag feel and debounce timing | FAN-03 | User interaction timing | Drag slider, verify 500ms delay before apply |

---

## Validation Sign-Off

- [x] All tasks have `<automated>` verify or Wave 0 dependencies
- [x] Sampling continuity: no 3 consecutive tasks without automated verify
- [x] Wave 0 covers all MISSING references
- [x] No watch-mode flags
- [x] Feedback latency < 10s
- [x] `nyquist_compliant: true` set in frontmatter

**Approval:** approved
