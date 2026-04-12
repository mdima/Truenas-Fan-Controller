---
phase: 07-dashboard-reconnect-ui
plan: "02"
subsystem: dashboard-ui
tags: [blazor, reconnect, bunit, ui, state-machine]
dependency_graph:
  requires: [IsAuthFailed-contract, reconnect-css-classes, MainLayout-event-driven-dot]
  provides: [reconnect-banner-ui, reconnect-banner-tests, dashboard-dimming-during-reconnect]
  affects: [Index.razor, ReconnectBannerTests.cs, DashboardLayoutTests.cs]
tech_stack:
  added: []
  patterns: [System.Threading.Timer-one-shot, async-void-event-handler-with-ObjectDisposedException-guard, IDisposable-event-cleanup, bunit-WaitForState]
key_files:
  created:
    - tests/NasFanController.Tests/Components/ReconnectBannerTests.cs
  modified:
    - src/NasFanController/Pages/Index.razor
    - tests/NasFanController.Tests/Components/DashboardLayoutTests.cs
decisions:
  - "Timer initialized with Timeout.Infinite so it only fires when explicitly triggered via .Change(2500, Timeout.Infinite) — prevents spurious firings on component init"
  - "_isApplying field pre-existing CS0414 warning retained as-is — out of scope for this plan"
  - "Reconnect banner placed above startup error-banner so both coexist as separate conditional blocks"
metrics:
  duration: "~12 minutes"
  completed: "2026-04-12"
  tasks_completed: 2
  files_modified: 3
---

# Phase 7 Plan 02: Reconnect Banner UI and Tests Summary

Reconnect banner state machine wired to Index.razor with Timer-based 2.5s confirmation, plus 8 new bUnit tests covering all state transitions.

## What Was Built

This plan delivers the user-visible reconnect banner in Index.razor and comprehensive bUnit test coverage:

1. **Reconnect banner markup** — Three conditional blocks inserted above the startup error-banner: `reconnect-banner--retrying` (amber, "Connection lost — retrying..." with pulsing dot), `reconnect-banner--connected` (green, "Connected"), `reconnect-banner--auth-failed` (red, "Authentication failed — check credentials"). All use CSS classes delivered by Plan 01.

2. **Event-driven state machine** — `OnConnectionStateChanged` event handler manages four boolean state fields (`_isConnected`, `_isReconnecting`, `_reconnectedConfirmation`, `_authFailed`). Subscribes to `ISshConnectionManager.ConnectionStateChanged` in `OnInitializedAsync`, unsubscribes in `Dispose`. `_confirmationTimer` (one-shot `System.Threading.Timer`) fires after 2.5 seconds to clear the "Connected" confirmation banner.

3. **Updated DimClass** — Cards dim when `!_isConnected || _isReconnecting`, ensuring the dimmed state persists throughout the entire reconnect cycle (not just when fully disconnected).

4. **ReconnectBannerTests.cs** — 6 bUnit tests covering: no banner when connected, retrying banner on transient disconnect, connected banner on reconnect, auth-failed banner on auth error, cards dimmed during reconnect, startup error-banner coexists with reconnect banner.

5. **DashboardLayoutTests.cs extended** — 2 new tests covering dot-reconnecting state in MainLayout: class appears on transient disconnect, reverts to dot-connected on reconnect. `CreateSshManager` helper updated to stub `IsAuthFailed.Returns(false)`.

## Tasks Completed

| Task | Name | Commit | Files |
|------|------|--------|-------|
| 1 | Add reconnect banner logic and markup to Index.razor | 769c81c | Index.razor |
| 2 | Create ReconnectBannerTests.cs and extend DashboardLayoutTests.cs | d92a67a | ReconnectBannerTests.cs, DashboardLayoutTests.cs |

## Decisions Made

- `Timer` initialized with `Timeout.Infinite` period so it never auto-repeats — only fires when `.Change(2500, Timeout.Infinite)` is called explicitly on reconnect. This prevents a spurious banner clear on component initialization.
- Banner markup placed above the startup error-banner so both blocks render independently in document order, satisfying the coexistence requirement.
- `_isApplying` CS0414 warning (pre-existing) left as-is — it was present before this plan and is out of scope.

## Deviations from Plan

None — plan executed exactly as written.

## Verification Results

1. `dotnet build src/NasFanController/` — 0 errors, 1 pre-existing CS0414 warning
2. `dotnet test --filter "ReconnectBannerTests"` — 6/6 tests pass
3. `dotnet test --filter "DashboardLayoutTests"` — 6/6 tests pass (4 existing + 2 new)
4. `dotnet test tests/NasFanController.Tests/` — 142/142 tests pass (134 existing + 8 new)
5. `grep -c "reconnect-banner" Index.razor` — 3 matches (retrying, connected, auth-failed)
6. `grep -c "OnConnectionStateChanged" Index.razor` — 3 matches (subscribe, handler, unsubscribe)

## Known Stubs

None — all reconnect banner states are fully wired with real event subscription and Timer logic.

## Threat Flags

No new network endpoints, auth paths, file access patterns, or schema changes introduced. All changes are read-only UI state display driven by existing `ISshConnectionManager` events.

## Self-Check

- [x] `src/NasFanController/Pages/Index.razor` — modified, contains `reconnect-banner--retrying`, `reconnect-banner--connected`, `reconnect-banner--auth-failed`
- [x] `tests/NasFanController.Tests/Components/ReconnectBannerTests.cs` — created, 6 tests
- [x] `tests/NasFanController.Tests/Components/DashboardLayoutTests.cs` — modified, 6 tests (4 + 2 new)
- [x] Commit 769c81c — Task 1
- [x] Commit d92a67a — Task 2

## Self-Check: PASSED
