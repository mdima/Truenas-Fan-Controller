---
phase: 03-blazor-dashboard
plan: 01
subsystem: dashboard-foundation
tags: [blazor, bunit, dark-theme, services, css, testing]
dependency_graph:
  requires: [02-services-and-data-layer, 02.1-ssh-hardware-layer]
  provides: [DashboardNotificationService, IFanControlService-fan-modes, dark-theme-css, MainLayout, TemperatureHelper]
  affects: [03-02-PLAN, 03-03-PLAN]
tech_stack:
  added: [bUnit 2.5.3]
  patterns: [event-bridge-service, singleton-notification, static-helper-class, bunit-layout-testing]
key_files:
  created:
    - src/NasFanController/Services/DashboardNotificationService.cs
    - src/NasFanController/Helpers/TemperatureHelper.cs
    - tests/NasFanController.Tests/Components/DashboardLayoutTests.cs
    - tests/NasFanController.Tests/Components/TemperatureColorTests.cs
    - tests/NasFanController.Tests/Components/StatsUpdateTests.cs
    - tests/NasFanController.Tests/Components/WarningBannerTests.cs
    - tests/NasFanController.Tests/Components/FanModeTests.cs
    - tests/NasFanController.Tests/Components/SparklineTests.cs
    - tests/NasFanController.Tests/Services/DashboardNotificationServiceTests.cs
  modified:
    - src/NasFanController/Services/IFanControlService.cs
    - src/NasFanController/Services/FanControlService.cs
    - src/NasFanController/Services/MonitoringService.cs
    - src/NasFanController/Program.cs
    - src/NasFanController/wwwroot/css/site.css
    - src/NasFanController/Shared/MainLayout.razor
    - src/NasFanController/Shared/MainLayout.razor.css
    - src/NasFanController/Shared/NavMenu.razor
    - src/NasFanController/Shared/NavMenu.razor.css
    - tests/NasFanController.Tests/Services/FanControlServiceTests.cs
    - tests/NasFanController.Tests/Services/MonitoringServiceTests.cs
decisions:
  - "bUnit 2.5.3 uses Render<T> not RenderComponent<T> (error-level obsolete in this version)"
  - "MainLayout uses LayoutComponentBase with Body parameter (not ChildContent) for bUnit testing"
  - "TestableMonitoringService constructor updated to accept DashboardNotificationService parameter"
  - "TemperatureHelper extracted as static class for testability instead of inline Razor switch"
metrics:
  duration: 7 minutes
  completed_date: "2026-03-04"
  tasks_completed: 3
  files_modified: 20
---

# Phase 3 Plan 01: Dashboard Foundation Summary

**One-liner:** bUnit 2.5.3 installed with 7 Wave-0 stub files, DashboardNotificationService singleton event bridge wiring MonitoringService to Blazor components, IFanControlService extended with RestoreAutoAsync/SetManualAsync/GetPwmEnableAsync, and TrueNAS-inspired dark theme CSS with responsive grid and minimal header layout.

## Tasks Completed

| Task | Name | Commit | Key Outputs |
|------|------|--------|-------------|
| 0 | Install bUnit + Wave 0 stubs | ede36fd | 7 test stub files, bUnit 2.5.3 package |
| 1 (RED) | Failing tests for services | 83b6222 | DashboardNotificationServiceTests, 6 new FanControlServiceTests |
| 1 (GREEN) | Service implementations | 3a90234 | DashboardNotificationService, 3 new IFanControlService methods, MonitoringService hookup |
| 2 | CSS + Layout + Tests | 94d5103 | site.css dark theme, MainLayout, TemperatureHelper, 15 passing bUnit/unit tests |

## What Was Built

### DashboardNotificationService
Singleton event bridge that connects `MonitoringService` to Blazor components. After each `_buffer.Add(reading)` call in `MonitoringService.SampleAsync`, `_notification.NotifyReading(reading)` is called, which raises `OnReading` to all subscribers. Registered as singleton in `Program.cs` before `MonitoringService`.

### IFanControlService Extensions
Three new methods added to the interface and implemented in `FanControlService`:
- `RestoreAutoAsync`: writes `"2"` to `PwmEnablePath`, restoring automatic fan control
- `SetManualAsync`: writes `"1"` to `PwmEnablePath`, enabling manual PWM control
- `GetPwmEnableAsync`: reads and parses the current `pwm1_enable` value
All three throw `InvalidOperationException` when `PwmEnablePath` is null.

### Dark Theme CSS
Complete replacement of `site.css` with TrueNAS SCALE-inspired dark palette using CSS custom properties (`--bg-primary: #1a1d23`, etc). Includes responsive 2-column stats grid that collapses to single column below 600px.

### MainLayout
Minimal header replacing default Blazor sidebar layout. Shows: app title "NAS Fan Controller", colored connection dot (green/red per `ISshConnectionManager.IsConnected`), and TrueNAS hostname from `IOptions<SshOptions>`.

### TemperatureHelper
Static class with `GetColorClass(double?)` and `GetSparklineColor(double?)` for threshold-based temperature color mapping (green/orange/red). Used by `Index.razor` in Plans 02+.

## Test Results

- Total tests: 101 (up from 86 before this plan)
- New tests added: 15 (2 service tests + 4 bUnit layout tests + 9 TemperatureColor Theory tests)
- All tests pass: YES

## Deviations from Plan

### Auto-fixed Issues

**1. [Rule 1 - Bug] bUnit 2.5.3 requires `Render<T>` instead of `RenderComponent<T>`**
- **Found during:** Task 2 (DashboardLayoutTests implementation)
- **Issue:** `RenderComponent<TComponent>` is CS0619 error-level obsolete in bUnit 2.5.3. Using it causes build failure.
- **Fix:** Changed all test render calls to use `Render<T>(...)` (the new bUnit API)
- **Files modified:** `tests/NasFanController.Tests/Components/DashboardLayoutTests.cs`
- **Commit:** 94d5103

**2. [Rule 1 - Bug] `LayoutComponentBase` uses `Body` parameter, not `ChildContent`**
- **Found during:** Task 2 (DashboardLayoutTests first run)
- **Issue:** bUnit's `AddChildContent` requires a `[Parameter] ChildContent` on the component. `LayoutComponentBase` exposes `Body` instead.
- **Fix:** Changed to use `.Add(p => p.Body, renderFragment)` in test parameter builder
- **Files modified:** `tests/NasFanController.Tests/Components/DashboardLayoutTests.cs`
- **Commit:** 94d5103

**3. [Rule 3 - Blocking] MonitoringServiceTests broken by new constructor parameter**
- **Found during:** Task 1 (GREEN phase) — adding `DashboardNotificationService` parameter to `MonitoringService` constructor broke existing tests
- **Fix:** Updated `TestableMonitoringService` constructor and `MonitoringServiceTests.CreateService()` to pass `DashboardNotificationService` instance
- **Files modified:** `tests/NasFanController.Tests/Services/MonitoringServiceTests.cs`
- **Commit:** 3a90234

## Self-Check: PASSED

All claimed files exist:
- FOUND: src/NasFanController/Services/DashboardNotificationService.cs
- FOUND: src/NasFanController/Helpers/TemperatureHelper.cs
- FOUND: src/NasFanController/wwwroot/css/site.css
- FOUND: src/NasFanController/Shared/MainLayout.razor
- FOUND: tests/NasFanController.Tests/Components/DashboardLayoutTests.cs
- FOUND: tests/NasFanController.Tests/Components/TemperatureColorTests.cs
- FOUND: tests/NasFanController.Tests/Services/DashboardNotificationServiceTests.cs

All commits verified:
- FOUND: ede36fd (Wave 0 stubs)
- FOUND: 83b6222 (RED tests)
- FOUND: 3a90234 (GREEN implementations)
- FOUND: 94d5103 (CSS + Layout + Tests)
