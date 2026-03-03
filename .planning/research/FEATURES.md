# Feature Research

**Domain:** NAS Fan Controller / Hardware Monitoring Web Dashboard
**Researched:** 2026-03-03
**Confidence:** HIGH (grounded in live project requirements + ecosystem survey of truefan, iDRAC, Netdata, SpeedFan, FanControl, Glances, and community NAS forums)

---

## Feature Landscape

### Table Stakes (Users Expect These)

Features users assume exist. Missing these = product feels incomplete.

| Feature | Why Expected | Complexity | Notes |
|---------|--------------|------------|-------|
| Real-time temperature display | Core purpose of a monitoring dashboard; any hardware monitor shows this | LOW | Poll via `/sys/class/thermal/` or `psutil`; update every 2-3s is sufficient |
| Color-coded temperature status | Industry-standard UX in SpeedFan, TG Pro, iDRAC, and every homelab tool; raw numbers without color require mental work | LOW | Green < 50°C, orange < 70°C, red >= 70°C matches typical server thresholds |
| Current fan speed (RPM) display | Fan controller with no RPM readout is unusable; users cannot verify control input worked | LOW | Read from `/sys/class/hwmon/hwmon*/fan*_input` or `psutil.sensors_fans()` |
| Manual fan speed control | The defining feature of the project; without it this is just a monitor | MEDIUM | PWM slider 0-255; debounce 500ms before applying to avoid rapid sysfs writes |
| Minimum fan speed floor | Safety expectation from every fan control tool; fans stopping cold is a known failure mode | LOW | Enforce PWM >= 30 server-side; never trust client-sent values alone |
| Low fan speed warning | Mirrors SpeedFan, iDRAC, and QNAP's own DSM behavior; silently running at low speed risks hardware | LOW | Warn in UI when PWM < 40; banner or color change on the slider is sufficient |
| Auto-restore fan control on shutdown | Every serious fan control tool (Dell iDRAC Docker, fan2go, truefan) restores automatic mode on exit; crash-safety is expected | MEDIUM | Write `pwm1_enable=2` in SIGTERM/SIGINT handler and Docker STOPSIGNAL |
| Input validation and PWM clamping | Server-side enforcement is a baseline security and safety expectation | LOW | Clamp to [floor, 255]; reject out-of-range; 400 on invalid input |
| REST API for stats and control | Required for dashboard polling; implied by any web UI that isn't fully SSR | LOW | GET `/api/stats`, POST `/api/fan/pwm`, POST `/api/fan/restore` |
| Responsive, mobile-friendly UI | Phone access from a server room or couch is a stated use case; single-column layout at small widths is expected | LOW | CSS media queries; no framework required for this scope |
| Dark theme | Homelab dashboards default to dark; bright backgrounds on monitoring UIs cause eyestrain in dim server rooms | LOW | CSS custom properties; one theme is sufficient |
| Fan speed change logging with timestamps | Audit trail expected by any sysadmin-oriented tool; helps diagnose "when did I last change this?" | LOW | Server-side log to stdout / container log; no database needed |
| Configurable hardware paths | QNAP hwmon paths vary per-system and can shift on reboot; a hard-coded path is a non-starter | MEDIUM | Environment variables via `.env`; detection utility for initial setup |
| Hardware path detection utility | Setup friction is high if users must manually discover hwmon paths; companion script expected alongside the main app | MEDIUM | One-shot Python script that walks `/sys/class/hwmon/` and prints candidates |

### Differentiators (Competitive Advantage)

Features that set the product apart. Not required, but valuable.

| Feature | Value Proposition | Complexity | Notes |
|---------|-------------------|------------|-------|
| Debounced auto-apply slider | Fluid UX without extra "Apply" button click; most tools require explicit confirm; 500ms debounce is the right balance | LOW | JavaScript `setTimeout`/`clearTimeout` on `input` event; no extra UI chrome |
| On-demand restore-to-auto endpoint | Lets users recover from manual override without restarting the container; not present in most basic fan control scripts | LOW | `POST /api/fan/restore`; sets `pwm1_enable=2`; zero hardware risk |
| Polling-based live refresh with visible staleness indicator | Users know data is current; dashboards that silently go stale are frustrating | LOW | JS `setInterval` every 2-3s; timestamp on last update visible in UI |
| Per-endpoint structured JSON responses | Makes future integrations (Home Assistant, scripts, curl) trivial; raw text APIs are a dead end | LOW | FastAPI returns Pydantic models; consistent shape across all endpoints |
| Docker-native deployment with privileged access documented | The sysfs write requirement is non-obvious; documenting the privileged flag and volume mounts removes the most common setup failure | LOW | `compose.yml` with `privileged: true` and clear README section |
| Expose on port 8080 with no auth required | Homelab-appropriate; no TLS/auth friction for a trusted LAN tool; `localhost:8080` or NAS-IP:8080 just works | LOW | Intentional scope choice; document the trust assumption explicitly |
| CPU usage percentage display | Adds system context alongside temperature; makes it easier to correlate fan noise with workload | LOW | `psutil.cpu_percent(interval=None)` is non-blocking |

### Anti-Features (Commonly Requested, Often Problematic)

Features that seem good but create problems.

| Feature | Why Requested | Why Problematic | Alternative |
|---------|---------------|-----------------|-------------|
| Historical data charting / time-series storage | Users often ask "show me temperature over the last hour"; looks impressive in demos | Requires a database (SQLite/InfluxDB) and a charting library, multiplying container size and complexity; the project's value is real-time, not forensics | If needed post-MVP, expose the `/api/stats` endpoint to Prometheus and use Grafana for historical charts — zero changes to this codebase |
| Automatic fan curves / PID controller | Sounds like the natural next step after manual PWM; prevents overheating automatically | High complexity, hardware-specific tuning required, wrong curve = hardware damage; the QNAP TS-469L's stock firmware handles automatic mode correctly when `pwm1_enable=2` | Restore automatic mode (`pwm1_enable=2`) when no longer in manual override; let the hardware controller handle curves |
| Multi-NAS / multi-host support | "What if I add another NAS?" is a common scope creep question | Requires agent architecture, per-host config, aggregation layer; doubles codebase complexity for a homelab-only tool | Single-host; deploy separate containers for separate hosts |
| User authentication | Security-conscious users reflexively want login screens | Adds sessions, password storage, and HTTPS requirements; homelab on a trusted LAN does not need this; it is complexity for zero security gain on a private network | Document that the app is designed for trusted LAN deployment only; use network-level controls (firewall rules) if needed |
| SNMP or IPMI integration | Enterprise-adjacent users want standards-based monitoring | The QNAP TS-469L and TrueNAS SCALE have direct hwmon/sysfs access that is simpler, faster, and more reliable than SNMP polling or IPMI for this use case | Direct sysfs / `psutil` reads are sufficient and already the chosen path |
| WebSocket / server-sent events for push updates | Real-time push sounds better than polling | Adds connection state management, reconnect logic, and CORS complexity; polling every 2-3s is indistinguishable from push at this cadence | `setInterval` polling via `fetch` is reliable, simple, and sufficient |
| Mobile app (iOS/Android) | "Can I get an app?" is a natural request for any dashboard | Entire separate codebase; the responsive web dashboard already works on mobile browsers | Dark-themed, mobile-responsive HTML dashboard loads correctly in mobile browser; add to home screen as PWA if desired |
| Notifications / alerting (email, webhook) | Users want to know when temperature is critical | Adds outbound network calls, config for credentials, and failure paths; out-of-scope for a display dashboard | Color-coded display and the low-fan warning are in-scope visual alerts; for proactive alerting, export metrics to Netdata/Grafana which already handle alerting |

---

## Feature Dependencies

```
[Hardware Path Detection Utility]
    └──required-before──> [Configurable Hardware Paths via .env]
                              └──required-before──> [Fan RPM Display]
                              └──required-before──> [Temperature Display]
                              └──required-before──> [PWM Slider Control]

[REST API (GET /api/stats)]
    └──required-before──> [Dashboard Polling / Live Refresh]
                              └──enhances──> [Color-coded Temperature Display]
                              └──enhances──> [Fan RPM Display]
                              └──enhances──> [CPU Usage Display]

[REST API (POST /api/fan/pwm)]
    └──required-before──> [PWM Slider Control]
                              └──requires──> [Minimum Fan Speed Floor (server-side)]
                              └──requires──> [Input Validation / PWM Clamping]
                              └──enhances──> [Debounced Auto-Apply]
                              └──triggers──> [Fan Speed Change Logging]

[REST API (POST /api/fan/restore)]
    └──required-before──> [On-Demand Restore-to-Auto Endpoint]

[Auto-Restore on Container Shutdown]
    └──independent-of──> [On-Demand Restore Endpoint]
    └──both-write──> [pwm1_enable=2]

[Low Fan Speed Warning]
    └──requires──> [PWM Slider Control]
    └──enhances──> [Fan RPM Display]

[Minimum Fan Speed Floor]
    └──conflicts-with──> [Full range 0-255 slider without floor]
```

### Dependency Notes

- **Hardware Path Detection requires manual run before .env is configured:** The detection utility is a setup prerequisite, not a runtime dependency. It runs once on the host and produces the values placed in `.env`.
- **Minimum Fan Speed Floor requires server-side enforcement:** The slider can visually allow low values, but the API must clamp before writing to sysfs. Client-side enforcement alone is unsafe.
- **Auto-Restore on Shutdown is independent of On-Demand Restore:** Both write `pwm1_enable=2`, but one fires on SIGTERM and the other on explicit API call. They share the implementation but have separate triggers.
- **Fan Speed Change Logging enhances debugging:** Every `/api/fan/pwm` call should log timestamp + PWM value. This is a side effect of control, not a separate feature requiring its own phase.
- **Color-coded temperature display requires the polling loop:** The thresholds must be evaluated in JavaScript on each refresh, not statically at page load.

---

## MVP Definition

### Launch With (v1)

Minimum viable product — validates that fan speed can be reliably read and manually controlled from a browser.

- [ ] Real-time CPU temperature with color coding (green/orange/red thresholds) — core value prop
- [ ] CPU usage percentage display — low-cost context alongside temperature
- [ ] Fan RPM display — verification that fan control is working
- [ ] PWM slider (0-255) with debounced auto-apply and minimum floor enforcement — the defining feature
- [ ] Low fan speed warning in UI — safety signal to the user
- [ ] Auto-restore fan to automatic mode on container shutdown — safety net
- [ ] On-demand restore-to-auto API endpoint — manual recovery without restart
- [ ] REST API (GET /api/stats, POST /api/fan/pwm, POST /api/fan/restore) — enables the dashboard
- [ ] Fan speed change logging to stdout — audit trail via container logs
- [ ] Hardware path detection utility — setup enabler
- [ ] Configurable hardware paths via .env — makes the project reusable
- [ ] Dark-themed, mobile-responsive single-page dashboard — expected baseline UX
- [ ] Docker container with privileged access and documented compose config — deployment story

### Add After Validation (v1.x)

Features to add once core control loop is working and stable.

- [ ] Expose `/api/stats` in a Prometheus-compatible format — enables Grafana integration without changing the core; add when users want historical data
- [ ] Persist last-applied PWM across container restarts — add if users report losing their preferred setting after restarts
- [ ] Health check endpoint (`/healthz`) — add when deploying alongside uptime monitors like Uptime Kuma

### Future Consideration (v2+)

Features to defer until the v1 is battle-tested.

- [ ] Automatic fan curve (temperature-to-PWM mapping) — defer; the QNAP hardware's automatic mode is the safe fallback; introduce only if users report the automatic mode is insufficient
- [ ] Multi-sensor support (disk temperatures, GPU) — defer; CPU temp is the primary concern; disk temps via `psutil` are addable but increase complexity for limited gain on v1
- [ ] WebSocket push instead of polling — defer; 2-3s polling is indistinguishable from push at this scale; only revisit if server-side load becomes an issue

---

## Feature Prioritization Matrix

| Feature | User Value | Implementation Cost | Priority |
|---------|------------|---------------------|----------|
| Temperature display with color coding | HIGH | LOW | P1 |
| Fan RPM display | HIGH | LOW | P1 |
| PWM slider with debounce and floor | HIGH | LOW | P1 |
| Auto-restore on shutdown | HIGH | LOW | P1 |
| REST API (stats + fan control) | HIGH | LOW | P1 |
| Hardware path detection utility | HIGH | MEDIUM | P1 |
| Configurable paths via .env | HIGH | LOW | P1 |
| Docker deployment with privileged docs | HIGH | LOW | P1 |
| Low fan speed warning | MEDIUM | LOW | P1 |
| CPU usage display | MEDIUM | LOW | P1 |
| Fan speed change logging | MEDIUM | LOW | P1 |
| On-demand restore-to-auto endpoint | MEDIUM | LOW | P1 |
| Dark theme + mobile responsive | MEDIUM | LOW | P1 |
| Prometheus metrics endpoint | LOW | LOW | P2 |
| Persist last PWM across restarts | LOW | LOW | P2 |
| Health check endpoint | LOW | LOW | P2 |
| Automatic fan curves | MEDIUM | HIGH | P3 |
| Multi-sensor (disk, GPU temps) | MEDIUM | MEDIUM | P3 |
| Historical charting (built-in) | LOW | HIGH | P3 — anti-feature |

**Priority key:**
- P1: Must have for launch
- P2: Should have, add when possible
- P3: Nice to have, future consideration

---

## Competitor Feature Analysis

| Feature | truefan (Flask/Docker) | iDRAC / IPMI | Netdata | This Project |
|---------|------------------------|--------------|---------|--------------|
| Temperature display | Yes — Chart.js graphs | Yes — per-sensor readings | Yes — per-second, with history | Yes — real-time, no history |
| Fan RPM display | Yes — live graphs | Yes | Yes | Yes — current value only |
| Fan control (PWM) | Yes — slider + profiles | Yes — via IPMI raw commands | No (monitor only) | Yes — slider, no profiles |
| Fan profiles | Yes — Silent/Cool/Aggressive | Configurable via BMC | N/A | No — manual only (scope decision) |
| Color-coded thresholds | Limited | Yes — status indicators | Yes — per alert level | Yes — green/orange/red |
| Auto-restore on exit | Not documented | BMC handles it | N/A | Yes — SIGTERM handler |
| Minimum fan floor | Not documented | Hardware-enforced | N/A | Yes — PWM >= 30 |
| Dark mode | Yes — persisted via localStorage | No | Yes | Yes — default dark |
| Mobile responsive | Planned | No (desktop BMC web UI) | Yes | Yes |
| Docker deployment | Yes | N/A | Yes | Yes |
| Historical charts | Yes — Chart.js | Yes — via IPMI | Yes — full history | No — explicitly out of scope |
| CSV export | Yes | Limited | Via Prometheus | No |
| Multi-host | No | Per-BMC | Yes — centralized | No — single host only |
| Authentication | No | Yes | Yes | No — LAN trust model |
| Hardware path config | lm-sensors based | BMC-native | lm-sensors plugin | Yes — .env + detection utility |

---

## Sources

- [truefan — Fan control app for TrueNAS Community Edition](https://github.com/Rocketplanner83/truefan)
- [TrueNAS Community: Feature Request for Native Fan Control](https://forums.truenas.com/t/closed-feature-request-native-fan-control-in-truenas-scale/47130)
- [Flashstor TrueNAS Fan Control](https://github.com/bernmc/flashstor-trueNAS-fancontrol)
- [Dell iDRAC Fan Controller Docker](https://github.com/tigerblue77/Dell_iDRAC_fan_controller_Docker)
- [Fan Control (Windows) — getfancontrol.com](https://getfancontrol.com/)
- [SpeedFan — Temperature and Fan Monitoring](https://almico.com/speedfan.php)
- [TG Pro — Temperature Monitoring and Fan Control (macOS)](https://www.tunabellysoftware.com/tgpro/)
- [ArchWiki: Fan Speed Control](https://wiki.archlinux.org/title/Fan_speed_control)
- [ArchWiki: lm_sensors](https://wiki.archlinux.org/title/Lm_sensors)
- [fan2go — Dynamic Fan Speed Control Daemon](https://github.com/markusressel/fan2go)
- [Synology DSM: Fan Speed Modes](https://kb.synology.com/en-us/DSM/tutorial/What_type_of_fan_speed_modes_are_available_on_my_Synology_NAS)
- [QNAP TrueNAS Forum: Fan Control Discussion](https://forums.truenas.com/t/qnap-1282-fan-control/4377)
- [Netdata Homelab Monitoring](https://www.netdata.cloud/homelab/)
- [Glances via Netdata](https://www.netdata.cloud/tags/glances/)
- [Homelab Dashboard Tools Overview — ItsFoss](https://itsfoss.com/homelab-dashboard/)
- [Build a Homelab Dashboard Part 9: IPMI — Homelab Rat](https://www.homelabrat.com/ipmi-dashboard/)
- [IPMI Fan Control — Virtual Bytes](https://www.virtualbytes.io/dell-poweredge-ipmi-fan-control/)

---

*Feature research for: NAS Fan Controller Web Dashboard (QNAP TS-469L / TrueNAS SCALE / Docker)*
*Researched: 2026-03-03*
