---
gsd_state_version: 1.0
milestone: v1.0
milestone_name: milestone
status: planning
stopped_at: Completed 04-docker-deployment 04-02-PLAN.md
last_updated: "2026-03-04T17:29:52.534Z"
last_activity: "2026-03-03 — Roadmap revised: removed API layer, added Services and Data Layer phase, charts and restore button moved to Blazor Dashboard phase. All 28 requirements mapped."
progress:
  total_phases: 5
  completed_phases: 5
  total_plans: 12
  completed_plans: 12
  percent: 0
---

# Project State

## Project Reference

See: .planning/PROJECT.md (updated 2026-03-03)

**Core value:** Fan speed can be reliably read and manually controlled from a web browser, preventing overheating while keeping noise manageable.
**Current focus:** Phase 1 - Hardware Foundation

## Current Position

Phase: 1 of 4 (Hardware Foundation)
Plan: 0 of 3 in current phase
Status: Ready to plan
Last activity: 2026-03-03 — Roadmap revised: removed API layer, added Services and Data Layer phase, charts and restore button moved to Blazor Dashboard phase. All 28 requirements mapped.

Progress: [░░░░░░░░░░] 0%

## Performance Metrics

**Velocity:**
- Total plans completed: 0
- Average duration: -
- Total execution time: 0 hours

**By Phase:**

| Phase | Plans | Total | Avg/Plan |
|-------|-------|-------|----------|
| - | - | - | - |

**Recent Trend:**
- Last 5 plans: -
- Trend: -

*Updated after each plan completion*
| Phase 01-hardware-foundation P01 | 3 | 2 tasks | 6 files |
| Phase 01-hardware-foundation P02 | 2 | 2 tasks | 3 files |
| Phase 02-services-and-data-layer P01 | 3 | 2 tasks | 5 files |
| Phase 02-services-and-data-layer P02 | 2 | 2 tasks | 6 files |
| Phase 02-services-and-data-layer P03 | 3 | 2 tasks | 4 files |
| Phase 02.1-ssh-hardware-layer P01 | 4 | 2 tasks | 10 files |
| Phase 02.1-ssh-hardware-layer P02 | 6 | 2 tasks | 7 files |
| Phase 03-blazor-dashboard P01 | 7 | 3 tasks | 20 files |
| Phase 03-blazor-dashboard P02 | 10 | 2 tasks | 5 files |
| Phase 03-blazor-dashboard P03 | 25 | 1 tasks | 5 files |
| Phase 04-docker-deployment P01 | 7 | 2 tasks | 6 files |
| Phase 04-docker-deployment P02 | 2 | 2 tasks | 2 files |

## Accumulated Context

### Decisions

Decisions are logged in PROJECT.md Key Decisions table.
Recent decisions affecting current work:

- Stack: .NET 10 + Blazor Server (ASP.NET Core backend, SignalR for real-time push, no Python/FastAPI)
- No REST API: Blazor components call injected services directly via DI — no API controllers
- In-memory charts: circular buffer (~100 data points, 5 min at 3s intervals) — no persistence
- Charts (sparklines for temp, CPU, fan RPM) are in Phase 3 (Blazor Dashboard), buffer in Phase 2 (Services and Data Layer)
- SAFE-03 "restore auto" is a UI button in the Blazor dashboard calling the fan service via DI, not an API endpoint
- Deployment: Docker container on separate LAN machine, SSH key mount for remote TrueNAS access, port 8080 (no privileged mode needed)
- [Phase 01-hardware-foundation]: blazorserver template does not accept -f net10.0; scaffolded with net7.0 then manually patched TargetFramework in csproj
- [Phase 01-hardware-foundation]: PwmEnablePath is nullable string with no [Required]; missing at runtime logs warning and continues per locked decision
- [Phase 01-hardware-foundation]: --detect check placed before WebApplication.CreateBuilder so HardwareStartupValidator never runs during detection mode
- [Phase 01-hardware-foundation]: PWM file matching: glob pwm? then filter \!Contains('_') to exclude pwm1_enable/pwm1_freq from PWM control list
- [Phase 02-services-and-data-layer]: CircularBuffer uses simple lock (not ReaderWriterLockSlim) — sufficient for 100 slots at 3s intervals
- [Phase 02-services-and-data-layer]: xunit template accepted --framework net10.0 flag (unlike blazorserver in Phase 1 which required manual patching)
- [Phase 02-services-and-data-layer]: PWM floor=30 and ceiling=255 are hardcoded constants (PwmFloor/PwmCeiling) — not configurable per locked decision
- [Phase 02-services-and-data-layer]: SafetyLifecycleService uses IHostedService not BackgroundService — no loop, lifecycle callbacks only
- [Phase 02-services-and-data-layer]: .GetAwaiter().GetResult() used in Register() callbacks — async lambda in Register is async void (dangerous)
- [Phase 02-services-and-data-layer]: Shutdown write failure is best-effort: log LogError but never rethrow from ApplicationStopping handler
- [Phase 02-services-and-data-layer]: MonitoringService uses PeriodicTimer(3s) not Task.Delay - cleaner cancellation semantics per research
- [Phase 02-services-and-data-layer]: SampleAsync is internal + InternalsVisibleTo to allow direct unit test calls without hosting overhead
- [Phase 02-services-and-data-layer]: ReadCpuUsageAsync is protected virtual - TestableMonitoringService overrides it to avoid /proc/stat on Windows dev machines
- [Phase 02-services-and-data-layer]: First /proc/stat read returns 0.0 - no previous delta available, state stored for next cycle
- [Phase 02.1-ssh-hardware-layer]: SSH.NET 2025.0.0 installed (2025.1.0 does not exist on NuGet)
- [Phase 02.1-ssh-hardware-layer]: ISshClientAdapter extracted as thin interface over SshClient to enable unit testing without a real SSH connection
- [Phase 02.1-ssh-hardware-layer]: SshConnectionManager.ComputeBackoffDelays() is public static to allow direct unit test verification of backoff sequence
- [Phase 02.1-ssh-hardware-layer]: HwmonDetector stays static class — signature changed to RunDetect(ISshConnectionManager ssh)
- [Phase 02.1-ssh-hardware-layer]: HardwareStartupValidator SSH check is first — fail-fast before any sysfs probing
- [Phase 02.1-ssh-hardware-layer]: Program.cs --detect validates SSH env vars present before attempting connection; actionable error messages for all failure modes
- [Phase 03-blazor-dashboard]: bUnit 2.5.3 uses Render<T> not RenderComponent<T> (error-level obsolete); LayoutComponentBase uses Body parameter not ChildContent for bUnit testing; TemperatureHelper extracted as static class for testability
- [Phase 03-blazor-dashboard]: svg:text used instead of plain <text> in SparklineChart — Blazor Razor parser intercepts <text> as special directive
- [Phase 03-blazor-dashboard]: CultureInfo.InvariantCulture added to ToString(F1) in Index.razor — locale-sensitive formatting produced commas instead of periods
- [Phase 03-blazor-dashboard]: StatsUpdateTests use buffer pre-loading not async event firing — bUnit async void + InvokeAsync timing limitation prevents WaitForAssertion from observing renders
- [Phase 03-blazor-dashboard]: _sliderValue and _lastReadPwm kept separate — slider position must not be overwritten by incoming readings while user is dragging (race condition prevention)
- [Phase 03-blazor-dashboard]: CancellationTokenSource cancel-and-restart debounce pattern: cancel previous CTS, dispose it, create new CTS, await Task.Delay(500, ct) — OperationCanceledException is swallowed silently
- [Phase 03-blazor-dashboard]: Visual verification deferred to UAT — user approved checkpoint without live TrueNAS SSH key; will test via /gsd:verify-work 3
- [Phase 04-docker-deployment]: Port 8080 locked: EXPOSE 8080 in Dockerfile and 8080:8080 in compose.yaml — HTTP-only homelab container deployment
- [Phase 04-docker-deployment]: No USER directive in Dockerfile: run as root per locked homelab-only trusted-LAN decision
- [Phase 04-docker-deployment]: UseHttpsRedirection removed from Program.cs: HTTP-only container, no TLS termination, eliminates log noise
- [Phase 04-docker-deployment]: stop_grace_period 30s and json-file logging with max-size/max-file limits locked in compose.yaml
- [Phase 04-docker-deployment]: README uses docker compose v2 syntax throughout (never docker-compose v1)
- [Phase 04-docker-deployment]: .env.example header updated to reference docker compose run --rm nasfancontroller --detect

### Roadmap Evolution

- Phase 2.1 inserted after Phase 2: SSH Hardware Layer — app runs remotely, not on TrueNAS. Replace local sysfs I/O with SSH-based remote access. (URGENT — architectural correction)

### Pending Todos

None yet.

### Blockers/Concerns

- Phase 1: it87 kernel module availability on TrueNAS SCALE Electric Eel (24.10) is unconfirmed — module loading approach confirmed on Dragonfish may not work on Electric Eel. Must test on actual hardware before or during Phase 1 implementation.
- Phase 1: QNAP TS-469L may expose hwmon via qnap-mcu-hwmon or qnap-ec driver rather than it87 depending on kernel version. Detection utility must handle multiple chip names.
- Phase 4: TrueNAS SCALE "Host Network Namespace" setting name and location may differ between UI versions — verify on target system before writing documentation.

## Session Continuity

Last session: 2026-03-04T17:29:52.529Z
Stopped at: Completed 04-docker-deployment 04-02-PLAN.md
Resume file: None
