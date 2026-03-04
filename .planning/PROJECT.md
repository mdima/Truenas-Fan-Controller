# Truenas-Fan-Control

## What This Is

A lightweight, single-page web dashboard for monitoring system stats and manually controlling fan speed on a QNAP TS-469L NAS running TrueNAS SCALE. It runs as a Docker container in a homelab environment, providing real-time CPU temperature, CPU usage, fan RPM readings, and a PWM slider for manual fan control.

## Core Value

The fan speed can be reliably read and manually controlled from a web browser, preventing overheating while keeping noise levels manageable.

## Requirements

### Validated

(None yet — ship to validate)

### Active

- [ ] Real-time CPU temperature display with color-coded thresholds (green < 50, orange < 70, red >= 70)
- [ ] Real-time CPU usage percentage display
- [ ] Current fan speed (RPM) display
- [ ] Manual fan speed control via PWM slider (0-255) with debounced auto-apply
- [ ] Rolling 5-minute sparkline charts for temp, CPU usage, and fan RPM (TrueNAS style)
- [ ] Hardware path detection utility for initial setup
- [ ] Configurable hardware paths via environment variables
- [ ] Automatic fan mode restoration on container shutdown
- [ ] Minimum fan speed floor (default PWM 30) to prevent fan from fully stopping
- [ ] PWM value clamping and input validation server-side
- [ ] Fan speed change logging with timestamps
- [ ] UI button to restore automatic fan control on demand
- [ ] Low fan speed warning in UI (< PWM 40)
- [ ] Dark-themed, mobile-friendly responsive design
- [ ] Docker container with privileged access for hwmon writes
- [ ] Real-time dashboard updates via SignalR push every 2-3 seconds

### Out of Scope

- REST API — all interaction through Blazor components calling services directly via DI
- Persistent historical data or database storage — charts use in-memory circular buffer only
- Multi-NAS support — single host only
- User authentication — homelab-only, trusted network
- SNMP or IPMI integration — direct hwmon/sysfs access is sufficient
- Automatic fan curve / PID controller — manual control only for v1

## Context

- **Hardware:** QNAP TS-469L with 8GB RAM upgrade, running TrueNAS SCALE (Linux-based)
- **Fan control mechanism:** Linux hwmon subsystem via `/sys/class/hwmon/` sysfs interface. PWM control requires setting `pwm1_enable` to `1` (manual mode). Value `2` restores automatic control.
- **Temperature sources:** `/sys/class/thermal/thermal_zone*/temp` via direct sysfs file reads
- **Fan sources:** `/sys/class/hwmon/hwmon*/fan*_input` via direct sysfs file reads
- **PWM write:** `/sys/class/hwmon/hwmon*/pwm*` — requires privileged Docker container
- **Deployment:** Docker container on a separate LAN machine (not on TrueNAS), connects to NAS via SSH for hardware access, accessed from browser/phone on local network

## Constraints

- **SSH access:** Docker container connects to TrueNAS via SSH (private key auth) to read/write sysfs for hardware control — no privileged mode needed
- **Hardware-specific paths:** hwmon paths vary by system — must be configurable via environment variables, detected via utility script
- **Tech stack:** .NET 10 + Blazor Server (ASP.NET Core backend, SignalR for real-time push)
- **Port:** Expose on 8080
- **Safety:** Minimum PWM floor to prevent fan stall, auto-restore on shutdown

## Key Decisions

| Decision | Rationale | Outcome |
|----------|-----------|---------|
| .NET 10 + Blazor Server | Full-stack C#, SignalR gives real-time push for free (no polling), single project | — Pending |
| Blazor Server (not WASM) | Lightweight client, server-side rendering, real-time SignalR updates, perfect for local dashboard | — Pending |
| No REST API | All interaction through Blazor; no separate API controllers needed | — Pending |
| In-memory charts (5 min) | Rolling sparklines for temp/CPU/fan — circular buffer in memory, no persistence | — Pending |
| Debounced auto-apply slider | Fluid UX, avoids extra click; 500ms debounce prevents rapid writes | — Pending |
| Auto-restore fan control on shutdown | Safety — if container crashes or stops, fan returns to automatic mode | — Pending |
| Privileged Docker container | Required for sysfs write access to hwmon PWM files | — Pending |
| Configurable paths via env vars | hwmon paths differ per system; detection utility + config solves this | — Pending |
| SignalR push instead of polling | Blazor Server already uses SignalR; push stats every 2-3s server-side, no client polling needed | — Pending |

---
*Last updated: 2026-03-03 after removing API layer, adding charts*
