# Truenas-Fan-Control

## What This Is

A lightweight web dashboard for monitoring and manually controlling fan speed on a QNAP TS-469L NAS running TrueNAS SCALE. Runs as a Docker container on any LAN machine, connects to TrueNAS via SSH, provides real-time CPU temperature, CPU usage, fan RPM, and a PWM slider for fan control.

## Core Value

Fan speed can be reliably read and manually controlled from a web browser, preventing overheating while keeping noise manageable.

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

### Active

#### Current Milestone: v1.1 Resilience & Test Coverage

**Goal:** Make the application production-resilient and improve confidence through comprehensive test coverage.

**Target features:**
- SSH connection retry on startup failure and mid-run disconnects (60-120s cycle)
- Dashboard reconnection status indicator
- Automatic resume of monitoring/fan control on reconnect
- Comprehensive unit test coverage for all core logic

### Out of Scope

- REST API — Blazor components call services via DI
- Persistent historical data — in-memory circular buffer only
- Multi-NAS support — single host, deploy separate containers
- User authentication — homelab trusted LAN
- Automatic fan curves / PID controller — manual control only

## Context

Shipped v1.0 with 2,402 LOC (C#/Razor/CSS). Tech stack: .NET 10, Blazor Server, SSH.NET, SignalR.
Published on Docker Hub as `michele73/truenas-fan-controller`.
GitHub: https://github.com/mdima/Truenas-Fan-Controller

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
*Last updated: 2026-04-12 after v1.1 milestone started*
