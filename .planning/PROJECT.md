# Truenas-Fan-Control

## What This Is

A lightweight web dashboard for monitoring and manually controlling fan speed on a QNAP TS-469L NAS running TrueNAS SCALE. Runs as a Docker container on any LAN machine, connects to TrueNAS via SSH, provides real-time CPU temperature, CPU usage, fan RPM, and a PWM slider for fan control.

## Core Value

Fan speed can be reliably read and manually controlled from a web browser, preventing overheating while keeping noise manageable.

## Current Milestone: v1.2 Startup Reliability & Coverage

**Goal:** Eliminate startup/power-cycle crash loops and raise automated test coverage to ≥85%, then release v1.2.

**Target features:**
- Enable manual fan mode (`pwm_enable=1`) before the startup PWM write-back probe so writes are not rejected with `EBUSY` while the fan is in automatic mode
- Make hardware probe failures non-fatal — surface them in the dashboard instead of crashing the host into a Docker restart loop
- Actionable error message for the `EBUSY` / automatic-mode case
- Survive QNAP power cycles (host off → graceful disconnect; host on → graceful re-probe, tolerate hwmon renumbering and automatic mode) without crashing
- Raise test coverage from ~75% to ≥85%

## Requirements

### Validated

- ✓ Real-time CPU temperature with color-coded thresholds — v1.0
- ✓ Real-time CPU usage percentage — v1.0
- ✓ Fan speed (RPM) display — v1.0
- ✓ Manual fan speed via PWM slider with debounced auto-apply — v1.0
- ✓ Rolling 5-minute sparkline charts — v1.0
- ✓ Hardware path detection utility — v1.0
- ✓ Configurable hardware paths via environment variables — v1.0
- ✓ Automatic fan mode restoration on shutdown — v1.0
- ✓ Minimum PWM floor (30) — v1.0
- ✓ SSH-based remote hardware access with persistent connection — v1.0
- ✓ Dark-themed responsive dashboard — v1.0
- ✓ Docker Hub deployment — v1.0
- ✓ cmd: prefix for midclt temperature queries — v1.0
- ✓ SSH connection retry on startup failure and mid-run disconnects (60-120s cycle) — v1.1
- ✓ Auth vs transient failure distinction (permanent error on wrong credentials) — v1.1
- ✓ Dashboard reconnecting banner with state transitions — v1.1
- ✓ MonitoringService silent skip during SSH disconnect — v1.1
- ✓ Automatic resume of monitoring/fan control on reconnect — v1.1
- ✓ StartupStatus cleared on successful reconnect — v1.1
- ✓ Test packages updated (bUnit 2.7.2, coverlet 8.0.1) — v1.1
- ✓ 150 unit/bUnit tests, coverage 68% → 75%+ — v1.1
- ✓ Manual mode set before startup PWM probe (fixes EBUSY crash-loop) — v1.2
- ✓ Non-fatal hardware probe failures reported to dashboard — v1.2
- ✓ Actionable EBUSY / automatic-mode error messaging — v1.2
- ✓ Survive QNAP power cycles (reconnect re-asserts manual mode, re-validates hwmon) — v1.2
- ✓ Half-open SSH detection via per-command timeout — v1.2
- ✓ Sampling-degraded dashboard banner for repeated read failures — v1.2
- ✓ Test coverage 92%, enforced ≥85% gate, 182 tests, xUnit v3 — v1.2

### Active

(No active milestone — run `/gsd-new-milestone` to start next version)

### Out of Scope

- REST API — Blazor components call services via DI
- Persistent historical data — in-memory circular buffer only
- Multi-NAS support — single host, deploy separate containers
- User authentication — homelab trusted LAN
- Automatic fan curves / PID controller — manual control only

## Context

v1.2 complete: fixed the startup EBUSY crash-loop and made the app survive QNAP power
cycles (reconnect re-asserts manual mode + re-validates hwmon). Tech stack: .NET 10,
Blazor Server, SSH.NET 2025.1, SignalR.
Published on Docker Hub as `michele73/truenas-fan-controller`.
GitHub: https://github.com/mdima/Truenas-Fan-Controller
182 tests (xUnit v3 + bUnit), 92% line coverage with an enforced ≥85% gate.

## Key Decisions

| Decision | Rationale | Outcome |
|----------|-----------|---------|
| .NET 10 + Blazor Server | Full-stack C#, SignalR for free | ✓ Good |
| No REST API | Blazor DI injection sufficient | ✓ Good |
| In-memory circular buffer | Simple, no persistence needed | ✓ Good |
| SSH remote access | Container doesn't need privileged mode | ✓ Good |
| Password auth (not key-based) | Simpler deployment for homelab | ✓ Good |
| cmd: prefix for temp | midclt gives accurate CPU temp when sysfs doesn't match | ✓ Good |
| Docker Hub deployment | No build required, single compose.yaml | ✓ Good |
| Manual mode before PWM probe (v1.2) | hwmon rejects pwm writes with EBUSY in auto mode; ApplicationStarted hook runs after the probe | ✓ Fixed crash-loop |
| Reconnect re-validates hardware (v1.2) | A host power cycle drops SSH and resets the fan to automatic | ✓ Survives power cycles |
| xUnit v3 + enforced coverage gate (v1.2) | Modern test stack; prevent coverage regressions | ✓ 92% |

## Constraints

- SSH password auth to TrueNAS for remote sysfs access
- Hardware paths vary by system — configurable via env vars
- Port 8080, HTTP only (homelab)
- Minimum PWM floor 30 to prevent fan stall

---
## Evolution

This document evolves at phase transitions and milestone boundaries.

**After each phase transition** (via `/gsd-transition`):
1. Requirements invalidated? → Move to Out of Scope with reason
2. Requirements validated? → Move to Validated with phase reference
3. New requirements emerged? → Add to Active
4. Decisions to log? → Add to Key Decisions
5. "What This Is" still accurate? → Update if drifted

**After each milestone** (via `/gsd-complete-milestone`):
1. Full review of all sections
2. Core Value check — still the right priority?
3. Audit Out of Scope — reasons still valid?
4. Update Context with current state

---
*Last updated: 2026-07-04 — v1.2 milestone complete, ready to release*
