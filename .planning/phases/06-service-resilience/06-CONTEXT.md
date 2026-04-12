# Phase 6: Service Resilience - Context

**Gathered:** 2026-04-12
**Status:** Ready for planning
**Mode:** Auto-generated (infrastructure phase — discuss skipped)

<domain>
## Phase Boundary

MonitoringService and FanControlService handle SSH disconnects gracefully — skipping work silently rather than flooding logs, and resuming automatically when connection is restored. Phase 5 added BeginRetryLoopAsync and ConnectionStateChanged to ISshConnectionManager — Phase 6 makes the service layer react to these signals.

</domain>

<decisions>
## Implementation Decisions

### Claude's Discretion
All implementation choices are at Claude's discretion — pure infrastructure phase. Use ROADMAP phase goal, success criteria, and codebase conventions to guide decisions.

Key research findings to incorporate:
- MonitoringService.SampleAsync should check ISshConnectionManager.IsConnected at the top; if false, log at Debug level and return (no exception, no warning spam)
- FanControlService already throws InvalidOperationException when SSH is disconnected (via SshSysfsReader) — this needs to be handled gracefully at the UI boundary or caught silently
- Monitoring and fan control resume automatically because the 3s PeriodicTimer keeps ticking — when SSH reconnects, the next tick succeeds
- No new interfaces needed — ISshConnectionManager.IsConnected already exists from v1.0
- MonitoringService needs ISshConnectionManager injected (currently only has ISysfsReader)

</decisions>

<code_context>
## Existing Code Insights

### Reusable Assets
- ISshConnectionManager.IsConnected — already exists, used by SshSysfsReader
- ISshConnectionManager.ConnectionStateChanged — added in Phase 5
- MonitoringService.SampleAsync — current exception catch logs Warning, needs to become Debug when disconnected
- FanControlService — already rejects via ISysfsReader when SSH is down

### Established Patterns
- ISysfsReader.ReadAsync/WriteAsync throw InvalidOperationException when SSH disconnected
- MonitoringService catches exceptions per-sample in SampleAsync try/catch
- DashboardNotificationService.OnReading event pattern for push notifications

### Integration Points
- MonitoringService constructor needs ISshConnectionManager added
- Program.cs DI registration already has ISshConnectionManager as singleton
- FanControlService may need to catch InvalidOperationException more gracefully

</code_context>

<specifics>
## Specific Ideas

No specific requirements — infrastructure phase. Refer to ROADMAP phase description and success criteria.

</specifics>

<deferred>
## Deferred Ideas

- MonitoringService CPU delta reset on reconnect (minor correctness issue — _prevIdle/_prevTotal persist across disconnects)
- Fan mode restore after SSH reconnect (product decision deferred)

</deferred>
