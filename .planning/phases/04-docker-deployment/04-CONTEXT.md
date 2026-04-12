# Phase 4: Docker Deployment - Context

**Gathered:** 2026-03-04
**Status:** Ready for planning

<domain>
## Phase Boundary

Ship the application as a correctly configured Docker container with SSH key mounting, compose configuration, and deployment documentation. User can `docker-compose up` on any LAN machine and manage their TrueNAS NAS remotely via SSH on port 8080.

Requirements: DEP-01, DEP-02, DEP-03, DEP-04

</domain>

<decisions>
## Implementation Decisions

### Container user & permissions
- Run as root inside the container for simplicity — homelab-only, trusted LAN, no external exposure
- SSH key mounted read-only at `/app/ssh/key` (volume mount pattern from Phase 2.1)
- If SSH key has wrong permissions or is missing: fail fast with actionable fix steps (consistent with Phase 1/2/2.1 fail-fast pattern)
- No auto-fix of permissions — transparent error messages are the established pattern

### Health check
- Skip HEALTHCHECK in Dockerfile for v1 — health endpoint is v2 (MET-01)
- User can verify the app works by loading the dashboard in a browser

### Detection utility in Docker
- Support `docker compose run nasfancontroller --detect` as an alternative entrypoint
- One container for both setup and running — simpler for the user
- Same SSH env vars and key mount used for detection as for running

### Graceful shutdown
- `stop_grace_period: 30s` in compose — generous buffer for SSH write to restore fan mode
- If SSH is dead during shutdown: best-effort single attempt to restore auto mode, log warning, exit cleanly (consistent with Phase 2 "best-effort shutdown" decision)
- No retry loop during shutdown — if SSH is unreachable, fan stays in manual until TrueNAS reboots

### Restart policy
- `restart: unless-stopped` — auto-restart after host reboot or crash, standard homelab practice
- No startup delay or dependency check — HardwareStartupValidator already fails fast if SSH can't connect
- If container starts before TrueNAS is ready, it fails and Docker restarts it on next cycle

### README structure
- Quick start first: 5-step guide (prerequisites, SSH setup, detect, configure .env, run)
- Detailed sections follow: SSH key setup, configuration reference, troubleshooting
- Full TrueNAS SSH walkthrough: enable SSH, generate key, ssh-copy-id, verify — exact commands included
- Troubleshooting section: SSH connection refused, permission denied, wrong hwmon paths, port conflicts
- Screenshot placeholder at top so users know what they're deploying

### Build & image strategy
- Local build only for v1 — `docker compose build` then `docker compose up`
- No registry publishing in this phase — structure compose.yaml so a registry image can be swapped in later
- .env passed at runtime via `env_file` in compose — image stays generic
- .env.example provided with documented sample values (already exists from Phase 2.1)
- amd64 only — QNAP TS-469L is x86, no ARM support needed

### Compose configuration
- `container_name: nasfancontroller` for easy identification
- Logging limits: `json-file` driver with max-size/max-file to prevent log bloat on homelab machine
- Port mapping: 8080:8080 (correcting existing 5108 to match PROJECT.md spec)
- SSH key volume: `~/.ssh/truenas_key:/app/ssh/key:ro`

### Claude's Discretion
- Exact Dockerfile optimization (layer caching, multi-stage build details)
- .dockerignore refinements
- Exact logging limit values (max-size, max-file)
- README formatting and exact wording
- Whether to include a `compose.debug.yaml` override or remove it

</decisions>

<specifics>
## Specific Ideas

- Existing VS-generated Dockerfile needs port correction (5108 -> 8080) and review of multi-stage build stages
- Existing compose.yaml has the right structure but needs port, restart policy, logging, and stop_grace_period additions
- Error messages should match the actionable, homelab-friendly tone established in Phases 1-2.1
- README should feel like a setup guide a homelab enthusiast can follow in 10 minutes

</specifics>

<code_context>
## Existing Code Insights

### Reusable Assets
- `Dockerfile` (src/NasFanController/Dockerfile): multi-stage build scaffolded — needs port and user corrections
- `compose.yaml`: SSH key volume mount and env_file already configured — needs port, restart, logging additions
- `.env`: all SSH + Hardware vars already defined with working values
- `.dockerignore`: standard exclusions already in place
- `HardwareStartupValidator`: already validates SSH + sysfs paths at startup — Docker just needs to surface these errors
- `SafetyLifecycleService`: already handles SIGTERM -> restore auto mode — Docker just needs adequate stop_grace_period

### Established Patterns
- Options pattern for config binding (`IOptions<T>`)
- Fail-fast startup validation with actionable multi-error reporting
- `env_file` approach in compose.yaml for runtime configuration
- SSH key path configurable via `SSH__KeyPath` env var

### Integration Points
- `Program.cs`: --detect entry point already exists — Docker just needs to pass args through
- `ASPNETCORE_URLS`: needs to be set to `http://+:8080` in Dockerfile
- `.env.example`: needs to document all vars with descriptions (partially exists)

</code_context>

<deferred>
## Deferred Ideas

- CI/CD pipeline with GitHub Actions to auto-build and publish to GHCR — future milestone
- HEALTHCHECK endpoint (/healthz) — v2 requirement MET-01
- Multi-platform builds (ARM support) — if demand arises

</deferred>

---

*Phase: 04-docker-deployment*
*Context gathered: 2026-03-04*
