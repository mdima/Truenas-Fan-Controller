# Phase 7: Dashboard Reconnect UI - Context

**Gathered:** 2026-04-12
**Status:** Ready for planning

<domain>
## Phase Boundary

Users see a visible reconnecting state in the dashboard when SSH is disconnected, and the UI transitions smoothly back to normal when connection is restored. This phase adds a reconnecting banner component to the Blazor dashboard and enhances the existing connection dot in the header.

</domain>

<decisions>
## Implementation Decisions

### Banner Design & Placement
- Banner appears at the top of the page, above the stats grid — consistent with existing error-banner placement in Index.razor
- Amber/warning color (`--warning-bg`) for disconnected state, blue (`--accent`) for actively reconnecting — matches existing CSS vars
- Reconnecting banner coexists with startup error-banner — they serve different concerns (startup auth vs runtime disconnect)
- Header connection dot gets a third "reconnecting" pulse state in amber, alongside existing green/red states

### State Transitions & Animation
- Banner appears with slide-down + fade-in CSS transition — smooth and non-jarring
- CSS pulse animation on a dot or icon while reconnecting — visual feedback that retry is active
- After reconnection, banner shows "Connected" confirmation for 2-3 seconds, then fades out
- Cards stay dimmed (existing `disconnected-dimmed` behavior) during the entire reconnect cycle

### Information Density
- Disconnected banner text: "Connection lost — retrying..." with a subtle pulse — minimal and clear
- No elapsed time display — the pulse animation conveys "working on it" sufficiently
- Auth failures show a distinct permanent red error banner ("Authentication failed — check credentials") since retry loop stops
- Reconnected confirmation shows just "Connected" with a brief green flash, no additional details

### Claude's Discretion
- Component architecture (inline in Index.razor vs separate component)
- Exact CSS animation timing values
- How to subscribe to ConnectionStateChanged (direct injection vs DashboardNotificationService bridge)
- Whether to use Timer for the 2-3s reconnected confirmation delay

</decisions>

<code_context>
## Existing Code Insights

### Reusable Assets
- ISshConnectionManager.ConnectionStateChanged event — emits (sender, bool connected)
- ISshConnectionManager.IsConnected — volatile bool, thread-safe reads
- StartupStatus.HasError/ErrorTitle/ErrorDetail — startup error state (distinct from runtime)
- Existing error-banner CSS in site.css — pattern to adapt for reconnecting banner
- CSS variables: --warning-bg, --accent, --temp-red, --temp-green — all relevant colors exist
- DashboardNotificationService — event bridge pattern (Action<SystemReading>) potentially reusable

### Established Patterns
- Index.razor already checks `_isConnected = SshManager.IsConnected` on each reading
- Cards already use `disconnected-dimmed` class when disconnected
- MainLayout.razor has connection dot with `dot-connected`/`dot-disconnected` classes
- Blazor `InvokeAsync(StateHasChanged)` for thread-safe UI updates from events
- Component lifecycle: OnInitialized subscribes, Dispose unsubscribes

### Integration Points
- Index.razor: inject ISshConnectionManager, subscribe to ConnectionStateChanged
- MainLayout.razor: enhance connection dot with third state
- site.css: add reconnecting banner styles, pulse animation, slide transition
- No new services needed — ISshConnectionManager already has all required signals

</code_context>

<specifics>
## Specific Ideas

No specific requirements — open to standard approaches. The existing codebase patterns (event subscription, CSS vars, error-banner layout) provide clear guidance for implementation.

</specifics>

<deferred>
## Deferred Ideas

None — discussion stayed within phase scope.

</deferred>
