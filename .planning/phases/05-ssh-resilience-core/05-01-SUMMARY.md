---
phase: 05-ssh-resilience-core
plan: "01"
subsystem: ssh-infrastructure
tags: [ssh, resilience, retry-loop, interlocked, cancellation]
dependency_graph:
  requires: []
  provides: [ISshConnectionManager.ConnectionStateChanged, ISshConnectionManager.BeginRetryLoopAsync, StartupStatus.ClearError]
  affects: [SshConnectionManager, ISshConnectionManager, StartupStatus]
tech_stack:
  added: [Renci.SshNet.Common.SshAuthenticationException, System.Threading.Interlocked]
  patterns: [Interlocked-guard, CancellationToken-threaded-delay, event-driven-state-notification]
key_files:
  created: []
  modified:
    - src/NasFanController/Infrastructure/ISshConnectionManager.cs
    - src/NasFanController/Infrastructure/SshConnectionManager.cs
    - src/NasFanController/Services/StartupStatus.cs
decisions:
  - "Use Interlocked.CompareExchange as the concurrency guard — zero allocation, no lock contention, correct for fire-and-forget retry loop pattern"
  - "OnErrorOccurred passes CancellationToken.None because mid-run SSH errors have no application-scoped token available at that call site"
  - "SshAuthenticationException exits the loop immediately to prevent brute-force retry on bad credentials (T-05-03 mitigation)"
  - "60s flat retry delay chosen over exponential backoff — reconnect is infrastructure recovery, not rate limiting"
metrics:
  duration_minutes: 8
  completed_date: "2026-04-12"
  tasks_completed: 2
  tasks_total: 2
  files_modified: 3
requirements: [RES-01, RES-02, RES-06]
---

# Phase 05 Plan 01: SSH Retry Loop Infrastructure Summary

**One-liner:** Interlocked-guarded indefinite SSH retry loop with auth-failure short-circuit and CancellationToken-threaded shutdown, replacing the old unguarded exponential-backoff reconnect.

## What Was Built

Two tasks added the core SSH resilience engine to the infrastructure layer:

**Task 1 — Interface contracts and StartupStatus.ClearError:**
- `ISshConnectionManager` extended with `event EventHandler<bool>? ConnectionStateChanged` and `Task BeginRetryLoopAsync(CancellationToken ct)`
- `StartupStatus.ClearError()` added to allow the dashboard to transition out of error state on successful reconnect

**Task 2 — SshConnectionManager implementation:**
- `_isReconnecting` field (`int`, Interlocked guard) added — prevents concurrent retry loops from `OnErrorOccurred` and startup paths
- `BeginRetryLoopAsync` implemented: retries indefinitely on transient SSH failures with 60s delay, exits immediately on `SshAuthenticationException`, honours `CancellationToken` in `Task.Delay` so application shutdown is not blocked
- `ConnectionStateChanged` event fires `true` on successful reconnect, `false` on auth failure or initial disconnect
- `OnErrorOccurred` updated: fires `ConnectionStateChanged(false)` then calls `BeginRetryLoopAsync(CancellationToken.None)` — replaces deleted `ReconnectWithBackoffAsync`
- `ReconnectWithBackoffAsync` fully removed
- `using Renci.SshNet.Common` added for `SshAuthenticationException`

## Commits

| Task | Commit | Description |
|------|--------|-------------|
| 1 | addc11f | feat(05-01): extend ISshConnectionManager interface and add StartupStatus.ClearError |
| 2 | fdcce47 | feat(05-01): implement BeginRetryLoopAsync with Interlocked guard in SshConnectionManager |

## Verification Results

- `dotnet build src/NasFanController/` — 0 errors, 0 warnings
- `dotnet test tests/NasFanController.Tests/` — 118/118 passed, 0 failed

## Threat Model Coverage

| Threat | Mitigation Applied |
|--------|--------------------|
| T-05-01 DoS (concurrent loops) | Interlocked.CompareExchange guard — only one loop at a time |
| T-05-01 DoS (shutdown hang) | CancellationToken passed to Task.Delay |
| T-05-03 EoP (brute-force retry) | SshAuthenticationException exits loop immediately |
| T-05-02 Info Disclosure | Accepted — logs are container-internal only |

## Deviations from Plan

None — plan executed exactly as written.

The plan anticipated a potential build failure after Task 1 (because `SshConnectionManager` would not yet implement new interface members). The build succeeded without error regardless, since the compiler's interface implementation check happens at the concrete class level, not at the interface declaration level. This is correct C# behavior and not a deviation.

## Known Stubs

None.

## Self-Check: PASSED

- `src/NasFanController/Infrastructure/ISshConnectionManager.cs` — FOUND, contains ConnectionStateChanged and BeginRetryLoopAsync
- `src/NasFanController/Infrastructure/SshConnectionManager.cs` — FOUND, contains Interlocked guard, BeginRetryLoopAsync, no ReconnectWithBackoffAsync
- `src/NasFanController/Services/StartupStatus.cs` — FOUND, contains ClearError()
- Commit addc11f — FOUND
- Commit fdcce47 — FOUND
- All 118 tests pass
