---
phase: 5
slug: ssh-resilience-core
status: draft
nyquist_compliant: false
wave_0_complete: false
created: 2026-04-12
---

# Phase 5 — Validation Strategy

> Per-phase validation contract for feedback sampling during execution.

---

## Test Infrastructure

| Property | Value |
|----------|-------|
| **Framework** | xUnit 2.9.3 + NSubstitute 5.3.0 |
| **Config file** | tests/NasFanController.Tests/NasFanController.Tests.csproj |
| **Quick run command** | `dotnet test --no-build --filter "Category=Phase5"` |
| **Full suite command** | `dotnet test` |
| **Estimated runtime** | ~10 seconds |

---

## Sampling Rate

- **After every task commit:** Run `dotnet test --no-build`
- **After every plan wave:** Run `dotnet test`
- **Before `/gsd-verify-work`:** Full suite must be green
- **Max feedback latency:** 15 seconds

---

## Per-Task Verification Map

| Task ID | Plan | Wave | Requirement | Test Type | Automated Command | Status |
|---------|------|------|-------------|-----------|-------------------|--------|
| 05-01-01 | 01 | 1 | RES-01 | unit | `dotnet test --filter "BeginRetryLoop"` | ⬜ pending |
| 05-01-02 | 01 | 1 | RES-02 | unit | `dotnet test --filter "AuthFailure"` | ⬜ pending |
| 05-01-03 | 01 | 1 | RES-06 | unit | `dotnet test --filter "ClearError"` | ⬜ pending |

*Status: ⬜ pending · ✅ green · ❌ red · ⚠️ flaky*

---

## Wave 0 Requirements

- [ ] Existing tests pass: `dotnet test` exits 0
- [ ] FakeSshClientAdapter supports simulating auth failure and transient failure
