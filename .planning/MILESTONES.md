# Milestones

## v1.0 MVP — Shipped 2026-03-07

**Phases:** 5 | **Plans:** 12 | **Requirements:** 31/31
**LOC:** 2,402 (C#/Razor/CSS) | **Commits:** 91

### Accomplishments

1. Hardware abstraction layer with auto-detection utility (`--detect`)
2. Fan control service with PWM clamping and safety lifecycle (auto-restore on shutdown)
3. SSH-based remote hardware access with persistent connection and exponential backoff reconnection
4. Real-time Blazor Server dashboard with sparkline charts and SignalR push
5. Interactive fan control with debounced PWM slider and mode switching
6. Docker Hub deployment (`michele73/truenas-fan-controller`)

### Delivered

A complete fan control dashboard for TrueNAS SCALE running on a QNAP TS-469L. Users deploy a single Docker container, configure SSH credentials and hardware paths, and get a real-time web dashboard for monitoring CPU temperature, CPU usage, fan RPM, and controlling fan speed via PWM — all over SSH from any browser on the LAN.
