# Stack Research

**Domain:** Lightweight NAS hardware monitoring and fan control web dashboard
**Researched:** 2026-03-03
**Confidence:** HIGH — all versions verified against PyPI and official sources

## Recommended Stack

### Core Technologies

| Technology | Version | Purpose | Why Recommended |
|------------|---------|---------|-----------------|
| Python | 3.12.x | Runtime | Slim Docker image widely available; 3.12 is the stable LTS-equivalent with full security patches as of early 2026. 3.13 exists but 3.12-slim images are more battle-tested in container deployments. |
| FastAPI | 0.135.1 | HTTP API framework | Industry standard for lightweight async Python APIs. Native SSE support added in 0.135.0 (released Feb 2026). Automatic OpenAPI docs included at zero cost. Pydantic v2 validation built in. Far less ceremony than Flask for JSON APIs. |
| Uvicorn | 0.41.0 | ASGI server | The only production-grade ASGI server for FastAPI. Single-process mode is correct for single-container homelab deployment — no Gunicorn needed here. Uvicorn 0.41.0 released Feb 16, 2026. |
| psutil | 7.2.2 | Hardware sensor reads | The standard library for CPU/memory/temperature/fan queries from Python. `sensors_temperatures()` and `sensors_fans()` abstract over sysfs cleanly. 30M+ weekly downloads. Verified stable, no known CVEs. |
| python-dotenv | 1.2.2 | Environment variable loading | Reads `.env` file for configurable hwmon paths. 12-factor compliant. Simple, zero magic. Latest release Mar 1, 2026. |
| pydantic | 2.12.5 | Request/response validation | FastAPI requires Pydantic >=2.7.0 (v1 dropped in FastAPI 0.126.0). PWM range clamping and input validation are free with Pydantic models. |
| pydantic-settings | 2.13.1 | Settings management | Reads env vars and `.env` file into a typed `Settings` model. Better than bare `os.environ` for configurable hwmon paths. Latest release Feb 19, 2026. |

### Supporting Libraries

| Library | Version | Purpose | When to Use |
|---------|---------|---------|-------------|
| python-multipart | >=0.0.18 | Form parsing for FastAPI | Required if any form submission is used. Include defensively since FastAPI[standard] pulls it in anyway. |
| httptools | >=0.6.4 | Fast HTTP parsing for Uvicorn | Included via `uvicorn[standard]`. Gives 10-20% request throughput gain. Irrelevant at 2-3 second polling intervals but zero cost to include. |
| uvloop | >=0.21.0 | Fast event loop for Uvicorn | Included via `uvicorn[standard]`. Only applies on Linux — exactly the deployment target. No Windows build needed, this is Docker-on-Linux. |

### Frontend Technologies

| Technology | Version/Standard | Purpose | Why Recommended |
|------------|-----------------|---------|-----------------|
| HTML5 / CSS3 / Vanilla JS | Browser-native | Single-page dashboard | No build step, no npm, no node_modules — the container stays small and the Dockerfile stays simple. `fetch()` + `setInterval()` is the correct polling primitive for 2-3 second refresh cycles. Adding React/Vue would add complexity and build infrastructure with zero benefit for a single-page read-mostly dashboard. |
| CSS Custom Properties | Browser-native | Dark theme variables | Avoids Tailwind/Bootstrap. A dozen CSS variables for colors and spacing is all that's needed. Mobile-friendly with Flexbox. |
| ES Modules | Browser-native | JS code organization | `<script type="module">` in modern browsers. Allows splitting fetch logic, DOM updates, and slider debounce into separate logical blocks without a bundler. |

### Development Tools

| Tool | Purpose | Notes |
|------|---------|-------|
| Docker | Container packaging | `python:3.12-slim` base image. Privileged mode required for sysfs PWM writes. Port 8080 exposed. |
| docker-compose | Local development and deployment | Simplest way to manage env vars, port bindings, and privileged flag. Single `compose.yaml` file. |
| `.env` file | hwmon path configuration | Variables: `FAN_PWM_PATH`, `FAN_RPM_PATH`, `CPU_TEMP_PATH`, `MIN_PWM`, `MAX_PWM`. Loaded by python-dotenv at startup. |

## Installation

```bash
# requirements.txt — pin exact versions for reproducible container builds
fastapi==0.135.1
uvicorn[standard]==0.41.0
psutil==7.2.2
python-dotenv==1.2.2
pydantic==2.12.5
pydantic-settings==2.13.1
```

```dockerfile
# Dockerfile
FROM python:3.12-slim

WORKDIR /app

# Layer caching: copy requirements first, install, then copy code
COPY requirements.txt .
RUN pip install --no-cache-dir -r requirements.txt

COPY . .

# Run as non-root where possible
# NOTE: privileged mode is set at docker run / compose level, not here
EXPOSE 8080
CMD ["uvicorn", "main:app", "--host", "0.0.0.0", "--port", "8080"]
```

```yaml
# compose.yaml
services:
  fan-controller:
    build: .
    ports:
      - "8080:8080"
    env_file: .env
    privileged: true          # Required for sysfs PWM writes
    restart: unless-stopped
```

## Alternatives Considered

| Recommended | Alternative | When to Use Alternative |
|-------------|-------------|-------------------------|
| FastAPI | Flask | If the team has deep Flask experience and prefers synchronous code. Flask 3.x now supports async but lacks automatic validation and OpenAPI. No benefit over FastAPI for this use case. |
| FastAPI | Starlette (raw) | If FastAPI's automatic validation overhead mattered — it doesn't at homelab scale. FastAPI is just Starlette + Pydantic, so there is no reason to drop to raw Starlette. |
| Uvicorn (single process) | Gunicorn + UvicornWorker | If multi-core CPU throughput were needed. A homelab fan controller serving 1-2 browsers does not need multiple workers. Single process is simpler and easier to reason about. |
| python:3.12-slim | python:3.12-alpine | Alpine uses musl libc. psutil builds from source on Alpine (no pre-built wheel), adding build time and potential compatibility issues with kernel sensor interfaces. Slim Debian is the correct choice. |
| python:3.12-slim | python:3.13-slim-trixie | 3.13 is available but 3.12 has more community-tested slim images as of early 2026. Upgrade when 3.12 reaches end-of-life (Oct 2028). |
| Vanilla HTML/CSS/JS | React / Vue / Svelte | Appropriate if the UI had multiple complex interactive views, client-side routing, or shared state. A single-page fan speed slider with 3 stat displays does not justify a frontend framework and build pipeline. |
| Vanilla HTML/CSS/JS | HTMX | Reasonable alternative if server-side HTML rendering is preferred. HTMX adds ~14KB and enables polling with `hx-trigger="every 2s"`. Perfectly valid, but the stated constraint is plain HTML/CSS/JS. |
| pydantic-settings | bare os.environ | pydantic-settings gives typed, validated config with default values in one class. Bare `os.environ.get()` calls scattered through the code are harder to audit and test. |
| psutil | direct sysfs reads | Direct `/sys/class/hwmon/*/temp*_input` reads work. psutil is preferred for temperature and fan RPM reads because it handles path discovery and unit conversion. Direct sysfs writes are still required for PWM control since psutil has no write API. |

## What NOT to Use

| Avoid | Why | Use Instead |
|-------|-----|-------------|
| Alpine base image | musl libc breaks psutil wheel resolution. Falls back to building from source — slower builds, potential sensor interface quirks | `python:3.12-slim` (Debian-based) |
| Pydantic v1 | Dropped in FastAPI 0.126.0+. No longer supported by Pydantic team for Python 3.14+. Dead end. | Pydantic v2 (included with FastAPI 0.135.1) |
| Gunicorn | Unnecessary complexity for a single-container homelab deployment. Gunicorn managed Uvicorn workers before Uvicorn gained its own worker management — that era is over. | `uvicorn` directly |
| WebSockets | Bidirectional protocol overkill for server-to-client dashboard updates. Higher complexity, no benefit over polling at 2-3 second intervals. | REST polling with `fetch` + `setInterval`, or FastAPI native SSE if push is preferred |
| SQLite / any database | The project explicitly out-of-scopes historical data storage. A database adds operational overhead (migrations, backups, Docker volume) for zero user value in v1. | In-memory state only |
| Redis | No inter-process communication needed. Single Uvicorn process, no background worker bus. | In-process Python dict / deque for any ephemeral state |
| lm-sensors (CLI tool) | Requires installing `lm-sensors` package in the container and parsing CLI output. psutil wraps the same sysfs data without the extra package. | psutil for reads; direct sysfs writes for PWM |
| nginx reverse proxy | Adds container complexity. For a homelab dashboard on a trusted network, Uvicorn serves HTTP directly on port 8080 without a reverse proxy. | Uvicorn directly |
| `fastapi[standard]` meta-package | Pulls in `fastapi-cli`, `email-validator`, `jinja2`, `python-multipart` — most of which are unused here. Pin individual packages for a leaner container. | Pin `fastapi`, `uvicorn[standard]`, and only what is needed |

## Stack Patterns by Variant

**If the project later adds automatic fan curves (PID controller):**
- Add `asyncio.create_task()` background loop in FastAPI lifespan
- No additional libraries needed — Python's async machinery handles this

**If the project later needs historical data (not in scope for v1):**
- Add `SQLite` via `aiosqlite` + `databases` for async access
- Or `InfluxDB` + `Grafana` for time-series dashboarding
- Do not retrofit into v1; design as a separate service

**If multi-NAS support is ever added:**
- Promote hwmon paths from env vars to a YAML/TOML config file
- Consider `tomllib` (stdlib in Python 3.11+, no extra dependency)

**If the frontend ever needs more than one page:**
- Add HTMX for server-side rendering approach (minimal JS)
- Or Alpine.js (~15KB) for reactive state without a build step
- Full React/Vue only if 5+ pages with complex shared state

## Version Compatibility

| Package | Compatible With | Notes |
|---------|-----------------|-------|
| fastapi==0.135.1 | pydantic>=2.7.0 | Pydantic v1 fully dropped. Do not mix. |
| fastapi==0.135.1 | starlette>=0.46.0 | Pulled automatically as dependency. Required for SSE and exception unwrapping. |
| uvicorn==0.41.0 | Python>=3.10 | Tested on Python 3.12 — the recommended runtime. |
| psutil==7.2.2 | Python>=3.6, CPython + PyPy | No known issues with Python 3.12 slim container. |
| python:3.12-slim | TrueNAS SCALE (Linux/Docker) | Debian glibc is compatible with TrueNAS SCALE's Linux kernel sysfs interface. |

## hwmon Path Strategy

This is the single most hardware-specific concern. hwmon indices (`hwmon0`, `hwmon1`, etc.) are assigned at kernel module load order and can shift between reboots or kernel updates.

**Correct approach:**
1. Ship a `detect_paths.py` utility script that scans `/sys/class/hwmon/*/name` and prints candidate paths
2. Operator runs the script once, copies results into `.env`
3. Container reads `.env` via pydantic-settings at startup
4. Log the resolved paths on startup so the operator can verify

**Do not** hardcode hwmon paths. **Do not** auto-detect at runtime without user confirmation — a wrong PWM path written at 255 on the wrong device is dangerous.

## Sources

- [PyPI — fastapi 0.135.1](https://pypi.org/project/fastapi/) — version and Python requirements verified
- [PyPI — uvicorn 0.41.0](https://pypi.org/project/uvicorn/) — version verified
- [PyPI — psutil 7.2.2](https://pypi.org/project/psutil/) — version verified
- [PyPI — python-dotenv 1.2.2](https://pypi.org/project/python-dotenv/) — version verified
- [PyPI — pydantic 2.12.5](https://pypi.org/project/pydantic/) — version verified
- [PyPI — pydantic-settings 2.13.1](https://pypi.org/project/pydantic-settings/) — version verified
- [FastAPI release notes — SSE native support in 0.135.0](https://fastapi.tiangolo.com/release-notes/) — HIGH confidence
- [pythonspeed.com — Best Docker base image for Python (Feb 2026)](https://pythonspeed.com/articles/base-image-python-docker-images/) — MEDIUM confidence (independent expert analysis)
- [FastAPI official docs — Server-Sent Events](https://fastapi.tiangolo.com/tutorial/server-sent-events/) — HIGH confidence
- [Linux Kernel docs — pwm-fan driver](https://docs.kernel.org/hwmon/pwm-fan.html) — HIGH confidence
- [ArchWiki — Fan speed control](https://wiki.archlinux.org/title/Fan_speed_control) — MEDIUM confidence (community-maintained, consistently accurate for hwmon)
- [TrueNAS Docs — Custom App Screens](https://www.truenas.com/docs/scale/scaleuireference/apps/installcustomappscreens/) — HIGH confidence (privileged mode confirmed available in TrueNAS SCALE Docker)

---
*Stack research for: NAS Fan Controller Dashboard (FastAPI + Vanilla JS + Docker)*
*Researched: 2026-03-03*
