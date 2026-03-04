---
phase: 04
slug: docker-deployment
status: draft
nyquist_compliant: false
wave_0_complete: false
created: 2026-03-04
---

# Phase 04 — Validation Strategy

> Per-phase validation contract for feedback sampling during execution.

---

## Test Infrastructure

| Property | Value |
|----------|-------|
| **Framework** | xunit 2.9.3 + NSubstitute 5.3.0 |
| **Config file** | none (uses default dotnet test discovery) |
| **Quick run command** | `dotnet test tests/NasFanController.Tests/ --no-build -x` |
| **Full suite command** | `dotnet test tests/NasFanController.Tests/ -x` |
| **Estimated runtime** | ~5 seconds |

---

## Sampling Rate

- **After every task commit:** Run `dotnet test tests/NasFanController.Tests/ --no-build -x`
- **After every plan wave:** Run `dotnet test tests/NasFanController.Tests/ -x`
- **Before `/gsd:verify-work`:** Full suite must be green + manual Docker smoke test
- **Max feedback latency:** 10 seconds

---

## Per-Task Verification Map

| Task ID | Plan | Wave | Requirement | Test Type | Automated Command | File Exists | Status |
|---------|------|------|-------------|-----------|-------------------|-------------|--------|
| 04-01-01 | 01 | 1 | DEP-01 | regression | `dotnet test tests/NasFanController.Tests/ --no-build -x` | ✅ | ⬜ pending |
| 04-01-02 | 01 | 1 | DEP-01 | regression | `dotnet test tests/NasFanController.Tests/ --no-build -x` | ✅ | ⬜ pending |
| 04-02-01 | 02 | 1 | DEP-02, DEP-03 | manual smoke | `docker compose build && docker compose up -d` | N/A | ⬜ pending |
| 04-02-02 | 02 | 1 | DEP-02 | manual smoke | `docker compose run --rm nasfancontroller --detect` | N/A | ⬜ pending |
| 04-02-03 | 02 | 1 | DEP-04 | manual review | n/a | ❌ W0 | ⬜ pending |

*Status: ⬜ pending · ✅ green · ❌ red · ⚠️ flaky*

---

## Wave 0 Requirements

- [ ] `README.md` — deployment guide covering all DEP-04 steps
- [ ] `.env.example` — verify/update all vars documented with descriptions

*Existing test infrastructure (119 tests from Phases 1-3) covers all unit-testable behavior. Phase 4 requirements are infrastructure/documentation — verified by Docker smoke tests and manual review.*

---

## Manual-Only Verifications

| Behavior | Requirement | Why Manual | Test Instructions |
|----------|-------------|------------|-------------------|
| Container starts and dashboard accessible at :8080 | DEP-01, DEP-03 | Docker infrastructure — requires running container | `docker compose up -d && curl http://localhost:8080` |
| SSH key mount and TrueNAS connectivity | DEP-02 | Requires real SSH key and TrueNAS host | `docker compose run --rm nasfancontroller --detect` |
| Graceful shutdown restores fan auto mode | DEP-03 | Requires live SSH connection to TrueNAS | `docker compose down` — check TrueNAS pwm1_enable=2 |
| README completeness | DEP-04 | Documentation review | Read README.md; verify all steps: SSH setup, detect, .env, build, deploy |

---

## Validation Sign-Off

- [ ] All tasks have `<automated>` verify or Wave 0 dependencies
- [ ] Sampling continuity: no 3 consecutive tasks without automated verify
- [ ] Wave 0 covers all MISSING references
- [ ] No watch-mode flags
- [ ] Feedback latency < 10s
- [ ] `nyquist_compliant: true` set in frontmatter

**Approval:** pending
