# Project Research Summary

**Project:** TrueNAS Fan Controller Dashboard
**Domain:** NAS hardware monitoring and fan control web dashboard (Linux hwmon/sysfs, Docker, TrueNAS SCALE)
**Researched:** 2026-03-03
**Confidence:** HIGH

## Executive Summary

This project is a single-host, homelab-grade fan control dashboard that reads temperature and fan RPM via the Linux hwmon sysfs interface and writes PWM values to control fan speed on a QNAP TS-469L running TrueNAS SCALE. The recommended approach is a minimal Python/FastAPI backend serving a vanilla HTML/CSS/JS frontend, packaged as a privileged Docker container — no frontend framework, no database, no background message bus. The entire application can be built and deployed from a single `compose.yaml` and a handful of Python files. The architecture research confirms this is a well-understood pattern: analogous projects (truefan, pifandashboard, fan2go) all converge on the same sysfs-read/sysfs-write loop behind a lightweight HTTP API.

The critical differentiator between a working implementation and a broken one is not the technology choice — it is the hardware-specific defensive coding. Three sysfs facts dominate the pitfalls: hwmon index numbers are unstable across reboots, `pwm1_enable` may not exist on all chip drivers, and sysfs writes fail silently in newer TrueNAS SCALE namespace configurations unless host network namespace access is granted. Every pitfall in this research traces back to one of these three realities. The recommended architecture addresses all three: path detection by chip name (not index), an existence check before touching `pwm1_enable`, and a startup write-test to verify sysfs is not read-only.

The main risk is hardware safety: a fan left at PWM 0 in manual mode after a container crash can cause thermal damage. This is mitigated by three overlapping controls — a server-side minimum PWM floor (30), exec-form Dockerfile CMD so Python receives SIGTERM and can restore automatic mode, and a FastAPI lifespan manager that restores `pwm1_enable=2` on any exit including exceptions. These are non-negotiable implementation requirements, not optional hardening.

## Key Findings

### Recommended Stack

The stack is intentionally minimal. Python 3.12-slim as the container base avoids Alpine's musl libc build issues with psutil. FastAPI 0.135.1 provides async HTTP, Pydantic v2 validation, and native SSE support with zero extra configuration. Uvicorn 0.41.0 runs as a single-process ASGI server — no Gunicorn, no multiple workers (multiple workers would create race conditions on the shared hardware state). psutil 7.2.2 handles temperature, RPM, and CPU usage reads with a clean API over sysfs. pydantic-settings manages env-var-based configuration for hwmon paths.

The frontend is deliberately zero-dependency: plain HTML5, CSS custom properties for dark theme, and ES module JavaScript using `fetch` + `setInterval` for polling. No React, no Tailwind, no npm build step. This keeps the container image small and the deployment story simple. The only configuration surface is a `.env` file with five variables (PWM path, fan input path, CPU temp path, PWM floor, polling interval).

**Core technologies:**
- Python 3.12 (python:3.12-slim): Container runtime — Debian glibc is required for psutil wheel compatibility
- FastAPI 0.135.1: HTTP API framework — native Pydantic v2 validation, async, OpenAPI docs at zero cost
- Uvicorn 0.41.0 (single worker): ASGI server — exec form CMD required for correct SIGTERM handling
- psutil 7.2.2: Hardware reads — wraps sysfs temperature, RPM, CPU usage behind a stable Python API
- pydantic-settings 2.13.1: Configuration — typed, validated env-var loading from `.env` file
- Vanilla HTML/CSS/JS: Frontend — no build step, no framework, correct for a single-page dashboard

### Expected Features

All planned features fall in the P1 (launch) or P2 (add after validation) tier. There are no features in P1 that require unusual implementation complexity. The feature research confirms that every item marked "table stakes" is genuinely expected by users of homelab monitoring tools — none can be safely deferred. The anti-features list is equally clear: historical charting, automatic fan curves, multi-NAS support, and user authentication are anti-features for v1 because they multiply complexity without improving the core value proposition.

**Must have (table stakes):**
- Real-time CPU temperature with green/orange/red color coding — core value, expected by all comparable tools
- Fan RPM display — users cannot verify their control input worked without this
- PWM slider (0-255) with 500ms debounce and server-side minimum floor — the defining feature
- Auto-restore fan to automatic mode on container shutdown — hardware safety, non-negotiable
- REST API: GET /api/stats, POST /api/fan/speed, POST /api/fan/restore — enables the dashboard
- Hardware path detection utility (detect_hwmon.py) — setup prerequisite; without it users cannot configure the app
- Configurable hwmon paths via .env — the app is useless if paths are hardcoded
- Docker container with privileged access and documented compose config — the deployment story

**Should have (competitive):**
- Debounced auto-apply slider (no explicit "Apply" button) — better UX than truefan and most comparable tools
- Low fan speed warning when PWM < 40 — safety signal; consistent with iDRAC and QNAP DSM behavior
- CPU usage percentage display — low-cost context alongside temperature
- Fan speed change logging to stdout — audit trail via container logs; expected by sysadmin audience
- On-demand restore-to-auto endpoint (POST /api/fan/restore) — manual recovery without container restart

**Defer (v2+):**
- Automatic fan curves / PID controller — high complexity, hardware-specific tuning, v1's manual control + hardware auto mode is safer
- Multi-sensor support (disk temps, GPU) — increases complexity for limited v1 gain
- Prometheus metrics endpoint — addable post-launch when users request Grafana integration
- Historical charting built-in — explicit anti-feature; export to Prometheus/Grafana instead

### Architecture Approach

The architecture is a three-layer monolith in a single container: a hardware abstraction layer (reader.py + fan_control.py), a thin FastAPI API layer (routes.py with Pydantic validation), and a vanilla JS frontend served as static files. There is no separate web server — FastAPI's StaticFiles mount serves the frontend from the same process. The FastAPI lifespan context manager owns the hardware mode transitions on startup and shutdown. The config module is the single source of truth for all hwmon paths and tuning parameters loaded from the environment.

**Major components:**
1. Hardware Reader (hardware/reader.py) — psutil-based reads for temperature, RPM, CPU usage; never touched by routes directly
2. Fan Control Service (hardware/fan_control.py) — sysfs PWM writes, floor/ceiling clamping, pwm1_enable existence check, auto-restore
3. FastAPI API Layer (api/routes.py) — validates input with Pydantic, delegates to hardware layer, returns structured JSON
4. Lifespan Manager (main.py) — enable_manual() on startup, restore_auto() in finally block on shutdown
5. Config / Path Registry (config.py) — pydantic-settings reads .env at startup; all other modules import from here
6. Static File Server — FastAPI StaticFiles mount serving index.html, app.js, styles.css
7. Hardware Detection Utility (scripts/detect_hwmon.py) — one-time setup script; enumerates /sys/class/hwmon/*/name by chip name, not index

### Critical Pitfalls

1. **Hardcoded hwmon index numbers** — The `hwmonN` index changes every reboot based on kernel module load order. Never hardcode `/sys/class/hwmon/hwmon2/pwm1`. The detection utility must enumerate by chip name (`it87`, `f71869a`, etc.) and write resolved absolute paths to `.env`. Re-validate paths on every container start.

2. **pwm1_enable may not exist** — On QNAP embedded controller (qnap-mcu-hwmon) drivers, `pwm1_enable` is an optional sysfs attribute that is deliberately absent. Writing to it without checking produces a `FileNotFoundError` that crashes the app at startup. Use `os.path.exists()` before every read/write of `pwm1_enable`.

3. **sysfs read-only after TrueNAS SCALE 23.10+** — The `privileged: true` Docker flag is necessary but not sufficient. TrueNAS SCALE Cobia and later may mount sysfs as a read-only namespace projection inside the container. The deployment config must also enable "Host Network Namespace" in the TrueNAS app settings. Add a startup write-test that reports a human-readable error if sysfs is read-only.

4. **Fan stuck in manual mode after SIGKILL** — SIGTERM cleanup (writing `pwm1_enable=2`) is only guaranteed if Python is PID 1. Use exec-form `CMD ["uvicorn", ...]` in the Dockerfile. Add `stop_grace_period: 30s` in compose. The PWM floor (30) limits thermal damage if cleanup is skipped by SIGKILL.

5. **Blocking sysfs I/O inside async def endpoints** — Plain `open()` calls in `async def` FastAPI handlers block the event loop. sysfs reads over slow I2C/LPC buses can stall for tens of milliseconds. Architecture decision: either use `def` endpoints (FastAPI offloads to thread pool automatically) or wrap all sysfs calls in `asyncio.to_thread()`. Decide at the start; do not mix.

6. **it87 kernel module wiped by TrueNAS OS updates** — The IT8721F chip driver is not built into the TrueNAS SCALE kernel. Each OS update removes the manually-compiled module. The detection utility must report a clear error when the module is absent. Document `modprobe it87` as a host-level prerequisite (outside Docker) via a TrueNAS init script.

7. **PWM 0 stops the fan entirely** — Enforce `PWM_FLOOR = 30` server-side unconditionally. Never accept and write a raw `pwm=0`. The slider minimum in the frontend should also be set to `PWM_FLOOR`, not 0.

## Implications for Roadmap

Based on research, the architecture's build-order section and the pitfall-to-phase mapping both converge on the same sequencing. The hardware layer must be proven before any API is built, and the API must be proven before the UI is built. Skip this order and debugging becomes exponentially harder — a UI bug and a sysfs permission bug look identical from the browser.

### Phase 1: Hardware Foundation and Path Detection

**Rationale:** All subsequent phases depend on verified sysfs access. If the hardware layer is broken, nothing else works. This is also where the highest-stakes pitfalls live — the `it87` module, the hwmon index instability, and the TrueNAS namespace issue must all be resolved before writing a single line of API code.
**Delivers:** `config.py` with env-var loading, `scripts/detect_hwmon.py` that enumerates chip names (not indexes), and `hardware/reader.py` + `hardware/fan_control.py` with direct sysfs verification.
**Addresses:** Configurable hardware paths via .env, hardware path detection utility.
**Avoids:** Pitfalls 1 (hardcoded index), 2 (missing pwm1_enable), 3 (sysfs read-only), 6 (missing kernel module).

### Phase 2: Backend API and Safety Mechanisms

**Rationale:** The API is the contract for the frontend. Build it before the UI so the contract is stable. The safety mechanisms (signal handling, lifespan manager, PWM floor) must be built in this phase — not added as afterthoughts — because they are architecturally load-bearing and affect how every endpoint behaves.
**Delivers:** `main.py` with lifespan context manager, `api/routes.py` with GET /api/stats, POST /api/fan/speed, POST /api/fan/restore. All endpoints validated with Pydantic, all sysfs writes going through fan_control.set_pwm(). Signal handling and shutdown cleanup functional.
**Uses:** FastAPI 0.135.1, Pydantic v2, Uvicorn exec-form CMD, single-worker configuration.
**Implements:** API Layer, Fan Control Service, Lifespan Manager components.
**Avoids:** Pitfalls 4 (fan in manual mode on crash), 5 (blocking event loop), 7 (PWM 0 fan stop).

### Phase 3: Frontend Dashboard

**Rationale:** The frontend is a consumer of the stable API from Phase 2. Building it last means the API contract will not change mid-UI development. The entire UI is read-mostly — it polls and renders. The only write path is the debounced slider.
**Delivers:** `static/index.html`, `static/app.js` (polling loop, debounced slider, DOM updates), `static/styles.css` (dark theme, responsive layout). Includes color-coded temperature display, RPM display, CPU usage, low-fan-speed warning, last-updated timestamp, and slider-vs-poll-cycle UX fix (suppress poll updates to slider while dragging).
**Addresses:** Dark theme, mobile-responsive layout, debounced auto-apply, real-time display with staleness indicator.
**Avoids:** UX pitfalls — slider fight with poll cycle, no feedback on write failure, raw PWM without percentage display.

### Phase 4: Docker Packaging and Deployment Documentation

**Rationale:** The container configuration and deployment documentation address the TrueNAS-specific deployment pitfalls that cannot be validated locally. This phase is last because it wraps the verified application in the correct container configuration.
**Delivers:** `Dockerfile` (exec-form CMD, non-root user, python:3.12-slim base), `compose.yaml` (privileged:true, stop_grace_period:30s, env_file:.env), `.env.example`, deployment checklist (host network namespace requirement, modprobe it87, sysfs write-test at startup).
**Avoids:** Pitfall 3 (sysfs read-only in TrueNAS 23.10+), Pitfall 4 (SIGTERM not reaching Python via shell PID 1).

### Phase Ordering Rationale

- Hardware before API before frontend is the dependency order enforced by the architecture itself. Each layer is a consumer of the layer below.
- Safety mechanisms (signal handling, PWM floor, lifespan manager) belong in Phase 2 because they are part of the API contract, not a polish layer.
- Deployment documentation belongs in Phase 4 because the TrueNAS-specific requirements (host namespace, modprobe it87) are deployment-environment concerns that can only be fully validated on the target hardware.
- The detection utility lands in Phase 1 because it is a prerequisite for configuring the `.env` file that all subsequent phases depend on.

### Research Flags

Phases likely needing deeper research during planning:
- **Phase 1 (Hardware Foundation):** The `it87` kernel module situation on TrueNAS SCALE Electric Eel (24.10) is flagged as potentially different from earlier releases. Verify module availability and loading mechanism on the actual target kernel before implementation. Community reports suggest the approach confirmed on Dragonfish (24.04) may not work on Electric Eel (24.10-RC). This needs hands-on validation.
- **Phase 4 (Deployment):** TrueNAS SCALE's "Host Network Namespace" option labeling and availability may change between TrueNAS UI versions. Verify the exact setting name and location in the current TrueNAS SCALE Electric Eel release before writing deployment documentation.

Phases with standard patterns (skip research-phase):
- **Phase 2 (Backend API):** FastAPI + Pydantic v2 + Uvicorn is a thoroughly documented, stable combination. The lifespan context manager pattern is the officially recommended replacement for the deprecated startup/shutdown event decorators. No additional research needed.
- **Phase 3 (Frontend):** Vanilla JS polling with `setInterval` + `fetch` is a standard, well-understood pattern. No framework research required.

## Confidence Assessment

| Area | Confidence | Notes |
|------|------------|-------|
| Stack | HIGH | All versions verified against PyPI. python:3.12-slim vs Alpine tradeoff well-documented. No uncertainty. |
| Features | HIGH | Grounded in live comparable projects (truefan, fan2go, iDRAC Docker controller) and community forum post-mortems. MVP boundary is clear. |
| Architecture | HIGH | Build order and component boundaries are directly validated by existing comparable projects. The lifespan manager pattern is from official FastAPI docs. |
| Pitfalls | HIGH | Multiple authoritative sources per pitfall: kernel docs, TrueNAS community posts with real failure reports, and open-source project issues. |

**Overall confidence:** HIGH

### Gaps to Address

- **it87 module on TrueNAS SCALE Electric Eel (24.10):** Community reports indicate the module loading approach confirmed on Dragonfish may not carry over to Electric Eel. Must be tested on the actual target system before Phase 1 implementation. If the module cannot be loaded, the entire project depends on an alternative hwmon chip being exposed by the stock kernel.
- **QNAP TS-469L specific hwmon chip exposure:** The IT8721F (IT87 family) is documented as the likely chip, but the TS-469L's TrueNAS SCALE environment may expose a different driver (`qnap-mcu-hwmon`, `qnap-ec`) depending on the kernel version. The detection utility in Phase 1 must be tested against the live system before drawing further conclusions.
- **Async vs sync endpoint strategy:** Research identifies both `def` endpoints (FastAPI thread pool) and `async def` + `asyncio.to_thread()` as valid approaches to avoid blocking sysfs I/O. Either works; the team must pick one and apply it consistently. The `def` approach is simpler and recommended for this project scale.

## Sources

### Primary (HIGH confidence)
- [PyPI — fastapi 0.135.1](https://pypi.org/project/fastapi/) — version and Python requirements verified
- [PyPI — uvicorn 0.41.0](https://pypi.org/project/uvicorn/) — version verified
- [PyPI — psutil 7.2.2](https://pypi.org/project/psutil/) — version verified
- [PyPI — pydantic-settings 2.13.1](https://pypi.org/project/pydantic-settings/) — version verified
- [Linux Kernel docs — hwmon/sysfs-interface](https://docs.kernel.org/hwmon/sysfs-interface.html) — pwmX_enable optional attribute confirmed
- [Linux sysfs rules](https://docs.kernel.org/admin-guide/sysfs-rules.html) — hwmon index instability confirmed
- [FastAPI official docs — lifespan context manager](https://fastapi.tiangolo.com/tutorial/lifespan/) — startup/shutdown pattern confirmed
- [FastAPI official docs — Static Files](https://fastapi.tiangolo.com/tutorial/static-files/) — StaticFiles mount pattern confirmed
- [TrueNAS Docs — Custom App Screens](https://www.truenas.com/docs/scale/scaleuireference/apps/installcustomappscreens/) — privileged mode available confirmed

### Secondary (MEDIUM confidence)
- [ArchWiki — Fan speed control](https://wiki.archlinux.org/title/Fan_speed_control) — hwmon write patterns, pwm1_enable usage
- [pythonspeed.com — Best Docker base image for Python](https://pythonspeed.com/articles/base-image-python-docker-images/) — python:3.12-slim vs Alpine analysis
- [TrueNAS Community — Docker container fan control from HDD temp](https://forums.truenas.com/t/how-i-used-a-docker-container-to-adjust-the-fans-from-the-hdd-temp/11146) — real deployment post-mortem
- [TrueNAS Community — Adventures in TrueNAS SCALE on QNAP hardware](https://www.truenas.com/community/threads/adventures-in-truenas-scale-on-qnap-hardware.95372/page-2) — QNAP-specific kernel module issues
- [petermalmgren.com — Signal handling in Docker](https://petermalmgren.com/signal-handling-docker/) — PID 1 SIGTERM forwarding
- [Hynek Schlawack — Why your Dockerized application isn't receiving signals](https://hynek.me/articles/docker-signals/) — exec form CMD requirement
- [joonas.fi — Stable device path for Linux hwmon interfaces](https://joonas.fi/2021/07/stable-device-path-for-linux-hwmon-interfaces/) — hwmon index enumeration by name

### Tertiary (MEDIUM-LOW confidence)
- [TrueNAS Community — QNAP 1282 fan control](https://forums.truenas.com/t/qnap-1282-fan-control/4377) — QNAP-specific hwmon behavior, community-reported
- [Unraid bug report — Auto Fan Control assumes pwmX_enable exists](https://forums.unraid.net/bug-reports/stable-releases/692-auto-fan-control-assumes-pwm-enable-sysfs-attribute-exists-r1617/) — real-world pwm1_enable absence failure, needs cross-validation on this specific hardware
- [GitHub — guedou/TS-453Be fan control documentation](https://github.com/guedou/TS-453Be/blob/master/doc/fan_control.md) — QNAP fan control reference, different model, directionally applicable

---
*Research completed: 2026-03-03*
*Ready for roadmap: yes*
