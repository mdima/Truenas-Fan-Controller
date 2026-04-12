# Phase 7: Dashboard Reconnect UI - Research

**Researched:** 2026-04-12
**Domain:** Blazor Server component state management, CSS animation, bUnit event testing
**Confidence:** HIGH

## Summary

Phase 7 adds a reconnecting banner to the Blazor dashboard so users see visible feedback during SSH disconnect/reconnect cycles. The infrastructure is fully in place from Phase 6: `ISshConnectionManager.ConnectionStateChanged` fires `(sender, bool connected)` on every state transition, and `BeginRetryLoopAsync` is already invoked automatically by `SshConnectionManager.OnErrorOccurred`. The UI layer (`Index.razor`, `MainLayout.razor`, `site.css`) is well-understood and follows consistent patterns that this phase extends.

The core implementation work is: subscribe `Index.razor` to `ConnectionStateChanged` to drive a new `_isReconnecting` flag, render a conditional banner above the stats grid using the existing CSS variable palette, add slide-down/fade CSS transitions in `site.css`, enhance `MainLayout.razor`'s connection dot with a third `dot-reconnecting` amber state, and implement the 2-3s "Connected" confirmation with a `Timer`. No new services are needed.

The test requirement (TEST-07: bUnit tests for dashboard state transitions connected → disconnected → reconnecting → connected) is straightforward with the existing `TestContext` + `NSubstitute` setup. The key technique is raising `ConnectionStateChanged` on the substitute via reflection or an `Action` wrapper exposed through a test helper, then using `cut.WaitForState()` or `InvokeAsync(StateHasChanged)` to assert banner presence.

**Primary recommendation:** Implement everything inline in `Index.razor` and `MainLayout.razor` (no new component files). Subscribe directly to `ISshConnectionManager.ConnectionStateChanged` — no DashboardNotificationService bridge needed. Use a `System.Threading.Timer` for the reconnected confirmation delay.

<user_constraints>
## User Constraints (from CONTEXT.md)

### Locked Decisions
- Banner at top of page, above stats grid — consistent with existing error-banner placement in Index.razor
- Amber/warning color (`--warning-bg`) for disconnected state, blue (`--accent`) for actively reconnecting — matches existing CSS vars
- Reconnecting banner coexists with startup error-banner — they serve different concerns
- Header connection dot gets a third "reconnecting" pulse state in amber, alongside existing green/red states
- Banner appears with slide-down + fade-in CSS transition
- CSS pulse animation on a dot or icon while reconnecting
- After reconnection, banner shows "Connected" confirmation for 2-3 seconds, then fades out
- Cards stay dimmed (existing `disconnected-dimmed` behavior) during the entire reconnect cycle
- Disconnected banner text: "Connection lost — retrying..." with a subtle pulse
- No elapsed time display
- Auth failures show a distinct permanent red error banner ("Authentication failed — check credentials") since retry loop stops
- Reconnected confirmation shows just "Connected" with a brief green flash, no additional details

### Claude's Discretion
- Component architecture (inline in Index.razor vs separate component)
- Exact CSS animation timing values
- How to subscribe to ConnectionStateChanged (direct injection vs DashboardNotificationService bridge)
- Whether to use Timer for the 2-3s reconnected confirmation delay

### Deferred Ideas (OUT OF SCOPE)
None — discussion stayed within phase scope.
</user_constraints>

<phase_requirements>
## Phase Requirements

| ID | Description | Research Support |
|----|-------------|------------------|
| RES-03 | Dashboard displays a visible reconnecting banner when SSH is disconnected and retrying | `ConnectionStateChanged` event (fires `false` when disconnected, `true` when reconnected) drives `_isReconnecting` / `_reconnected` flags in `Index.razor`. Banner markup uses existing `error-banner` pattern. CSS transition classes cover slide-down + pulse. |
</phase_requirements>

## Standard Stack

### Core
| Library | Version | Purpose | Why Standard |
|---------|---------|---------|--------------|
| Blazor Server (built-in) | .NET 10 | Component state and rendering | Project's UI framework — already in use |
| bUnit | 2.5.3 | Component rendering tests | Already in test project |
| NSubstitute | 5.3.0 | Mock `ISshConnectionManager` in tests | Already in test project |
| System.Threading.Timer | BCL | 2-3s reconnected confirmation delay | No external dep; already used indirectly in project |

[VERIFIED: codebase grep — NasFanController.Tests.csproj lists bUnit 2.5.3, NSubstitute 5.3.0]

### No new packages needed
All required functionality is in the existing stack. No npm, no JS interop, no new NuGet packages.

## Architecture Patterns

### Recommended Project Structure (no new files needed)
```
src/NasFanController/
├── Pages/
│   └── Index.razor              # ADD: _isReconnecting, _authFailed flags; subscribe ConnectionStateChanged; banner markup
├── Shared/
│   └── MainLayout.razor         # ADD: subscribe ConnectionStateChanged; dot-reconnecting third state
└── wwwroot/css/
    └── site.css                 # ADD: reconnect-banner styles, pulse keyframes, slide-down transition, dot-reconnecting
```

### Pattern 1: ConnectionStateChanged subscription in Index.razor
**What:** Subscribe to `ISshConnectionManager.ConnectionStateChanged` in `OnInitializedAsync`, unsubscribe in `Dispose`. Event fires on background thread — use `InvokeAsync(StateHasChanged)` for thread-safe UI update.

**When to use:** Any time a Blazor component needs to react to a non-UI-thread event from a singleton service.

**Example (from existing codebase pattern):**
```csharp
// Source: established pattern in SshConnectionManagerTests.cs + Index.razor existing structure
protected override Task OnInitializedAsync()
{
    SshManager.ConnectionStateChanged += OnConnectionStateChanged;
    _isConnected = SshManager.IsConnected;
    // ... existing init ...
    return base.OnInitializedAsync();
}

private async void OnConnectionStateChanged(object? sender, bool connected)
{
    try
    {
        if (connected)
        {
            _isConnected = true;
            _isReconnecting = false;
            _reconnectedConfirmation = true;
            await InvokeAsync(StateHasChanged);
            // Start 2-3s timer to clear confirmation
            _confirmationTimer?.Change(2500, Timeout.Infinite);
        }
        else if (SshManager.IsAuthFailed)  // See note below on auth failure detection
        {
            _isConnected = false;
            _isReconnecting = false;
            _authFailed = true;
            await InvokeAsync(StateHasChanged);
        }
        else
        {
            _isConnected = false;
            _isReconnecting = true;
            _reconnectedConfirmation = false;
            await InvokeAsync(StateHasChanged);
        }
    }
    catch (ObjectDisposedException) { }
}

public void Dispose()
{
    Notifications.OnReading -= OnReadingReceived;
    SshManager.ConnectionStateChanged -= OnConnectionStateChanged;
    _confirmationTimer?.Dispose();
    _debounceCts?.Cancel();
    _debounceCts?.Dispose();
}
```
[VERIFIED: existing Index.razor pattern — `async void` event handler + `InvokeAsync(StateHasChanged)` + `ObjectDisposedException` guard already present for `OnReadingReceived`]

### Pattern 2: Distinguishing auth failure vs. transient disconnect
**What:** `ConnectionStateChanged` fires `false` for both auth failure and transient disconnect. The component needs to distinguish them to show the correct banner.

**Current `SshConnectionManager` behavior:**
- Transient disconnect → `OnErrorOccurred` → fires `false`, starts `BeginRetryLoopAsync`
- Auth failure → `BeginRetryLoopAsync` catches `SshAuthenticationException` → fires `false` and returns without scheduling more retries

**Detection approach:** After a `false` event fires, the component cannot directly know whether auth failed from the event alone. Two valid options (Claude's discretion):

1. **Check `IsConnected` + inspect after a tick:** Not reliable — both cases set `_isConnected = false`.
2. **Add `IsAuthFailed` bool property to `ISshConnectionManager`** — set to `true` when `SshAuthenticationException` is caught in `BeginRetryLoopAsync`. This is a clean, minimal surface addition that the component can read. [RECOMMENDED]
3. **Two-event approach:** Add a separate `event EventHandler AuthFailed` to `ISshConnectionManager`. More surface area, not needed for this phase.
4. **Rely on `StartupStatus.HasError`:** `HardwareStartupValidator` already calls `StartupStatus.SetError` when startup fails, and `Index.razor` already renders the `error-banner` from that. But runtime auth failure (mid-session reconnect that fails auth) does NOT go through `HardwareStartupValidator`. For Phase 7's scope (runtime reconnect banner), we'd be expanding StartupStatus responsibility — possible but requires updating SshConnectionManager to inject StartupStatus.

**Recommended:** Option 2 — add `bool IsAuthFailed { get; }` to `ISshConnectionManager` interface (and implement in `SshConnectionManager`). This is the smallest, most explicit addition. Component reads `SshManager.IsAuthFailed` in `OnConnectionStateChanged` when `connected == false` to decide which banner to show. The planner should treat this as a required API addition in `ISshConnectionManager`.

[VERIFIED: ISshConnectionManager interface read — `IsAuthFailed` property does not currently exist. Addition required.]

### Pattern 3: Timer for reconnected confirmation delay
**What:** After reconnect, show "Connected" for 2-3 seconds then hide. Use `System.Threading.Timer` — fires on thread pool, so callback must use `InvokeAsync`.

**Example:**
```csharp
// Source: standard Blazor pattern [ASSUMED — matches BCL Timer + InvokeAsync]
private Timer? _confirmationTimer;

// In OnInitializedAsync:
_confirmationTimer = new Timer(_ =>
{
    _reconnectedConfirmation = false;
    InvokeAsync(StateHasChanged);
}, null, Timeout.Infinite, Timeout.Infinite);

// On reconnect detected:
_reconnectedConfirmation = true;
_confirmationTimer?.Change(2500, Timeout.Infinite); // fire once after 2.5s
await InvokeAsync(StateHasChanged);
```

[VERIFIED: `System.Threading.Timer` with `Timeout.Infinite` period for one-shot behavior is standard BCL pattern. The `InvokeAsync` thread-safety requirement is confirmed by existing `OnReadingReceived` pattern in Index.razor.]

### Pattern 4: MainLayout.razor third dot state
**What:** `MainLayout.razor` currently reads `SshManager.IsConnected` once at render time — it does NOT subscribe to events. For the dot to react to state changes, it needs its own subscription, OR the component must re-render when connection state changes.

**Challenge:** `MainLayout.razor` is a layout component rendered independently from `Index.razor`. It cannot receive state changes from `Index.razor` directly.

**Options:**
1. **Subscribe `MainLayout.razor` to `ConnectionStateChanged`** — inject `ISshConnectionManager`, subscribe in `OnInitialized`, call `StateHasChanged` on event. [RECOMMENDED — same pattern as Index.razor, minimal new code]
2. **Use a shared state singleton** — overkill for a single dot color change.

**Implementation note:** `MainLayout.razor` must also implement `IDisposable` to unsubscribe the event handler.

[VERIFIED: MainLayout.razor source read — currently `@inject ISshConnectionManager SshManager` is already present. Does not currently implement `IDisposable` or subscribe to events.]

### Pattern 5: Banner markup structure (above stats grid in Index.razor)
**What:** Conditional banners above `.stats-grid`, modeled on existing `.error-banner`.

```razor
@* Source: existing Index.razor error-banner pattern, extended for reconnect states *@

@if (_isReconnecting)
{
    <div class="reconnect-banner reconnect-banner--retrying">
        <span class="reconnect-pulse-dot"></span>
        Connection lost — retrying...
    </div>
}
else if (_reconnectedConfirmation)
{
    <div class="reconnect-banner reconnect-banner--connected">
        Connected
    </div>
}
else if (_authFailed)
{
    <div class="reconnect-banner reconnect-banner--auth-failed">
        Authentication failed — check credentials
    </div>
}

@if (Startup.HasError)
{
    <div class="error-banner">
        ...
    </div>
}
```

[VERIFIED: Index.razor read — `Startup.HasError` banner renders independently at top of page. New reconnect banners coexist above it per locked decision.]

### Anti-Patterns to Avoid
- **Polling `IsConnected` on a timer:** The event-driven `ConnectionStateChanged` is already wired — polling would add latency and redundant work.
- **Updating UI state from a non-`InvokeAsync` call:** `ConnectionStateChanged` fires on a background thread. Direct `StateHasChanged()` without `InvokeAsync` will throw in Blazor Server.
- **Forgetting to unsubscribe in `Dispose`:** Both `Index.razor` and `MainLayout.razor` must unsubscribe from `ConnectionStateChanged`. Memory/event leak otherwise. Existing code already demonstrates this pattern via `Notifications.OnReading -= OnReadingReceived`.
- **Using `async Task` for event handlers subscribed to `EventHandler<T>`:** Must use `async void` for C# event handler convention (or a synchronous wrapper that kicks off a task). Existing `OnReadingReceived` uses `async void` — match that pattern.

## Don't Hand-Roll

| Problem | Don't Build | Use Instead | Why |
|---------|-------------|-------------|-----|
| CSS pulse animation | Custom JS animation loop | CSS `@keyframes` + `animation` property | Browser-native, zero JS, already used in dark theme |
| Slide-down transition | JS classList toggling | CSS `transition: max-height, opacity` or `@keyframes` on appear | No JS required in Blazor for pure CSS transitions |
| 2-3s delay before hiding banner | `Task.Delay` on UI thread | `System.Threading.Timer` (one-shot, fires on thread pool) | `Task.Delay` would block the async void handler scope; Timer is the idiomatic approach for non-blocking deferred UI updates |
| State machine tracking | Custom state enum service | Flags (`_isReconnecting`, `_reconnectedConfirmation`, `_authFailed`) in component | Scope is entirely local to the banner component — a service would be over-engineering |

**Key insight:** This is a pure UI phase. All plumbing is in place. The work is wiring existing events to new CSS classes and conditional markup.

## Common Pitfalls

### Pitfall 1: MainLayout not reactive to state changes
**What goes wrong:** The connection dot in `MainLayout.razor` does not update to `dot-reconnecting` because `MainLayout` doesn't subscribe to events — it only reads `IsConnected` at initial render.
**Why it happens:** `MainLayout` is a layout component; `@Body` re-renders don't cause `MainLayout` itself to re-render.
**How to avoid:** Implement `IDisposable` in `MainLayout.razor`, subscribe to `SshManager.ConnectionStateChanged` in `OnInitialized`, call `await InvokeAsync(StateHasChanged)` in the handler. Track a local `_isReconnecting` field.
**Warning signs:** Dot stays green/red but never shows amber during test.

### Pitfall 2: Auth failure scenario shows wrong banner
**What goes wrong:** When `SshAuthenticationException` causes the retry loop to stop, `ConnectionStateChanged` fires `false` — same signal as a transient disconnect. Without distinguishing them, the UI shows "Connection lost — retrying..." indefinitely with a pulsing dot, which is incorrect (retry has stopped).
**Why it happens:** `ConnectionStateChanged(false)` is used for both auth failure and transient disconnect.
**How to avoid:** Add `IsAuthFailed` to `ISshConnectionManager`, set it to `true` in `BeginRetryLoopAsync` when `SshAuthenticationException` is caught. Component checks this flag before deciding which banner to show.
**Warning signs:** After injecting auth failure in bUnit test, banner reads "retrying..." instead of "Authentication failed".

### Pitfall 3: Timer callback throws because component is disposed
**What goes wrong:** Timer fires 2.5s after reconnect, but the user has navigated away. `InvokeAsync(StateHasChanged)` on a disposed component throws `ObjectDisposedException`.
**Why it happens:** `Timer` is not automatically cancelled when component is disposed.
**How to avoid:** Dispose the `Timer` in `Dispose()`. Also wrap the timer callback body in `try { } catch (ObjectDisposedException) { }` as a safety net — same pattern as existing `OnReadingReceived`.
**Warning signs:** Intermittent `ObjectDisposedException` in logs during navigation.

### Pitfall 4: DimClass not covering the reconnecting phase
**What goes wrong:** Cards become undimmed during the reconnecting phase because `_isConnected` is updated by `OnReadingReceived` (which checks `SshManager.IsConnected`) and a reading might briefly succeed before the reconnect fully stabilizes.
**Why it happens:** `OnReadingReceived` already updates `_isConnected = SshManager.IsConnected`, which could overwrite the flag set by `OnConnectionStateChanged`.
**How to avoid:** Update `DimClass` to check `_isConnected && !_isReconnecting` — cards should stay dimmed throughout the entire reconnect cycle per locked decision. Current: `private string DimClass => _isConnected ? "" : "disconnected-dimmed";` needs updating.
**Warning signs:** Cards briefly flash undimmed during the reconnect cycle.

### Pitfall 5: bUnit cannot raise `EventHandler<bool>` on NSubstitute substitute
**What goes wrong:** NSubstitute cannot raise events on interface substitutes directly with `Raise.Event<EventHandler<bool>>()` in all versions.
**Why it happens:** NSubstitute's event raising syntax requires the event type to match the invocation helper.
**How to avoid:** Use the correct NSubstitute event raising syntax:
```csharp
// Source: NSubstitute docs [ASSUMED — standard NSubstitute pattern for EventHandler<T>]
ssh.ConnectionStateChanged += Raise.EventWith(ssh, false);
```
Or expose a test helper `Action` via the substitute setup. Verify the exact syntax works by running the test — bUnit's `WaitForState` handles the async rendering cycle.
**Warning signs:** Tests compile but event is never received by component.

## Code Examples

Verified patterns from existing codebase:

### CSS pulse animation (to add to site.css)
```css
/* Source: CSS standard [ASSUMED — @keyframes pulse is universal CSS] */
@keyframes reconnect-pulse {
    0%, 100% { opacity: 1; }
    50%       { opacity: 0.4; }
}

.reconnect-pulse-dot {
    display: inline-block;
    width: 8px;
    height: 8px;
    border-radius: 50%;
    background: var(--temp-orange);
    animation: reconnect-pulse 1.2s ease-in-out infinite;
    margin-right: 0.5rem;
    vertical-align: middle;
}

.dot-reconnecting {
    background: var(--temp-orange);
    animation: reconnect-pulse 1.2s ease-in-out infinite;
}
```

### CSS slide-down banner transition
```css
/* Source: CSS standard [ASSUMED] */
.reconnect-banner {
    border-radius: 8px;
    padding: 0.75rem 1.25rem;
    margin: 0.75rem auto;
    max-width: 600px;
    display: flex;
    align-items: center;
    font-size: 0.95rem;
    font-weight: 500;
    animation: slide-down-fade 0.25s ease-out;
}

@keyframes slide-down-fade {
    from { opacity: 0; transform: translateY(-8px); }
    to   { opacity: 1; transform: translateY(0); }
}

.reconnect-banner--retrying {
    background: var(--warning-bg);
    border: 1px solid var(--temp-orange);
    color: var(--temp-orange);
}

.reconnect-banner--connected {
    background: rgba(81, 207, 102, 0.12);
    border: 1px solid var(--temp-green);
    color: var(--temp-green);
}

.reconnect-banner--auth-failed {
    background: rgba(255, 107, 107, 0.15);
    border: 1px solid var(--temp-red);
    color: var(--temp-red);
}
```

### ISshConnectionManager interface addition
```csharp
// Source: ISshConnectionManager.cs read [VERIFIED]
// Add to ISshConnectionManager:

/// <summary>
/// True when the most recent connection failure was an authentication error.
/// Set permanently when SshAuthenticationException is caught in BeginRetryLoopAsync.
/// </summary>
bool IsAuthFailed { get; }
```

### bUnit test pattern for ConnectionStateChanged event
```csharp
// Source: existing WarningBannerTests.cs and DashboardLayoutTests.cs patterns
// [VERIFIED: existing bUnit setup; event raise syntax [ASSUMED for NSubstitute Raise.EventWith]]

[Fact]
public async Task ReconnectBanner_Visible_WhenConnectionStateChangedFiresFalse()
{
    RegisterServices(isConnected: true);
    var ssh = Services.GetRequiredService<ISshConnectionManager>();

    var cut = Render<NasFanController.Pages.Index>();
    await cut.InvokeAsync(() => Task.CompletedTask);

    // Simulate disconnect
    ssh.IsConnected.Returns(false);
    ssh.IsAuthFailed.Returns(false);
    ssh.ConnectionStateChanged += Raise.EventWith(ssh, false);

    cut.WaitForState(() => cut.Markup.Contains("reconnect-banner--retrying"));

    Assert.Contains("Connection lost", cut.Find(".reconnect-banner--retrying").TextContent);
}
```

## State of the Art

| Old Approach | Current Approach | When Changed | Impact |
|--------------|------------------|--------------|--------|
| Polling `IsConnected` on a timer | Event-driven via `ConnectionStateChanged` | Phase 6 | No polling needed — event fires immediately on disconnect/reconnect |
| `Startup.HasError` for all errors | `Startup.HasError` for startup only; runtime banner for runtime disconnect | Phase 7 | Cleaner separation of startup vs. runtime error state |

**No deprecated approaches applicable to this phase.**

## Assumptions Log

| # | Claim | Section | Risk if Wrong |
|---|-------|---------|---------------|
| A1 | NSubstitute event raising syntax: `Raise.EventWith(ssh, false)` works for `EventHandler<bool>` | Code Examples | Tests fail to compile or raise event — need to adjust syntax to `Raise.Event<EventHandler<bool>>(ssh, false)` or similar |
| A2 | `System.Threading.Timer` with `Timeout.Infinite` period is the idiomatic one-shot timer pattern in .NET | Architecture Patterns / Don't Hand-Roll | Functionally correct but planner could also use `Task.Delay` in a fire-and-forget async method — both work |
| A3 | CSS `@keyframes` slide-down animation timing values (0.25s, 1.2s) | Code Examples | CSS values are discretionary (per CONTEXT.md) — exact values are not locked |
| A4 | `ISshConnectionManager.IsAuthFailed` is the recommended way to distinguish auth failure from transient failure | Architecture Patterns | If planner prefers two separate events (`AuthFailed` / `Disconnected`) or StartupStatus injection, the approach changes |

## Open Questions (RESOLVED)

1. **`IsAuthFailed` vs. separate `AuthFailed` event**
   - What we know: `ConnectionStateChanged(false)` fires for both auth failure and transient disconnect
   - What's unclear: The planner has discretion on the implementation approach
   - Recommendation: `bool IsAuthFailed { get; }` property is smallest surface area change; planner should confirm before implementing ISshConnectionManager interface change
   - RESOLVED: Plan 07-01 Task 1 implements `IsAuthFailed` as a bool property on ISshConnectionManager/SshConnectionManager — smallest surface area approach adopted

2. **`MainLayout.razor` needs `IDisposable` — test coverage**
   - What we know: `DashboardLayoutTests.cs` tests `MainLayout` rendering but not event subscription/disposal
   - What's unclear: TEST-07 scope — does it cover `MainLayout` dot state or only `Index.razor` banner?
   - Recommendation: Add a `DashboardLayoutTests` case for `dot-reconnecting` class appearing when `ConnectionStateChanged` fires; dispose test confirms no leak
   - RESOLVED: Plan 07-01 Task 3 adds IDisposable to MainLayout, Plan 07-02 Task 2 extends DashboardLayoutTests with dot-reconnecting assertions

## Environment Availability

Step 2.6: SKIPPED (no external dependencies — pure Blazor/CSS/bUnit work using already-installed .NET 10 and existing test infrastructure).

Current test suite: 134 tests passing (verified 2026-04-12).

## Validation Architecture

### Test Framework
| Property | Value |
|----------|-------|
| Framework | xUnit 2.9.3 + bUnit 2.5.3 |
| Config file | none (default xUnit discovery) |
| Quick run command | `dotnet test tests/NasFanController.Tests/ --filter "Category=Unit" --no-build` |
| Full suite command | `dotnet test tests/NasFanController.Tests/ --no-build` |

### Phase Requirements → Test Map

| Req ID | Behavior | Test Type | Automated Command | File Exists? |
|--------|----------|-----------|-------------------|-------------|
| RES-03 | Reconnecting banner visible when `ConnectionStateChanged` fires `false` (transient) | bUnit | `dotnet test --filter "FullyQualifiedName~ReconnectBannerTests" --no-build` | No — Wave 0 gap |
| RES-03 | Banner disappears when `ConnectionStateChanged` fires `true` (reconnected) | bUnit | same | No — Wave 0 gap |
| RES-03 | "Connected" confirmation shown for 2-3s then removed | bUnit | same | No — Wave 0 gap |
| RES-03 | Auth failure shows permanent red banner, not retrying banner | bUnit | same | No — Wave 0 gap |
| RES-03 | `dot-reconnecting` class applied to connection dot in `MainLayout` | bUnit | `dotnet test --filter "FullyQualifiedName~DashboardLayoutTests" --no-build` | Yes (file exists, test to ADD) |
| RES-03 | Cards remain dimmed (`disconnected-dimmed`) during reconnect cycle | bUnit | same | No — Wave 0 gap |

### Sampling Rate
- **Per task commit:** `dotnet test tests/NasFanController.Tests/ --filter "FullyQualifiedName~ReconnectBannerTests|FullyQualifiedName~DashboardLayoutTests" --no-build`
- **Per wave merge:** `dotnet test tests/NasFanController.Tests/ --no-build`
- **Phase gate:** Full suite green (currently 134 tests) before `/gsd-verify-work`

### Wave 0 Gaps
- [ ] `tests/NasFanController.Tests/Components/ReconnectBannerTests.cs` — covers all RES-03 banner behaviors
- [ ] Add 1-2 test cases to existing `tests/NasFanController.Tests/Components/DashboardLayoutTests.cs` — covers `dot-reconnecting` and `MainLayout` disposal

## Security Domain

No security-relevant changes in this phase. All changes are:
- Pure UI state display (read-only rendering of existing connection state)
- No user input accepted
- No new endpoints, no new auth paths, no data persistence
- CSS animations and Blazor component re-renders only

ASVS categories V2, V3, V4, V6 do not apply. V5 (input validation) does not apply — no new inputs introduced.

## Sources

### Primary (HIGH confidence)
- Codebase: `src/NasFanController/Infrastructure/ISshConnectionManager.cs` — interface definition, `ConnectionStateChanged` event signature
- Codebase: `src/NasFanController/Infrastructure/SshConnectionManager.cs` — how and when `ConnectionStateChanged` fires
- Codebase: `src/NasFanController/Pages/Index.razor` — all existing component patterns (injection, event subscription, `DimClass`, `InvokeAsync(StateHasChanged)`, `async void` handlers, `ObjectDisposedException` guard)
- Codebase: `src/NasFanController/Shared/MainLayout.razor` — current dot rendering, no event subscription
- Codebase: `src/NasFanController/wwwroot/css/site.css` — all CSS variables, existing `.error-banner`, `.disconnected-dimmed`, `.dot-connected`, `.dot-disconnected`
- Codebase: `tests/NasFanController.Tests/Components/` — all existing bUnit test patterns, `TestContext`, NSubstitute setup

### Secondary (MEDIUM confidence)
- `tests/NasFanController.Tests/NasFanController.Tests.csproj` — bUnit 2.5.3, NSubstitute 5.3.0 confirmed [VERIFIED: file read]

### Tertiary (LOW confidence)
- NSubstitute event raise syntax (`Raise.EventWith`) — standard documented pattern [ASSUMED: matches NSubstitute 5.x API, not verified via Context7 in this session]
- `System.Threading.Timer` one-shot pattern — standard BCL [ASSUMED: well-known .NET pattern]
- CSS `@keyframes` animation values — [ASSUMED: standard CSS, exact values are discretionary per CONTEXT.md]

## Metadata

**Confidence breakdown:**
- Standard stack: HIGH — all packages confirmed from csproj files; no new packages needed
- Architecture: HIGH — all integration points verified by reading actual source files; patterns derived directly from existing code
- Pitfalls: HIGH — derived from direct code analysis (e.g., MainLayout not subscribing to events is factual observation, not assumption)
- CSS patterns: MEDIUM — variable names verified from site.css; animation timing values assumed (discretionary)
- bUnit event syntax: MEDIUM — NSubstitute pattern standard but not verified via Context7

**Research date:** 2026-04-12
**Valid until:** 2026-05-12 (stable stack — Blazor .NET 10 + bUnit 2.5.3)
