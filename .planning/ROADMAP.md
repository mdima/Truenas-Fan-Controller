# Roadmap: NAS Fan Controller Dashboard

## Overview

Build a .NET 10 + Blazor Server fan control dashboard for a QNAP TS-469L running TrueNAS SCALE. The hardware abstraction layer is proven first (sysfs reads and writes verified), then the application services and data layer is built on top (fan control, safety lifecycle, background monitoring, and in-memory circular buffer), then the Blazor Server dashboard with SignalR real-time push, sparkline charts, and fan control UI, and finally the Docker packaging that delivers the full application to the NAS. Blazor components call injected services directly — there are no REST API controllers.

## Phases

**Phase Numbering:**
- Integer phases (1, 2, 3): Planned milestone work
- Decimal phases (2.1, 2.2): Urgent insertions (marked with INSERTED)

Decimal phases appear between their surrounding integers in numeric order.

- [ ] **Phase 1: Hardware Foundation** - Hardware abstraction layer and path detection utility proven against live sysfs
- [ ] **Phase 2: Services and Data Layer** - Fan control service, safety lifecycle, background monitoring service, and in-memory circular buffer
- [ ] **Phase 3: Blazor Dashboard** - Single-page Blazor Server dashboard with SignalR real-time push, sparkline charts, and fan control UI
- [ ] **Phase 4: Docker Deployment** - Docker packaging, compose configuration, and deployment documentation

## Phase Details

### Phase 1: Hardware Foundation
**Goal**: Hardware reads and writes are verified to work against the live sysfs interface, and a detection utility generates the environment variable values needed to configure the app
**Depends on**: Nothing (first phase)
**Requirements**: CFG-01, CFG-02, CFG-03
**Success Criteria** (what must be TRUE):
  1. Running the detection utility prints available hwmon chip names, temperature paths, fan input paths, and PWM paths found under /sys/class/hwmon/
  2. The .env.example file documents every required environment variable with sample values and descriptions
  3. The application configuration layer reads all hardware paths from environment variables at startup and fails fast with a clear error message if required paths are missing or unreadable
  4. A startup write-test verifies sysfs PWM write access and reports a human-readable error if sysfs is read-only (TrueNAS SCALE namespace issue)
**Plans**: TBD

Plans:
- [ ] 01-01: Hardware service layer (sysfs reads for temp, RPM, CPU usage via direct file I/O)
- [ ] 01-02: Fan control service (sysfs PWM writes, pwm1_enable existence check, floor/ceiling clamping)
- [ ] 01-03: Configuration module (env-var loading via IConfiguration, .env.example, detection utility)

### Phase 2: Services and Data Layer
**Goal**: All application services are registered and functional — fan control with validation, safety lifecycle hooks, a background monitoring service sampling hardware every 2-3 seconds, and an in-memory circular buffer holding the last 5 minutes of readings. Blazor components can call these services directly via DI with no API controllers in the loop.
**Depends on**: Phase 1
**Requirements**: SAFE-01, SAFE-02, SAFE-04, FAN-01, FAN-02, FAN-04, DATA-01, DATA-02
**Success Criteria** (what must be TRUE):
  1. On application startup, fan control is switched to manual mode (pwm1_enable=1) automatically with no user action required
  2. On application shutdown (SIGTERM / docker stop), fan control is restored to automatic mode (pwm1_enable=2) before the process exits
  3. A background service samples CPU temperature, CPU usage, and fan RPM every 2-3 seconds and writes each reading into the circular buffer
  4. The circular buffer holds approximately 100 data points (5 minutes at 3-second intervals) and discards the oldest entry when full
  5. Calling the fan control service with a PWM value below 30 writes 30 (floor enforced), and a value above 255 is rejected with a validation error
  6. Every fan speed change is recorded to stdout with a timestamp in the application log
**Plans**: TBD

Plans:
- [ ] 02-01: Background monitoring service (IHostedService sampling loop, DI registration, circular buffer population)
- [ ] 02-02: In-memory circular buffer (fixed-capacity ring buffer, thread-safe reads for SignalR broadcast)
- [ ] 02-03: Safety lifecycle and fan control service (IHostApplicationLifetime hooks, PWM floor/ceiling enforcement, change logging)

### Phase 3: Blazor Dashboard
**Goal**: A single-page Blazor Server dashboard displays live system stats and rolling 5-minute sparkline charts via SignalR push and lets the user control fan speed and restore automatic mode entirely through the UI — no REST API involved
**Depends on**: Phase 2
**Requirements**: MON-01, MON-02, MON-03, MON-04, MON-05, MON-06, MON-07, FAN-03, SAFE-03, UI-01, UI-02, UI-03, UI-04
**Success Criteria** (what must be TRUE):
  1. CPU temperature, CPU usage percentage, fan RPM, and current PWM value all update on the page every 2-3 seconds without any page reload or manual refresh
  2. CPU temperature display shows green below 50C, orange below 70C, and red at 70C and above
  3. Rolling 5-minute sparkline charts for CPU temperature, CPU usage, and fan RPM are visible on the dashboard and scroll in real time as new data arrives
  4. Moving the PWM slider applies the new fan speed automatically after ~500ms with no extra button click required
  5. A warning banner appears when fan speed is set below PWM 40
  6. Clicking the "Restore Auto" button in the dashboard switches the fan back to automatic mode (pwm1_enable=2) immediately
  7. The dashboard is usable on a mobile phone screen (responsive layout, readable text and controls without zooming)
**Plans**: TBD

Plans:
- [ ] 03-01: Blazor Server dashboard page (layout, stats display, color-coded temperature, dark theme, responsive styles)
- [ ] 03-02: SignalR push integration (server-side broadcast of stats and buffer data every 2-3s, Blazor component subscription)
- [ ] 03-03: Fan control UI (debounced PWM slider, low-speed warning banner, "Restore Auto" button calling service via DI)
- [ ] 03-04: Sparkline chart components (rolling 5-minute charts for temp, CPU usage, fan RPM backed by circular buffer data)

### Phase 4: Docker Deployment
**Goal**: The application ships as a correctly configured Docker container that a user can deploy to TrueNAS SCALE by following documented steps
**Depends on**: Phase 3
**Requirements**: DEP-01, DEP-02, DEP-03, DEP-04
**Success Criteria** (what must be TRUE):
  1. docker-compose up starts the application and it is accessible at http://[nas-ip]:8080 from a browser on the local network
  2. The container runs privileged with /sys/class/hwmon and /sys/class/thermal mounted and the application reads hardware data correctly
  3. docker-compose down triggers automatic fan mode restoration before the container stops
  4. The README provides step-by-step instructions covering: running the detection utility, configuring the .env file, building and deploying with docker-compose, and troubleshooting sysfs read-only issues on TrueNAS SCALE
**Plans**: TBD

Plans:
- [ ] 04-01: Dockerfile (multi-stage build, .NET 10 runtime image, exec-form entrypoint, non-root user)
- [ ] 04-02: docker-compose.yml, .env.example, README deployment documentation

## Progress

**Execution Order:**
Phases execute in numeric order: 1 → 2 → 3 → 4

| Phase | Plans Complete | Status | Completed |
|-------|----------------|--------|-----------|
| 1. Hardware Foundation | 0/3 | Not started | - |
| 2. Services and Data Layer | 0/3 | Not started | - |
| 3. Blazor Dashboard | 0/4 | Not started | - |
| 4. Docker Deployment | 0/2 | Not started | - |
