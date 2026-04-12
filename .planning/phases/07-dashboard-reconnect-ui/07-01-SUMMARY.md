---
phase: 07-dashboard-reconnect-ui
plan: "01"
subsystem: dashboard-ui
tags: [blazor, css, ssh, reconnect, ui]
dependency_graph:
  requires: []
  provides: [IsAuthFailed-contract, reconnect-css-classes, MainLayout-event-driven-dot]
  affects: [ISshConnectionManager, SshConnectionManager, MainLayout, site.css]
tech_stack:
  added: []
  patterns: [IDisposable-event-cleanup, async-void-event-handler-with-ObjectDisposedException-guard, volatile-bool-property]
key_files:
  created: []
  modified:
    - src/NasFanController/Infrastructure/ISshConnectionManager.cs
    - src/NasFanController/Infrastructure/SshConnectionManager.cs
    - src/NasFanController/wwwroot/css/site.css
    - src/NasFanController/Shared/MainLayout.razor
decisions:
  - "IsAuthFailed is a permanent (write-once) bool set only on SshAuthenticationException — never reset"
  - "dot-reconnecting uses amber pulse, dot-disconnected (auth-fail) uses static red — distinct visual states"
  - "async void event handler pattern with ObjectDisposedException guard matches existing Index.razor convention"
metrics:
  duration: "~15 minutes"
  completed: "2026-04-12"
  tasks_completed: 3
  files_modified: 4
---

# Phase 7 Plan 01: Reconnect UI Foundations Summary

IsAuthFailed interface contract, reconnect banner CSS (3 variants + animations), and MainLayout event-driven three-state connection dot.

## What Was Built

This plan establishes the foundational contracts and layout-level reactivity for the Phase 7 reconnect banner feature:

1. **IsAuthFailed contract** — `ISshConnectionManager` gains a `bool IsAuthFailed { get; }` property. `SshConnectionManager` implements it with a `private volatile bool _isAuthFailed` field set permanently when `SshAuthenticationException` is caught in `BeginRetryLoopAsync`, before invoking `ConnectionStateChanged`.

2. **Reconnect banner CSS** — `site.css` gains two keyframe animations (`slide-down-fade`, `reconnect-pulse`) and full reconnect banner class set: `.reconnect-banner` base + three modifier variants (retrying/amber, connected/green, auth-failed/red), `.reconnect-pulse-dot` for inline pulsing indicators, and `.dot-reconnecting` third dot state. All colors use existing CSS custom properties only.

3. **MainLayout event-driven dot** — `MainLayout.razor` upgraded from a static inline ternary to a reactive three-state dot. Implements `IDisposable`, subscribes to `ConnectionStateChanged` in `OnInitialized`, unsubscribes in `Dispose`. The `DotClass` computed property emits `dot-reconnecting` (amber pulse) on transient disconnect, `dot-disconnected` (static red) on auth failure, `dot-connected` (green) when connected. `aria-label` attribute follows the UI-SPEC copywriting contract.

## Tasks Completed

| Task | Name | Commit | Files |
|------|------|--------|-------|
| 1 | Add IsAuthFailed to ISshConnectionManager and implement in SshConnectionManager | 2a00546 | ISshConnectionManager.cs, SshConnectionManager.cs |
| 2 | Add reconnect banner CSS styles and keyframe animations to site.css | 7f2fccb | site.css |
| 3 | Enhance MainLayout.razor with IDisposable, event subscription, and dot-reconnecting state | 189da50 | MainLayout.razor |

## Decisions Made

- `IsAuthFailed` is write-once — set to `true` on `SshAuthenticationException` and never reset. Matches the locked decision that the retry loop stops permanently on auth failure.
- The `dot-reconnecting` amber pulse vs static `dot-disconnected` red distinction gives users clear visual differentiation between "retrying (transient)" and "permanently failed (auth error)".
- `async void` event handler pattern with `catch (ObjectDisposedException)` guard was retained from the existing `Index.razor` convention rather than introducing a new pattern.

## Deviations from Plan

None — plan executed exactly as written.

## Verification Results

1. `dotnet build src/NasFanController/` — 0 errors, 0 warnings (pre-existing CS0414 warning resolved by the MainLayout rewrite)
2. `dotnet test tests/NasFanController.Tests/ --no-build` — 134/134 tests pass, 0 failures
3. `grep "bool IsAuthFailed" ISshConnectionManager.cs` — match confirmed
4. `grep "dot-reconnecting" MainLayout.razor` — match confirmed
5. `grep -c "reconnect-banner" site.css` — 4 matches confirmed

## Known Stubs

None — all contracts are fully implemented. Plan 02 will wire the `reconnect-banner` CSS classes to actual UI in `Index.razor`.

## Self-Check

- [x] `src/NasFanController/Infrastructure/ISshConnectionManager.cs` — modified, contains `bool IsAuthFailed { get; }`
- [x] `src/NasFanController/Infrastructure/SshConnectionManager.cs` — modified, contains `_isAuthFailed = true`
- [x] `src/NasFanController/wwwroot/css/site.css` — modified, 4 `reconnect-banner` matches
- [x] `src/NasFanController/Shared/MainLayout.razor` — modified, contains `dot-reconnecting`
- [x] Commit 2a00546 — Task 1
- [x] Commit 7f2fccb — Task 2
- [x] Commit 189da50 — Task 3

## Self-Check: PASSED
