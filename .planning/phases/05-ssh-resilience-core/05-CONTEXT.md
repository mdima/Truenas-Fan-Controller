# Phase 5: SSH Resilience Core - Context

**Gathered:** 2026-04-12
**Status:** Ready for planning
**Mode:** Auto-generated (infrastructure phase — discuss skipped)

<domain>
## Phase Boundary

The application recovers automatically from SSH outages — retrying indefinitely on transient failures, failing permanently on auth errors, and resetting error state on reconnect. This phase modifies ISshConnectionManager, SshConnectionManager, HardwareStartupValidator, and StartupStatus to add retry infrastructure.

</domain>

<decisions>
## Implementation Decisions

### Claude's Discretion
All implementation choices are at Claude's discretion — pure infrastructure phase. Use ROADMAP phase goal, success criteria, and codebase conventions to guide decisions.

Key research findings to incorporate:
- Retry state belongs in SshConnectionManager, not HardwareStartupValidator
- ISshConnectionManager needs: `event EventHandler<bool>? ConnectionStateChanged` and `Task BeginRetryLoopAsync(CancellationToken ct)`
- HardwareStartupValidator catches SSH exception → SetError → calls BeginRetryLoopAsync → returns (does not block host startup)
- Auth failures (SshAuthenticationException) must NOT be retried — permanent error
- Transient failures (SocketException, timeout) retry on 60-120s cycle
- StartupStatus needs ClearError() method for reconnect flow
- Use Interlocked.CompareExchange on _isReconnecting int field to prevent concurrent loops
- Pass CancellationToken to Task.Delay in retry loops (prevent shutdown hang)
- Do NOT add Polly — existing hand-rolled pattern is correct

</decisions>

<code_context>
## Existing Code Insights

### Reusable Assets
- SshConnectionManager.ReconnectWithBackoffAsync() — existing mid-run reconnect (needs unification with startup retry)
- SshConnectionManager.ComputeBackoffDelays() — existing backoff math (2s→4s→8s→30s cap)
- FakeSshClientAdapter — existing test fake for ISshClientAdapter
- TestHostApplicationLifetime — existing test helper

### Established Patterns
- volatile bool _isConnected for connection state
- SemaphoreSlim for thread-safe command execution
- IHostedService for startup/shutdown lifecycle
- IOptions<T> for configuration binding

### Integration Points
- HardwareStartupValidator.StartAsync() — single ConnectAsync call that needs retry
- SafetyLifecycleService — hooks ApplicationStarted/Stopping, depends on SSH being connected
- MonitoringService — polls every 3s, currently catches exceptions per-sample
- DashboardNotificationService — event bridge pattern (Action<SystemReading>) reusable for connection state

</code_context>

<specifics>
## Specific Ideas

No specific requirements — infrastructure phase. Refer to ROADMAP phase description and success criteria.

</specifics>

<deferred>
## Deferred Ideas

- Fan mode restore after SSH reconnect (product decision deferred to future milestone)
- MonitoringService CPU delta reset on reconnect (minor correctness issue, track for Phase 6)

</deferred>
