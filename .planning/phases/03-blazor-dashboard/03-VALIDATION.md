---
phase: 3
slug: blazor-dashboard
status: draft
nyquist_compliant: false
wave_0_complete: false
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
| 03-01-01 | 01 | 1 | UI-01, UI-02, UI-03 | unit (bUnit) | `dotnet test --filter "FullyQualifiedName~DashboardLayoutTests"` | ❌ W0 | ⬜ pending |
| 03-01-02 | 01 | 1 | MON-02 | unit (bUnit) | `dotnet test --filter "FullyQualifiedName~TemperatureColorTests"` | ❌ W0 | ⬜ pending |
| 03-02-01 | 02 | 1 | UI-04 | unit | `dotnet test --filter "FullyQualifiedName~DashboardNotificationServiceTests"` | ❌ W0 | ⬜ pending |
| 03-02-02 | 02 | 1 | MON-01, MON-03, MON-04 | unit (bUnit) | `dotnet test --filter "FullyQualifiedName~StatsUpdateTests"` | ❌ W0 | ⬜ pending |
| 03-03-01 | 03 | 2 | FAN-03 | unit (bUnit) | `dotnet test --filter "FullyQualifiedName~WarningBannerTests"` | ❌ W0 | ⬜ pending |
| 03-03-02 | 03 | 2 | SAFE-03 | unit (bUnit) | `dotnet test --filter "FullyQualifiedName~FanModeTests"` | ❌ W0 | ⬜ pending |
| 03-04-01 | 04 | 2 | MON-05, MON-06, MON-07 | unit (bUnit) | `dotnet test --filter "FullyQualifiedName~SparklineTests"` | ❌ W0 | ⬜ pending |

*Status: ⬜ pending · ✅ green · ❌ red · ⚠️ flaky*

---

## Wave 0 Requirements

- [ ] `dotnet add tests/NasFanController.Tests/NasFanController.Tests.csproj package bunit --version 2.5.3` — install bUnit
- [ ] `tests/NasFanController.Tests/Components/DashboardLayoutTests.cs` — stubs for UI-01, UI-02, UI-03
- [ ] `tests/NasFanController.Tests/Components/TemperatureColorTests.cs` — stubs for MON-02
- [ ] `tests/NasFanController.Tests/Services/DashboardNotificationServiceTests.cs` — stubs for UI-04, event raise/subscribe
- [ ] `tests/NasFanController.Tests/Components/StatsUpdateTests.cs` — stubs for MON-01, MON-03, MON-04
- [ ] `tests/NasFanController.Tests/Components/WarningBannerTests.cs` — stubs for FAN-03
- [ ] `tests/NasFanController.Tests/Components/FanModeTests.cs` — stubs for SAFE-03
- [ ] `tests/NasFanController.Tests/Components/SparklineTests.cs` — stubs for MON-05, MON-06, MON-07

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

- [ ] All tasks have `<automated>` verify or Wave 0 dependencies
- [ ] Sampling continuity: no 3 consecutive tasks without automated verify
- [ ] Wave 0 covers all MISSING references
- [ ] No watch-mode flags
- [ ] Feedback latency < 10s
- [ ] `nyquist_compliant: true` set in frontmatter

**Approval:** pending
