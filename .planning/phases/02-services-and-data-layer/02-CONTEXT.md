# Phase 2: Services and Data Layer - Context

**Gathered:** 2026-03-04
**Status:** Ready for planning

<domain>
## Phase Boundary

All application services registered and functional: fan control with PWM validation and floor enforcement, safety lifecycle hooks (manual mode on startup, auto-restore on shutdown), a background monitoring service sampling hardware every 2-3 seconds, and an in-memory circular buffer holding the last 5 minutes of readings. Blazor components call these services directly via DI — no API controllers.

Requirements: SAFE-01, SAFE-02, SAFE-04, FAN-01, FAN-02, FAN-04, DATA-01, DATA-02

</domain>

<decisions>
## Implementation Decisions

### Shutdown safety
- Auto-restore (pwm1_enable=2) on shutdown via IHostApplicationLifetime — no custom timeout needed, sysfs writes are near-instant
- When PwmEnablePath is null: start normally, log a warning that mode-switching and auto-restore are unavailable. Consistent with Phase 1 decision (PwmEnablePath optional)
- On startup: automatically switch to manual mode (pwm1_enable=1) immediately — don't wait for first user action

### PWM floor and ceiling
- Floor: PWM 30 minimum, silently clamp any value below 30 to 30 (safety net, not a user-facing rule)
- Ceiling: clamp values above 255 to 255
- Service returns the actual value written so callers know what was applied
- Floor value (30) is hardcoded — not configurable via env var (safety feature, don't let users set to 0)
- Phase 3 slider range: 30-255 (floor enforced in UI too), service still clamps as backend safety net

### Fan change logging
- Use .NET ILogger (already established in Phase 1), not plain Console.WriteLine
- Log entry includes: timestamp + old value + new value (e.g., "Fan speed changed: PWM 80 -> 128")
- Log level: Information for normal changes. Claude's discretion for edge cases (floor-clamped, restore)
- Monitoring loop (2-3s polling): silent — only fan speed changes get logged. Debug-level logging for individual readings available via log config

### Monitoring readings and circular buffer
- Single CircularBuffer<SystemReading> with composite readings — one entry per sample
- Each data point: {timestamp, cpuTemp, cpuUsage, fanRpm, pwmValue}
- CPU temperature: converted from millidegrees to decimal degrees in the service layer (parse once, consumers get clean values)
- On sysfs read failure: skip that reading, log warning, try again next cycle. Buffer gets a gap but app stays running
- ~100 data points capacity (5 minutes at 3-second intervals), oldest entry discarded when full
- Thread-safe for concurrent reads (SignalR broadcast) and single writer (monitoring loop)

### Claude's Discretion
- CPU usage calculation approach (likely /proc/stat based)
- Exact circular buffer implementation (array-backed ring buffer, ConcurrentQueue, etc.)
- Thread synchronization strategy (lock, ReaderWriterLockSlim, etc.)
- Service interface granularity (one service vs separate fan control / monitoring / buffer services)
- IHostedService internal structure for the monitoring loop
- Error handling details beyond the decisions above

</decisions>

<specifics>
## Specific Ideas

- Error messages should remain actionable and homelab-friendly (Phase 1 pattern)
- The service layer is the safety boundary — all PWM validation lives here, UI is just a convenience layer on top

</specifics>

<code_context>
## Existing Code Insights

### Reusable Assets
- `ISysfsReader` (singleton): ReadAsync, WriteAsync, Exists — all sysfs I/O goes through this
- `HardwareOptions`: TempInputPath, FanInputPath, PwmPath, PwmEnablePath (nullable) — already validated on startup
- `HardwareStartupValidator` pattern: IHostedService with fail-fast collect-all-errors — reusable for Phase 2 service validation

### Established Patterns
- Options pattern: `AddOptions<T>().Bind().ValidateDataAnnotations().ValidateOnStart()` — extend for any new config
- DI registration in Program.cs: singleton for stateless services, scoped for request-bound
- ILogger<T> for structured logging (already used in Phase 1 validator and detector)
- Nullable PwmEnablePath: guard with null check, log warning, continue

### Integration Points
- Program.cs: register new services (fan control, monitoring, buffer) via DI
- ISysfsReader: inject into monitoring and fan control services for all hardware I/O
- IOptions<HardwareOptions>: inject for configured sysfs paths
- IHostApplicationLifetime: hook ApplicationStarted/ApplicationStopping for safety lifecycle
- Phase 3 will inject these services into Blazor components and SignalR hub

</code_context>

<deferred>
## Deferred Ideas

None — discussion stayed within phase scope

</deferred>

---

*Phase: 02-services-and-data-layer*
*Context gathered: 2026-03-04*
