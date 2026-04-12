# Architecture Research

**Domain:** Hardware monitoring and fan control web dashboard (NAS / embedded Linux)
**Researched:** 2026-03-03
**Confidence:** HIGH

## Standard Architecture

### System Overview

```
┌─────────────────────────────────────────────────────────────────────┐
│                         Browser (Client)                            │
│  ┌──────────────────────────────────────────────────────────────┐   │
│  │  index.html — polling loop (setInterval 2-3s)                │   │
│  │  GET /api/stats  ←→  POST /api/fan/speed                     │   │
│  │  PWM slider (debounced 500ms)  ·  color-coded temp display   │   │
│  └──────────────────────────────┬───────────────────────────────┘   │
└─────────────────────────────────│───────────────────────────────────┘
                                  │  HTTP/JSON  (port 8080)
┌─────────────────────────────────▼───────────────────────────────────┐
│                       Docker Container (privileged)                  │
│                                                                      │
│  ┌────────────────────────────────────────────────────────────────┐  │
│  │                    FastAPI Application                          │  │
│  │                                                                 │  │
│  │  ┌──────────────┐  ┌──────────────┐  ┌──────────────────────┐  │  │
│  │  │  API Layer   │  │  Fan Service │  │  Hardware Reader     │  │  │
│  │  │              │  │              │  │                      │  │  │
│  │  │  GET /stats  │  │  set_pwm()   │  │  read_temp()         │  │  │
│  │  │  POST /fan/  │  │  restore()   │  │  read_rpm()          │  │  │
│  │  │  POST /fan/  │  │  clamp()     │  │  read_cpu_usage()    │  │  │
│  │  │    restore   │  │  floor check │  │                      │  │  │
│  │  └──────┬───────┘  └──────┬───────┘  └──────────┬───────────┘  │  │
│  │         │                  │                      │              │  │
│  │         └──────────────────┴──────────────────────┘              │  │
│  │                            │                                     │  │
│  │  ┌─────────────────────────▼──────────────────────────────────┐  │  │
│  │  │              Config / Path Registry                         │  │  │
│  │  │  (reads .env — hwmon paths, PWM floor, polling interval)   │  │  │
│  │  └────────────────────────────────────────────────────────────┘  │  │
│  │                                                                   │  │
│  │  ┌────────────────────────────────────────────────────────────┐  │  │
│  │  │              Lifespan Manager (startup / shutdown)          │  │  │
│  │  │  startup: set pwm1_enable=1 (manual mode)                  │  │  │
│  │  │  shutdown: set pwm1_enable=2 (auto mode) — SIGTERM hook    │  │  │
│  │  └────────────────────────────────────────────────────────────┘  │  │
│  └────────────────────────────────────────────────────────────────┘  │
│                                                                      │
│  ┌─────────────────────────────────────────────────────────────────┐ │
│  │                 StaticFiles mount (/static or /)                 │ │
│  │         serves index.html, app.js, styles.css                   │ │
│  └─────────────────────────────────────────────────────────────────┘ │
└──────────────────────────────────────────────┬──────────────────────┘
                                               │  sysfs (bind-mounted or
                                               │  privileged container)
┌──────────────────────────────────────────────▼──────────────────────┐
│                   Host Kernel — hwmon subsystem                      │
│                                                                      │
│  /sys/class/hwmon/hwmonX/                                            │
│      name          (driver name, e.g. "it8718")                      │
│      pwm1          (write: 0-255 duty cycle)                         │
│      pwm1_enable   (write: 1=manual, 2=auto)                         │
│      fan1_input    (read: RPM)                                        │
│                                                                      │
│  /sys/class/thermal/thermal_zoneX/temp  (temp in millidegrees C)     │
│  psutil.sensors_temperatures()          (higher-level wrapper)       │
│  psutil.sensors_fans()                  (higher-level wrapper)       │
└─────────────────────────────────────────────────────────────────────┘
```

### Component Responsibilities

| Component | Responsibility | Typical Implementation |
|-----------|----------------|------------------------|
| Browser Dashboard | Poll API, render stats, send PWM commands via debounced slider | Plain HTML/CSS/JS, `setInterval`, `fetch` |
| FastAPI API Layer | Expose REST endpoints, validate input, coordinate services | FastAPI route handlers, Pydantic models for validation |
| Fan Service | Apply PWM writes, enforce floor/ceiling, log changes, restore auto mode | Python class with direct sysfs file writes |
| Hardware Reader | Read temperatures, fan RPM, CPU usage | `psutil` for temps/RPM/CPU; fallback to direct sysfs reads |
| Config / Path Registry | Hold hwmon paths loaded from env at startup | `pydantic-settings` or `os.environ` with validated defaults |
| Lifespan Manager | Set manual mode on startup, restore auto mode on shutdown | FastAPI `lifespan` context manager + `asyncio` signal handling |
| StaticFiles Mount | Serve the frontend files without a separate web server | `fastapi.staticfiles.StaticFiles` via Starlette |

## Recommended Project Structure

```
/app/                         # Container working directory
├── main.py                   # FastAPI app instance, lifespan, route registration
├── config.py                 # Settings loaded from env vars (paths, floor, interval)
├── hardware/
│   ├── __init__.py
│   ├── reader.py             # read_temp(), read_fan_rpm(), read_cpu_usage()
│   └── fan_control.py        # set_pwm(), restore_auto(), enable_manual()
├── api/
│   ├── __init__.py
│   └── routes.py             # GET /api/stats, POST /api/fan/speed, POST /api/fan/restore
├── static/
│   ├── index.html            # Single-page dashboard
│   ├── app.js                # Polling loop, slider logic, DOM updates
│   └── styles.css            # Dark theme, responsive layout
├── scripts/
│   └── detect_hwmon.py       # One-time utility: scan /sys/class/hwmon/*/name and print paths
├── requirements.txt
└── Dockerfile
```

### Structure Rationale

- **hardware/:** Isolates all sysfs/psutil I/O behind a clean Python interface. API routes never touch file paths directly, making the hardware layer independently testable and swappable.
- **api/:** Keeps HTTP concerns separate from hardware logic. Routes validate, delegate to `hardware/`, and return JSON — nothing more.
- **config.py:** Single source of truth for all env-configurable values. Every other module imports from here, preventing scattered `os.getenv()` calls.
- **static/:** Co-located with the backend in one container. FastAPI's `StaticFiles` mount serves these without Nginx or a separate process.
- **scripts/detect_hwmon.py:** Intentionally separate from the running app — it is a one-time setup tool run manually to discover paths, then its output feeds the `.env` file.

## Architectural Patterns

### Pattern 1: Lifespan-Managed Hardware State

**What:** Use FastAPI's `lifespan` async context manager to own the hardware mode transition. On startup, write `pwm1_enable=1` (manual mode). On shutdown (SIGTERM or normal stop), write `pwm1_enable=2` (auto mode) before the process exits.

**When to use:** Any time a resource must be left in a safe state on process exit. This is the modern replacement for `@app.on_event("startup")` / `@app.on_event("shutdown")` (deprecated as of FastAPI 0.95+).

**Trade-offs:** Clean and reliable when the process receives SIGTERM. Does not cover SIGKILL. Use `CMD ["uvicorn", ...]` exec form in Dockerfile (not shell form) so Python is PID 1 and receives SIGTERM directly.

**Example:**
```python
from contextlib import asynccontextmanager
from fastapi import FastAPI
from hardware.fan_control import enable_manual, restore_auto

@asynccontextmanager
async def lifespan(app: FastAPI):
    enable_manual()       # startup: take control of fan
    try:
        yield
    finally:
        restore_auto()    # shutdown: always runs, even on exception

app = FastAPI(lifespan=lifespan)
```

### Pattern 2: Thin API Layer over Hardware Abstractions

**What:** Route handlers contain no hardware knowledge — they call `hardware/` functions and return Pydantic-validated responses. All validation (PWM clamping, floor enforcement) lives in `fan_control.py`, not in routes.

**When to use:** Always, for this class of project. Prevents business logic from leaking into HTTP handlers and makes the hardware layer reusable from scripts like `detect_hwmon.py`.

**Trade-offs:** Small extra indirection for a small project, but the benefit is clear separation: you can test hardware logic without a running HTTP server.

**Example:**
```python
# api/routes.py
@router.post("/fan/speed")
async def set_fan_speed(cmd: FanSpeedCommand):
    applied = fan_control.set_pwm(cmd.pwm)   # clamping lives here
    logger.info(f"PWM set to {applied} at {datetime.now()}")
    return {"applied_pwm": applied}

# hardware/fan_control.py
def set_pwm(value: int) -> int:
    clamped = max(PWM_FLOOR, min(255, value))
    Path(config.PWM_PATH).write_text(str(clamped))
    return clamped
```

### Pattern 3: Client-Side Polling (not WebSockets)

**What:** The frontend polls `GET /api/stats` every 2-3 seconds via `setInterval` + `fetch`. No WebSocket connection, no server-sent events.

**When to use:** When the data update frequency is low (2-3s), the number of concurrent clients is 1-2 (homelab), and simplicity is paramount. WebSockets add real-time feel but also connection management, reconnection logic, and complexity that is not warranted here.

**Trade-offs:** Each poll is a full HTTP round-trip. At 2-3s intervals with 1-2 users this is negligible. The slight latency (up to one poll interval) is acceptable for a manual fan controller.

**Example:**
```javascript
async function refreshStats() {
    const data = await fetch('/api/stats').then(r => r.json());
    updateTemperatureDisplay(data.cpu_temp_c);
    updateFanDisplay(data.fan_rpm);
    updateCpuUsage(data.cpu_usage_pct);
}
setInterval(refreshStats, 2500);
```

## Data Flow

### Read Flow (polling)

```
Browser setInterval (2-3s)
    │
    ▼  GET /api/stats
FastAPI route handler
    │
    ▼  hardware/reader.py
psutil.sensors_temperatures()    →  CPU temp (°C)
psutil.sensors_fans()            →  Fan RPM
psutil.cpu_percent()             →  CPU usage (%)
    │
    ▼  JSON response
{"cpu_temp_c": 52, "fan_rpm": 1200, "cpu_usage_pct": 14}
    │
    ▼
Browser DOM update (color-coded temp, RPM display)
```

### Write Flow (PWM control)

```
User moves slider
    │  (500ms debounce)
    ▼  POST /api/fan/speed  {"pwm": 180}
FastAPI route — Pydantic validates int 0-255
    │
    ▼  hardware/fan_control.set_pwm(180)
Clamp: max(PWM_FLOOR=30, min(255, 180)) = 180
Write "180" → /sys/class/hwmon/hwmonX/pwm1
Log: "2026-03-03T14:32:00 PWM set to 180"
    │
    ▼  {"applied_pwm": 180}
Browser: update slider label, optionally show warning if < 40
```

### Startup / Shutdown Flow

```
docker run (or systemd start)
    │
    ▼  uvicorn starts (exec form — Python is PID 1)
lifespan startup:
    write "1" → /sys/class/hwmon/hwmonX/pwm1_enable  (manual mode)
    │
    ▼  App serves requests
    │
docker stop → SIGTERM → Python PID 1 receives signal
    │
    ▼  lifespan finally block:
    write "2" → /sys/class/hwmon/hwmonX/pwm1_enable  (auto mode restored)
    │
    ▼  Process exits cleanly
```

### hwmon Path Discovery Flow (one-time setup)

```
Developer runs: python scripts/detect_hwmon.py
    │
    ▼  Scan /sys/class/hwmon/hwmon*/name
    Match name containing "it87" or similar
    Print matched paths for pwm1, fan1_input
    │
    ▼  Developer copies paths into .env file
HWMON_PWM_PATH=/sys/class/hwmon/hwmon2/pwm1
HWMON_FAN_INPUT_PATH=/sys/class/hwmon/hwmon2/fan1_input
    │
    ▼  Container reads .env on startup via config.py
```

## Scaling Considerations

This is a single-host homelab tool. Scaling is not a goal. The table below captures only the relevant operational boundary.

| Scale | Architecture Adjustment |
|-------|--------------------------|
| 1-2 concurrent users | No changes needed — single uvicorn worker is ideal. Multiple workers would each try to own the hardware state. |
| Single host, one fan | Current design. Hardcoded to one PWM output via env var. |
| Multiple fans | Extend `config.py` to list multiple `(pwm_path, fan_input_path)` pairs. Fan service iterates over them. |
| Database / history | Out of scope for v1. If ever needed, add SQLite with a simple append-only log table. Do not add Postgres for this use case. |

### Single-Worker Constraint

Run uvicorn with exactly one worker (`--workers 1`). If multiple workers ran, each would write conflicting PWM values and each lifespan would try to toggle `pwm1_enable`, causing race conditions on the hardware.

## Anti-Patterns

### Anti-Pattern 1: Hardcoding hwmon Paths

**What people do:** Write `/sys/class/hwmon/hwmon1/pwm1` directly in the source code.
**Why it's wrong:** The hwmon index number (`hwmon1`, `hwmon2`, etc.) is assigned by the kernel based on module load order and changes across reboots. The hardcoded path silently reads from the wrong device.
**Do this instead:** Load paths from environment variables. Provide `scripts/detect_hwmon.py` to discover correct paths at setup time. Document that paths must be verified after kernel updates.

### Anti-Pattern 2: Writing PWM from the API Route Handler

**What people do:** Put `open('/sys/class/hwmon/...', 'w').write(str(value))` directly inside the FastAPI route function.
**Why it's wrong:** The route handler now has knowledge of filesystem paths and clamping logic. It becomes impossible to test the safety logic (floor, ceiling, logging) without an HTTP request. The logic is also duplicated if a shutdown hook needs to write the same file.
**Do this instead:** Route handler calls `fan_control.set_pwm(value)`. All sysfs writes, clamping, and logging live in `fan_control.py`.

### Anti-Pattern 3: Using Shell Form CMD in Dockerfile

**What people do:** `CMD python main.py` (shell form) in the Dockerfile.
**Why it's wrong:** The shell (`/bin/sh`) becomes PID 1 and does not forward SIGTERM to the Python process. When `docker stop` fires, Python never receives SIGTERM, the lifespan shutdown block never runs, and `pwm1_enable` is never restored to auto mode. The fan stays in manual mode at whatever PWM value was last written.
**Do this instead:** `CMD ["uvicorn", "main:app", "--host", "0.0.0.0", "--port", "8080"]` (exec form). Python/uvicorn becomes PID 1 and receives SIGTERM directly.

### Anti-Pattern 4: Polling via WebSockets

**What people do:** Add a WebSocket endpoint for "real-time" stats updates to avoid polling.
**Why it's wrong:** For a 2-3 second update interval with 1-2 users, WebSocket complexity (connection management, reconnect on drop, browser tab visibility handling) is pure overhead. HTTP polling is simpler, more debuggable, and completely sufficient.
**Do this instead:** `setInterval` + `fetch` on the frontend. Only consider WebSockets if update frequency drops below 500ms or connection count grows to hundreds of clients.

### Anti-Pattern 5: Running Multiple uvicorn Workers

**What people do:** `uvicorn main:app --workers 4` to "improve performance."
**Why it's wrong:** Hardware state (pwm1_enable mode) is global. Multiple workers create race conditions on who owns the manual mode flag. The fan may flicker between manual and auto as workers start/stop. Shutdown becomes non-deterministic — only one worker's lifespan finally block actually runs last.
**Do this instead:** Single worker only. Hardware I/O is never the bottleneck for a local dashboard with 1-2 users.

## Integration Points

### External Services

| Service | Integration Pattern | Notes |
|---------|---------------------|-------|
| Linux hwmon sysfs | Direct file read/write via `pathlib.Path` | Requires `--privileged` Docker flag. Use full absolute paths from `.env`. |
| psutil | Python library import | Wraps hwmon reads. Use for temperature and RPM reads. Falls back to sysfs if psutil sensors return empty. |
| Docker host network | Port 8080 exposed in Dockerfile | Access from LAN browser. No auth needed for homelab. |

### Internal Boundaries

| Boundary | Communication | Notes |
|----------|---------------|-------|
| API routes ↔ Fan Service | Direct Python function call | Synchronous is fine — sysfs writes are fast (microseconds). No async needed. |
| API routes ↔ Hardware Reader | Direct Python function call | `psutil` calls are blocking but complete in <1ms. Wrap in `asyncio.to_thread` if ever a concern. |
| Frontend ↔ Backend | HTTP/JSON REST | `GET /api/stats` (read), `POST /api/fan/speed` (write), `POST /api/fan/restore` (restore auto). |
| Config ↔ All modules | Module-level import | `config.py` is imported at startup. No dependency injection framework needed at this scale. |
| Lifespan ↔ Fan Service | Direct call in context manager | `enable_manual()` in startup branch, `restore_auto()` in finally branch. |

## Build Order Implications

Components have clear dependencies. Build in this order to avoid blocking:

1. **config.py + detect_hwmon.py** — No dependencies. Foundation for everything else. Validate that paths load from env and detect_hwmon.py correctly identifies hardware paths.

2. **hardware/reader.py + hardware/fan_control.py** — Depends on config.py. Build and manually test sysfs reads/writes before any HTTP layer exists. Verifies the hardware access works in the privileged container context.

3. **main.py lifespan manager** — Depends on fan_control.py. Validates the startup/shutdown state transitions work correctly before routes are built.

4. **api/routes.py** — Depends on reader.py, fan_control.py, and lifespan. Can be tested with curl/httpie before the frontend exists.

5. **static/ frontend** — Depends on the API being stable. Build last. The UI is a consumer of the API, not a producer. Design API contract first.

## Sources

- [Fan speed control — ArchWiki](https://wiki.archlinux.org/title/Fan_speed_control) (HIGH confidence — official community documentation)
- [Linux Kernel hwmon sysfs-interface documentation](https://www.kernel.org/doc/Documentation/hwmon/sysfs-interface) (HIGH confidence — kernel official docs)
- [FastAPI Background Tasks](https://fastapi.tiangolo.com/tutorial/background-tasks/) (HIGH confidence — official FastAPI docs)
- [FastAPI Static Files](https://fastapi.tiangolo.com/tutorial/static-files/) (HIGH confidence — official FastAPI docs)
- [afancontrol documentation](https://afancontrol.readthedocs.io/en/latest/) (MEDIUM confidence — well-maintained open source project)
- [hhfc — Hwmon Handheld Fan Controller](https://github.com/Samsagax/hhfc) (MEDIUM confidence — open source reference implementation)
- [PID 1 Signal Handling in Docker — Peter Malmgren](https://petermalmgren.com/signal-handling-docker/) (MEDIUM confidence — widely cited, verified against Docker docs)
- [Pi Fan Dashboard — JustASquirrelinAround](https://github.com/JustASquirrelinAround/pifandashboard) (MEDIUM confidence — direct comparable project)
- [psutil documentation](https://psutil.readthedocs.io/) (HIGH confidence — official library docs)

---
*Architecture research for: NAS Fan Controller Dashboard (FastAPI + sysfs/hwmon + Docker)*
*Researched: 2026-03-03*
