---
phase: 06-service-resilience
plan: "01"
subsystem: monitoring
tags: [resilience, ssh, monitoring, tdd]
requirements: [RES-04, RES-05]

dependency_graph:
  requires:
    - "ISshConnectionManager.IsConnected (from phase 05-01)"
  provides:
    - "MonitoringService SSH disconnect guard"
    - "Debug-level skip log during SSH outage"
    - "Auto-resume on next PeriodicTimer tick after reconnect"
  affects:
    - "src/NasFanController/Services/MonitoringService.cs"
    - "tests/NasFanController.Tests/Services/MonitoringServiceTests.cs"

tech_stack:
  added: []
  patterns:
    - "Constructor injection of ISshConnectionManager into BackgroundService"
    - "IsConnected guard at top of hot-path method to short-circuit on disconnect"
    - "TDD RED/GREEN cycle with NSubstitute mock for interface property"

key_files:
  created: []
  modified:
    - "src/NasFanController/Services/MonitoringService.cs"
    - "tests/NasFanController.Tests/Services/MonitoringServiceTests.cs"

decisions:
  - "Inject ISshConnectionManager as second constructor parameter — DI resolves automatically, no Program.cs change needed"
  - "Guard placed before try block so disconnected path emits Debug only, never Warning"
  - "No ConnectionStateChanged subscription — PeriodicTimer auto-resume is sufficient"

metrics:
  duration_minutes: 2
  completed_date: "2026-04-12"
  tasks_completed: 2
  files_modified: 2
  tests_added: 5
  tests_total: 123
---

# Phase 6 Plan 01: MonitoringService SSH Disconnect Guard Summary

**One-liner:** ISshConnectionManager.IsConnected guard in MonitoringService.SampleAsync eliminates 3-second Warning log flood during SSH outages and auto-resumes via PeriodicTimer tick.

## What Was Built

MonitoringService now checks `_connectionManager.IsConnected` at the top of `SampleAsync` before any sysfs reads. When disconnected, it logs a single Debug message and returns immediately — no buffer write, no sysfs call, no Warning log. When SSH reconnects, the next PeriodicTimer tick succeeds without any explicit resume logic.

## Tasks Completed

| Task | Name | Commit | Files |
|------|------|--------|-------|
| 1 | Add ISshConnectionManager guard to MonitoringService + update TestableMonitoringService | 6337df0 | MonitoringService.cs, MonitoringServiceTests.cs |
| 2 | Verify full test suite and auto-resume behavior | 573da10 | MonitoringServiceTests.cs |

## Acceptance Criteria Verification

- `_connectionManager.IsConnected` exists in MonitoringService.cs: YES (1 occurrence)
- `ISshConnectionManager connectionManager` in constructor: YES
- `LogDebug.*SSH disconnected` guard: YES (2 LogDebug calls total — existing sample log + new disconnect log)
- `ISshConnectionManager connectionManager` in TestableMonitoringService: YES
- `SampleAsync_WhenDisconnected_SkipsBufferAndLogsDebug`: YES
- `SampleAsync_WhenDisconnected_DoesNotCallSysfsRead`: YES
- `SampleAsync_WhenConnected_PopulatesBuffer`: YES
- `SampleAsync_WhenConnectedAndSysfsThrows_StillLogsWarning`: YES
- `SampleAsync_AfterReconnect_ResumesNormally`: YES
- Full test suite: 123 passed, 0 failed
- Production build: 0 errors, 0 warnings

## Deviations from Plan

None — plan executed exactly as written.

## Threat Surface Scan

No new network endpoints, auth paths, file access patterns, or schema changes introduced. The IsConnected property read is an in-process volatile bool check — no new trust boundary. T-06-01 (log flood DoS) mitigated as planned. T-06-02 (debug log content) accepted as planned.

## Known Stubs

None.

## Self-Check: PASSED

- `src/NasFanController/Services/MonitoringService.cs` — FOUND
- `tests/NasFanController.Tests/Services/MonitoringServiceTests.cs` — FOUND
- Commit 6337df0 — FOUND
- Commit 573da10 — FOUND
- Full test suite: 123 passed, 0 failed — VERIFIED
