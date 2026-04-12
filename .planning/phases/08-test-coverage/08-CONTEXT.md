# Phase 8: Test Coverage - Context

**Gathered:** 2026-04-12
**Status:** Ready for planning
**Mode:** Auto-generated (infrastructure phase — discuss skipped)

<domain>
## Phase Boundary

All production code is covered by unit and bUnit tests at near 100%, giving confidence that resilience logic and service behavior are correct and regressions are caught automatically. This phase updates test packages, adds unit tests for SSH retry/reconnect logic, and adds bUnit tests for dashboard state transitions.

</domain>

<decisions>
## Implementation Decisions

### Claude's Discretion
All implementation choices are at Claude's discretion — pure infrastructure phase. Use ROADMAP phase goal, success criteria, and codebase conventions to guide decisions.

Key constraints from ROADMAP success criteria:
- Test packages must be updated: coverlet 8.0.1, bUnit 2.7.2, Microsoft.NET.Test.Sdk 18.4.0, xunit.runner.visualstudio 3.1.5
- SSH startup retry loop must be unit tested: retry on transient, permanent stop on auth, cancellation stops loop
- Reconnect guard must be unit tested: concurrent ErrorOccurred events don't spawn duplicate loops
- MonitoringService and FanControlService disconnect behavior must be unit tested: skip, reject, resume
- Dashboard state transitions must be bUnit tested: connected -> disconnected -> reconnecting -> connected

Note: Phase 7 already added 8 bUnit tests (6 ReconnectBannerTests + 2 DashboardLayoutTests). Phase 8 should build on these and fill remaining gaps.

</decisions>

<code_context>
## Existing Code Insights

Codebase context will be gathered during plan-phase research.

</code_context>

<specifics>
## Specific Ideas

No specific requirements — infrastructure phase. Refer to ROADMAP phase description and success criteria.

</specifics>

<deferred>
## Deferred Ideas

None — discuss phase skipped.

</deferred>
