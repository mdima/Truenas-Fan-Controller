# Phase 1: Hardware Foundation - Context

**Gathered:** 2026-03-03
**Status:** Ready for planning

<domain>
## Phase Boundary

Hardware abstraction layer and path detection utility proven against live sysfs. The app can read CPU temperature, fan RPM, and CPU usage from sysfs, write PWM values, and detect available hardware paths. Configuration is loaded from environment variables. A detection utility discovers hardware and verifies write access.

Requirements: CFG-01, CFG-02, CFG-03

</domain>

<decisions>
## Implementation Decisions

### Detection utility experience
- Integrated as an app subcommand (`--detect` flag), not a separate console project — one binary, different mode
- Output: structured human-readable report of all discovered hwmon chips (name, driver, capabilities: has PWM? has fan input? has temp?) followed by a ready-to-paste .env block for the recommended fan-capable chip
- Show all discovered chips, highlight/recommend the one with PWM control capability
- Full probe mode: reads chip names and paths AND attempts a test write to verify sysfs is writable, reporting clearly if read-only (TrueNAS namespace issue)

### Startup failure behavior
- Fail fast: if required sysfs paths are missing or unreadable, the app refuses to start — no web server starts
- Diagnostic error messages with fix suggestions: each error includes what's wrong, what was expected, and a concrete fix (e.g., "Run `dotnet run -- --detect` to discover available paths, then update your .env file")
- Report all validation errors at once: check every configured path, collect all failures, print them in one diagnostic block — user can fix everything in one pass
- Missing pwm1_enable: warn and continue — log a warning that mode-switching isn't available on this chip, but proceed normally since PWM writes still work (pwm1_enable is optional per hwmon spec)

### Claude's Discretion
- Exact env var naming convention (HWMON_PWM_PATH, HWMON_FAN_INPUT_PATH, etc.)
- Internal service/interface structure for the hardware abstraction layer
- sysfs read implementation details (sync vs async file I/O)
- Test project structure and approach
- Detection utility report formatting details

</decisions>

<specifics>
## Specific Ideas

- The detection utility should feel like a setup wizard — run it once, get everything you need to configure
- Error messages should be actionable, not cryptic — this is a homelab tool, not enterprise software

</specifics>

<code_context>
## Existing Code Insights

### Reusable Assets
- No existing code — greenfield project

### Established Patterns
- .NET 10 + Blazor Server stack decided (PROJECT.md)
- IConfiguration for env var loading (standard .NET pattern)
- IHostApplicationLifetime for startup/shutdown hooks
- Direct sysfs file I/O (not psutil — that's Python-only)

### Integration Points
- sysfs paths: /sys/class/hwmon/hwmon*/name, pwm1, pwm1_enable, fan1_input
- Temperature paths: /sys/class/thermal/thermal_zone*/temp
- Environment variables loaded via IConfiguration
- Services registered via DI for downstream phases (Phase 2 builds on these)

</code_context>

<deferred>
## Deferred Ideas

None — discussion stayed within phase scope

</deferred>

---

*Phase: 01-hardware-foundation*
*Context gathered: 2026-03-03*
