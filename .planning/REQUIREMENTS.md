# Requirements: TrueNAS Fan Controller

**Defined:** 2026-04-12
**Core Value:** Fan speed can be reliably read and manually controlled from a web browser, preventing overheating while keeping noise manageable.

## v1.1 Requirements

Requirements for milestone v1.1 — Resilience & Test Coverage. Each maps to roadmap phases.

### SSH Resilience

- [ ] **RES-01**: App retries SSH connection on a 60-120s cycle when TrueNAS is offline at container startup, instead of giving up permanently
- [ ] **RES-02**: App distinguishes auth failures (wrong credentials) from transient failures (host unreachable) — auth failures are treated as permanent errors, not retried
- [ ] **RES-03**: Dashboard displays a visible reconnecting banner when SSH is disconnected and retrying
- [ ] **RES-04**: MonitoringService skips samples silently (debug-level log) when SSH is disconnected, instead of logging warnings every 3 seconds
- [ ] **RES-05**: When SSH reconnects after a transient failure, monitoring and fan control resume automatically without user intervention
- [ ] **RES-06**: StartupStatus can be cleared on successful reconnect so the dashboard transitions from error state to normal

### Test Coverage

- [ ] **TEST-01**: Test packages updated (coverlet 8.0.1, bUnit 2.7.2, Microsoft.NET.Test.Sdk 18.4.0, xunit.runner.visualstudio 3.1.5)
- [ ] **TEST-02**: Unit tests for SSH startup retry loop (retry on transient failure, stop on auth failure, cancellation stops retry)
- [ ] **TEST-03**: Unit tests for reconnect guard (Interlocked idempotency — concurrent ErrorOccurred events don't spawn duplicate loops)
- [ ] **TEST-04**: Unit tests for MonitoringService behavior during disconnect (skips samples, resumes on reconnect)
- [ ] **TEST-05**: Unit tests for FanControlService behavior during disconnect (rejects writes, resumes on reconnect)
- [ ] **TEST-06**: Unit tests for SafetyLifecycleService shutdown (fan restore attempt during shutdown)
- [ ] **TEST-07**: bUnit tests for dashboard state transitions (connected → disconnected → reconnecting → connected)
- [ ] **TEST-08**: Near 100% code coverage across all production code (services, hardware, infrastructure, detection, data, helpers, components)

## Future Requirements

### v2 Candidates

- **AUTO-01**: Automatic fan curves / PID controller based on temperature
- **MULTI-01**: Multi-NAS support from a single dashboard
- **KEY-01**: SSH key-based authentication as alternative to password

## Out of Scope

| Feature | Reason |
|---------|--------|
| Polly retry library | Existing hand-rolled backoff is correct for indefinite SSH reconnect; Polly is designed for transient HTTP faults |
| xUnit v3 migration | ~80-90% performance regression on .NET 10 (open dotnet/runtime issue) |
| Fan mode restore after reconnect | Product decision deferred — if NAS reboots, fan mode resets to NAS default |
| REST API | Blazor DI injection sufficient for single-page dashboard |
| Persistent historical data | In-memory circular buffer only |

## Traceability

| Requirement | Phase | Status |
|-------------|-------|--------|
| RES-01 | Phase 5 | Pending |
| RES-02 | Phase 5 | Pending |
| RES-06 | Phase 5 | Pending |
| RES-04 | Phase 6 | Pending |
| RES-05 | Phase 6 | Pending |
| RES-03 | Phase 7 | Pending |
| TEST-01 | Phase 8 | Pending |
| TEST-02 | Phase 8 | Pending |
| TEST-03 | Phase 8 | Pending |
| TEST-04 | Phase 8 | Pending |
| TEST-05 | Phase 8 | Pending |
| TEST-06 | Phase 8 | Pending |
| TEST-07 | Phase 8 | Pending |
| TEST-08 | Phase 8 | Pending |

**Coverage:**
- v1.1 requirements: 14 total
- Mapped to phases: 14
- Unmapped: 0 ✓

---
*Requirements defined: 2026-04-12*
*Last updated: 2026-04-12 after roadmap creation*
