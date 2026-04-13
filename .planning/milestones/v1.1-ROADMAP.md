# Roadmap: Truenas-Fan-Control

## Milestones

- ✅ **v1.0 MVP** — Phases 1-4 (shipped 2026-03-07) — [Archive](milestones/v1.0-ROADMAP.md)
- 🚧 **v1.1 Resilience & Test Coverage** — Phases 5-8 (in progress)

## Phases

<details>
<summary>✅ v1.0 MVP (Phases 1-4) — SHIPPED 2026-03-07</summary>

- [x] Phase 1: Hardware Foundation (2/2 plans) — completed 2026-03-03
- [x] Phase 2: Services and Data Layer (3/3 plans) — completed 2026-03-04
- [x] Phase 2.1: SSH Hardware Layer (2/2 plans) — completed 2026-03-04
- [x] Phase 3: Blazor Dashboard (3/3 plans) — completed 2026-03-04
- [x] Phase 4: Docker Deployment (2/2 plans) — completed 2026-03-04

</details>

### 🚧 v1.1 Resilience & Test Coverage (In Progress)

**Milestone Goal:** Make the application production-resilient against SSH outages and establish near 100% test coverage across all production code.

- [x] **Phase 5: SSH Resilience Core** - Retry loop, auth vs transient failure distinction, StartupStatus.ClearError (completed 2026-04-12)
- [x] **Phase 6: Service Resilience** - MonitoringService silent skip and auto-resume on reconnect (completed 2026-04-12)
- [ ] **Phase 7: Dashboard Reconnect UI** - Visible reconnecting banner and state transitions
- [ ] **Phase 8: Test Coverage** - Updated test packages and near 100% unit/bUnit test coverage

## Phase Details

### Phase 5: SSH Resilience Core
**Goal**: The application recovers automatically from SSH outages — retrying indefinitely on transient failures, failing permanently on auth errors, and resetting error state on reconnect
**Depends on**: Phase 4 (v1.0 foundation)
**Requirements**: RES-01, RES-02, RES-06
**Success Criteria** (what must be TRUE):
  1. When TrueNAS is offline at container startup, the app retries SSH on a 60-120s cycle instead of giving up permanently
  2. When SSH fails due to wrong credentials, the app stops retrying immediately and surfaces a permanent error — it does not retry on a loop
  3. When SSH reconnects after a transient failure, StartupStatus is cleared so the app transitions cleanly out of error state
**Plans**: 2 plans
Plans:
- [x] 05-01-PLAN.md — Interface contracts + SshConnectionManager retry loop with Interlocked guard
- [x] 05-02-PLAN.md — HardwareStartupValidator startup retry wiring + comprehensive unit tests

### Phase 6: Service Resilience
**Goal**: MonitoringService and FanControlService handle SSH disconnects gracefully — skipping work silently rather than flooding logs, and resuming automatically when connection is restored
**Depends on**: Phase 5
**Requirements**: RES-04, RES-05
**Success Criteria** (what must be TRUE):
  1. When SSH is disconnected, MonitoringService skips samples at debug log level — no warning spam every 3 seconds
  2. When SSH reconnects, monitoring and fan control resume automatically without user action or container restart
  3. FanControlService rejects PWM writes while disconnected without crashing or logging errors
**Plans**: 1 plan
Plans:
- [x] 06-01-PLAN.md — MonitoringService ISshConnectionManager guard + disconnect/resume tests

### Phase 7: Dashboard Reconnect UI
**Goal**: Users see a visible reconnecting state in the dashboard when SSH is disconnected, and the UI transitions smoothly back to normal when connection is restored
**Depends on**: Phase 6
**Requirements**: RES-03
**Success Criteria** (what must be TRUE):
  1. A visible reconnecting banner appears in the dashboard when SSH is disconnected and retrying
  2. The banner disappears and the dashboard returns to normal operation when SSH reconnects
  3. The dashboard transitions correctly through all states: connected -> disconnected -> reconnecting -> connected
**Plans**: 2 plans
Plans:
- [x] 07-01-PLAN.md — IsAuthFailed interface contract + reconnect CSS styles + MainLayout dot-reconnecting state
- [x] 07-02-PLAN.md — Index.razor reconnect banner logic + bUnit tests for all state transitions
**UI hint**: yes

### Phase 8: Test Coverage
**Goal**: All production code is covered by unit and bUnit tests at near 100%, giving confidence that resilience logic and service behavior are correct and regressions are caught automatically
**Depends on**: Phase 7
**Requirements**: TEST-01, TEST-02, TEST-03, TEST-04, TEST-05, TEST-06, TEST-07, TEST-08
**Success Criteria** (what must be TRUE):
  1. Test packages are updated (coverlet 8.0.1, bUnit 2.7.2, Microsoft.NET.Test.Sdk 18.4.0, xunit.runner.visualstudio 3.1.5) and all tests pass
  2. The SSH startup retry loop is unit tested — retry on transient failure, permanent stop on auth failure, cancellation stops the loop
  3. The reconnect guard is unit tested — concurrent ErrorOccurred events do not spawn duplicate reconnect loops
  4. MonitoringService and FanControlService disconnect behavior is unit tested — skip, reject, resume
  5. Dashboard state transitions are bUnit tested — connected -> disconnected -> reconnecting -> connected
**Plans**: 2 plans
Plans:
- [x] 08-01-PLAN.md — Package upgrades (bUnit 2.7.2, coverlet 8.0.1, Test.Sdk 18.4.0, xunit.runner.vs 3.1.5) + TestContext to BunitContext migration
- [x] 08-02-PLAN.md — Coverage gap closure: ReadCpuUsageAsync, probe helpers, FanControlService disconnect, SafetyLifecycleService StopAsync, HwmonDetector

## Progress

| Phase | Milestone | Plans Complete | Status | Completed |
|-------|-----------|----------------|--------|-----------|
| 1. Hardware Foundation | v1.0 | 2/2 | Complete | 2026-03-03 |
| 2. Services and Data Layer | v1.0 | 3/3 | Complete | 2026-03-04 |
| 2.1. SSH Hardware Layer | v1.0 | 2/2 | Complete | 2026-03-04 |
| 3. Blazor Dashboard | v1.0 | 3/3 | Complete | 2026-03-04 |
| 4. Docker Deployment | v1.0 | 2/2 | Complete | 2026-03-04 |
| 5. SSH Resilience Core | v1.1 | 2/2 | Complete    | 2026-04-12 |
| 6. Service Resilience | v1.1 | 1/1 | Complete    | 2026-04-12 |
| 7. Dashboard Reconnect UI | v1.1 | 0/2 | Not started | - |
| 8. Test Coverage | v1.1 | 0/2 | Not started | - |
