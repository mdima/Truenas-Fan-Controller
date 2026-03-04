# Phase 3: Blazor Dashboard - Context

**Gathered:** 2026-03-04
**Status:** Ready for planning

<domain>
## Phase Boundary

Single-page Blazor Server dashboard that displays live system stats (CPU temp, CPU usage, fan RPM, current PWM) with rolling 5-minute sparkline charts via SignalR push, and provides fan speed control (PWM slider, low-speed warning, Restore Auto button). No REST API — Blazor components call injected services directly via DI.

Requirements: MON-01, MON-02, MON-03, MON-04, MON-05, MON-06, MON-07, FAN-03, SAFE-03, UI-01, UI-02, UI-03, UI-04

</domain>

<decisions>
## Implementation Decisions

### Dashboard layout
- Remove default Blazor sidebar/nav — single-page app with no navigation
- Minimal header bar: app title + TrueNAS hostname + connection status indicator (colored dot)
- Below header: 2x2 card grid on desktop (temp + CPU top row, RPM + fan control bottom row)
- On mobile: cards stack into a single column
- Each stat card contains: prominent current value + embedded sparkline chart inside the card

### Dark theme
- TrueNAS SCALE-inspired dark color palette (dark grays/blues)
- Consistent with the NAS context — feels familiar to TrueNAS users
- Temperature color-coding: green < 50C, orange < 70C, red >= 70C (per MON-02)

### Sparkline charts
- Embedded inside each stat card (temp, CPU usage, fan RPM) — not separate sections
- Line chart with semi-transparent gradient area fill below the line
- Small Y-axis min/max labels for scale context, no tooltips
- Temperature sparkline: color-coded line matching threshold colors (green/orange/red as value changes)
- CPU usage and fan RPM sparklines: fixed accent color
- ~100 data points from CircularBuffer, scrolling in real-time as new data arrives via SignalR

### Fan control panel
- Large prominent PWM number displayed above the slider
- Slider range 30-255 (floor enforced in UI, backend clamps as safety net — Phase 2 decision)
- Debounced auto-apply ~500ms — no submit button needed
- Low-speed warning (PWM < 40): warning banner inside the fan control card, below the slider
- "Restore Auto" button: immediate action, no confirmation dialog (restoring auto is the safe action)
- After restoring auto mode: slider becomes disabled/grayed out
- "Switch to Manual" button appears when in auto mode — clicking it re-enables the slider and sets pwm1_enable=1

### SSH disconnect behavior
- Header connection dot turns red when SSH is disconnected
- All stat values show last known values in a grayed/dimmed style (not '--' placeholders)
- All controls disabled (slider, Restore Auto button) while disconnected
- On reconnect: silent resume — dot goes green, values start updating, controls re-enable. No toast notification
- Hostname displayed next to status dot in header — confirms which TrueNAS host is being managed

### Claude's Discretion
- Chart library/technology choice (JS interop library vs pure SVG — balance simplicity and visual quality)
- Exact CSS color values for the TrueNAS-inspired dark theme
- Sparkline animation and transition behavior
- Exact spacing, typography, and card sizing
- SignalR hub implementation details
- Error handling for edge cases not covered above

</decisions>

<specifics>
## Specific Ideas

- Cards should feel like a monitoring dashboard — each metric is self-contained with its own sparkline
- TrueNAS SCALE UI as the visual reference for dark theme palette
- Area fill gradient on charts adds visual weight on dark backgrounds
- The fan control card is the "action" card — visually distinct from the read-only stat cards

</specifics>

<code_context>
## Existing Code Insights

### Reusable Assets
- `CircularBuffer<SystemReading>` (singleton, 100 capacity): GetAll() returns oldest-first snapshot — direct data source for sparklines
- `SystemReading` record: Timestamp, CpuTempCelsius, CpuUsagePercent, FanRpm, PwmValue — all fields needed for dashboard
- `IFanControlService`: SetPwmAsync(int) returns actual value written, GetCurrentPwmAsync() — inject into Blazor component for slider
- `SafetyLifecycleService`: manages pwm1_enable — Restore Auto button writes pwm1_enable=2 via ISysfsReader
- `ISshConnectionManager`: exposes connection state — dashboard can check IsConnected for status indicator
- `MonitoringService`: BackgroundService with 3s PeriodicTimer — drives the data that SignalR will broadcast

### Established Patterns
- DI registration in Program.cs: singleton services, IOptions<T> for config
- ILogger<T> for structured logging
- Blazor Server with MapBlazorHub() already configured in Program.cs
- Options pattern for configuration binding

### Integration Points
- Program.cs: already has `AddServerSideBlazor()` and `MapBlazorHub()` — SignalR infrastructure in place
- Index.razor: placeholder page ready to be replaced with dashboard
- MainLayout.razor: default template layout — needs replacement with minimal header layout
- wwwroot/css: static assets for dark theme CSS
- MonitoringService: needs to broadcast readings via SignalR hub (currently only writes to buffer)

</code_context>

<deferred>
## Deferred Ideas

None — discussion stayed within phase scope

</deferred>

---

*Phase: 03-blazor-dashboard*
*Context gathered: 2026-03-04*
