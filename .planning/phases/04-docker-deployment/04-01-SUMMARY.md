---
phase: 04-docker-deployment
plan: 01
subsystem: infra
tags: [docker, dotnet, compose, dockerfile, aspnetcore]

# Dependency graph
requires:
  - phase: 03-blazor-dashboard
    provides: Complete Blazor app with all services registered in Program.cs
provides:
  - Corrected Dockerfile exposing port 8080 with exec-form ENTRYPOINT for SIGTERM
  - compose.yaml with all locked deployment fields (restart, logging limits, grace period)
  - .gitignore excluding .env and build artifacts from version control
  - Program.cs without UseHttpsRedirection (HTTP-only container mode)
affects:
  - 04-docker-deployment future plans (testing, documentation)

# Tech tracking
tech-stack:
  added: []
  patterns:
    - "Docker multi-stage build: base (aspnet runtime) -> build (sdk) -> publish -> final"
    - "exec-form ENTRYPOINT ensures SIGTERM reaches .NET as PID 1"
    - "env_file pattern for runtime config injection without baking secrets into image"

key-files:
  created:
    - .gitignore
  modified:
    - src/NasFanController/Dockerfile
    - compose.yaml
    - compose.debug.yaml
    - .dockerignore
    - src/NasFanController/Program.cs

key-decisions:
  - "Port 8080 locked: EXPOSE 8080 in Dockerfile, 8080:8080 in compose.yaml — no HTTPS in homelab container"
  - "No USER directive in Dockerfile — run as root per locked homelab-only trusted-LAN decision"
  - "stop_grace_period 30s — generous buffer for SSH restore of fan auto mode on SIGTERM"
  - "json-file logging with max-size 10m / max-file 3 — 30MB cap prevents log bloat on long-running container"
  - "UseHttpsRedirection removed from Program.cs — HTTP-only container, no TLS termination, eliminates log noise"

patterns-established:
  - "Docker port: always 8080 (container) mapped to 8080 (host) — no HTTPS port"
  - "SSH key mount pattern: ~/.ssh/truenas_key:/app/ssh/key:ro in compose.yaml volumes"

requirements-completed:
  - DEP-01
  - DEP-02
  - DEP-03

# Metrics
duration: 7min
completed: 2026-03-04
---

# Phase 4 Plan 01: Docker Deployment Fixes Summary

**Corrected VS-scaffolded Dockerfile (port 5108->8080, removed USER app) and compose.yaml (added restart/logging/grace period), removed UseHttpsRedirection from Program.cs, and added .gitignore**

## Performance

- **Duration:** ~7 min
- **Started:** 2026-03-04T17:27:18Z
- **Completed:** 2026-03-04T17:34:00Z
- **Tasks:** 2
- **Files modified:** 5 (Dockerfile, Program.cs, compose.yaml, compose.debug.yaml, .dockerignore) + 1 created (.gitignore)

## Accomplishments
- Fixed Dockerfile: port corrected to 8080, USER app directive removed, exec-form ENTRYPOINT preserved for PID 1 SIGTERM handling
- Rewrote compose.yaml with all locked deployment fields: container_name, restart policy, stop_grace_period, json-file logging limits, SSH key volume
- Removed UseHttpsRedirection from Program.cs eliminating "Failed to determine the https port for redirect" log noise
- Created .gitignore protecting .env secrets and excluding build artifacts from version control
- All 119 existing tests continue passing (regression verified)

## Task Commits

Each task was committed atomically:

1. **Task 1: Fix Dockerfile and Program.cs for container deployment** - `734a144` (fix)
2. **Task 2: Fix compose.yaml and compose.debug.yaml with all locked fields** - `50c7b1a` (fix)

## Files Created/Modified
- `src/NasFanController/Dockerfile` - Fixed port 8080, removed USER app, kept exec-form ENTRYPOINT
- `src/NasFanController/Program.cs` - Removed app.UseHttpsRedirection() line
- `compose.yaml` - Rewritten with container_name, port 8080:8080, restart unless-stopped, stop_grace_period 30s, json-file logging, SSH key volume ro
- `compose.debug.yaml` - Port corrected from 5108 to 8080, VS HTTPS comment removed
- `.dockerignore` - Added tests/ and .planning/ exclusions
- `.gitignore` - New file: excludes .env, bin/, obj/, .vs/, *.user

## Decisions Made
- Port 8080 throughout: Dockerfile EXPOSE, ASPNETCORE_URLS, compose.yaml ports — no HTTPS port exposed
- No USER directive: run as root (locked homelab decision, trusted LAN, no privilege escalation risk)
- stop_grace_period 30s: generous window for SSH fan-mode restore on shutdown
- json-file logging limits: max-size 10m / max-file 3 (30MB total cap on long-running container)
- UseHttpsRedirection removed: HTTP-only container deployment, TLS terminated at network edge if needed

## Deviations from Plan

None - plan executed exactly as written.

## Issues Encountered
- `dotnet test` does not accept `-x` flag on .NET 10 SDK — ran without it. All 119 tests passed.

## User Setup Required
None - no external service configuration required. The `.env` file referenced by compose.yaml must be created manually by the operator before running `docker compose up`.

## Next Phase Readiness
- Docker configuration is complete and correct
- Container can be built with `docker compose build` and started with `docker compose up -d`
- Operator must create `.env` file with SSH__Host, SSH__Username, SSH__KeyPath, Hardware__* variables before first run
- SSH key must be present at `~/.ssh/truenas_key` on the Docker host

---
*Phase: 04-docker-deployment*
*Completed: 2026-03-04*

## Self-Check: PASSED

All created files found. Both task commits verified.
