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
| **Framework** | xUnit + Microsoft.Extensions.DependencyInjection testing |
| **Config file** | none — Wave 0 installs |
| **Quick run command** | `dotnet test --filter "Category=Phase02"` |
| **Full suite command** | `dotnet test` |
| **Estimated runtime** | ~5 seconds |

---

## Sampling Rate

- **After every task commit:** Run `dotnet test --filter "Category=Phase02"`
- **After every plan wave:** Run `dotnet test`
- **Before `/gsd:verify-work`:** Full suite must be green
- **Max feedback latency:** 5 seconds

---

## Per-Task Verification Map

| Task ID | Plan | Wave | Requirement | Test Type | Automated Command | File Exists | Status |
|---------|------|------|-------------|-----------|-------------------|-------------|--------|
| 02-01-01 | 01 | 1 | DATA-01 | unit | `dotnet test --filter "Category=Phase02"` | ❌ W0 | ⬜ pending |
| 02-02-01 | 02 | 1 | DATA-02 | unit | `dotnet test --filter "Category=Phase02"` | ❌ W0 | ⬜ pending |
| 02-03-01 | 03 | 1 | SAFE-01, SAFE-02 | unit | `dotnet test --filter "Category=Phase02"` | ❌ W0 | ⬜ pending |
| 02-03-02 | 03 | 1 | FAN-01, FAN-02, FAN-04 | unit | `dotnet test --filter "Category=Phase02"` | ❌ W0 | ⬜ pending |
| 02-03-03 | 03 | 1 | SAFE-04 | unit | `dotnet test --filter "Category=Phase02"` | ❌ W0 | ⬜ pending |

*Status: ⬜ pending · ✅ green · ❌ red · ⚠️ flaky*

---

## Wave 0 Requirements

- [ ] Test project `tests/NasFanController.Tests/` — xUnit test project targeting net10.0
- [ ] `NasFanController.Tests.csproj` — references main project, xUnit, Moq or NSubstitute
- [ ] Shared fixtures for ISysfsReader mock setup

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
