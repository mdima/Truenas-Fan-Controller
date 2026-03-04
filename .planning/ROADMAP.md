# Roadmap: Truenas-Fan-Control

## Overview

Build a .NET 10 + Blazor Server fan control dashboard that runs on a separate LAN machine and remotely manages a QNAP TS-469L running TrueNAS SCALE via SSH. The hardware abstraction layer provides local sysfs interfaces (Phase 1), application services handle fan control, safety lifecycle, and monitoring (Phase 2), then SSH-based remote access replaces local file I/O (Phase 2.1), followed by the Blazor Server dashboard with SignalR real-time push (Phase 3), and finally Docker packaging with SSH key mounting (Phase 4). Blazor components call injected services directly — there are no REST API controllers.

## Phases

**Phase Numbering:**
- Integer phases (1, 2, 3): Planned milestone work
- Decimal phases (2.1, 2.2): Urgent insertions (marked with INSERTED)

Decimal phases appear between their surrounding integers in numeric order.

- [x] **Phase 1: Hardware Foundation** - Hardware abstraction layer and path detection utility proven against live sysfs (completed 2026-03-03)
- [x] **Phase 2: Services and Data Layer** - Fan control service, safety lifecycle, background monitoring service, and in-memory circular buffer (completed 2026-03-04)
- [ ] **Phase 3: Blazor Dashboard** - Single-page Blazor Server dashboard with SignalR real-time push, sparkline charts, and fan control UI
- [x] **Phase 4: Docker Deployment** - Docker packaging, compose configuration, and deployment documentation (completed 2026-03-04)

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
**Plans:** 2/2 plans complete

Plans:
- [x] 01-01-PLAN.md — .NET project scaffold, hardware abstraction layer (ISysfsReader, HardwareOptions), and startup validator with fail-fast diagnostics
- [x] 01-02-PLAN.md — Hardware detection utility (--detect subcommand) and .env.example documentation

### Phase 2: Services and Data Layer
**Goal**: All application services are registered and functional — fan control with validation, safety lifecycle hooks, a background monitoring service sampling hardware every 2-3 seconds, and an in-memory circular buffer holding the last 5 minutes of readings. Blazor components can call these services directly via DI with no API controllers in the loop.
**Depends on**: Phase 1
**Requirements**: SAFE-01, SAFE-02, SAFE-04, FAN-01, FAN-02, FAN-04, DATA-01, DATA-02
**Success Criteria** (what must be TRUE):
  1. On application startup, fan control is switched to manual mode (pwm1_enable=1) automatically with no user action required
  2. On application shutdown (SIGTERM / docker stop), fan control is restored to automatic mode (pwm1_enable=2) before the process exits
  3. A background service samples CPU temperature, CPU usage, and fan RPM every 2-3 seconds and writes each reading into the circular buffer
  4. The circular buffer holds approximately 100 data points (5 minutes at 3-second intervals) and discards the oldest entry when full
  5. Calling the fan control service with a PWM value below 30 writes 30 (floor enforced), and a value above 255 is clamped to 255
  6. Every fan speed change is recorded to stdout with a timestamp in the application log
**Plans:** 3/3 plans complete

Plans:
- [ ] 02-01-PLAN.md — Test infrastructure, SystemReading record, and CircularBuffer with TDD tests
- [ ] 02-02-PLAN.md — FanControlService (PWM clamp/logging) and SafetyLifecycleService (startup/shutdown hooks)
- [ ] 02-03-PLAN.md — MonitoringService (BackgroundService polling loop) and DI wiring in Program.cs

### Phase 02.1: SSH Hardware Layer (INSERTED)

**Goal**: Replace local sysfs file I/O with SSH-based remote access to TrueNAS. SshSysfsReader implements ISysfsReader over a persistent SSH connection, HwmonDetector and startup validator work remotely, MonitoringService reads /proc/stat via SSH. Docker container no longer needs privileged mode — just an SSH key mount.
**Depends on:** Phase 2
**Requirements**: SSH-01, SSH-02, SSH-03
**Success Criteria** (what must be TRUE):
  1. The application connects to the TrueNAS host via SSH using a private key and can read/write sysfs files remotely
  2. The --detect utility discovers hwmon chips on the remote TrueNAS host over SSH (not locally)
  3. The startup validator verifies SSH connectivity and remote sysfs access, failing fast with actionable errors if SSH connection fails
  4. MonitoringService reads CPU temperature, fan RPM, PWM, and CPU usage (/proc/stat) from the remote host via SSH
  5. The SSH connection is persistent (not reconnecting every 3 seconds) and recovers gracefully from transient disconnections
**Plans:** 2/2 plans complete

Plans:
- [ ] 02.1-01-PLAN.md — SSH.NET package, SshOptions, ISshConnectionManager, SshConnectionManager (persistent + reconnect), SshSysfsReader
- [ ] 02.1-02-PLAN.md — HwmonDetector remote refactor, MonitoringService /proc/stat via SSH, HardwareStartupValidator SSH-first checks, DI wiring, .env.example

### Phase 3: Blazor Dashboard
**Goal**: A single-page Blazor Server dashboard displays live system stats and rolling 5-minute sparkline charts via SignalR push and lets the user control fan speed and restore automatic mode entirely through the UI — no REST API involved
**Depends on**: Phase 02.1
**Requirements**: MON-01, MON-02, MON-03, MON-04, MON-05, MON-06, MON-07, FAN-03, SAFE-03, UI-01, UI-02, UI-03, UI-04
**Success Criteria** (what must be TRUE):
  1. CPU temperature, CPU usage percentage, fan RPM, and current PWM value all update on the page every 2-3 seconds without any page reload or manual refresh
  2. CPU temperature display shows green below 50C, orange below 70C, and red at 70C and above
  3. Rolling 5-minute sparkline charts for CPU temperature, CPU usage, and fan RPM are visible on the dashboard and scroll in real time as new data arrives
  4. Moving the PWM slider applies the new fan speed automatically after ~500ms with no extra button click required
  5. A warning banner appears when fan speed is set below PWM 40
  6. Clicking the "Restore Auto" button in the dashboard switches the fan back to automatic mode (pwm1_enable=2) immediately
  7. The dashboard is usable on a mobile phone screen (responsive layout, readable text and controls without zooming)
**Plans:** 3 plansPlans:- [ ] 03-01-PLAN.md — Service layer extensions (DashboardNotificationService, IFanControlService mode methods), dark theme CSS, minimal header layout- [ ] 03-02-PLAN.md — SparklineChart SVG component and dashboard Index.razor with live stats, color-coded temp, and embedded sparklines- [ ] 03-03-PLAN.md — Fan control card (debounced PWM slider, low-speed warning, Restore Auto / Switch to Manual buttons) + human verification

### Phase 4: Docker Deployment
**Goal**: The application ships as a correctly configured Docker container that a user can deploy to any LAN machine and manage their TrueNAS NAS remotely via SSH
**Depends on**: Phase 3
**Requirements**: DEP-01, DEP-02, DEP-03, DEP-04
**Success Criteria** (what must be TRUE):
  1. docker-compose up starts the application and it is accessible at http://[host-ip]:8080 from a browser on the local network
  2. The container mounts an SSH private key volume and connects to the TrueNAS host to read hardware data correctly (no privileged mode needed)
  3. docker-compose down triggers automatic fan mode restoration on the remote TrueNAS host before the container stops
  4. The README provides step-by-step instructions covering: enabling SSH on TrueNAS, generating/deploying SSH keys, running the detection utility, configuring the .env file, building and deploying with docker-compose
**Plans:** 2/2 plans complete

Plans:
- [ ] 04-01-PLAN.md — Dockerfile corrections (port 8080, remove USER), compose.yaml (restart, logging, grace period), Program.cs UseHttpsRedirection removal, .gitignore
- [ ] 04-02-PLAN.md — .env.example documentation update and README.md deployment guide

## Progress

**Execution Order:**
Phases execute in numeric order: 1 → 2 → 2.1 → 3 → 4

| Phase | Plans Complete | Status | Completed |
|-------|----------------|--------|-----------|
| 1. Hardware Foundation | 2/2 | Complete   | 2026-03-03 |
| 2. Services and Data Layer | 3/3 | Complete   | 2026-03-04 |
| 2.1. SSH Hardware Layer (INSERTED) | 0/2 | Not started | - |
| 3. Blazor Dashboard | 0/4 | Not started | - |
| 4. Docker Deployment | 2/2 | Complete   | 2026-03-04 |
