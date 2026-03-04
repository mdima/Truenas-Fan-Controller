# Phase 2: Services and Data Layer - Research

**Researched:** 2026-03-04
**Domain:** .NET 10 hosted services, BackgroundService polling, IHostApplicationLifetime lifecycle hooks, thread-safe circular buffer, /proc/stat CPU usage
**Confidence:** HIGH

---

<user_constraints>
## User Constraints (from CONTEXT.md)

### Locked Decisions

**Shutdown safety**
- Auto-restore (pwm1_enable=2) on shutdown via IHostApplicationLifetime — no custom timeout needed, sysfs writes are near-instant
- When PwmEnablePath is null: start normally, log a warning that mode-switching and auto-restore are unavailable. Consistent with Phase 1 decision (PwmEnablePath optional)
- On startup: automatically switch to manual mode (pwm1_enable=1) immediately — don't wait for first user action

**PWM floor and ceiling**
- Floor: PWM 30 minimum, silently clamp any value below 30 to 30 (safety net, not a user-facing rule)
- Ceiling: clamp values above 255 to 255
- Service returns the actual value written so callers know what was applied
- Floor value (30) is hardcoded — not configurable via env var (safety feature, don't let users set to 0)
- Phase 3 slider range: 30-255 (floor enforced in UI too), service still clamps as backend safety net

**Fan change logging**
- Use .NET ILogger (already established in Phase 1), not plain Console.WriteLine
- Log entry includes: timestamp + old value + new value (e.g., "Fan speed changed: PWM 80 -> 128")
- Log level: Information for normal changes. Claude's discretion for edge cases (floor-clamped, restore)
- Monitoring loop (2-3s polling): silent — only fan speed changes get logged. Debug-level logging for individual readings available via log config

**Monitoring readings and circular buffer**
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

### Deferred Ideas (OUT OF SCOPE)

None — discussion stayed within phase scope
</user_constraints>

---

<phase_requirements>
## Phase Requirements

| ID | Description | Research Support |
|----|-------------|-----------------|
| SAFE-01 | On container startup, fan control is set to manual mode (pwm1_enable=1) | IHostApplicationLifetime.ApplicationStarted callback; write "1" to PwmEnablePath on app start |
| SAFE-02 | On container shutdown (SIGTERM), fan control is automatically restored to automatic mode (pwm1_enable=2) | IHostApplicationLifetime.ApplicationStopping callback; write "2" to PwmEnablePath before process exits |
| SAFE-04 | Every fan speed change is logged server-side with a timestamp to stdout | ILogger<T>.LogInformation with old/new PWM values; .NET default console logger outputs to stdout |
| FAN-01 | User can set fan speed via PWM slider (range 0-255) with debounced auto-apply (~500ms) | FanControlService.SetPwmAsync(int value) — service validates, clamps, writes, returns actual value applied |
| FAN-02 | Server enforces a minimum fan speed floor (default PWM 30) — values below the floor are clamped | Silent clamp in FanControlService: if value < 30 write 30; service returns actual written value |
| FAN-04 | Server rejects PWM values outside 0-255 range with a validation error | Ceiling clamp at 255 (values above 255 → write 255); floor clamp at 30 (values below 30 → write 30) |
| DATA-01 | An in-memory circular buffer stores the last 5 minutes of readings (~100 data points at 3s intervals) | Array-backed ring buffer, capacity 100, lock-protected for thread safety |
| DATA-02 | Chart data is populated from the circular buffer and pushed to connected clients via SignalR | Buffer exposes GetAll() returning a snapshot array; MonitoringService writes; SignalR hub reads (Phase 3) |
</phase_requirements>

---

## Summary

Phase 2 builds three cooperating services on top of the Phase 1 hardware abstraction layer. The fan control service owns all PWM writes and enforces the safety floor/ceiling. The safety lifecycle service hooks `IHostApplicationLifetime` to switch the fan to manual mode on startup and auto mode on shutdown — both are synchronous sysfs writes via the existing `ISysfsReader`, so no timeout extension is needed. The background monitoring service is a `BackgroundService` that uses `PeriodicTimer` for clean 3-second polling, writing composite `SystemReading` entries into an array-backed circular buffer.

CPU usage is calculated from `/proc/stat` using the standard delta-idle method: read the CPU line twice, compute `(1 - delta_idle / delta_total) * 100`. The circular buffer is the only stateful data structure in the phase. It needs to be thread-safe for one writer (monitoring loop) and N readers (SignalR broadcast in Phase 3) — a simple `lock` on a fixed-size array ring buffer is the right tool at this scale; `ReaderWriterLockSlim` is not worth the complexity for 100 slots at 3-second intervals.

**Primary recommendation:** Implement three services registered as singletons — `IFanControlService`, a safety-lifecycle `IHostedService`, and `MonitoringService : BackgroundService` — plus a `CircularBuffer<SystemReading>` registered as a singleton. Blazor components and the SignalR hub in Phase 3 inject `IFanControlService` and the buffer directly.

---

## Standard Stack

### Core
| Library | Version | Purpose | Why Standard |
|---------|---------|---------|--------------|
| `Microsoft.Extensions.Hosting` | Built into .NET 10 SDK web | `BackgroundService`, `IHostedService`, `IHostApplicationLifetime` | Part of ASP.NET Core framework; no install needed with `Microsoft.NET.Sdk.Web` |
| `Microsoft.Extensions.Logging` | Built into .NET 10 SDK web | `ILogger<T>` structured logging to stdout | Phase 1 already uses this; outputs to Docker stdout by default |
| `Microsoft.Extensions.Options` | Built into .NET 10 SDK web | `IOptions<HardwareOptions>` for sysfs path injection | Phase 1 already wired; just inject in new services |

### Supporting
| Library | Version | Purpose | When to Use |
|---------|---------|---------|-------------|
| `System.Threading.PeriodicTimer` | Built into .NET 6+ | Clean cooperative-cancel polling loop | Use inside `BackgroundService.ExecuteAsync` instead of `Task.Delay` loop |
| `System.Threading.ReaderWriterLockSlim` | Built into .NET | Multi-reader/single-writer lock | Only if profiling shows lock contention — overkill at 100 slots / 3s intervals |

### Alternatives Considered
| Instead of | Could Use | Tradeoff |
|------------|-----------|----------|
| Array-backed ring buffer with `lock` | `ConcurrentQueue<T>` trimmed to 100 entries | ConcurrentQueue doesn't enforce fixed capacity; requires extra dequeue logic; no random access for GetAll snapshot |
| `lock` on array buffer | `ReaderWriterLockSlim` | Better read throughput under high concurrency, but Phase 2/3 load is trivial; adds Dispose complexity |
| `/proc/stat` delta approach | `System.Diagnostics.Process.TotalProcessorTime` | Process-based approach measures this process only, not system CPU; `/proc/stat` gives system-wide usage which is what a NAS dashboard wants |

**Installation:** No new packages required. All dependencies are part of the .NET 10 web SDK framework.

---

## Architecture Patterns

### Recommended Project Structure
```
src/NasFanController/
├── Hardware/                    # Phase 1 — ISysfsReader, HardwareOptions, SysfsReader, HardwareStartupValidator
├── Services/
│   ├── IFanControlService.cs    # Interface: SetPwmAsync, GetCurrentPwmAsync
│   ├── FanControlService.cs     # Implementation: clamp, write, log, return actual
│   ├── MonitoringService.cs     # BackgroundService: PeriodicTimer loop, writes to CircularBuffer
│   └── SafetyLifecycleService.cs# IHostedService: ApplicationStarted/Stopping hooks
├── Data/
│   ├── SystemReading.cs         # Record: Timestamp, CpuTempCelsius, CpuUsagePercent, FanRpm, PwmValue
│   └── CircularBuffer.cs        # Fixed-capacity array ring buffer, thread-safe
└── Program.cs                   # Register new services
```

### Pattern 1: BackgroundService with PeriodicTimer (Monitoring Loop)
**What:** Long-running polling service using `PeriodicTimer` for clean cancellation support
**When to use:** Any service that needs to execute on a fixed interval until application shutdown

```csharp
// Source: https://learn.microsoft.com/en-us/aspnet/core/fundamentals/host/hosted-services?view=aspnetcore-10.0
public class MonitoringService : BackgroundService
{
    private readonly ISysfsReader _sysfs;
    private readonly IOptions<HardwareOptions> _options;
    private readonly CircularBuffer<SystemReading> _buffer;
    private readonly ILogger<MonitoringService> _logger;

    // Previous /proc/stat values for delta calculation
    private float _prevIdle;
    private float _prevTotal;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await SampleAndStoreAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown — stoppingToken was cancelled
        }
    }
}
```

**NOTE on .NET 10 change:** In .NET 10, `BackgroundService.ExecuteAsync` is started on a background thread automatically. The old `Task.Run` workaround is no longer needed and should not be used.

### Pattern 2: IHostApplicationLifetime Safety Hooks
**What:** Register callbacks on ApplicationStarted and ApplicationStopping to manage fan mode
**When to use:** Any operation that must run at host lifecycle transitions (not inside a polling loop)

```csharp
// Source: https://learn.microsoft.com/en-us/dotnet/api/microsoft.extensions.hosting.ihostapplicationlifetime
public class SafetyLifecycleService : IHostedService
{
    private readonly ISysfsReader _sysfs;
    private readonly IOptions<HardwareOptions> _options;
    private readonly ILogger<SafetyLifecycleService> _logger;
    private readonly IHostApplicationLifetime _lifetime;

    public Task StartAsync(CancellationToken cancellationToken)
    {
        _lifetime.ApplicationStarted.Register(async () =>
        {
            if (_options.Value.PwmEnablePath is null)
            {
                _logger.LogWarning("PwmEnablePath not configured — manual mode switching unavailable");
                return;
            }
            await _sysfs.WriteAsync(_options.Value.PwmEnablePath, "1");
            _logger.LogInformation("Fan control set to manual mode (pwm1_enable=1)");
        });

        _lifetime.ApplicationStopping.Register(async () =>
        {
            if (_options.Value.PwmEnablePath is null) return;
            await _sysfs.WriteAsync(_options.Value.PwmEnablePath, "2");
            _logger.LogInformation("Fan control restored to automatic mode (pwm1_enable=2)");
        });

        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
```

**WARNING:** `CancellationToken.Register` callbacks are synchronous by contract. Async lambdas registered this way become `async void` — unhandled exceptions will crash the process. Prefer wrapping with `.GetAwaiter().GetResult()` or restructuring as a `Task.Run(...).Wait()` for the shutdown callback, OR override `StopAsync` in an `IHostedService` instead of relying solely on `ApplicationStopping`. See pitfall section below.

### Pattern 3: Array-Backed Circular Buffer (Fixed Capacity, Thread-Safe)
**What:** Fixed-size ring buffer using a lock-guarded array with head/count tracking
**When to use:** Bounded rolling history with a single writer and multiple readers

```csharp
// Custom implementation — no built-in circular buffer in .NET BCL
// Source: https://github.com/dotnet/runtime/issues/15145 (confirmed: not in BCL as of .NET 10)
public sealed class CircularBuffer<T>
{
    private readonly T[] _buffer;
    private int _head;   // index of the next write position
    private int _count;  // number of valid entries
    private readonly object _lock = new();

    public CircularBuffer(int capacity)
    {
        _buffer = new T[capacity];
    }

    public void Add(T item)
    {
        lock (_lock)
        {
            _buffer[_head] = item;
            _head = (_head + 1) % _buffer.Length;
            if (_count < _buffer.Length) _count++;
        }
    }

    /// <summary>Returns a point-in-time snapshot of all valid entries, oldest first.</summary>
    public T[] GetAll()
    {
        lock (_lock)
        {
            if (_count == 0) return [];
            var result = new T[_count];
            // oldest entry is at (_head - _count + Length) % Length
            var start = (_head - _count + _buffer.Length) % _buffer.Length;
            for (int i = 0; i < _count; i++)
                result[i] = _buffer[(start + i) % _buffer.Length];
            return result;
        }
    }

    public int Count { get { lock (_lock) return _count; } }
}
```

### Pattern 4: FanControlService — Clamp, Write, Log, Return Actual
**What:** Service that owns all PWM writes, enforces floor/ceiling, and logs every change

```csharp
public class FanControlService : IFanControlService
{
    private const int PwmFloor = 30;
    private const int PwmCeiling = 255;

    private int _currentPwm = -1;  // -1 = unknown (pre-first-read)
    private readonly ISysfsReader _sysfs;
    private readonly IOptions<HardwareOptions> _options;
    private readonly ILogger<FanControlService> _logger;

    public async Task<int> SetPwmAsync(int requestedValue, CancellationToken ct = default)
    {
        // Read current value for logging
        var rawCurrent = await _sysfs.ReadAsync(_options.Value.PwmPath, ct);
        var oldPwm = int.TryParse(rawCurrent.Trim(), out var parsed) ? parsed : _currentPwm;

        // Clamp
        var clamped = Math.Clamp(requestedValue, PwmFloor, PwmCeiling);
        if (clamped != requestedValue)
            _logger.LogDebug("PWM {Requested} clamped to {Clamped}", requestedValue, clamped);

        await _sysfs.WriteAsync(_options.Value.PwmPath, clamped.ToString(), ct);
        _currentPwm = clamped;

        _logger.LogInformation("Fan speed changed: PWM {Old} -> {New}", oldPwm, clamped);
        return clamped;
    }
}
```

### Pattern 5: CPU Usage from /proc/stat
**What:** System-wide CPU usage percentage via delta calculation on /proc/stat
**When to use:** Linux-only system dashboard; produces system-wide CPU%, not process CPU%

```csharp
// Source: https://rosettacode.org/wiki/Linux_CPU_utilization (C# section)
// /proc/stat first line format: cpu  user nice system idle iowait irq softirq steal guest guest_nice
private async Task<double> ReadCpuUsageAsync(CancellationToken ct)
{
    var line = (await File.ReadAllTextAsync("/proc/stat", ct))
        .Split('\n')[0];  // first line: "cpu  ..."

    var parts = line.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                    .Skip(1)  // skip "cpu" label
                    .Select(double.Parse)
                    .ToArray();

    var idle = parts[3];  // 4th column (0-indexed: index 3)
    var total = parts.Sum();

    double cpuPercent;
    if (_prevTotal == 0)
    {
        // First reading — no delta yet
        cpuPercent = 0;
    }
    else
    {
        var deltaIdle = idle - _prevIdle;
        var deltaTotal = total - _prevTotal;
        cpuPercent = deltaTotal > 0 ? (1.0 - deltaIdle / deltaTotal) * 100.0 : 0;
    }

    _prevIdle = idle;
    _prevTotal = total;

    return Math.Round(Math.Max(0, cpuPercent), 1);
}
```

**Note:** Direct `File.ReadAllTextAsync("/proc/stat", ct)` is appropriate here — this is a Linux-only container, and `/proc/stat` is not a real file so `ISysfsReader` abstraction is not needed (no path configuration required, and it's always present on Linux).

### Pattern 6: SystemReading Record (Composite Data Point)

```csharp
// Data/SystemReading.cs
public sealed record SystemReading(
    DateTimeOffset Timestamp,
    double CpuTempCelsius,    // converted from millidegrees in service layer
    double CpuUsagePercent,   // 0.0-100.0
    int FanRpm,
    int PwmValue
);
```

### Anti-Patterns to Avoid
- **`async void` in lifecycle callbacks:** `CancellationToken.Register(async () => ...)` creates an `async void` lambda — exceptions escape to the thread pool and crash the process. Use `.GetAwaiter().GetResult()` or override `StopAsync` for async cleanup.
- **Polling with `Task.Delay` loop:** `while (!ct.IsCancellationRequested) { ...; await Task.Delay(3000, ct); }` — works but `PeriodicTimer` is cleaner and doesn't drift over time.
- **`ConcurrentQueue` for the circular buffer:** Does not enforce capacity; requires `.TryDequeue()` trim logic on every write; no `GetAll()` snapshot in correct order.
- **Reading `/proc/stat` through ISysfsReader:** The `/proc` virtual filesystem is always present on Linux and needs no configuration — adding a path env var for it is unnecessary coupling.
- **BackgroundService writing directly to Blazor state:** Use the shared `CircularBuffer<SystemReading>` singleton as the intermediary. Phase 3 reads from the buffer; Phase 2 writes to it. No direct coupling between monitoring service and Blazor components.

---

## Don't Hand-Roll

| Problem | Don't Build | Use Instead | Why |
|---------|-------------|-------------|-----|
| Background polling loop | Custom `System.Threading.Timer` + double-check logic | `PeriodicTimer` inside `BackgroundService.ExecuteAsync` | PeriodicTimer handles cancellation cleanly, doesn't overlap executions, available since .NET 6 |
| Application lifecycle hooks | Manual signal handlers (SIGTERM via PosixSignalRegistration) | `IHostApplicationLifetime.ApplicationStopping` | The generic host already handles SIGTERM, SIGINT, Ctrl+C — hooks fire automatically on `docker stop` |
| Structured logging | `Console.WriteLine` with string formatting | `ILogger<T>` (already in Phase 1) | Timestamps, log levels, structured properties; outputs to Docker stdout by default |
| DI lifetime management | Manual `new` or static instances for services | `AddSingleton` / `AddHostedService` via DI | Ensures single instance of CircularBuffer and FanControlService across the app |

**Key insight:** .NET's generic host (`Microsoft.Extensions.Hosting`) handles SIGTERM → ApplicationStopping → StopAsync automatically. Docker's `docker stop` sends SIGTERM, which triggers graceful shutdown including the ApplicationStopping callbacks.

---

## Common Pitfalls

### Pitfall 1: async void in CancellationToken.Register
**What goes wrong:** `_lifetime.ApplicationStopping.Register(async () => { await ... })` compiles silently but creates an `async void` lambda. Any exception thrown inside is unobserved and crashes the process without cleanup.
**Why it happens:** `CancellationToken.Register` accepts `Action`, not `Func<Task>`. The compiler silently wraps async lambdas as `async void`.
**How to avoid:** For the shutdown callback, use `.GetAwaiter().GetResult()` synchronously (sysfs writes are fast — this is fine), OR override `StopAsync` in the service to perform async cleanup when the host calls it.
**Warning signs:** No exception logged on shutdown, but fan mode doesn't restore.

### Pitfall 2: ApplicationStarted vs StartAsync Timing
**What goes wrong:** Attempting to write to sysfs in `StartAsync` may execute before the host has finished starting. More importantly, `HardwareStartupValidator` is also an `IHostedService` — hosted services run sequentially in registration order, so `SafetyLifecycleService.StartAsync` runs *after* `HardwareStartupValidator.StartAsync` if registered in order.
**Why it happens:** `IHostedService.StartAsync` runs during host startup, before the app is fully running. `IHostApplicationLifetime.ApplicationStarted` fires after all hosted services have started.
**How to avoid:** Register the safety lifecycle callback on `ApplicationStarted` (fires after all `StartAsync` calls complete), not inside `StartAsync` itself. This guarantees the validator has already confirmed sysfs is writable.
**Warning signs:** Fan mode set to manual before validator confirms write access, causing confusing failure ordering.

### Pitfall 3: StopAsync Not Called on Crash
**What goes wrong:** If the process is killed with SIGKILL (not SIGTERM) — e.g., Docker's `kill -9` or OOM killer — `StopAsync` and `ApplicationStopping` callbacks are never invoked. Fan remains in manual mode.
**Why it happens:** This is expected OS behavior; graceful shutdown hooks require the process to receive the signal and handle it.
**How to avoid:** This is a known limitation documented in the REQUIREMENTS (SAFE-02 says "on container shutdown (SIGTERM)"). The decision is: use standard `docker stop` which sends SIGTERM. Document this limitation; the automatic hwmon fallback (pwm1_enable=2) is a best-effort safety mechanism, not a hard guarantee against power loss or crash.
**Warning signs:** Fan stuck in manual mode after unexpected container crash.

### Pitfall 4: /proc/stat First-Reading Produces Garbage
**What goes wrong:** The delta calculation on the first cycle has `prevTotal == 0` and `prevIdle == 0`, so the formula produces 100% or 0% CPU depending on values.
**Why it happens:** No previous snapshot exists on the first sample.
**How to avoid:** Return `0.0` on the first cycle (before `prevTotal` is set), or take a "priming" read during `StartAsync` and discard it. The circular buffer gets `CpuUsagePercent = 0` for the first entry, which is acceptable.
**Warning signs:** First data point shows 100% CPU in the dashboard chart.

### Pitfall 5: Millidegree Temperature Parsing
**What goes wrong:** Sysfs reports temperature in millidegrees Celsius (e.g., `45000` = 45.0°C). Forgetting to divide by 1000 shows the dashboard reading `45000°C`.
**Why it happens:** hwmon spec stores thermal values in millidegrees for integer precision without floating point files.
**How to avoid:** Convert in the monitoring service when building `SystemReading`: `cpuTempCelsius = rawMillidegrees / 1000.0`. This is a locked decision in CONTEXT.md.
**Warning signs:** Color-coded temperature thresholds never trigger (everything looks green) because 45000 > 70.

### Pitfall 6: Thread-Safety Assumption on CircularBuffer
**What goes wrong:** Reading `_count` or `_head` outside the lock while the monitoring loop writes will produce torn reads on 32-bit values, or observe partially-updated state.
**Why it happens:** Two threads (monitoring writer, SignalR broadcaster) accessing the buffer concurrently without synchronization.
**How to avoid:** All public methods of `CircularBuffer<T>` lock on `_lock`. The `GetAll()` snapshot creates a copy under the lock — callers never hold a reference to the internal array.
**Warning signs:** Index-out-of-range exceptions or missing/duplicate chart data points.

---

## Code Examples

Verified patterns from official sources:

### IHostedService Registration Order in Program.cs
```csharp
// Source: https://learn.microsoft.com/en-us/aspnet/core/fundamentals/host/hosted-services?view=aspnetcore-10.0
// Phase 1 services (already registered)
builder.Services.AddSingleton<ISysfsReader, SysfsReader>();
builder.Services.AddHostedService<HardwareStartupValidator>();

// Phase 2 additions
builder.Services.AddSingleton<CircularBuffer<SystemReading>>(
    _ => new CircularBuffer<SystemReading>(capacity: 100));
builder.Services.AddSingleton<IFanControlService, FanControlService>();
builder.Services.AddHostedService<SafetyLifecycleService>();    // hooks ApplicationStarted/Stopping
builder.Services.AddHostedService<MonitoringService>();          // polling loop
```

### PeriodicTimer Monitoring Loop (Complete Pattern)
```csharp
// Source: https://learn.microsoft.com/en-us/aspnet/core/fundamentals/host/hosted-services?view=aspnetcore-10.0
protected override async Task ExecuteAsync(CancellationToken stoppingToken)
{
    _logger.LogInformation("Monitoring service started");
    using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
    try
    {
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            await SampleAsync(stoppingToken);
        }
    }
    catch (OperationCanceledException)
    {
        _logger.LogInformation("Monitoring service stopping");
    }
}
```

### Shutdown Callback — Safe Synchronous Write
```csharp
// Source: https://learn.microsoft.com/en-us/dotnet/api/microsoft.extensions.hosting.ihostapplicationlifetime
// Safe pattern: .GetAwaiter().GetResult() because sysfs writes complete in microseconds
_lifetime.ApplicationStopping.Register(() =>
{
    if (_options.Value.PwmEnablePath is null) return;
    try
    {
        _sysfs.WriteAsync(_options.Value.PwmEnablePath, "2")
              .GetAwaiter().GetResult();
        _logger.LogInformation("Fan control restored to automatic mode (pwm1_enable=2)");
    }
    catch (Exception ex)
    {
        _logger.LogError(ex, "Failed to restore automatic fan mode on shutdown");
    }
});
```

---

## State of the Art

| Old Approach | Current Approach | When Changed | Impact |
|--------------|------------------|--------------|--------|
| `Task.Delay` polling loop in `BackgroundService` | `PeriodicTimer` with `WaitForNextTickAsync` | .NET 6 (2021) | Cleaner cancellation, no timer drift |
| `System.Threading.Timer` callbacks | `BackgroundService.ExecuteAsync` + `PeriodicTimer` | .NET Core 2.1+ / .NET 6+ | Template Method pattern, lifecycle managed by host |
| `BackgroundService.ExecuteAsync` blocking startup | Automatic background thread in .NET 10 | .NET 10 (2025) | No more `Task.Run` workaround needed; ExecuteAsync starts on background thread |
| Manual SIGTERM handler via P/Invoke | `IHostApplicationLifetime.ApplicationStopping` | .NET Core 3.0+ (2019) | Framework handles SIGTERM, Ctrl+C, SIGINT automatically |

**Deprecated/outdated:**
- `Task.Run(() => ExecuteAsync(...))` workaround: was needed pre-.NET 10 to avoid blocking startup; .NET 10 handles this automatically — do not add this wrapper.
- `System.Threading.Timer` for polling: still works but creates synchronization complexity; `PeriodicTimer` is the idiomatic replacement since .NET 6.

---

## Open Questions

1. **ApplicationStopping callback timing under Docker stop**
   - What we know: `docker stop` sends SIGTERM, .NET generic host handles SIGTERM → triggers ApplicationStopping callbacks → default 30-second shutdown timeout
   - What's unclear: Whether TrueNAS SCALE's Docker (or Kubernetes) sends SIGTERM before force-killing with a timeout shorter than 30 seconds
   - Recommendation: Use `STOPSIGNAL SIGTERM` in the Dockerfile (Phase 4) and ensure the restore write completes in < 1 second (sysfs writes are near-instant). Log a warning if the timeout is relevant. No change needed to Phase 2 implementation.

2. **CPU usage on first monitoring cycle**
   - What we know: First call to `ReadCpuUsageAsync` has no previous snapshot; delta formula is undefined
   - What's unclear: Whether a 0.0 first reading will cause visible chart artifact
   - Recommendation: Return 0.0 on first cycle. Acceptable — chart starts at 0 and normalizes within 3 seconds.

---

## Validation Architecture

### Test Framework
| Property | Value |
|----------|-------|
| Framework | xUnit v2 (targeting net10.0) |
| Config file | none — see Wave 0 |
| Quick run command | `dotnet test tests/NasFanController.Tests/ --no-build -x` |
| Full suite command | `dotnet test tests/NasFanController.Tests/` |

### Phase Requirements → Test Map
| Req ID | Behavior | Test Type | Automated Command | File Exists? |
|--------|----------|-----------|-------------------|-------------|
| SAFE-01 | SafetyLifecycleService writes "1" to PwmEnablePath on ApplicationStarted | unit | `dotnet test --filter "SafetyLifecycle"` | Wave 0 |
| SAFE-01 | When PwmEnablePath is null, logs warning and does not write | unit | `dotnet test --filter "SafetyLifecycle"` | Wave 0 |
| SAFE-02 | SafetyLifecycleService writes "2" to PwmEnablePath on ApplicationStopping | unit | `dotnet test --filter "SafetyLifecycle"` | Wave 0 |
| SAFE-04 | FanControlService logs "Fan speed changed: PWM X -> Y" at Information level | unit | `dotnet test --filter "FanControl"` | Wave 0 |
| FAN-01 | SetPwmAsync writes the requested value to sysfs and returns it | unit | `dotnet test --filter "FanControl"` | Wave 0 |
| FAN-02 | SetPwmAsync with value 10 writes 30 and returns 30 | unit | `dotnet test --filter "FanControl"` | Wave 0 |
| FAN-04 | SetPwmAsync with value 300 writes 255 and returns 255 | unit | `dotnet test --filter "FanControl"` | Wave 0 |
| DATA-01 | CircularBuffer<T> Add() discards oldest when full at capacity 100 | unit | `dotnet test --filter "CircularBuffer"` | Wave 0 |
| DATA-01 | CircularBuffer<T> GetAll() returns entries oldest-first | unit | `dotnet test --filter "CircularBuffer"` | Wave 0 |
| DATA-02 | MonitoringService writes a SystemReading to the buffer on each poll cycle | unit | `dotnet test --filter "MonitoringService"` | Wave 0 |

### Sampling Rate
- **Per task commit:** `dotnet test tests/NasFanController.Tests/ --filter "Category=unit"` (fast; all unit tests)
- **Per wave merge:** `dotnet test tests/NasFanController.Tests/`
- **Phase gate:** Full suite green before `/gsd:verify-work`

### Wave 0 Gaps
- [ ] `tests/NasFanController.Tests/NasFanController.Tests.csproj` — xUnit test project (net10.0), references main project
- [ ] `tests/NasFanController.Tests/Services/FanControlServiceTests.cs` — covers FAN-01, FAN-02, FAN-04, SAFE-04
- [ ] `tests/NasFanController.Tests/Services/SafetyLifecycleServiceTests.cs` — covers SAFE-01, SAFE-02
- [ ] `tests/NasFanController.Tests/Data/CircularBufferTests.cs` — covers DATA-01
- [ ] `tests/NasFanController.Tests/Services/MonitoringServiceTests.cs` — covers DATA-02 (mock ISysfsReader, verify buffer write)
- [ ] Framework install: `dotnet new xunit -o tests/NasFanController.Tests --framework net10.0 && dotnet add tests/NasFanController.Tests reference src/NasFanController`

---

## Sources

### Primary (HIGH confidence)
- [Microsoft Learn — Background tasks with hosted services in ASP.NET Core (aspnetcore-10.0)](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/host/hosted-services?view=aspnetcore-10.0) — BackgroundService, PeriodicTimer, IHostedService patterns; verified against .NET 10 docs (updated 2025-08-28)
- [Microsoft Learn — IHostApplicationLifetime](https://learn.microsoft.com/en-us/dotnet/api/microsoft.extensions.hosting.ihostapplicationlifetime) — ApplicationStarted, ApplicationStopping token registration
- [Rosetta Code — Linux CPU utilization (C#)](https://rosettacode.org/wiki/Linux_CPU_utilization) — /proc/stat delta algorithm and C# implementation

### Secondary (MEDIUM confidence)
- [dotnet/runtime issue #15145](https://github.com/dotnet/runtime/issues/15145) — Confirmed: no built-in circular buffer in .NET BCL as of .NET 10 (custom implementation required)
- [.NET 10 BackgroundService background thread change](https://github.com/dotnet/extensions/issues/1245) — Confirmed: .NET 10 starts ExecuteAsync on background thread; Task.Run workaround no longer needed

### Tertiary (LOW confidence)
- None

---

## Metadata

**Confidence breakdown:**
- Standard stack: HIGH — all dependencies are BCL/framework, no third-party packages needed
- Architecture: HIGH — BackgroundService + PeriodicTimer + IHostApplicationLifetime are official, stable APIs verified against .NET 10 docs
- Pitfalls: HIGH — async void in Register callbacks is a documented .NET gotcha; millidegree conversion is hwmon spec behavior; /proc/stat first-reading is a known algorithm edge case
- CPU usage implementation: MEDIUM — /proc/stat is the correct Linux approach, verified via Rosetta Code and multiple sources; edge cases (iowait attribution, virtualized environments) are low risk for a single-host homelab container

**Research date:** 2026-03-04
**Valid until:** 2026-09-04 (stable .NET APIs — 6 months; /proc/stat format has been stable for decades)
