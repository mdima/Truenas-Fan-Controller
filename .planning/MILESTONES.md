# Milestones

## v1.2 Startup Reliability & Coverage — Shipped 2026-07-04

**Phases:** 3 (9–11) | **Plans:** 3 | **Requirements:** 10/10
**Tests:** 182 | **Coverage:** 77.5% → 92.1% line (enforced ≥85% gate)

### Accomplishments

1. Fixed the startup EBUSY crash-loop — manual mode (`pwm_enable=1`) is set before the PWM write probe (the `SafetyLifecycleService` `ApplicationStarted` hook ran too late)
2. Non-fatal hardware validation — probe failures are reported to the dashboard instead of crashing the host into a Docker restart loop, with an actionable EBUSY message
3. Power-cycle survival — reconnect re-asserts manual mode and re-validates hwmon paths; half-open SSH detected via a per-command timeout
4. Sampling-degraded dashboard banner for repeated read failures while connected
5. Coverage 77.5% → 92.1% with an enforced ≥85% gate; restored the retry-loop + idempotency tests; removed dead `ComputeBackoffDelays`; migrated to xUnit v3

### Delivered

The controller no longer crash-loops when the QNAP boots with the fan in automatic mode, and it rides through host power cycles — reconnecting, restoring manual control, and re-validating hardware without a container restart. 182 tests at 92% line coverage with a CI-enforceable gate (`scripts/coverage.ps1`).

### Closed from v1.1 known gaps

- **TEST-02** (retry-loop tests) and **TEST-03** (reconnect idempotency guard) restored via `FakeSshClientAdapter.EnqueueConnectBehavior`

---

## v1.1 Resilience & Test Coverage — Shipped 2026-04-13

**Phases:** 4 | **Plans:** 7 | **Requirements:** 12/14 (2 partial — test-layer only)
**Tests:** 150 | **Commits:** 59 | **Coverage:** 68% → 75%+

### Accomplishments

1. SSH retry loop with auth vs transient failure distinction — app recovers automatically from outages
2. Graceful service disconnect/resume — MonitoringService and FanControlService skip silently, resume on reconnect
3. Dashboard reconnect banner with full state machine (connected → disconnected → reconnecting → connected)
4. Test infrastructure modernized (bUnit 2.7.2, coverlet 8.0.1, Microsoft.NET.Test.Sdk 18.4.0)
5. Coverage gap closure — ReadCpuUsageAsync, FanControlService, HwmonDetector, SafetyLifecycleService

### Delivered

Production-resilient SSH connectivity that survives host reboots, network outages, and credential changes — with clear visual feedback in the dashboard and automatic recovery. 150 tests covering all resilience logic, services, and UI state transitions.

### Known Gaps

- TEST-02 (partial): BeginRetryLoopAsync retry-loop unit tests lost during Windows worktree divergence
- TEST-03 (partial): Interlocked idempotency guard test not present — FakeSshClientAdapter needs EnqueueConnectBehavior

---

## v1.0 MVP — Shipped 2026-03-07

**Phases:** 5 | **Plans:** 12 | **Requirements:** 31/31
**LOC:** 2,402 (C#/Razor/CSS) | **Commits:** 91

### Accomplishments

1. Hardware abstraction layer with auto-detection utility (`--detect`)
2. Fan control service with PWM clamping and safety lifecycle (auto-restore on shutdown)
3. SSH-based remote hardware access with persistent connection and exponential backoff reconnection
4. Real-time Blazor Server dashboard with sparkline charts and SignalR push
5. Interactive fan control with debounced PWM slider and mode switching
6. Docker Hub deployment (`michele73/truenas-fan-controller`)

### Delivered

A complete fan control dashboard for TrueNAS SCALE running on a QNAP TS-469L. Users deploy a single Docker container, configure SSH credentials and hardware paths, and get a real-time web dashboard for monitoring CPU temperature, CPU usage, fan RPM, and controlling fan speed via PWM — all over SSH from any browser on the LAN.
