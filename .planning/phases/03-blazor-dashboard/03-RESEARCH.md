# Phase 3: Blazor Dashboard - Research

**Researched:** 2026-03-04
**Domain:** Blazor Server, SignalR push, SVG sparklines, CSS dark theme
**Confidence:** HIGH

---

<user_constraints>
## User Constraints (from CONTEXT.md)

### Locked Decisions

**Dashboard layout:**
- Remove default Blazor sidebar/nav — single-page app with no navigation
- Minimal header bar: app title + TrueNAS hostname + connection status indicator (colored dot)
- Below header: 2x2 card grid on desktop (temp + CPU top row, RPM + fan control bottom row)
- On mobile: cards stack into a single column
- Each stat card contains: prominent current value + embedded sparkline chart inside the card

**Dark theme:**
- TrueNAS SCALE-inspired dark color palette (dark grays/blues)
- Consistent with the NAS context — feels familiar to TrueNAS users
- Temperature color-coding: green < 50C, orange < 70C, red >= 70C (per MON-02)

**Sparkline charts:**
- Embedded inside each stat card (temp, CPU usage, fan RPM) — not separate sections
- Line chart with semi-transparent gradient area fill below the line
- Small Y-axis min/max labels for scale context, no tooltips
- Temperature sparkline: color-coded line matching threshold colors (green/orange/red as value changes)
- CPU usage and fan RPM sparklines: fixed accent color
- ~100 data points from CircularBuffer, scrolling in real-time as new data arrives via SignalR

**Fan control panel:**
- Large prominent PWM number displayed above the slider
- Slider range 30-255 (floor enforced in UI, backend clamps as safety net)
- Debounced auto-apply ~500ms — no submit button needed
- Low-speed warning (PWM < 40): warning banner inside the fan control card, below the slider
- "Restore Auto" button: immediate action, no confirmation dialog
- After restoring auto mode: slider becomes disabled/grayed out
- "Switch to Manual" button appears when in auto mode — clicking it re-enables the slider and sets pwm1_enable=1

**SSH disconnect behavior:**
- Header connection dot turns red when SSH is disconnected
- All stat values show last known values in a grayed/dimmed style (not '--' placeholders)
- All controls disabled (slider, Restore Auto button) while disconnected
- On reconnect: silent resume — dot goes green, values start updating, controls re-enable. No toast
- Hostname displayed next to status dot in header

**Architecture:**
- No REST API — Blazor components call injected services directly via DI
- No separate JavaScript SignalR client — Blazor Server already runs over SignalR

### Claude's Discretion
- Chart library/technology choice (JS interop library vs pure SVG)
- Exact CSS color values for the TrueNAS-inspired dark theme
- Sparkline animation and transition behavior
- Exact spacing, typography, and card sizing
- SignalR hub implementation details
- Error handling for edge cases not covered above

### Deferred Ideas (OUT OF SCOPE)
None — discussion stayed within phase scope

</user_constraints>

---

<phase_requirements>
## Phase Requirements

| ID | Description | Research Support |
|----|-------------|-----------------|
| MON-01 | CPU temperature in Celsius, updated every 2-3 seconds via SignalR push | SignalR notification service broadcasts SystemReading from MonitoringService; component subscribes and calls InvokeAsync(StateHasChanged) |
| MON-02 | CPU temperature display color-coded: green < 50C, orange < 70C, red >= 70C | CSS class switching via C# computed property in component code-behind |
| MON-03 | CPU usage percentage, updated every 2-3 seconds | Same SignalR push path as MON-01 |
| MON-04 | Fan speed in RPM, updated every 2-3 seconds | Same SignalR push path as MON-01 |
| MON-05 | Rolling 5-minute sparkline chart for CPU temperature | Pure SVG polyline component computed from CircularBuffer snapshot |
| MON-06 | Rolling 5-minute sparkline chart for CPU usage | Same SVG component pattern as MON-05 |
| MON-07 | Rolling 5-minute sparkline chart for fan RPM | Same SVG component pattern as MON-05 |
| FAN-03 | Warning banner when fan speed set below PWM 40 | Conditional Blazor markup block, threshold check in component |
| SAFE-03 | "Restore Auto" button in dashboard UI calls fan service via DI | IFanControlService already injectable; SafetyLifecycleService handles pwm1_enable; need new method or direct ISysfsReader call for pwm1_enable=2 on demand |
| UI-01 | Dark theme suitable for homelab/server room use | CSS custom properties in site.css + component isolation files; TrueNAS SCALE palette |
| UI-02 | Responsive, usable on mobile devices | CSS Grid with auto-fill columns; media query for single-column breakpoint |
| UI-03 | All monitoring values and charts in single-page layout | Single Index.razor page replacing placeholder; MainLayout replaced with minimal header layout |
| UI-04 | Real-time updates via SignalR, no client-side polling | Singleton notification service raises C# event; component subscribes in OnInitialized; InvokeAsync(StateHasChanged) triggers re-render |

</phase_requirements>

---

## Summary

Phase 3 builds the Blazor Server dashboard on top of the complete service layer from Phases 1-2 and 02.1. The existing infrastructure is largely complete: `CircularBuffer<SystemReading>` holds 100 data points, `MonitoringService` polls every 3 seconds, `IFanControlService` handles PWM writes, `ISshConnectionManager.IsConnected` exposes connection state, and `Program.cs` already registers Blazor Server with `MapBlazorHub()`.

The two key architectural decisions are: (1) **do not create a new SignalR hub or JavaScript SignalR client** — instead use a singleton C# notification service that Blazor components subscribe to directly (Blazor Server runs over SignalR internally; a separate hub would be redundant); (2) **use pure SVG sparklines rendered in Razor** — no JavaScript charting library, no JS interop, fully server-rendered with automatic re-render when data arrives. This keeps the dependency footprint minimal and the implementation entirely in C#.

The main technical challenges in this phase are correct thread-safe component updates (all `StateHasChanged` calls from background events must be wrapped in `InvokeAsync`), the debounced slider (cancel-and-restart `CancellationTokenSource` pattern), and SVG coordinate normalization (mapping data values to the SVG viewBox coordinate space).

**Primary recommendation:** Implement a `DashboardNotificationService` singleton with a C# `event Action<SystemReading>` that `MonitoringService` raises after each buffer write; Blazor components subscribe in `OnInitialized` and unsubscribe in `Dispose`; SVG sparklines are pure Razor SVG elements with C# coordinate math; debounce uses a `CancellationTokenSource` per slider interaction.

---

## Standard Stack

### Core

| Library | Version | Purpose | Why Standard |
|---------|---------|---------|--------------|
| Microsoft.AspNetCore.Components (built-in) | .NET 10 | Blazor Server component model, lifecycle, DI | Already in project; the framework itself |
| Microsoft.AspNetCore.SignalR (built-in) | .NET 10 | Underlying transport for Blazor Server push | Already registered via `AddServerSideBlazor()` |
| System.Threading (built-in) | .NET 10 | `CancellationTokenSource` for debounce timer | No extra dependency; BCL |
| Bootstrap 5 (already in wwwroot) | 5.x | Responsive grid layout, slider base styles | Already present in `wwwroot/css/bootstrap/` |

### Supporting (no new packages required)

| Library | Version | Purpose | When to Use |
|---------|---------|---------|-------------|
| bUnit | 2.5.3 | Unit-test Blazor component rendering and interactions | Wave 0 — add to test project for component tests |
| NSubstitute | 5.3.0 (already) | Mock injected services in component tests | Already installed; same mock library as other tests |

### Alternatives Considered

| Instead of | Could Use | Tradeoff |
|------------|-----------|----------|
| Pure SVG sparklines | Chart.js via JS interop (Chartist.js, ApexCharts, Blazor-ApexCharts) | JS interop adds JS dependency, more complex lifecycle (OnAfterRenderAsync), more surface area for bugs. Pure SVG is 50-70 lines of C# math, zero JS, fully server-rendered. |
| C# notification service event | Full IHubContext<THub> broadcast to Blazor component via JS SignalR client | Blazor Server already runs over SignalR; a secondary hub requires adding `builder.Services.AddSignalR()`, a Hub class, a JS client hub connection, and JS interop. The notification service approach is simpler and supported by Microsoft docs for same-process Blazor Server. |
| CancellationTokenSource debounce | `System.Timers.Timer` debounce | CancellationTokenSource is cleaner: cancels the async delay task directly; no Timer.Elapsed async-void handler; no IDisposable timer to track. |

**Installation:** No new NuGet packages required for the main project. For test project only:

```bash
dotnet add tests/NasFanController.Tests/NasFanController.Tests.csproj package bunit --version 2.5.3
```

---

## Architecture Patterns

### Recommended Project Structure

```
src/NasFanController/
├── Hubs/                      # (optional) SignalR Hub class if needed for future non-Blazor clients
│                              # For this phase: NOT needed — use notification service instead
├── Services/
│   ├── DashboardNotificationService.cs   # NEW: singleton, raises event after each reading
│   ├── MonitoringService.cs              # MODIFY: call notification service after buffer write
│   └── ...
├── Pages/
│   └── Index.razor            # REPLACE placeholder with full dashboard
├── Shared/
│   ├── MainLayout.razor       # REPLACE default layout with minimal header layout
│   └── NavMenu.razor          # DELETE or leave empty (navigation removed)
├── Components/                # NEW folder for reusable Blazor components
│   └── SparklineChart.razor   # Reusable pure-SVG sparkline
└── wwwroot/css/
    └── site.css               # REPLACE with dark theme CSS custom properties
```

### Pattern 1: Singleton Notification Service (push stats to components)

**What:** A C# singleton service that MonitoringService calls after each buffer write. Blazor components subscribe to its event in `OnInitialized` and call `InvokeAsync(StateHasChanged)` to trigger re-render.

**When to use:** Any time a background service needs to push data to Blazor Server components in the same process. This is the recommended approach per Microsoft docs for same-process Blazor Server — avoids creating a redundant SignalR hub.

**Example:**

```csharp
// Source: Microsoft docs pattern, swimburger.net/blog/dotnet/pushing-ui-changes-from-blazor-server-to-browser-on-server-raised-events
// Services/DashboardNotificationService.cs
namespace NasFanController.Services;

public sealed class DashboardNotificationService
{
    // Raised on the MonitoringService background thread after each buffer write
    public event Action<SystemReading>? OnReading;

    public void NotifyReading(SystemReading reading) => OnReading?.Invoke(reading);
}
```

```csharp
// Services/MonitoringService.cs  — add DashboardNotificationService dependency
// After _buffer.Add(reading); add:
_notification.NotifyReading(reading);
```

```razor
@* Pages/Index.razor — component subscription *@
@implements IDisposable
@inject DashboardNotificationService Notifications

@code {
    private SystemReading? _latest;

    protected override void OnInitialized()
    {
        Notifications.OnReading += OnReadingReceived;
    }

    private async void OnReadingReceived(SystemReading reading)
    {
        _latest = reading;
        // MUST use InvokeAsync — this fires on the MonitoringService thread, not the renderer thread
        await InvokeAsync(StateHasChanged);
    }

    public void Dispose()
    {
        Notifications.OnReading -= OnReadingReceived;  // prevent memory leak
    }
}
```

**CRITICAL:** Always use `InvokeAsync(StateHasChanged)` — not bare `StateHasChanged()` — when calling from outside the renderer's synchronization context (i.e., from a background service callback). Calling `StateHasChanged()` directly from a non-renderer thread throws an exception.

### Pattern 2: Pure SVG Sparkline Component

**What:** A Razor component that accepts a `double[]` data array and renders a pure SVG `<polyline>` with an `<linearGradient>` area fill. No JavaScript, no JS interop.

**When to use:** Whenever a small inline line chart is needed. All coordinate math is in C#; Blazor's re-render mechanism automatically redraws when `@Data` parameter changes.

**Example:**

```razor
@* Components/SparklineChart.razor *@
<svg viewBox="0 0 @Width @Height" xmlns="http://www.w3.org/2000/svg" style="width:100%;height:60px">
    <defs>
        <linearGradient id="grad-@_id" x1="0" x2="0" y1="0" y2="1">
            <stop offset="0%" stop-color="@Color" stop-opacity="0.4"/>
            <stop offset="100%" stop-color="@Color" stop-opacity="0"/>
        </linearGradient>
    </defs>
    @if (Data != null && Data.Length > 1)
    {
        <polygon points="@AreaPoints" fill="url(#grad-@_id)" />
        <polyline points="@LinePoints" fill="none" stroke="@Color" stroke-width="1.5" stroke-linejoin="round"/>
    }
</svg>

@code {
    private static int _idCounter;
    private readonly int _id = System.Threading.Interlocked.Increment(ref _idCounter);

    [Parameter] public double[]? Data { get; set; }
    [Parameter] public string Color { get; set; } = "#4dabf7";
    [Parameter] public int Width { get; set; } = 200;
    [Parameter] public int Height { get; set; } = 60;
    [Parameter] public double? MinOverride { get; set; }  // null = auto from data
    [Parameter] public double? MaxOverride { get; set; }

    private string LinePoints => ComputePoints(false);
    private string AreaPoints => ComputePoints(true);

    private string ComputePoints(bool asArea)
    {
        if (Data == null || Data.Length < 2) return string.Empty;
        double min = MinOverride ?? Data.Min();
        double max = MaxOverride ?? Data.Max();
        if (max == min) { min -= 1; max += 1; }
        var pts = new System.Text.StringBuilder();
        if (asArea) pts.Append($"{0},{Height} ");
        for (int i = 0; i < Data.Length; i++)
        {
            double x = (double)i / (Data.Length - 1) * Width;
            double y = Height - ((Data[i] - min) / (max - min)) * Height;
            pts.Append($"{x:F1},{y:F1} ");
        }
        if (asArea) pts.Append($"{Width},{Height}");
        return pts.ToString().Trim();
    }
}
```

**Notes on gradient IDs:** SVG gradient IDs are global in the browser DOM. If multiple `SparklineChart` components use the same `id="grad"`, they share the gradient. Use the static counter `_id` to generate unique IDs per component instance. (Confirmed pitfall from SVG-in-Blazor usage.)

### Pattern 3: Debounced Slider (CancellationTokenSource)

**What:** On each slider `@oninput` event, cancel the previous pending task and start a new 500ms delay. If the delay completes without cancellation, apply the PWM value.

**When to use:** Any auto-apply input where you want to wait for the user to stop moving before firing an action.

**Example:**

```csharp
// Source: blog.jeremylikness.com/blog/an-easier-blazor-debounce/  (adapted)
private int _pwmValue = 128;
private CancellationTokenSource? _debounceCts;

private async Task OnSliderInput(ChangeEventArgs e)
{
    if (!int.TryParse(e.Value?.ToString(), out var newValue)) return;
    _pwmValue = newValue;
    StateHasChanged();  // update the prominent PWM number immediately

    // Cancel any pending debounce and start a fresh one
    _debounceCts?.Cancel();
    _debounceCts?.Dispose();
    _debounceCts = new CancellationTokenSource();
    var ct = _debounceCts.Token;

    try
    {
        await Task.Delay(500, ct);
        await FanControl.SetPwmAsync(_pwmValue);
    }
    catch (OperationCanceledException)
    {
        // User moved slider again — do nothing
    }
}
```

**Dispose:** Call `_debounceCts?.Dispose()` in the component's `Dispose()` method.

### Pattern 4: Temperature Color CSS Class Switching

```csharp
private string TempColorClass => _latest?.CpuTempCelsius switch
{
    < 50 => "temp-green",
    < 70 => "temp-orange",
    _    => "temp-red"
};
```

```css
/* In site.css or component .razor.css */
.temp-green  { color: #51cf66; }
.temp-orange { color: #ff922b; }
.temp-red    { color: #ff6b6b; }
```

### Pattern 5: Fan Mode State (Auto/Manual)

The UI needs to know if the fan is in auto mode (pwm1_enable=2) or manual mode (pwm1_enable=1). `SafetyLifecycleService` writes pwm1_enable but does not expose current state. The dashboard component needs a way to:
1. Set pwm1_enable=2 (Restore Auto) on demand
2. Set pwm1_enable=1 (Switch to Manual) on demand
3. Know current pwm1_enable value

**Recommended approach:** Add `RestoreAutoAsync()` and `SetManualAsync()` methods to `IFanControlService`, plus a `GetPwmEnableAsync()` method. These call `ISysfsReader` directly on `HardwareOptions.PwmEnablePath`. The dashboard component tracks the mode locally after each call and on initial load.

### Anti-Patterns to Avoid

- **Bare StateHasChanged() from background callback:** Always `await InvokeAsync(StateHasChanged)`. Direct call from non-renderer thread throws InvalidOperationException.
- **async void component event handlers without try/catch:** `OnReadingReceived` is `async void` (required for event subscription). Unhandled exceptions in async void crash the circuit. Always wrap in try/catch.
- **Creating a secondary SignalR hub for Blazor Server internal push:** Blazor Server already uses SignalR internally. A second hub adds complexity for zero benefit in a same-process scenario.
- **Duplicate SVG gradient IDs:** Multiple SparklineChart instances on the same page will clash on `id="grad"` — use per-instance unique IDs.
- **Forgetting to unsubscribe from singleton events in Dispose:** The singleton `DashboardNotificationService` outlives the component. Not unsubscribing causes memory leaks and ghost callbacks after the user navigates away.
- **Setting `_pwmValue` from SignalR update while user is dragging slider:** If the component updates `_pwmValue` from incoming readings while the debounce is pending, it overwrites what the user set. Separate state: `_displayPwm` for the slider (user-controlled), `_lastReadPwm` for the latest reading from the buffer.

---

## Don't Hand-Roll

| Problem | Don't Build | Use Instead | Why |
|---------|-------------|-------------|-----|
| Thread-safe component re-render from background thread | Custom synchronization | `await InvokeAsync(StateHasChanged)` | Framework-provided, handles all Blazor Server threading; bare StateHasChanged throws |
| Debounce logic | Manual timer management with bool flags | CancellationTokenSource cancel-and-restart | Cleaner cancellation, no async-void Timer.Elapsed, no IDisposable timer tracking |
| SVG coordinate normalization | Ad-hoc pixel math | Systematic min/max normalization with guard for equal values | Edge cases: all-same values, empty buffer, single point — must guard all |
| Component-level CSS scoping | Global class naming conventions | `.razor.css` CSS isolation files | Built-in, zero-config, guaranteed no cross-component style leakage |
| Fan mode state persistence | In-memory flags only | Read-then-cache: read pwm1_enable on component init, update on each user action | State must reflect what's actually on the hardware, not just what the UI thinks |

**Key insight:** The most common source of bugs in Blazor Server real-time UIs is calling `StateHasChanged` from the wrong thread. The framework does not make this obvious — it throws at runtime, not compile time. Every background callback must go through `InvokeAsync`.

---

## Common Pitfalls

### Pitfall 1: StateHasChanged from Wrong Thread

**What goes wrong:** Component crashes with `InvalidOperationException: The current thread is not associated with the Dispatcher` or similar.
**Why it happens:** `OnReadingReceived` fires on the `MonitoringService` PeriodicTimer thread, not the Blazor renderer's synchronization context.
**How to avoid:** Always `await InvokeAsync(StateHasChanged)` — never bare `StateHasChanged()` — in any callback that originates from a background service or non-UI thread.
**Warning signs:** Works fine in development with a single user, crashes intermittently under load.

### Pitfall 2: Memory Leak from Singleton Event Subscription

**What goes wrong:** After a browser tab reload, old component instances remain alive in memory and continue receiving events.
**Why it happens:** `DashboardNotificationService` is a singleton. It holds a reference to each component's `OnReadingReceived` delegate. If `Dispose()` is not called, the component is never garbage collected.
**How to avoid:** Implement `IDisposable` on the component, add `@implements IDisposable`, and unsubscribe the delegate in `Dispose()`.
**Warning signs:** Memory grows over time; server CPU climbs as ghost components process events.

### Pitfall 3: Duplicate SVG Gradient IDs

**What goes wrong:** The sparkline charts display the wrong gradient color, or all three use the same color.
**Why it happens:** SVG `<linearGradient id="grad">` IDs are scoped to the HTML document, not the SVG element. Multiple components with `id="grad"` collide.
**How to avoid:** Generate a unique ID per component instance using a static counter or `Guid.NewGuid()`.
**Warning signs:** Two sparklines showing identical gradients despite different `Color` parameters.

### Pitfall 4: Slider State Race Between User and Data Push

**What goes wrong:** User drags slider to 200, then a new reading arrives and resets the slider to 128 (the actual current PWM).
**Why it happens:** Component uses a single `_pwmValue` field for both the slider binding and the reading display.
**How to avoid:** Use separate fields: `_sliderValue` (user-controlled, only updated on user input), `_lastReadPwm` (updated from incoming readings). Only update `_sliderValue` from readings when the user is not actively editing (i.e., no pending debounce).
**Warning signs:** Slider "snaps back" while user is dragging.

### Pitfall 5: async void Event Handler Without Error Handling

**What goes wrong:** An exception in `OnReadingReceived` (which must be `async void`) crashes the Blazor circuit silently or noisily.
**Why it happens:** `async void` exceptions are not awaitable; unhandled ones propagate to the thread pool and can crash the process or the circuit.
**How to avoid:** Wrap `async void` event handlers in try/catch. Log exceptions via `ILogger`.
**Warning signs:** Page goes blank; browser shows "Reconnecting..."

### Pitfall 6: pwm1_enable Read at Startup

**What goes wrong:** Dashboard shows "Auto" mode but the fan is actually in manual mode (pwm1_enable=1) because `SafetyLifecycleService` set it on startup.
**Why it happens:** Component infers mode from its own previous action, not from reading the actual hardware state.
**How to avoid:** Read `pwm1_enable` via `ISysfsReader` during `OnInitializedAsync` to get the true hardware state.
**Warning signs:** Mode indicator shows wrong state after container restart.

---

## Code Examples

### Registration in Program.cs

```csharp
// Source: Microsoft docs - Host ASP.NET Core SignalR in background services
// learn.microsoft.com/en-us/aspnet/core/signalr/background-services

// Add after existing service registrations in Program.cs:
builder.Services.AddSingleton<DashboardNotificationService>();

// No new MapHub needed — Blazor Server already has MapBlazorHub()
// No AddSignalR() needed — AddServerSideBlazor() includes it
```

### MonitoringService Modification

```csharp
// Inject DashboardNotificationService alongside existing dependencies:
public MonitoringService(
    ISysfsReader sysfs,
    IOptions<HardwareOptions> options,
    CircularBuffer<SystemReading> buffer,
    DashboardNotificationService notifications,
    ILogger<MonitoringService> logger)

// After _buffer.Add(reading); in SampleAsync:
_notification.NotifyReading(reading);
```

### IFanControlService Extension for Mode Control

```csharp
// IFanControlService.cs — add:
Task RestoreAutoAsync(CancellationToken ct = default);   // writes pwm1_enable=2
Task SetManualAsync(CancellationToken ct = default);     // writes pwm1_enable=1
Task<int> GetPwmEnableAsync(CancellationToken ct = default); // reads pwm1_enable
```

### Minimal Header Layout (MainLayout.razor replacement)

```razor
@inherits LayoutComponentBase
@inject ISshConnectionManager SshManager
@inject IOptions<SshOptions> SshOptions

<div class="dashboard-root">
    <header class="app-header">
        <span class="app-title">NAS Fan Controller</span>
        <span class="host-info">
            <span class="connection-dot @(SshManager.IsConnected ? "dot-connected" : "dot-disconnected")"></span>
            @SshOptions.Value.Host
        </span>
    </header>
    <main class="dashboard-main">
        @Body
    </main>
</div>
```

### CSS Grid Responsive Card Layout

```css
/* site.css — replace content with dark theme + grid */
:root {
    --bg-primary:    #1a1d23;
    --bg-card:       #242832;
    --bg-card-hover: #2c3040;
    --text-primary:  #e8eaf0;
    --text-muted:    #8890a4;
    --accent:        #4dabf7;
    --border:        #2e3446;
    --temp-green:    #51cf66;
    --temp-orange:   #ff922b;
    --temp-red:      #ff6b6b;
    --warning-bg:    rgba(255, 146, 43, 0.15);
}

html, body { background: var(--bg-primary); color: var(--text-primary); margin: 0; }

.stats-grid {
    display: grid;
    grid-template-columns: repeat(2, 1fr);
    gap: 1rem;
    padding: 1rem;
}

@media (max-width: 600px) {
    .stats-grid { grid-template-columns: 1fr; }
}
```

---

## State of the Art

| Old Approach | Current Approach | When Changed | Impact |
|--------------|------------------|--------------|--------|
| Blazor OnAfterRenderAsync + JS chart library | Pure SVG in Razor, C# coordinate math | Blazor matured ~.NET 6+ | No JS interop, no library dependency, server-side re-render |
| JS Timer.Elapsed debounce | CancellationTokenSource cancel-and-restart | .NET 6 Task.Delay improvements | Cleaner async, no async-void timer handler |
| `System.Threading.Timer` in Blazor | PeriodicTimer (used in MonitoringService) | .NET 6 | Already established in this codebase |
| Blazor WebAssembly for real-time dashboards | Blazor Server for server-bound data | .NET 5+ | Server owns the data — no need to expose API, circuit is the connection |

**Deprecated/outdated:**
- Startup.cs Configure/ConfigureServices: Already using minimal API pattern with `Program.cs` — correct for .NET 6+
- `@using Microsoft.JSInterop` in `_Imports.razor`: Already present but not needed for this phase's SVG approach; remove if JS interop is not used
- Default sidebar `NavMenu.razor`: Will be deleted/emptied — no navigation needed in single-page dashboard

---

## Open Questions

1. **SafetyLifecycleService vs on-demand pwm1_enable writes**
   - What we know: `SafetyLifecycleService` already writes pwm1_enable=1 on startup and pwm1_enable=2 on shutdown. It does not expose a method for on-demand restore.
   - What's unclear: Should "Restore Auto" be a new method on `IFanControlService` (cleanest), or should the dashboard component inject `ISysfsReader` + `HardwareOptions` directly?
   - Recommendation: Add `RestoreAutoAsync()` and `SetManualAsync()` to `IFanControlService` / `FanControlService`. Keeps hardware access centralized, makes testing straightforward.

2. **Connection status polling frequency**
   - What we know: `ISshConnectionManager.IsConnected` is a bool property updated by the SSH manager's reconnect loop.
   - What's unclear: The header connection dot needs to update when SSH reconnects/disconnects. The notification service only fires when readings arrive (every 3s). During disconnect, no readings arrive — the dot would only update on the next successful reading.
   - Recommendation: Add a separate `event Action<bool>? OnConnectionChanged` to `DashboardNotificationService`, raised by `SshConnectionManager` when `IsConnected` changes. OR: have the component check `IsConnected` during each `OnReadingReceived` — the dot will update on the next successful reading, which is acceptable.

3. **bUnit testing scope for this phase**
   - What we know: xUnit + NSubstitute already in test project. bUnit 2.5.3 supports .NET 10.
   - What's unclear: Component tests for sparklines (pure SVG rendering) and slider debounce may be fragile as integration tests.
   - Recommendation: Add bUnit for component tests. Test: temperature color class switching, warning banner threshold, mode button visibility. Do NOT try to test sparkline SVG pixel coordinates — too brittle.

---

## Validation Architecture

### Test Framework

| Property | Value |
|----------|-------|
| Framework | xUnit 2.9.3 + bUnit 2.5.3 (bUnit is Wave 0 addition) |
| Config file | none — test discovery via xunit runner |
| Quick run command | `dotnet test tests/NasFanController.Tests/ --filter "Category=Unit" -x` |
| Full suite command | `dotnet test tests/NasFanController.Tests/` |

### Phase Requirements to Test Map

| Req ID | Behavior | Test Type | Automated Command | File Exists? |
|--------|----------|-----------|-------------------|-------------|
| MON-02 | TempColorClass returns "temp-green" for < 50C | unit (bUnit) | `dotnet test --filter "FullyQualifiedName~DashboardTests"` | Wave 0 |
| MON-02 | TempColorClass returns "temp-orange" for < 70C | unit (bUnit) | same | Wave 0 |
| MON-02 | TempColorClass returns "temp-red" for >= 70C | unit (bUnit) | same | Wave 0 |
| FAN-03 | Warning banner visible when PWM < 40 | unit (bUnit) | same | Wave 0 |
| FAN-03 | Warning banner hidden when PWM >= 40 | unit (bUnit) | same | Wave 0 |
| SAFE-03 | Slider disabled after RestoreAutoAsync called | unit (bUnit) | same | Wave 0 |
| SAFE-03 | Switch-to-Manual button appears in auto mode | unit (bUnit) | same | Wave 0 |
| UI-04 | OnReadingReceived subscribes in OnInitialized and unsubscribes in Dispose | unit (bUnit) | same | Wave 0 |
| MON-01/03/04 | Stats update when notification service raises event | unit (bUnit) | same | Wave 0 |

### Sampling Rate

- **Per task commit:** `dotnet test tests/NasFanController.Tests/`
- **Per wave merge:** `dotnet test tests/NasFanController.Tests/`
- **Phase gate:** Full suite green before `/gsd:verify-work`

### Wave 0 Gaps

- [ ] `tests/NasFanController.Tests/Components/DashboardTests.cs` — covers MON-02, FAN-03, SAFE-03, UI-04
- [ ] `tests/NasFanController.Tests/Services/DashboardNotificationServiceTests.cs` — covers event raise/subscribe
- [ ] bUnit install: `dotnet add tests/NasFanController.Tests/NasFanController.Tests.csproj package bunit --version 2.5.3`

---

## Sources

### Primary (HIGH confidence)

- Microsoft Learn — Host ASP.NET Core SignalR in background services: https://learn.microsoft.com/en-us/aspnet/core/signalr/background-services?view=aspnetcore-8.0
- Microsoft Learn — ASP.NET Core Blazor synchronization context: https://learn.microsoft.com/en-us/aspnet/core/blazor/components/synchronization-context
- Microsoft Learn — ASP.NET Core Blazor CSS isolation: https://learn.microsoft.com/en-us/aspnet/core/blazor/components/css-isolation
- bUnit official site: https://bunit.dev/

### Secondary (MEDIUM confidence)

- swimburger.net — Pushing UI changes from Blazor Server to browser on server raised events: https://swimburger.net/blog/dotnet/pushing-ui-changes-from-blazor-server-to-browser-on-server-raised-events (aligns with Microsoft sync context docs)
- storck.io — Draw a line chart with Blazor and SVG: https://storck.io/posts/charts-and-graphs-with-blazor-svg/ (verified approach against GitHub martijn/BlazorCharts)
- blog.jeremylikness.com — An Easier Blazor Debounce: https://blog.jeremylikness.com/blog/an-easier-blazor-debounce/ (timer-based debounce; CancellationTokenSource variant is standard .NET pattern)

### Tertiary (LOW confidence — not needed, alternatives researched but not used)

- Syncfusion Blazor Sparkline: commercial library, rejected in favour of pure SVG
- Chart.js / Blazor-ApexCharts: JS interop approach, rejected per discretion decision

---

## Metadata

**Confidence breakdown:**
- Standard stack: HIGH — all libraries are built-in .NET 10 or already in project; bUnit version verified on NuGet
- Architecture patterns (notification service, SVG sparklines, CancellationTokenSource debounce): HIGH — each verified against official Microsoft docs or established Blazor community resources
- CSS dark theme specifics (exact color values): MEDIUM — TrueNAS palette reverse-engineered from visual reference; exact values are Claude's discretion per CONTEXT.md
- Pitfalls (StateHasChanged threading, memory leak, SVG ID collision): HIGH — documented in official Blazor threading/lifecycle docs

**Research date:** 2026-03-04
**Valid until:** 2026-06-04 (stable framework APIs — 90 days; revisit if upgrading beyond .NET 10)
