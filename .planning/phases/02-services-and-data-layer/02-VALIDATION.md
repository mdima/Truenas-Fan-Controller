---
phase: 2
slug: services-and-data-layer
status: draft
nyquist_compliant: false
wave_0_complete: false
created: 2026-03-04
---

# Phase 2 — Validation Strategy

> Per-phase validation contract for feedback sampling during execution.

---

## Test Infrastructure

| Property | Value |
|----------|-------|
| **Framework** | xUnit + NSubstitute |
| **Config file** | none — Plan 01 Task 1 creates test project |
| **Quick run command** | `dotnet test tests/NasFanController.Tests/` |
| **Full suite command** | `dotnet test` |
| **Estimated runtime** | ~5 seconds |

---

## Sampling Rate

- **After every task commit:** Run `dotnet test tests/NasFanController.Tests/`
- **After every plan wave:** Run `dotnet test`
- **Before `/gsd:verify-work`:** Full suite must be green
- **Max feedback latency:** 5 seconds

---

## Per-Task Verification Map

| Task ID | Plan | Wave | Requirement | Test Type | Automated Command | Status |
|---------|------|------|-------------|-----------|-------------------|--------|
| 02-01-T1 | 01 | 1 | DATA-01 | build | `dotnet build tests/NasFanController.Tests/` | pending |
| 02-01-T2 | 01 | 1 | DATA-01 | unit | `dotnet test tests/NasFanController.Tests/ --filter "CircularBuffer"` | pending |
| 02-02-T1 | 02 | 2 | FAN-01, FAN-02, FAN-04 | unit | `dotnet test tests/NasFanController.Tests/ --filter "FanControl"` | pending |
| 02-02-T2 | 02 | 2 | SAFE-01, SAFE-02, SAFE-04 | unit | `dotnet test tests/NasFanController.Tests/ --filter "SafetyLifecycle"` | pending |
| 02-03-T1 | 03 | 3 | DATA-02 | unit | `dotnet test tests/NasFanController.Tests/ --filter "MonitoringService"` | pending |
| 02-03-T2 | 03 | 3 | DATA-02 | build | `dotnet build src/NasFanController/` | pending |

*Status: pending / green / red / flaky*

---

## Wave 0 Requirements

- [ ] Test project `tests/NasFanController.Tests/` — xUnit test project targeting net10.0 (created by Plan 01 Task 1)
- [ ] `NasFanController.Tests.csproj` — references main project, xUnit, NSubstitute
- [ ] InternalsVisibleTo for testing internal methods

*If none: "Existing infrastructure covers all phase requirements."*

---

## Manual-Only Verifications

| Behavior | Requirement | Why Manual | Test Instructions |
|----------|-------------|------------|-------------------|
| Fan mode switches to manual on startup | SAFE-01 | Requires live sysfs | Start container on NAS, verify `cat pwm1_enable` shows `1` |
| Fan mode restores to auto on shutdown | SAFE-02 | Requires live sysfs + SIGTERM | Run `docker stop`, verify `cat pwm1_enable` shows `2` |
| Monitoring reads real hardware values | DATA-01 | Requires live hwmon | Start container, check logs for non-zero temp/RPM readings |

*Automated unit tests verify the service logic with mocked ISysfsReader. Manual tests verify end-to-end on real hardware.*

---

## Validation Sign-Off

- [ ] All tasks have `<automated>` verify or Wave 0 dependencies
- [ ] Sampling continuity: no 3 consecutive tasks without automated verify
- [ ] Wave 0 covers all MISSING references
- [ ] No watch-mode flags
- [ ] Feedback latency < 5s
- [ ] `nyquist_compliant: true` set in frontmatter

**Approval:** pending
