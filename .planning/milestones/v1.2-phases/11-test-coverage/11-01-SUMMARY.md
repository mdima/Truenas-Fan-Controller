# Phase 11 — Test Coverage to ≥85% (Summary)

**Status:** ✅ Complete
**Requirements:** TEST-09, TEST-10, TEST-11, TEST-12 — all met
**Commit:** (this phase)

## Outcome

**Line coverage 77.5% → 92.1%** (branch 70.5% → 84.4%). **182 tests passing** (up from 169).
All four risk files individually clear a high per-file floor.

| Risk file | Line coverage |
|-----------|---------------|
| MonitoringService | 96.5% |
| HardwareStartupValidator | 94.7% |
| SafetyLifecycleService | 90.0% |
| SshConnectionManager | 82.4% (gap = untestable real-SSH client construction) |

## What changed

**TEST-09 — tooling reconciled + gate:**
- Resolved the xUnit v2-vs-v3 fork by adopting the already-committed xUnit v3 3.2.2 +
  coverlet.collector 10.0.1 upgrade into v1.2 (cherry-picked `chore/dependency-updates`).
- Added `coverlet.runsettings` — excludes bootstrapping (`Program`, `ErrorModel`, generated
  Razor docs) and the untestable `RenciSshClientAdapter` SSH.NET pass-through; deliberately
  keeps the four risk files in scope.
- Added `scripts/coverage.ps1` — the coverage gate: runs tests with collection, parses the
  cobertura report, and fails if line coverage < 85%. Documented in the README dev section.

**TEST-10 — restore lost retry-loop + idempotency tests:**
- Added `FakeSshClientAdapter.EnqueueConnectBehavior(...)` (per-attempt connect behaviors).
- New tests: retry-on-transient-then-reconnect, stop-on-auth-failure, stop-on-cancellation,
  and the Interlocked idempotency guard (concurrent `BeginRetryLoopAsync` → one loop).

**TEST-11 — dead-code reconciliation:**
- Removed the unused `ComputeBackoffDelays` (production uses a fixed `RetryDelay`, not
  exponential backoff — the "60–120s cycle" of RES-01 is intentional). Its misleading test
  is replaced by a behavioral test asserting the loop waits the fixed `RetryDelay`.

**TEST-12 — per-file floors:**
- Verified each of the four risk files individually (script prints per-file coverage).
- New coverage also lands on the previously-0% local `SysfsReader` (temp-file tests),
  `MonitoringService.ExecuteAsync` (start/stop loop test), and the dashboard fan-control
  handlers (bUnit: switch-to-manual, restore-auto, debounced slider apply).

## New/changed test files

- `Infrastructure/SshConnectionManagerTests.cs` — retry-loop suite + `EnqueueConnectBehavior`,
  removed the `ComputeBackoffDelays` test.
- `Hardware/SysfsReaderTests.cs` (new) — local filesystem reader.
- `Components/FanControlInteractionTests.cs` (new) — bUnit fan-control handlers.
- `Services/MonitoringServiceTests.cs` — `ExecuteAsync` start/stop.

## Notes

- No exclusions were applied to the four risk files (guards against coverage gaming, per
  the research flag). Exclusions cover only legitimate boundaries/bootstrapping.
- SshConnectionManager sits at 82.4% because the production `SshClient` construction inside
  `ConnectAsync` requires a live connection; the retry/timeout/command logic is fully tested.
