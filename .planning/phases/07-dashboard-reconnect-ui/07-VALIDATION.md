---
phase: 7
slug: dashboard-reconnect-ui
status: draft
nyquist_compliant: false
wave_0_complete: false
created: 2026-04-12
---

# Phase 7 — Validation Strategy

> Per-phase validation contract for feedback sampling during execution.

---

## Test Infrastructure

| Property | Value |
|----------|-------|
| **Framework** | xunit 2.9.3 + bUnit 2.0.33 + NSubstitute 5.3.0 |
| **Config file** | tests/NasFanController.Tests/NasFanController.Tests.csproj |
| **Quick run command** | `dotnet test tests/NasFanController.Tests --filter "Category!=Integration" --no-build` |
| **Full suite command** | `dotnet test tests/NasFanController.Tests` |
| **Estimated runtime** | ~10 seconds |

---

## Sampling Rate

- **After every task commit:** Run `dotnet test tests/NasFanController.Tests --filter "Category!=Integration" --no-build`
- **After every plan wave:** Run `dotnet test tests/NasFanController.Tests`
- **Before `/gsd-verify-work`:** Full suite must be green
- **Max feedback latency:** 15 seconds

---

## Per-Task Verification Map

| Task ID | Plan | Wave | Requirement | Threat Ref | Secure Behavior | Test Type | Automated Command | File Exists | Status |
|---------|------|------|-------------|------------|-----------------|-----------|-------------------|-------------|--------|
| 07-01-01 | 01 | 1 | RES-03 | — | N/A | unit | `dotnet test --filter "ReconnectBanner"` | ❌ W0 | ⬜ pending |
| 07-01-02 | 01 | 1 | RES-03 | — | N/A | manual | Browser visual inspection | N/A | ⬜ pending |

*Status: ⬜ pending · ✅ green · ❌ red · ⚠️ flaky*

---

## Wave 0 Requirements

- [ ] bUnit test file for reconnect banner state transitions (deferred to Phase 8 per ROADMAP — coordinate with planner)

*Existing infrastructure covers most phase requirements. Phase 8 will add comprehensive bUnit tests.*

---

## Manual-Only Verifications

| Behavior | Requirement | Why Manual | Test Instructions |
|----------|-------------|------------|-------------------|
| Banner slide-down animation | RES-03 | CSS animation cannot be verified in bUnit | Load dashboard, disconnect SSH, verify banner slides down with amber color |
| Banner fade-out after reconnect | RES-03 | CSS transition timing | Reconnect SSH, verify "Connected" flash appears for ~2.5s then fades |
| Header dot pulse animation | RES-03 | CSS keyframe animation | Disconnect SSH, verify header dot turns amber and pulses |

---

## Validation Sign-Off

- [ ] All tasks have `<automated>` verify or Wave 0 dependencies
- [ ] Sampling continuity: no 3 consecutive tasks without automated verify
- [ ] Wave 0 covers all MISSING references
- [ ] No watch-mode flags
- [ ] Feedback latency < 15s
- [ ] `nyquist_compliant: true` set in frontmatter

**Approval:** pending
