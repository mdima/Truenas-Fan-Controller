# Requirements: Truenas-Fan-Control — Milestone v1.2

**Defined:** 2026-07-04
**Milestone:** v1.2 Startup Reliability & Coverage
**Core Value:** Fan speed can be reliably read and manually controlled from a web browser, preventing overheating while keeping noise manageable.

## v1.2 Requirements

Requirements for this milestone. Each maps to exactly one roadmap phase.

### Startup Reliability (STARTUP)

- [ ] **STARTUP-01**: The app switches the fan to manual mode (`pwm_enable=1`) and confirms it *before* the startup PWM write-access probe, so the probe write is not rejected with `EBUSY` while the fan is in automatic mode
- [ ] **STARTUP-02**: A hardware probe failure at startup (including an SSH command failure surfaced as `InvalidOperationException`) is non-fatal — it is caught, recorded to `StartupStatus`, and shown in the dashboard while the container keeps running, instead of crashing the host into a Docker restart loop
- [ ] **STARTUP-03**: When a PWM write is rejected for the automatic-mode / `EBUSY` reason, the dashboard/log shows an actionable message explaining the cause and remedy (configure/verify `Hardware__PwmEnablePath`, re-run `--detect`)

### Power-Cycle Resilience (RES — continues from v1.1 RES-06)

- [ ] **RES-07**: When SSH reconnects after the TrueNAS host is powered off and back on, the app automatically re-asserts manual mode and re-validates the configured hwmon paths — manual fan control resumes without a container restart
- [ ] **RES-08**: The app detects a half-open SSH connection via an explicit per-command timeout instead of blocking indefinitely on the shared command lock
- [ ] **RES-09**: Repeated hardware/monitoring failures after a reconnect are surfaced as a distinct dashboard state rather than being silently swallowed

### Test Coverage (TEST — continues from v1.1 TEST-08)

- [ ] **TEST-09**: The coverage-tooling path is reconciled (xUnit version + coverlet flavor) and a coverage threshold gate is wired into `dotnet test`; aggregate line coverage is ≥85%
- [ ] **TEST-10**: Retry-loop and reconnect-idempotency tests are restored (closes v1.1 gaps TEST-02/TEST-03), backed by a `FakeSshClientAdapter.EnqueueConnectBehavior(...)` helper that makes multi-attempt connect sequences testable
- [ ] **TEST-11**: `ComputeBackoffDelays` is reconciled with production (wired into the retry loop if backoff is intended, otherwise removed/relabeled) and its test is replaced with one that asserts the retry loop's actual timing behavior
- [ ] **TEST-12**: The four highest-risk files (`HardwareStartupValidator`, `SafetyLifecycleService`, `SshConnectionManager`, `MonitoringService`) each individually clear a high per-file coverage floor, so the aggregate ≥85% is not gamed by well-covered low-risk files

> **Acceptance note (Phase 9):** The regression tests for the headline bug ship *with* the fix, not in the coverage phase — a test that throws `InvalidOperationException` from a mocked `ISysfsReader.WriteAsync` and asserts non-fatal handling, and a test asserting the manual-mode write happens before the PWM probe write.

## Future Requirements

Deferred beyond v1.2. Tracked but not in this roadmap.

### Hardware Detection (HWDET)

- **HWDET-01**: Automatically re-resolve a stale hwmon path by chip name on reconnect (active re-detection/remapping), rather than tolerate-and-report

## Out of Scope

Explicitly excluded from v1.2. Documented to prevent scope creep.

| Feature | Reason |
|---------|--------|
| Active hwmon re-detection/remapping at runtime | Materially larger feature; v1.2 tolerates renumbering by reporting clearly, not auto-repairing (→ HWDET-01, future) |
| Exact restoration of a pre-outage automatic-mode value | Only matters for multi-mode drivers (nct6775); current scope is it87-family which uses `2` for automatic |
| Redesigning retry into true exponential backoff | Only if TEST-11 confirms backoff was intended; otherwise the fixed 60–120s cycle stays as-is per v1.1 RES-01 |
| Mutation testing (Stryker.NET) as a hard CI gate | Useful to spot-check test quality in Phase 11, but not a milestone gate |
| Migrating away from SSH password auth | Homelab trusted-LAN decision unchanged (→ KEY-01, future) |

## Traceability

Which phases cover which requirements. Populated during roadmap creation.

| Requirement | Phase | Status |
|-------------|-------|--------|
| STARTUP-01 | Phase 9 | Pending |
| STARTUP-02 | Phase 9 | Pending |
| STARTUP-03 | Phase 9 | Pending |
| RES-07 | Phase 10 | Pending |
| RES-08 | Phase 10 | Pending |
| RES-09 | Phase 10 | Pending |
| TEST-09 | Phase 11 | Pending |
| TEST-10 | Phase 11 | Pending |
| TEST-11 | Phase 11 | Pending |
| TEST-12 | Phase 11 | Pending |

**Coverage:**
- v1.2 requirements: 10 total
- Mapped to phases: 10
- Unmapped: 0 ✓

---
*Requirements defined: 2026-07-04*
*Last updated: 2026-07-04 after initial definition*
