# Requirements: NAS Fan Controller Dashboard

**Defined:** 2026-03-03
**Core Value:** Fan speed can be reliably read and manually controlled from a web browser, preventing overheating while keeping noise manageable.

## v1 Requirements

Requirements for initial release. Each maps to roadmap phases.

### Monitoring

- [ ] **MON-01**: User can see current CPU temperature in Celsius, updated every 2-3 seconds via SignalR push
- [ ] **MON-02**: CPU temperature display is color-coded: green below 50C, orange below 70C, red at 70C and above
- [ ] **MON-03**: User can see current CPU usage percentage, updated every 2-3 seconds
- [ ] **MON-04**: User can see current fan speed in RPM, updated every 2-3 seconds

### Fan Control

- [ ] **FAN-01**: User can set fan speed via a PWM slider (range 0-255) with debounced auto-apply (~500ms)
- [ ] **FAN-02**: Server enforces a minimum fan speed floor (default PWM 30) — slider values below the floor are clamped
- [ ] **FAN-03**: UI displays a warning banner when fan speed is set below PWM 40
- [ ] **FAN-04**: Server rejects PWM values outside 0-255 range with a validation error

### Safety

- [ ] **SAFE-01**: On container startup, fan control is set to manual mode (pwm1_enable=1)
- [ ] **SAFE-02**: On container shutdown (SIGTERM), fan control is automatically restored to automatic mode (pwm1_enable=2)
- [ ] **SAFE-03**: User can restore automatic fan control on demand via a dedicated API endpoint (POST /api/fan/auto)
- [ ] **SAFE-04**: Every fan speed change is logged server-side with a timestamp to stdout

### API

- [ ] **API-01**: GET /api/stats returns JSON with cpu_temp_celsius, cpu_usage_percent, fan_speed_rpm, and fan_pwm
- [ ] **API-02**: POST /api/fan accepts JSON with pwm value (0-255) and sets the fan speed
- [ ] **API-03**: POST /api/fan/auto restores automatic fan control (pwm1_enable=2)

### Setup & Configuration

- [ ] **CFG-01**: Hardware paths (temp, fan input, PWM, PWM enable) are configurable via environment variables
- [ ] **CFG-02**: A hardware detection utility scans /sys/class/hwmon/ and prints available paths for temperature, fan input, and PWM control
- [ ] **CFG-03**: An .env.example file documents all required environment variables with sample values

### Frontend

- [ ] **UI-01**: Dashboard uses a dark theme suitable for homelab/server room use
- [ ] **UI-02**: Dashboard is responsive and usable on mobile devices
- [ ] **UI-03**: Dashboard displays all monitoring values (temp, CPU, fan RPM, current PWM) in a single-page layout
- [ ] **UI-04**: Dashboard receives real-time updates via SignalR (no client-side polling)

### Deployment

- [ ] **DEP-01**: Application runs as a Docker container using .NET 10 runtime image
- [ ] **DEP-02**: docker-compose.yml runs container as privileged with /sys/class/hwmon and /sys/class/thermal mounted
- [ ] **DEP-03**: Container exposes port 8080 and restarts unless stopped
- [ ] **DEP-04**: README documents how to run the detection utility, configure .env, build and deploy with docker-compose

## v2 Requirements

Deferred to future release. Tracked but not in current roadmap.

### Metrics & Observability

- **MET-01**: /api/stats endpoint exposes data in Prometheus-compatible format for Grafana integration
- **MET-02**: Health check endpoint (/healthz) returns container health status

### Persistence

- **PER-01**: Last-applied PWM value persists across container restarts

### Extended Monitoring

- **EXT-01**: Dashboard displays disk temperatures alongside CPU temperature
- **EXT-02**: Dashboard displays multiple fan sensors if available

## Out of Scope

| Feature | Reason |
|---------|--------|
| Historical data charting / time-series DB | Real-time only; use Prometheus + Grafana if history needed |
| Automatic fan curves / PID controller | Manual control only; hardware automatic mode (pwm1_enable=2) is the safe fallback |
| Multi-NAS / multi-host support | Single host; deploy separate containers per NAS |
| User authentication | Homelab on trusted LAN; network-level controls if needed |
| SNMP or IPMI integration | Direct sysfs access is simpler and sufficient |
| WebSocket polling fallback | Blazor Server SignalR handles transport negotiation automatically |
| Mobile native app | Responsive web dashboard works on mobile browsers |

## Traceability

| Requirement | Phase | Status |
|-------------|-------|--------|
| MON-01 | — | Pending |
| MON-02 | — | Pending |
| MON-03 | — | Pending |
| MON-04 | — | Pending |
| FAN-01 | — | Pending |
| FAN-02 | — | Pending |
| FAN-03 | — | Pending |
| FAN-04 | — | Pending |
| SAFE-01 | — | Pending |
| SAFE-02 | — | Pending |
| SAFE-03 | — | Pending |
| SAFE-04 | — | Pending |
| API-01 | — | Pending |
| API-02 | — | Pending |
| API-03 | — | Pending |
| CFG-01 | — | Pending |
| CFG-02 | — | Pending |
| CFG-03 | — | Pending |
| UI-01 | — | Pending |
| UI-02 | — | Pending |
| UI-03 | — | Pending |
| UI-04 | — | Pending |
| DEP-01 | — | Pending |
| DEP-02 | — | Pending |
| DEP-03 | — | Pending |
| DEP-04 | — | Pending |

**Coverage:**
- v1 requirements: 26 total
- Mapped to phases: 0
- Unmapped: 26 (awaiting roadmap)

---
*Requirements defined: 2026-03-03*
*Last updated: 2026-03-03 after initial definition*
