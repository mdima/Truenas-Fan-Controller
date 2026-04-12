# Phase 04: Docker Deployment - Research

**Researched:** 2026-03-04
**Domain:** Docker / docker compose / .NET 10 container packaging
**Confidence:** HIGH

---

<user_constraints>
## User Constraints (from CONTEXT.md)

### Locked Decisions

- **Container user:** Run as root inside the container — homelab-only, trusted LAN, no external exposure
- **SSH key mount:** Read-only at `/app/ssh/key` (volume mount pattern from Phase 2.1)
- **SSH key errors:** Fail fast with actionable fix steps — no auto-fix of permissions
- **Health check:** Skip HEALTHCHECK in Dockerfile for v1 — health endpoint is v2 (MET-01)
- **Detection utility:** Support `docker compose run nasfancontroller --detect` — one container for both setup and running; same SSH env vars and key mount used for detection as for running
- **Graceful shutdown:** `stop_grace_period: 30s` — best-effort single attempt to restore auto mode on SSH failure during shutdown, log warning, exit cleanly
- **Restart policy:** `restart: unless-stopped` — no startup delay or dependency check
- **README structure:** Quick start first (5-step guide), then detailed sections; full TrueNAS SSH walkthrough with exact commands; troubleshooting section
- **Build strategy:** Local build only for v1 — `docker compose build` then `docker compose up`; no registry publishing; image stays generic via env_file
- **Platform:** amd64 only — QNAP TS-469L is x86, no ARM support needed
- **Compose config:** `container_name: nasfancontroller`; logging limits with json-file driver; port 8080:8080; SSH key volume `~/.ssh/truenas_key:/app/ssh/key:ro`

### Claude's Discretion

- Exact Dockerfile optimization (layer caching, multi-stage build details)
- .dockerignore refinements
- Exact logging limit values (max-size, max-file)
- README formatting and exact wording
- Whether to include a `compose.debug.yaml` override or remove it

### Deferred Ideas (OUT OF SCOPE)

- CI/CD pipeline with GitHub Actions to auto-build and publish to GHCR
- HEALTHCHECK endpoint (/healthz) — v2 requirement MET-01
- Multi-platform builds (ARM support)
</user_constraints>

---

<phase_requirements>
## Phase Requirements

| ID | Description | Research Support |
|----|-------------|-----------------|
| DEP-01 | Application runs as a Docker container using .NET 10 runtime image | Multi-stage Dockerfile using `mcr.microsoft.com/dotnet/aspnet:10.0` as runtime base; SDK image for build stage |
| DEP-02 | docker-compose.yml runs container — SSH key mounted read-only, env_file for config | SSH key volume `:ro`, env_file directive, root user, port 8080:8080 |
| DEP-03 | Container exposes port 8080 and restarts unless stopped | `ports: ["8080:8080"]`, `restart: unless-stopped`, `stop_grace_period: 30s` |
| DEP-04 | README documents how to run detection utility, configure .env, build and deploy | `docker compose run nasfancontroller --detect`, .env.example documentation, step-by-step guide |
</phase_requirements>

---

## Summary

Phase 4 packages the completed .NET 10 Blazor Server application into a Docker container and documents the deployment workflow for homelab users. The application is already feature-complete (Phases 1-3); this phase is purely infrastructure and documentation.

The existing VS-scaffolded `Dockerfile` and `compose.yaml` are correct in structure but need targeted corrections: port 5108 must become 8080 everywhere, the `USER app` directive must be removed (root per locked decision), `ASPNETCORE_URLS` must be updated, and compose.yaml needs `restart`, `stop_grace_period`, `container_name`, and logging entries added.

The `--detect` subcommand is already implemented in `Program.cs` and works by reading SSH env vars before the web host starts. Docker surfaces it naturally via `docker compose run nasfancontroller --detect` — no Dockerfile changes are needed for this to work; the existing exec-form ENTRYPOINT already passes args through.

**Primary recommendation:** Fix port/user in existing Dockerfile, add compose fields, write .env.example, write README. This is configuration correction, not new development.

---

## Standard Stack

### Core

| Library / Tool | Version | Purpose | Why Standard |
|----------------|---------|---------|--------------|
| `mcr.microsoft.com/dotnet/aspnet` | 10.0 | Runtime base image | Official Microsoft image; SDK excluded from final layer |
| `mcr.microsoft.com/dotnet/sdk` | 10.0 | Build stage only | Compiles and publishes the app; not in final image |
| Docker Compose v2 | (bundled with Docker Desktop / Docker Engine) | Container orchestration | `docker compose` (v2 CLI) — no version key needed in compose.yaml |

### Supporting

| Tool | Version | Purpose | When to Use |
|------|---------|---------|-------------|
| `.dockerignore` | n/a | Exclude non-essential files from build context | Always; reduces build time and avoids leaking .env/secrets |
| `json-file` logging driver | built-in | Log rotation to prevent disk exhaustion | Default driver; configure max-size/max-file |

### Alternatives Considered

| Instead of | Could Use | Tradeoff |
|------------|-----------|----------|
| `mcr.microsoft.com/dotnet/aspnet:10.0` | `-alpine` variant | Alpine saves ~80MB but requires musl-compat testing; standard Debian image is safer for SSH.NET native libs |
| `json-file` driver | `local` driver | local has better compression but requires explicit `docker logs` config; json-file is universally understood |
| `restart: unless-stopped` | `restart: always` | `always` restarts even after explicit `docker stop`; `unless-stopped` respects intentional stops — correct choice for homelab |

**Installation (user-side prerequisites):**
```bash
# Docker Engine (Linux) or Docker Desktop (Windows/macOS)
docker --version   # must be 20.10+
docker compose version  # must be v2 (compose plugin)
```

---

## Architecture Patterns

### Recommended Project Structure

```
/ (repo root)
├── src/NasFanController/
│   └── Dockerfile          # multi-stage build (build → publish → final)
├── compose.yaml            # production compose file
├── compose.debug.yaml      # VS debug override (keep or remove per discretion)
├── .dockerignore           # already correct
├── .env                    # runtime secrets (gitignored)
├── .env.example            # committed template with all vars documented
└── README.md               # deployment guide
```

### Pattern 1: Multi-Stage Dockerfile (Corrected)

**What:** Build stage uses SDK image; final stage uses lightweight ASP.NET runtime image. Build artifacts copied via `COPY --from=publish`.

**When to use:** Always for .NET production containers — keeps image small (~200MB vs 2GB+).

**Key corrections needed on existing Dockerfile:**
- `EXPOSE 5108` → `EXPOSE 8080`
- `ENV ASPNETCORE_URLS=http://+:5108` → `ENV ASPNETCORE_URLS=http://+:8080`
- Remove `USER app` (root per locked decision)
- ENTRYPOINT is already exec-form `["dotnet", "NasFanController.dll"]` — do NOT change; exec-form is required for SIGTERM to reach the .NET process as PID 1

**Example (corrected final stage):**
```dockerfile
# Source: existing src/NasFanController/Dockerfile + corrections
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS base
WORKDIR /app
EXPOSE 8080
ENV ASPNETCORE_URLS=http://+:8080
# No USER directive — run as root per homelab decision

FROM --platform=$BUILDPLATFORM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG configuration=Release
WORKDIR /src
COPY ["src/NasFanController/NasFanController.csproj", "src/NasFanController/"]
RUN dotnet restore "src/NasFanController/NasFanController.csproj"
COPY . .
WORKDIR "/src/src/NasFanController"
RUN dotnet build "NasFanController.csproj" -c $configuration -o /app/build

FROM build AS publish
ARG configuration=Release
RUN dotnet publish "NasFanController.csproj" -c $configuration -o /app/publish /p:UseAppHost=false

FROM base AS final
WORKDIR /app
COPY --from=publish /app/publish .
ENTRYPOINT ["dotnet", "NasFanController.dll"]
```

### Pattern 2: Compose File with All Required Fields

**What:** Single compose.yaml with all locked fields: port, restart, grace period, logging, SSH key volume, env_file.

**Example (corrected compose.yaml):**
```yaml
services:
  nasfancontroller:
    container_name: nasfancontroller
    image: nasfancontroller
    build:
      context: .
      dockerfile: src/NasFanController/Dockerfile
    ports:
      - "8080:8080"
    env_file:
      - .env
    volumes:
      - ~/.ssh/truenas_key:/app/ssh/key:ro
    user: root
    restart: unless-stopped
    stop_grace_period: 30s
    logging:
      driver: json-file
      options:
        max-size: "10m"
        max-file: "3"
```

### Pattern 3: Detection via `docker compose run`

**What:** Run the `--detect` subcommand without starting the web host. Uses the same service definition — Docker passes trailing args as CMD, which .NET receives via `args`.

**Command (user runs):**
```bash
docker compose run --rm nasfancontroller --detect
```

**How it works:** Exec-form ENTRYPOINT `["dotnet", "NasFanController.dll"]` becomes `dotnet NasFanController.dll --detect`. `Program.cs` checks `args.Contains("--detect")` before `WebApplication.CreateBuilder` — Kestrel never starts. SSH vars come from the same `.env` file; key mounts from the same volume definition.

**No Dockerfile changes needed** — this works with the current ENTRYPOINT because `docker compose run SERVICE ARGS` appends ARGS to the ENTRYPOINT, not replaces it (exec-form behavior).

### Pattern 4: .env.example

**What:** Committed template with all variables, their purpose, and example values. Users copy to `.env` and edit.

**Example:**
```dotenv
# ============================================================
# TrueNAS Fan Controller — Environment Variables
# Copy to .env and fill in values for your system
# ============================================================

# SSH connection to TrueNAS host
SSH__Host=truenas.local       # hostname or IP of your TrueNAS machine
SSH__Port=22                  # SSH port (default 22)
SSH__Username=root            # SSH user with sysfs access
SSH__KeyPath=/app/ssh/key     # path inside container — do not change

# Temperature sensor path (millidegrees Celsius — app divides by 1000)
Hardware__TempInputPath=/sys/class/thermal/thermal_zone0/temp

# Fan speed sensor path (RPM)
Hardware__FanInputPath=/sys/class/hwmon/hwmon0/fan1_input

# PWM control output path (0-255)
Hardware__PwmPath=/sys/class/hwmon/hwmon0/pwm1

# PWM mode control path (OPTIONAL — leave blank if not available)
Hardware__PwmEnablePath=/sys/class/hwmon/hwmon0/pwm1_enable
```

### Anti-Patterns to Avoid

- **Shell-form ENTRYPOINT (`ENTRYPOINT dotnet NasFanController.dll`):** The shell becomes PID 1 and swallows SIGTERM. The .NET process never receives the shutdown signal. SafetyLifecycleService (which restores fan auto mode) is never triggered. Always use exec-form brackets.
- **Port mismatch between EXPOSE/ASPNETCORE_URLS/compose ports:** .NET 8+ containers default to 8080. If Dockerfile sets `ASPNETCORE_URLS=http://+:5108` but compose maps `8080:5108`, Kestrel won't answer on 8080. All three must agree.
- **Missing `stop_grace_period`:** Default Docker grace period is 10 seconds. SSH write to restore fan mode may take 2-5s; container teardown overhead adds more. Without 30s grace, SIGKILL arrives before `ApplicationStopping` completes.
- **`restart: always` instead of `unless-stopped`:** `always` restarts even after explicit `docker compose stop`, preventing intentional shutdowns. `unless-stopped` is the correct homelab policy.
- **Committing .env:** The `.dockerignore` already excludes `**/.env` from the build context but `.gitignore` must also exclude it. Verify `.gitignore` has `.env` before Phase 4 is done.

---

## Don't Hand-Roll

| Problem | Don't Build | Use Instead | Why |
|---------|-------------|-------------|-----|
| Log rotation | Custom log cleanup script | `json-file` driver `max-size`/`max-file` options | Built into Docker; zero maintenance |
| Container restart on crash | Watchdog process or systemd unit | `restart: unless-stopped` in compose | Native compose; handles host reboot too |
| SIGTERM → graceful shutdown | Signal trap script | Exec-form ENTRYPOINT + existing SafetyLifecycleService | ASP.NET Core host already handles SIGTERM via IHostedService.StopAsync |
| SSH key permissions check | Shell script in entrypoint | Existing `HardwareStartupValidator` fail-fast logic | Already implemented in Phase 2.1; just surface its error output |

**Key insight:** All the hard work is done. Phases 1-3 implemented SSH fail-fast, graceful shutdown via SafetyLifecycleService, and `--detect`. Phase 4 is wiring and documentation, not new logic.

---

## Common Pitfalls

### Pitfall 1: ASPNETCORE_URLS Mismatch After Port Correction

**What goes wrong:** Developer changes `EXPOSE` to 8080 but forgets to update `ENV ASPNETCORE_URLS`. Container starts, Kestrel binds to old port, browser gets connection refused on 8080.

**Why it happens:** Two separate Dockerfile directives control port — `EXPOSE` (documentation) and `ASPNETCORE_URLS` (actual binding). VS scaffold sets both to 5108.

**How to avoid:** Change both in the same edit. Verify with `docker compose logs nasfancontroller | grep "Now listening"` — must show `http://[::]:8080`.

**Warning signs:** `curl http://localhost:8080/` returns `Connection refused` immediately (not a timeout).

### Pitfall 2: HTTPS Redirect Warning in Logs

**What goes wrong:** `Program.cs` calls `app.UseHttpsRedirection()`. In HTTP-only container mode, this logs `Failed to determine the https port for redirect` on every request.

**Why it happens:** The middleware is included in the pipeline but no HTTPS port is configured.

**How to avoid:** Either remove `app.UseHttpsRedirection()` (correct for homelab HTTP-only deployment) or set `ASPNETCORE_ENVIRONMENT=Production` and suppress with `if (!app.Environment.IsDevelopment())` guard (already done). In practice, just remove `UseHttpsRedirection` in the final image since there's no TLS termination.

**Warning signs:** Noisy warning logs on every page load.

### Pitfall 3: SSH Key Volume Path on Windows Host

**What goes wrong:** `~/.ssh/truenas_key` expands differently on Windows hosts (`C:\Users\name\.ssh\truenas_key`). Docker Desktop handles `~` expansion on Windows, but `docker compose run` on WSL2 may not.

**Why it happens:** compose.yaml volume path `~/.ssh/truenas_key` works on Linux/macOS. On Windows Docker Desktop with WSL2 integration, `~` maps correctly. On plain WSL2 without Docker Desktop, users must use absolute paths.

**How to avoid:** Document both cases in README troubleshooting. The compose.yaml should keep `~/.ssh/truenas_key` (works for primary audience — Linux/macOS homelab machines). README notes Windows alternative.

**Warning signs:** Container fails to start with `SSH key file not found at '/app/ssh/key'` even though the local key exists.

### Pitfall 4: `docker compose run` Port Mapping Behavior

**What goes wrong:** User runs `docker compose run nasfancontroller --detect` expecting it to behave exactly like `up`. But `docker compose run` does NOT publish ports by default — the web UI on 8080 is not accessible during a `run` session.

**Why it happens:** By design. `run` is for one-off commands; port publishing is opt-in (`--service-ports` flag).

**How to avoid:** This is correct behavior for `--detect`. Document clearly: use `docker compose run --rm nasfancontroller --detect` for detection, `docker compose up -d` for running the app.

**Warning signs:** User confusion if README doesn't distinguish the two commands.

### Pitfall 5: compose.debug.yaml Still References Port 5108

**What goes wrong:** Existing `compose.debug.yaml` has `ports: ["5108:5108"]`. If kept, VS debugging continues to use the wrong port.

**Why it happens:** VS scaffolded it when the app used port 5108.

**How to avoid:** Either update `compose.debug.yaml` to use 8080, or remove it (Claude's discretion). Recommend keeping it but correcting port to 8080 for consistency.

### Pitfall 6: `UseHttpsRedirection` in Production Container

**What goes wrong:** `app.UseHttpsRedirection()` in `Program.cs` is outside the `if (!app.Environment.IsDevelopment())` guard and runs unconditionally. In HTTP-only container, it generates noise.

**Why it happens:** The current `Program.cs` has `app.UseHttpsRedirection()` at line 128, unconditionally. The `app.UseHsts()` is guarded but redirect is not.

**How to avoid:** Move `app.UseHttpsRedirection()` inside the `if (!app.Environment.IsDevelopment())` block, or remove it entirely for this homelab deployment. Recommended: remove it — no TLS in homelab.

---

## Code Examples

Verified patterns from existing code and official sources:

### Exec-Form ENTRYPOINT (Signal Handling)
```dockerfile
# Source: existing Dockerfile (already correct — do not change)
# Exec-form: dotnet receives SIGTERM as PID 1 -> ApplicationStopping fires -> SafetyLifecycleService restores auto mode
ENTRYPOINT ["dotnet", "NasFanController.dll"]
```

### docker compose run for --detect
```bash
# Source: docker compose CLI docs
# --rm removes the container after detection completes
# --detect is passed as CMD, appended to exec-form ENTRYPOINT
docker compose run --rm nasfancontroller --detect
```

### Logging Configuration in compose.yaml
```yaml
# Source: Docker json-file logging driver docs
# 10m × 3 = max 30MB total log storage per container — appropriate for homelab
logging:
  driver: json-file
  options:
    max-size: "10m"
    max-file: "3"
```

### ASPNETCORE_HTTP_PORTS (Modern Alternative to ASPNETCORE_URLS)
```dockerfile
# Source: Microsoft Learn — Breaking change: Default ASP.NET Core port changed to 8080
# Either ASPNETCORE_URLS or ASPNETCORE_HTTP_PORTS works for .NET 8+
# ASPNETCORE_URLS is already in existing Dockerfile — keep it (widely understood, works)
ENV ASPNETCORE_URLS=http://+:8080
```

### Full compose.yaml Corrected Fields
```yaml
# Source: docker compose spec + project decisions
restart: unless-stopped
stop_grace_period: 30s
container_name: nasfancontroller
ports:
  - "8080:8080"
```

---

## State of the Art

| Old Approach | Current Approach | When Changed | Impact |
|--------------|------------------|--------------|--------|
| Default ASP.NET Core port 80 | Default port 8080 in containers | .NET 8 (2023) | VS scaffold uses 5108 override — must correct to 8080 |
| `version: '3'` key in compose files | No version key (deprecated) | Compose Spec (2022) | Existing compose.yaml already omits version — correct |
| `docker-compose` (v1, Python) | `docker compose` (v2, Go plugin) | Docker Desktop 3.4+ (2021) | README must use `docker compose` not `docker-compose` |
| `USER app` non-root for security | Root for homelab (locked decision) | N/A | The CONTEXT.md locked root for simplicity |

**Deprecated/outdated in existing files:**
- `EXPOSE 5108` and `ENV ASPNETCORE_URLS=http://+:5108`: Must change to 8080
- `ports: - 5108:5108`: Must change to `8080:8080` in both compose.yaml and compose.debug.yaml
- `USER app` in Dockerfile: Must remove (locked decision: root)

---

## Open Questions

1. **Remove or update compose.debug.yaml?**
   - What we know: It's VS-generated, references port 5108, mounts VS debugger
   - What's unclear: Whether users doing local VS debugging need it; it's listed as Claude's discretion
   - Recommendation: Keep it but update port to 8080; remove the VS debugger volume mount (not needed for Docker deployment phase)

2. **`UseHttpsRedirection` removal scope**
   - What we know: It's in Program.cs unconditionally; causes log noise in HTTP-only container
   - What's unclear: Whether Phase 4 plan should modify Program.cs or just document the behavior
   - Recommendation: Plan 04-01 should remove `app.UseHttpsRedirection()` from Program.cs as a Dockerfile companion fix. This is a one-line change.

3. **TrueNAS UI location for SSH enable**
   - What we know: STATE.md flags "TrueNAS SCALE Host Network Namespace setting name may differ between UI versions"
   - What's unclear: Exact menu path in TrueNAS SCALE Electric Eel (24.10) vs earlier
   - Recommendation: README should note "check your TrueNAS version's UI" and link to TrueNAS docs rather than hardcoding menu paths that may change

---

## Validation Architecture

### Test Framework

| Property | Value |
|----------|-------|
| Framework | xunit 2.9.3 + NSubstitute 5.3.0 |
| Config file | none (uses default dotnet test discovery) |
| Quick run command | `dotnet test tests/NasFanController.Tests/ --no-build -x` |
| Full suite command | `dotnet test tests/NasFanController.Tests/ -x` |

### Phase Requirements → Test Map

| Req ID | Behavior | Test Type | Automated Command | File Exists? |
|--------|----------|-----------|-------------------|-------------|
| DEP-01 | Application builds and runs as .NET 10 Docker container | smoke (manual) | `docker compose build && docker compose up -d` | N/A — Docker smoke |
| DEP-02 | SSH key mounted at /app/ssh/key; env_file vars loaded correctly | smoke (manual) | `docker compose run --rm nasfancontroller --detect` | N/A — Docker smoke |
| DEP-03 | Port 8080 accessible from LAN; restarts on crash | smoke (manual) | `curl http://localhost:8080` | N/A — Docker smoke |
| DEP-04 | README covers all setup steps | manual review | n/a | ❌ Wave 0 — write README.md |

**Note:** DEP-01 through DEP-03 are infrastructure requirements verified by Docker smoke tests, not unit tests. No new xunit tests are needed for this phase. The existing 119 tests (Phases 1-3) continue to pass and provide regression coverage.

### Sampling Rate

- **Per task commit:** `dotnet test tests/NasFanController.Tests/ --no-build -x` (verify no regressions from any Program.cs edits)
- **Per wave merge:** `dotnet test tests/NasFanController.Tests/ -x`
- **Phase gate:** Full suite green before `/gsd:verify-work` + manual Docker smoke test

### Wave 0 Gaps

- [ ] `README.md` — deployment guide (DEP-04) — write as part of Plan 04-02
- [ ] `.env.example` — document all vars (CFG-03 partial) — update/verify as part of Plan 04-02

*(Existing test infrastructure fully covers all unit-testable behavior from prior phases.)*

---

## Sources

### Primary (HIGH confidence)
- Microsoft Learn — [Breaking change: Default ASP.NET Core port changed from 80 to 8080](https://learn.microsoft.com/en-us/dotnet/core/compatibility/containers/8.0/aspnet-port) — port configuration, ASPNETCORE_URLS vs ASPNETCORE_HTTP_PORTS
- Docker Docs — [JSON File logging driver](https://docs.docker.com/engine/logging/drivers/json-file/) — max-size, max-file options
- Docker Docs — [docker compose run](https://docs.docker.com/reference/cli/docker/compose/run/) — args override behavior with exec-form ENTRYPOINT
- Existing codebase — `src/NasFanController/Dockerfile`, `compose.yaml`, `Program.cs`, `.env` — ground truth for current state

### Secondary (MEDIUM confidence)
- [Docker Blog — 9 Tips for Containerizing .NET Applications](https://www.docker.com/blog/9-tips-for-containerizing-your-net-application/) — exec-form ENTRYPOINT signal handling
- [Docker Blog — Choosing Between RUN, CMD, and ENTRYPOINT](https://www.docker.com/blog/docker-best-practices-choosing-between-run-cmd-and-entrypoint/) — exec vs shell form
- [Docker graceful shutdown / stop_grace_period](https://www.sobyte.net/post/2022-05/docker-compose-graceful-stop/) — compose grace period behavior

### Tertiary (LOW confidence)
- WebSearch on homelab logging best practices — logging values (10m/3) are common community practice, not prescribed by official docs

---

## Metadata

**Confidence breakdown:**
- Standard stack: HIGH — official Microsoft images, verified current docs
- Architecture patterns: HIGH — based on existing scaffolded code + targeted corrections verified against official sources
- Pitfalls: HIGH — port mismatch and ENTRYPOINT form are well-documented; SSH volume pitfall is project-specific from existing code analysis
- Validation: HIGH — test framework already established in prior phases

**Research date:** 2026-03-04
**Valid until:** 2026-09-04 (stable domain — Docker Compose spec and .NET container images evolve slowly)
