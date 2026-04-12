---
phase: 03-blazor-dashboard
verified: 2026-03-04T00:00:00Z
status: human_needed
score: 13/13 must-haves verified
re_verification: false
human_verification:
  - test: "Open browser to http://localhost:5000 and watch live stats update"
    expected: "CPU temperature, CPU usage, fan RPM, and current PWM update every ~3 seconds without page reload. Values are color-coded (green/orange/red for temperature)."
    why_human: "Real-time push behavior from MonitoringService background thread cannot be verified without a running TrueNAS SSH target."
  - test: "Observe sparkline charts fill in over 5 minutes"
    expected: "Three stat cards (CPU temp, CPU usage, fan RPM) each contain a scrolling SVG sparkline chart with area fill. Temperature sparkline color changes threshold (green/orange/red)."
    why_human: "Visual rendering of SVG sparklines requires a live browser — bUnit DOM output alone cannot confirm correct pixel layout."
  - test: "Move the PWM slider, pause, observe fan speed change"
    expected: "Slider value updates immediately; actual SetPwmAsync call fires ~500ms after the last slider movement (no button needed)."
    why_human: "Debounce timing (CancellationTokenSource 500ms) requires real interaction and live SSH to verify end-to-end."
  - test: "Set slider below PWM 40 and observe warning banner"
    expected: "An orange warning banner reading 'Low fan speed — risk of overheating' appears inside the fan control card."
    why_human: "Visual verification of warning banner positioning and styling in the rendered page."
  - test: "Click 'Restore Auto', then 'Switch to Manual'"
    expected: "After Restore Auto: slider disappears, 'Switch to Manual' button appears, fan mode indicator shows AUTO. After Switch to Manual: slider reappears, 'Restore Auto' button appears."
    why_human: "Mode toggle visual feedback and pwm1_enable hardware writes require live SSH connection."
  - test: "Resize browser to mobile width (< 600px)"
    expected: "Four stat cards reflow from 2-column to 1-column layout. stat-value font size reduces to 2rem."
    why_human: "Responsive CSS breakpoint requires a real browser viewport resize."
  - test: "Observe SSH connection dot in header"
    expected: "Header shows 'NAS Fan Controller', TrueNAS hostname, and a green dot when connected (red dot when SSH is down)."
    why_human: "Color state of connection dot depends on ISshConnectionManager.IsConnected against a live SSH target."
---

# Phase 3: Blazor Dashboard Verification Report

**Phase Goal:** A single-page Blazor Server dashboard displays live system stats and rolling 5-minute sparkline charts via SignalR push and lets the user control fan speed and restore automatic mode entirely through the UI — no REST API involved

**Verified:** 2026-03-04
**Status:** human_needed — all automated checks pass; 7 items require a running TrueNAS + browser to confirm
**Re-verification:** No — initial verification

---

## Goal Achievement

### Observable Truths

| #  | Truth | Status | Evidence |
|----|-------|--------|---------|
| 1  | CPU temp, CPU usage, fan RPM, and current PWM update every ~3 seconds without page reload | VERIFIED | Index.razor subscribes to DashboardNotificationService.OnReading; MonitoringService calls `_notification.NotifyReading(reading)` after every buffer write; InvokeAsync(StateHasChanged) triggers re-render on Blazor's SignalR channel |
| 2  | CPU temperature display is color-coded: green <50C, orange <70C, red >=70C | VERIFIED | TemperatureHelper.GetColorClass implemented and tested (9 Theory tests in TemperatureColorTests.cs); Index.razor uses it on the stat-value div |
| 3  | Rolling 5-minute sparkline charts for CPU temp, CPU usage, and fan RPM are visible | VERIFIED | SparklineChart.razor renders SVG polyline + polygon; Index.razor embeds SparklineChart in cards 1-3 with CircularBuffer data; 6 bUnit tests pass |
| 4  | Sparkline data scrolls in real-time as new data arrives | VERIFIED | OnReadingReceived calls Buffer.GetAll() and updates _tempData/_cpuData/_rpmData before InvokeAsync(StateHasChanged) |
| 5  | Moving the PWM slider applies the new fan speed after ~500ms debounce, no button click needed | VERIFIED | OnSliderInput uses CancellationTokenSource cancel-and-restart debounce: `await Task.Delay(500, ct)` then `FanControl.SetPwmAsync(_sliderValue)` |
| 6  | Warning banner appears when PWM is set below 40 | VERIFIED | Index.razor renders `.low-speed-warning` div when `_sliderValue < 40`; 3 WarningBannerTests pass |
| 7  | Clicking Restore Auto switches fan to automatic mode and disables slider | VERIFIED | OnRestoreAuto calls `FanControl.RestoreAutoAsync()`; sets `_isAutoMode = true`; Razor conditional hides slider when `_isAutoMode` is true; FanModeTests Test 4 verifies RestoreAutoAsync is called |
| 8  | Clicking Switch to Manual re-enables slider and calls SetManualAsync | VERIFIED | OnSwitchToManual calls `FanControl.SetManualAsync()`; sets `_isAutoMode = false`; FanModeTests Test 1 verifies auto-mode shows Switch-to-Manual button |
| 9  | All controls disabled when SSH is disconnected | VERIFIED | disabled="@(!_isConnected)" on slider and both buttons; FanModeTests Test 3 asserts disabled attribute |
| 10 | Dashboard is usable on mobile (single-column layout on narrow screens) | VERIFIED | site.css `@media (max-width: 600px)` sets `.stats-grid { grid-template-columns: 1fr; }` |
| 11 | Live updates are delivered via SignalR (no client-side polling) | VERIFIED | Blazor Server uses MapBlazorHub(); DashboardNotificationService event bridge + InvokeAsync(StateHasChanged) pushes updates over Blazor's built-in SignalR channel — no polling, no REST API |
| 12 | No REST API is involved in any interaction | VERIFIED | No ApiController, ControllerBase, MapControllers, or [HttpGet]/[HttpPost] in src/; all fan control calls go through IFanControlService DI injection in the component |
| 13 | Dashboard shows header with app title, hostname, and connection status dot | VERIFIED | MainLayout.razor renders `<span class="app-title">NAS Fan Controller</span>` + `<span class="connection-dot @(SshManager.IsConnected ? "dot-connected" : "dot-disconnected")">` + `@SshOpts.Value.Host`; 4 bUnit tests in DashboardLayoutTests pass |

**Score:** 13/13 truths verified (automated)

---

## Required Artifacts

### Plan 01 Artifacts

| Artifact | Expected | Status | Details |
|----------|----------|--------|---------|
| `src/NasFanController/Services/DashboardNotificationService.cs` | Singleton notification service with OnReading event | VERIFIED | Exists, 22 lines, sealed class with `event Action<SystemReading>? OnReading` and `NotifyReading` method |
| `src/NasFanController/wwwroot/css/site.css` | Dark theme CSS custom properties and responsive grid | VERIFIED | Contains `--bg-primary: #1a1d23`, 13 CSS custom properties on `:root`, `.fan-slider`, `.low-speed-warning`, `@media (max-width: 600px)` breakpoint |
| `src/NasFanController/Shared/MainLayout.razor` | Minimal header layout with connection status | VERIFIED | Contains `connection-dot`, `SshManager.IsConnected`, `dot-connected`/`dot-disconnected`, hostname from SshOpts |
| `src/NasFanController/Helpers/TemperatureHelper.cs` | Static helper for temperature-to-CSS-class mapping | VERIFIED | Exists, 30 lines, GetColorClass and GetSparklineColor with correct thresholds |
| `tests/NasFanController.Tests/Components/DashboardLayoutTests.cs` | bUnit tests for layout | VERIFIED | Substantive: 4 [Fact] tests for header title, connected/disconnected dot, hostname |

### Plan 02 Artifacts

| Artifact | Expected | Status | Details |
|----------|----------|--------|---------|
| `src/NasFanController/Components/SparklineChart.razor` | Reusable pure-SVG sparkline component | VERIFIED | Contains `<polyline`, `<polygon`, `Interlocked.Increment`, `linearGradient`, `svg:text` for Y-axis labels |
| `src/NasFanController/Pages/Index.razor` | Dashboard page with 4 stat cards and live data subscription | VERIFIED | Contains `DashboardNotificationService`, `@implements IDisposable`, 4 stat-card divs, `InvokeAsync(StateHasChanged)` |
| `tests/NasFanController.Tests/Components/SparklineTests.cs` | 6 bUnit tests for SparklineChart | VERIFIED | 6 substantive [Fact] tests covering polyline, polygon, null/empty data, unique gradient IDs, Y-axis labels |
| `tests/NasFanController.Tests/Components/StatsUpdateTests.cs` | 5 bUnit tests for Index live updates | VERIFIED | 5 substantive [Fact] tests covering 4 stat cards, temp-green class, subscription, dispose, stats display |

### Plan 03 Artifacts

| Artifact | Expected | Status | Details |
|----------|----------|--------|---------|
| `src/NasFanController/Pages/Index.razor` (fan control card) | Fan control card with slider, debounce, warning, mode buttons | VERIFIED | Contains `RestoreAutoAsync`, `OnSliderInput`, `_debounceCts`, `low-speed-warning`, `fan-slider` |
| `src/NasFanController/wwwroot/css/site.css` (fan control styles) | Fan control card styles, warning banner, slider styling | VERIFIED | Contains `.fan-slider`, `.low-speed-warning`, `.fan-btn`, `.fan-btn-auto`, `.fan-btn-manual` |
| `tests/NasFanController.Tests/Components/WarningBannerTests.cs` | 3 bUnit tests for warning banner | VERIFIED | 3 substantive async [Fact] tests covering banner visibility and overheating text |
| `tests/NasFanController.Tests/Components/FanModeTests.cs` | 4 bUnit tests for fan mode logic | VERIFIED | 4 substantive async [Fact] tests covering auto mode, manual mode, disabled controls, RestoreAutoAsync call |

---

## Key Link Verification

| From | To | Via | Status | Details |
|------|----|-----|--------|---------|
| `MonitoringService.cs` | `DashboardNotificationService` | `_notification.NotifyReading(reading)` | WIRED | Line 92: `_notification.NotifyReading(reading);` called after `_buffer.Add(reading)` in SampleAsync |
| `Program.cs` | `DashboardNotificationService` | `AddSingleton` registration | WIRED | Line 114: `builder.Services.AddSingleton<DashboardNotificationService>();` registered before MonitoringService |
| `Index.razor` | `DashboardNotificationService` | `@inject` and `OnReading` event subscription | WIRED | `[Inject] private DashboardNotificationService Notifications`; `Notifications.OnReading += OnReadingReceived` in OnInitializedAsync |
| `Index.razor` | `CircularBuffer<SystemReading>` | `Buffer.GetAll()` for sparkline data | WIRED | `[Inject] private CircularBuffer<SystemReading> Buffer`; called in OnInitializedAsync and OnReadingReceived |
| `Index.razor` | `SparklineChart.razor` | Component reference with Data parameter | WIRED | `<SparklineChart Data="@_tempData" .../>` in 3 stat cards |
| `Index.razor` | `IFanControlService` | SetPwmAsync, RestoreAutoAsync, SetManualAsync | WIRED | `[Inject] private IFanControlService FanControl`; used in OnSliderInput, OnRestoreAuto, OnSwitchToManual |
| `Index.razor` | `ISshConnectionManager.IsConnected` | Disabling controls when disconnected | WIRED | `disabled="@(!_isConnected)"` on slider and both buttons; `_isConnected = SshManager.IsConnected` updated in OnReadingReceived |

---

## Requirements Coverage

| Requirement | Source Plan | Description | Status | Evidence |
|-------------|------------|-------------|--------|---------|
| MON-01 | 03-02 | CPU temperature updated every 2-3 seconds via SignalR push | SATISFIED | MonitoringService 3-second PeriodicTimer → DashboardNotificationService → InvokeAsync(StateHasChanged) on Blazor Server SignalR |
| MON-02 | 03-02 | CPU temp color-coded: green <50C, orange <70C, red >=70C | SATISFIED | TemperatureHelper.GetColorClass with correct switch thresholds; Index.razor applies to stat-value class |
| MON-03 | 03-02 | CPU usage percentage, updated every 2-3 seconds | SATISFIED | `_cpuData` updated in OnReadingReceived; displayed as `@(_latest?.CpuUsagePercent.ToString("F1", InvariantCulture) ?? "--")` |
| MON-04 | 03-02 | Fan speed in RPM, updated every 2-3 seconds | SATISFIED | `_rpmData` updated in OnReadingReceived; displayed as `@(_latest?.FanRpm.ToString() ?? "--")` RPM |
| MON-05 | 03-02 | Rolling 5-minute sparkline for CPU temperature | SATISFIED | SparklineChart with `_tempData` from CircularBuffer (capacity 100, ~5 min at 3s); color matches TemperatureHelper.GetSparklineColor |
| MON-06 | 03-02 | Rolling 5-minute sparkline for CPU usage | SATISFIED | SparklineChart with `_cpuData`, MinOverride=0, MaxOverride=100 for fixed Y-axis |
| MON-07 | 03-02 | Rolling 5-minute sparkline for fan RPM | SATISFIED | SparklineChart with `_rpmData` |
| FAN-03 | 03-03 | Warning banner when fan speed set below PWM 40 | SATISFIED | `@if (_sliderValue < 40)` renders `.low-speed-warning` div with "risk of overheating" text; 3 bUnit tests pass |
| SAFE-03 | 03-03 | User can restore automatic fan control via UI button | SATISFIED | "Restore Auto" button calls `FanControl.RestoreAutoAsync()` → writes pwm1_enable=2; bUnit Test 4 in FanModeTests verifies |
| UI-01 | 03-01 | Dark theme suitable for homelab/server room | SATISFIED | site.css: `--bg-primary: #1a1d23`, `html/body background: var(--bg-primary)`, TrueNAS SCALE-inspired palette |
| UI-02 | 03-03 | Responsive, usable on mobile devices | SATISFIED | `@media (max-width: 600px) { .stats-grid { grid-template-columns: 1fr; } }` in site.css |
| UI-03 | 03-02 | All monitoring values and charts in single-page layout | SATISFIED | Single Index.razor page at route "/"; 4 stat cards in `.stats-grid` div; no navigation required |
| UI-04 | 03-01 | Real-time updates via SignalR (no client-side polling) | SATISFIED | Blazor Server MapBlazorHub() + DashboardNotificationService event bridge; no polling, no REST API; confirmed by grep showing no ApiController/HttpGet |

**All 13 Phase 3 requirements satisfied.**

Note: The phase goal states "SignalR push" — this is implemented through Blazor Server's built-in SignalR transport (MapBlazorHub) rather than a custom SignalR Hub class. The DashboardNotificationService event bridge + `await InvokeAsync(StateHasChanged)` is the correct Blazor Server pattern: it triggers a diff-and-push over the Blazor circuit (which IS SignalR). This satisfies UI-04 and MON-01 through MON-04.

---

## Anti-Patterns Found

| File | Line | Pattern | Severity | Impact |
|------|------|---------|----------|--------|
| `src/NasFanController/Pages/Index.razor` | 110 | `_isApplying` field assigned but value never used (CS0414 warning) | Info | No functional impact; `_isApplying = true/false` is set during debounce but the field is not read in markup. Could be used to show a spinner in a future iteration. |
| Multiple test files | Various | `TestContext` is CS0618 obsolete (should use `BunitContext`) | Info | Build warnings only; tests function correctly. Should be migrated in a future plan. |

No blocker or warning-severity anti-patterns found. No placeholder text, empty return values, or unimplemented handlers detected in production code.

---

## Human Verification Required

All automated checks pass (13/13 truths verified, 119/119 tests pass, build clean). The following items require a running application with a live TrueNAS SSH connection.

### 1. Live Stats Update Cadence

**Test:** Run `dotnet run --project src/NasFanController/` and open the browser. Watch the CPU temperature, CPU usage, fan RPM, and PWM values.
**Expected:** Values refresh approximately every 3 seconds without any page reload or polling. Color coding on CPU temp changes as temperature changes (green/orange/red thresholds at 50C and 70C).
**Why human:** PeriodicTimer + SignalR push cannot be confirmed without a live SSH target providing real hardware readings.

### 2. Sparkline Chart Visual Rendering

**Test:** After at least 30 seconds of runtime, inspect the three sparkline charts inside CPU Temperature, CPU Usage, and Fan RPM cards.
**Expected:** Each card shows a smooth SVG polyline with a gradient area fill below it. The temperature sparkline line color matches the temperature zone (green/orange/red). CPU Usage sparkline has a fixed 0-100% Y-axis. Y-axis min/max labels appear in the upper-left and lower-left of each chart.
**Why human:** SVG path rendering in a real browser cannot be validated from bUnit DOM string output alone.

### 3. Debounced PWM Slider

**Test:** Move the PWM slider slowly. Pause at a value for ~1 second.
**Expected:** The PWM number in the stat-value updates immediately as the slider moves. The actual fan speed change (audible or measurable) occurs approximately 500ms after the last slider movement — not on every pixel move. No submit button is needed.
**Why human:** The 500ms debounce delay and its effect on the actual fan hardware require real interaction and a live SSH connection.

### 4. Low-Speed Warning Banner

**Test:** Move the PWM slider to a value below 40 (minimum is 30).
**Expected:** An orange warning banner with text "Low fan speed — risk of overheating" appears inside the fan control card while the slider is below 40. It disappears when the slider is moved to 40 or above.
**Why human:** Visual styling of the warning (orange color, background, border-radius) must be confirmed in a real browser.

### 5. Restore Auto / Switch to Manual Mode Toggle

**Test:** Click "Restore Auto". Then click "Switch to Manual".
**Expected:** After "Restore Auto": the slider disappears, "AUTO" text appears in green, and only "Switch to Manual" button is shown. The TrueNAS fan should switch to automatic speed control (pwm1_enable=2). After "Switch to Manual": the slider reappears with the current PWM value, and "Restore Auto" button is shown.
**Why human:** The actual pwm1_enable hardware write and visual mode toggle require live SSH.

### 6. Mobile Responsive Layout

**Test:** Open the dashboard in a browser and resize the window to below 600px width (or use browser DevTools mobile emulation).
**Expected:** The four stat cards reflow from a 2-column grid to a single-column stack. The stat-value font shrinks from 2.5rem to 2rem.
**Why human:** CSS breakpoint behavior requires a real browser viewport.

### 7. Connection Status Dot

**Test:** Observe the header dot while connected. Then stop the TrueNAS SSH service and wait for reconnection failure.
**Expected:** Dot is green when ISshConnectionManager.IsConnected is true. Dot turns red when SSH connection is lost. Stat card values dim (opacity 0.4 via .disconnected-dimmed) and all fan control buttons/slider become disabled.
**Why human:** SSH disconnect behavior requires a live TrueNAS instance.

---

## Summary

Phase 3's goal — a single-page Blazor Server dashboard with live stats, rolling sparkline charts, and fan control entirely through the UI with no REST API — is fully implemented and verified at the code level.

All three plans (01: foundation + services, 02: sparklines + live stats, 03: fan control card) delivered their stated artifacts. The complete data flow from TrueNAS hardware through SSH → MonitoringService → DashboardNotificationService event → Index.razor → InvokeAsync(StateHasChanged) → Blazor Server SignalR → browser is wired end-to-end.

The 119-test suite (up from 86 before Phase 3) covers all component behaviors including: DashboardNotificationService event bridge, IFanControlService fan mode methods, layout/header rendering, temperature color thresholds, sparkline rendering edge cases, stat card updates, warning banner visibility, auto/manual mode toggle, disabled-when-disconnected behavior, and RestoreAutoAsync call verification.

The only items requiring human sign-off are visual/interactive behaviors that inherently require a live browser and TrueNAS SSH target: real-time update cadence, sparkline visual rendering, slider debounce feel, warning banner styling, mode toggle visual feedback, mobile layout reflow, and SSH disconnect dot behavior.

---

_Verified: 2026-03-04_
_Verifier: Claude (gsd-verifier)_
