# Requirements: NAS Fan Controller Dashboard

**Defined:** 2026-03-03
**Core Value:** Fan speed can be reliably read and manually controlled from a web browser, preventing overheating while keeping noise manageable.

## v1 Requirements

Requirements for initial release. Each maps to roadmap phases.

### Monitoring

- [x] **MON-01**: User can see current CPU temperature in Celsius, updated every 2-3 seconds via SignalR push
- [x] **MON-02**: CPU temperature display is color-coded: green below 50C, orange below 70C, red at 70C and above
- [x] **MON-03**: User can see current CPU usage percentage, updated every 2-3 seconds
- [x] **MON-04**: User can see current fan speed in RPM, updated every 2-3 seconds
- [x] **MON-05**: Dashboard shows a rolling 5-minute sparkline chart for CPU temperature (TrueNAS style)
- [x] **MON-06**: Dashboard shows a rolling 5-minute sparkline chart for CPU usage (TrueNAS style)
- [x] **MON-07**: Dashboard shows a rolling 5-minute sparkline chart for fan RPM (TrueNAS style)

### Fan Control

- [x] **FAN-01**: User can set fan speed via a PWM slider (range 0-255) with debounced auto-apply (~500ms)
- [x] **FAN-02**: Server enforces a minimum fan speed floor (default PWM 30) — values below the floor are clamped
- [x] **FAN-03**: UI displays a warning banner when fan speed is set below PWM 40
- [x] **FAN-04**: Server clamps PWM values to valid range (floor 30, ceiling 255)

### Safety

- [x] **SAFE-01**: On container startup, fan control is set to manual mode (pwm1_enable=1)
- [x] **SAFE-02**: On container shutdown (SIGTERM), fan control is automatically restored to automatic mode (pwm1_enable=2)
- [x] **SAFE-03**: User can restore automatic fan control on demand via a button in the dashboard UI
- [x] **SAFE-04**: Every fan speed change is logged server-side with a timestamp to stdout

### SSH Connectivity

- [x] **SSH-01**: Application connects to the TrueNAS host via SSH using a private key (configurable host, port, username, key path via environment variables)
- [x] **SSH-02**: All sysfs reads and writes (temperature, fan RPM, PWM, pwm_enable) are performed on the remote TrueNAS host over SSH
- [x] **SSH-03**: SSH connection is persistent with automatic reconnection on transient failures

### Setup & Configuration

- [x] **CFG-01**: Hardware paths (temp, fan input, PWM, PWM enable) are configurable via environment variables
- [x] **CFG-02**: A hardware detection utility scans /sys/class/hwmon/ and prints available paths for temperature, fan input, and PWM control
- [x] **CFG-03**: An .env.example file documents all required environment variables with sample values

### Frontend

- [x] **UI-01**: Dashboard uses a dark theme suitable for homelab/server room use
- [x] **UI-02**: Dashboard is responsive and usable on mobile devices
- [x] **UI-03**: Dashboard displays all monitoring values (temp, CPU, fan RPM, current PWM) and charts in a single-page layout
- [x] **UI-04**: Dashboard receives real-time updates via SignalR (no client-side polling)

### Data

- [x] **DATA-01**: An in-memory circular buffer stores the last 5 minutes of readings (~100 data points at 3s intervals)
- [x] **DATA-02**: Chart data is populated from the circular buffer and pushed to connected clients via SignalR

### Deployment

- [x] **DEP-01**: Application runs as a Docker container using .NET 10 runtime image
- [x] **DEP-02**: docker-compose.yml runs container as privileged with /sys/class/hwmon and /sys/class/thermal mounted
- [x] **DEP-03**: Container exposes port 8080 and restarts unless stopped
- [x] **DEP-04**: README documents how to run the detection utility, configure .env, build and deploy with docker-compose

## v2 Requirements

Deferred to future release. Tracked but not in current roadmap.

### Metrics & Observability

- **MET-01**: Health check endpoint (/healthz) returns container health status

### Persistence

- **PER-01**: Last-applied PWM value persists across container restarts

### Extended Monitoring

- **EXT-01**: Dashboard displays disk temperatures alongside CPU temperature
- **EXT-02**: Dashboard displays multiple fan sensors if available

## Out of Scope

| Feature | Reason |
|---------|--------|
| REST API | All interaction through Blazor components calling services via DI — no API controllers |
| Persistent historical data / time-series DB | Charts use in-memory circular buffer only; use Prometheus + Grafana if long-term history needed |
| Automatic fan curves / PID controller | Manual control only; hardware automatic mode (pwm1_enable=2) is the safe fallback |
| Multi-NAS / multi-host support | Single host; deploy separate containers per NAS |
| User authentication | Homelab on trusted LAN; network-level controls if needed |
| SNMP or IPMI integration | Direct sysfs access is simpler and sufficient |
| Mobile native app | Responsive web dashboard works on mobile browsers |

## Traceability

| Requirement | Phase | Status |
|-------------|-------|--------|
| MON-01 | Phase 3 | Complete |
| MON-02 | Phase 3 | Complete |
| MON-03 | Phase 3 | Complete |
| MON-04 | Phase 3 | Complete |
| MON-05 | Phase 3 | Complete |
| MON-06 | Phase 3 | Complete |
| MON-07 | Phase 3 | Complete |
| FAN-01 | Phase 2 | Complete |
| FAN-02 | Phase 2 | Complete |
| FAN-03 | Phase 3 | Complete |
| FAN-04 | Phase 2 | Complete |
| SAFE-01 | Phase 2 | Complete |
| SAFE-02 | Phase 2 | Complete |
| SAFE-03 | Phase 3 | Complete |
| SAFE-04 | Phase 2 | Complete |
| CFG-01 | Phase 1 | Complete |
| CFG-02 | Phase 1 | Complete |
| CFG-03 | Phase 1 | Complete |
| UI-01 | Phase 3 | Complete |
| UI-02 | Phase 3 | Complete |
| UI-03 | Phase 3 | Complete |
| UI-04 | Phase 3 | Complete |
| DATA-01 | Phase 2 | Complete |
| DATA-02 | Phase 2 | Complete |
| DEP-01 | Phase 4 | Complete |
| DEP-02 | Phase 4 | Complete |
| DEP-03 | Phase 4 | Complete |
| SSH-01 | Phase 2.1 | Complete |
| SSH-02 | Phase 2.1 | Complete |
| SSH-03 | Phase 2.1 | Complete |
| DEP-04 | Phase 4 | Complete |

**Coverage:**
- v1 requirements: 31 total
- Mapped to phases: 31
- Unmapped: 0

---
*Requirements defined: 2026-03-03*
*Last updated: 2026-03-03 — removed API layer, added charts, restore via UI button, all 28 requirements mapped*
