# Roadmap: Truenas-Fan-Control

## Milestones

- ✅ **v1.0 MVP** — Phases 1-4 (shipped 2026-03-07) — [Archive](milestones/v1.0-ROADMAP.md)
- ✅ **v1.1 Resilience & Test Coverage** — Phases 5-8 (shipped 2026-04-13) — [Archive](milestones/v1.1-ROADMAP.md)
- 🚧 **v1.2 Startup Reliability & Coverage** — Phases 9-11 (in progress)

## Phases

<details>
<summary>✅ v1.0 MVP (Phases 1-4) — SHIPPED 2026-03-07</summary>

- [x] Phase 1: Hardware Foundation (2/2 plans) — completed 2026-03-03
- [x] Phase 2: Services and Data Layer (3/3 plans) — completed 2026-03-04
- [x] Phase 2.1: SSH Hardware Layer (2/2 plans) — completed 2026-03-04
- [x] Phase 3: Blazor Dashboard (3/3 plans) — completed 2026-03-04
- [x] Phase 4: Docker Deployment (2/2 plans) — completed 2026-03-04

</details>

<details>
<summary>✅ v1.1 Resilience & Test Coverage (Phases 5-8) — SHIPPED 2026-04-13</summary>

- [x] Phase 5: SSH Resilience Core (2/2 plans) — completed 2026-04-12
- [x] Phase 6: Service Resilience (1/1 plans) — completed 2026-04-12
- [x] Phase 7: Dashboard Reconnect UI (2/2 plans) — completed 2026-04-12
- [x] Phase 8: Test Coverage (2/2 plans) — completed 2026-04-12

</details>

### 🚧 v1.2 Startup Reliability & Coverage (In Progress)

**Milestone Goal:** Eliminate startup/power-cycle crash loops and raise automated test coverage to ≥85%, then release v1.2.

- [x] **Phase 9: Startup-Ordering Fix** - Enable manual mode before the startup PWM probe; non-fatal exception handling; actionable EBUSY messaging — completed 2026-07-04
- [x] **Phase 10: Non-Fatal Probe Failures & Power-Cycle Survival** - Permanent reconnect re-validation, SSH command timeout, consecutive-failure dashboard state — completed 2026-07-04
- [x] **Phase 11: Test Coverage to ≥85%** - Coverage tooling reconciled, retry-loop/idempotency tests restored, per-file coverage floors enforced — completed 2026-07-04 (92.1%)

## Phase Details

### Phase 9: Startup-Ordering Fix
**Goal**: The app enables manual fan mode before the startup PWM write-access probe, and no hardware probe failure at startup can crash the host into a Docker restart loop
**Depends on**: Phase 8 (v1.1 foundation)
**Requirements**: STARTUP-01, STARTUP-02, STARTUP-03
**Success Criteria** (what must be TRUE):
  1. Container starts and stays running when the fan is in automatic mode at startup — the PWM write-access probe no longer fails with EBUSY
  2. A hardware probe failure (including an SSH command failure surfaced as `InvalidOperationException`) is caught, recorded to `StartupStatus`, and shown in the dashboard, instead of crashing the container
  3. When a PWM write is rejected for the automatic-mode/EBUSY reason, the dashboard/log shows an actionable message naming the cause and remedy (verify `Hardware__PwmEnablePath`, re-run `--detect`)
  4. A regression test proves an `InvalidOperationException` thrown from a mocked `ISysfsReader.WriteAsync` is handled non-fatally
  5. A regression test proves the manual-mode write happens before the PWM probe write
**Plans**: TBD
**UI hint**: yes

### Phase 10: Non-Fatal Probe Failures & Power-Cycle Survival
**Goal**: The app survives QNAP power cycles and repeated hardware faults in steady state without crashing, automatically restoring manual fan control after reconnect
**Depends on**: Phase 9
**Requirements**: RES-07, RES-08, RES-09
**Success Criteria** (what must be TRUE):
  1. After the TrueNAS host is powered off and back on, SSH reconnects and the app automatically re-asserts manual mode and re-validates the configured hwmon paths — manual fan control resumes without a container restart
  2. Hwmon path renumbering across a power cycle is tolerated and reported clearly rather than crashing the container
  3. A half-open SSH connection is detected via an explicit per-command timeout instead of hanging indefinitely on the shared command lock
  4. Repeated hardware/monitoring failures after a reconnect are surfaced as a distinct, visible dashboard state instead of being silently swallowed
**Plans**: TBD
**UI hint**: yes

### Phase 11: Test Coverage to ≥85%
**Goal**: Automated tests give trustworthy evidence that the app's resilience logic is correct, with an enforced ≥85% coverage gate and the riskiest files individually well covered
**Depends on**: Phase 10
**Requirements**: TEST-09, TEST-10, TEST-11, TEST-12
**Success Criteria** (what must be TRUE):
  1. The xUnit-version/coverlet-flavor path is reconciled and `dotnet test` fails when aggregate line coverage drops below 85%
  2. Retry-loop and reconnect-idempotency tests exist and pass, driven by a new `FakeSshClientAdapter.EnqueueConnectBehavior` helper that makes multi-attempt connect sequences testable
  3. `ComputeBackoffDelays` is either wired into the real retry loop and tested for its actual timing behavior, or removed/relabeled with its misleading test replaced
  4. `HardwareStartupValidator`, `SafetyLifecycleService`, `SshConnectionManager`, and `MonitoringService` each individually clear a high per-file coverage floor, not just the aggregate
**Plans**: TBD

## Progress

| Phase | Milestone | Plans Complete | Status | Completed |
|-------|-----------|----------------|--------|-----------|
| 1. Hardware Foundation | v1.0 | 2/2 | Complete | 2026-03-03 |
| 2. Services and Data Layer | v1.0 | 3/3 | Complete | 2026-03-04 |
| 2.1. SSH Hardware Layer | v1.0 | 2/2 | Complete | 2026-03-04 |
| 3. Blazor Dashboard | v1.0 | 3/3 | Complete | 2026-03-04 |
| 4. Docker Deployment | v1.0 | 2/2 | Complete | 2026-03-04 |
| 5. SSH Resilience Core | v1.1 | 2/2 | Complete | 2026-04-12 |
| 6. Service Resilience | v1.1 | 1/1 | Complete | 2026-04-12 |
| 7. Dashboard Reconnect UI | v1.1 | 2/2 | Complete | 2026-04-12 |
| 8. Test Coverage | v1.1 | 2/2 | Complete | 2026-04-12 |
| 9. Startup-Ordering Fix | v1.2 | 1/1 | Complete | 2026-07-04 |
| 10. Non-Fatal Probe Failures & Power-Cycle Survival | v1.2 | 1/1 | Complete | 2026-07-04 |
| 11. Test Coverage to ≥85% | v1.2 | 1/1 | Complete | 2026-07-04 |
