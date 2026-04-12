# Architecture Research

**Domain:** .NET 10 Blazor Server fan controller — SSH resilience and test coverage (v1.1)
**Researched:** 2026-04-12
**Confidence:** HIGH (all analysis is from direct code inspection of the existing codebase)

---

## Standard Architecture

### System Overview (Current — v1.0 Shipped)

```
┌─────────────────────────────────────────────────────────────┐
│                    Blazor Server (Kestrel :8080)            │
│                                                             │
│  ┌──────────────┐   ┌─────────────────────────────────┐    │
│  │ Index.razor  │   │     IHostedServices              │    │
│  │              │   │  ┌────────────────────────────┐  │    │
│  │ subscribes   │   │  │ HardwareStartupValidator   │  │    │
│  │ OnReading    │   │  │  (StartAsync once — fails  │  │    │
│  │ reads        │   │  │   permanently on SSH error)│  │    │
│  │ ISshConnection│   │  └────────────────────────────┘  │    │
│  │ Manager      │   │  ┌────────────────────────────┐  │    │
│  │ .IsConnected │   │  │ SafetyLifecycleService     │  │    │
│  └──────┬───────┘   │  │  (fan mode on start/stop)  │  │    │
│         │           │  └────────────────────────────┘  │    │
│         │           │  ┌────────────────────────────┐  │    │
│  ┌──────▼───────┐   │  │ MonitoringService          │  │    │
│  │DashboardNoti-│◄──│──│  (3s PeriodicTimer loop)   │  │    │
│  │ficationService│  │  └────────────────────────────┘  │    │
│  │ (Action event)│  └─────────────────────────────────┘    │
│  └──────────────┘                                           │
│                                                             │
│  ┌──────────────────────────────────────────────────────┐  │
│  │ Singletons                                           │  │
│  │  SshConnectionManager  (ISshConnectionManager)       │  │
│  │  SshSysfsReader        (ISysfsReader)                │  │
│  │  FanControlService     (IFanControlService)          │  │
│  │  CircularBuffer<SystemReading>                       │  │
│  │  StartupStatus                                       │  │
│  └──────────────────────┬───────────────────────────────┘  │
└─────────────────────────│───────────────────────────────────┘
                          │  SSH (SSH.NET, persistent)
┌─────────────────────────▼───────────────────────────────────┐
│               TrueNAS SCALE (remote host)                   │
│  /sys/class/hwmon/hwmonX/temp1_input                        │
│  /sys/class/hwmon/hwmonX/fan1_input                         │
│  /sys/class/hwmon/hwmonX/pwm1  (+pwm1_enable optional)      │
│  /proc/stat                                                  │
└─────────────────────────────────────────────────────────────┘
```

### Component Responsibilities (Current)

| Component | Responsibility | Singleton? |
|-----------|----------------|------------|
| `SshConnectionManager` | Persistent SSH connection, SemaphoreSlim command serialization, exponential backoff on `ErrorOccurred` mid-run | Yes |
| `HardwareStartupValidator` | One-shot startup check: SSH connect → sysfs probe. Sets `StartupStatus` on failure, returns permanently | IHostedService |
| `MonitoringService` | 3s PeriodicTimer poll, writes `SystemReading` to `CircularBuffer`, fires `DashboardNotificationService` | BackgroundService |
| `SafetyLifecycleService` | Hooks `ApplicationStarted`/`Stopping` to write manual/auto mode to pwm1_enable | IHostedService |
| `FanControlService` | PWM clamping [30,255], get/set PWM and enable via `ISysfsReader` | Yes |
| `DashboardNotificationService` | `Action<SystemReading>` event bridge from `MonitoringService` to Blazor | Yes |
| `StartupStatus` | Permanent error record set by `HardwareStartupValidator`, read by `Index.razor` | Yes |
| `Index.razor` | Subscribes `OnReading`, manages slider + debounce, reads `SshManager.IsConnected` on each reading | Scoped (per-circuit) |

---

## v1.1 Architecture Changes: SSH Retry Integration

### The Core Problem

`HardwareStartupValidator.StartAsync` calls `ConnectAsync` once. If SSH fails at startup it sets `StartupStatus` and returns — permanently. `SshConnectionManager.ReconnectWithBackoffAsync` handles mid-run disconnects (via `ErrorOccurred` event) but this path is not reachable during startup because the connection never succeeded. The validator gives up, `MonitoringService` keeps running but all reads throw `InvalidOperationException("SSH disconnected")` — silently swallowed per-sample. The dashboard shows stale data with no clear status.

**v1.1 goal:** retry startup SSH failures on a 60-120s cycle until connected, then resume monitoring and fan control automatically.

---

### Where Retry State Lives

**Verdict: retry state belongs in `SshConnectionManager`, exposed via `ISshConnectionManager`.**

Rationale:
- `SshConnectionManager` already owns `_isConnected` (volatile bool), `ReconnectWithBackoffAsync`, and the `ErrorOccurred` handler. All retry logic is already in one place.
- The retry cycle for startup failure is structurally identical to mid-run reconnect — same backoff, same outcome (transition `IsConnected` to true). Unifying avoids two divergent reconnect paths.
- `HardwareStartupValidator` should not own a retry loop — it is an `IHostedService` with `StartAsync`/`StopAsync`. A long-running retry loop in `StartAsync` would block host startup sequencing or require fire-and-forget task management inside a hosted service, which is fragile.

**What changes in `ISshConnectionManager`:**

Add one event to the interface:

```csharp
/// <summary>
/// Raised when the connection state changes (connected → disconnected or vice versa).
/// Allows consumers (dashboard, monitoring gating) to react without polling.
/// </summary>
event EventHandler<bool>? ConnectionStateChanged;
```

`SshConnectionManager` fires this in two places: when `ConnectAsync` completes and sets `_isConnected = true`, and when `OnErrorOccurred` sets `_isConnected = false`. This keeps state ownership inside `SshConnectionManager` and lets `Index.razor` and `MonitoringService` subscribe rather than poll.

**`StartupStatus` remains the startup error display mechanism.** It does not need to become a live connection tracker. Its job is one-shot: "startup validation failed with this message." Once `SshConnectionManager` reconnects, the monitoring resumes without needing to clear `StartupStatus` — the dashboard can suppress the error banner based on `IsConnected` instead.

---

### Modified Components

#### `SshConnectionManager` — add `ConnectionStateChanged` event and unify retry

The current `ReconnectWithBackoffAsync` is already correct for mid-run reconnects. Extend it to cover startup failure:

- `HardwareStartupValidator.StartAsync` catches SSH exceptions, sets `StartupStatus`, then calls a new method on the connection manager: `ScheduleRetryAsync()` (or simply lets the validator return and the manager fire a retry loop on its own).
- The cleanest approach: if `ConnectAsync` throws, `SshConnectionManager` does NOT auto-retry (that is the validator's job at startup). The validator catches, sets status, then calls `_ssh.BeginRetryLoopAsync(ct)` — a new method that runs the same backoff loop, fires `ConnectionStateChanged` on success, and is cancellable when the host shuts down.

This gives `HardwareStartupValidator` control over when retry begins (after it has set the error state for the user) while keeping the loop implementation inside `SshConnectionManager`.

**Interface additions (minimal):**

```csharp
public interface ISshConnectionManager : IDisposable
{
    bool IsConnected { get; }
    event EventHandler<bool>? ConnectionStateChanged;   // NEW
    Task ConnectAsync(CancellationToken ct = default);
    Task BeginRetryLoopAsync(CancellationToken ct = default);  // NEW — starts background retry
    Task<string> RunCommandAsync(string command, CancellationToken ct = default);
}
```

`BeginRetryLoopAsync` returns immediately (fires `_ = ReconnectWithBackoffAsync(ct)` internally) and is idempotent (no-op if already connected or already retrying). It accepts the host `CancellationToken` so the loop stops cleanly on shutdown.

#### `HardwareStartupValidator` — delegate retry, don't own loop

Current behavior: catch SSH exception → `SetError` → `return`.
New behavior: catch SSH exception → `SetError` → `await _ssh.BeginRetryLoopAsync(cancellationToken)` → `return`.

No structural change to the class. One line added per catch block.

#### `MonitoringService` — add SSH-aware pause guard

Currently `SampleAsync` catches all exceptions and logs a warning. With retry in place, it should pause cleanly during disconnection rather than flooding logs. Two approaches:

**Approach A (preferred):** Check `_ssh.IsConnected` at the top of `SampleAsync`. If false, skip sample silently or log at Debug. This requires injecting `ISshConnectionManager` into `MonitoringService` — currently it only depends on `ISysfsReader`.

**Approach B:** Subscribe `MonitoringService` to `ConnectionStateChanged` and set a `_paused` flag. Resume happens automatically on reconnect event.

Approach A is simpler: one bool check per 3s tick. Approach B is more responsive but adds event subscription management to a BackgroundService.

Recommendation: **Approach A** for v1.1. If monitoring needs to actively restart on reconnect (e.g., reset CPU delta state), add event subscription later.

**Constructor change:**

```csharp
public MonitoringService(
    ISysfsReader sysfs,
    ISshConnectionManager ssh,       // NEW
    IOptions<HardwareOptions> options,
    CircularBuffer<SystemReading> buffer,
    DashboardNotificationService notification,
    ILogger<MonitoringService> logger)
```

`ISshConnectionManager` is already a singleton — no registration change needed in `Program.cs`.

#### `SafetyLifecycleService` — no change needed

The fan mode writes go through `ISysfsReader` which routes through `SshSysfsReader` which calls `_ssh.RunCommandAsync`. If SSH is disconnected, the write throws and `SafetyLifecycleService` logs the error. This is already the correct behavior. On reconnect, `SafetyLifecycleService` does not re-run (it only hooks `ApplicationStarted`). Fan mode restoration on reconnect is a separate feature decision — not in v1.1 scope.

---

### Dashboard Connection Status — How UI Reflects State

#### Current mechanism

`Index.razor` sets `_isConnected = SshManager.IsConnected` inside `OnReadingReceived` (called every 3s). The `DimClass` CSS class dims the stats grid when disconnected. Buttons are disabled via `disabled="@(!_isConnected)"`.

This works but has a lag: the UI only updates when a new reading arrives. During SSH outage, `MonitoringService` pauses (with the Approach A guard), so no new readings arrive, so `OnReadingReceived` is never called, so `_isConnected` never updates.

#### v1.1 change: subscribe `Index.razor` to `ConnectionStateChanged`

```csharp
protected override async Task OnInitializedAsync()
{
    // existing subscriptions...
    SshManager.ConnectionStateChanged += OnConnectionStateChanged;
}

private async void OnConnectionStateChanged(object? sender, bool isConnected)
{
    _isConnected = isConnected;
    await InvokeAsync(StateHasChanged);
}

public void Dispose()
{
    Notifications.OnReading -= OnReadingReceived;
    SshManager.ConnectionStateChanged -= OnConnectionStateChanged;  // NEW
    // existing dispose...
}
```

This makes the UI react immediately when the connection drops or recovers, independent of the monitoring cycle.

#### New UI element: reconnection status indicator

Add a visible banner distinct from the `StartupStatus` error banner. The connection status indicator shows during runtime disconnects:

```
┌─────────────────────────────────────────────────┐
│  SSH reconnecting… (attempt 3, next in 16s)     │
└─────────────────────────────────────────────────┘
```

This requires `SshConnectionManager` to expose retry state for display. Options:

- **Option A:** Expose `RetryAttempt` (int) and `NextRetryIn` (TimeSpan) properties on `ISshConnectionManager`. Fire `ConnectionStateChanged` with extra context. Simple but couples display concerns to the manager.
- **Option B:** Add a new `ConnectionStatus` singleton (like `StartupStatus`) that `SshConnectionManager` writes to during retry. `Index.razor` reads it.
- **Option C (recommended):** Fire `ConnectionStateChanged` only with the bool `isConnected` value. For the "reconnecting" banner, `Index.razor` checks `!_isConnected && !Startup.HasError` to show a generic "Reconnecting…" message. No attempt count needed for homelab UX.

Option C keeps the interface minimal and avoids threading complexity around retry counters. The reconnecting banner is a simple: `@if (!_isConnected && !Startup.HasError) { <div class="reconnecting-banner">SSH reconnecting…</div> }`. The startup error banner (`Startup.HasError`) takes precedence and shows the detailed error message.

---

## Recommended Project Structure (No Change to Folders)

The existing structure handles v1.1 without new folders. All changes are within existing files or add new test files to existing test folders.

```
src/NasFanController/
├── Infrastructure/
│   ├── ISshConnectionManager.cs      MODIFIED — add ConnectionStateChanged, BeginRetryLoopAsync
│   ├── ISshClientAdapter.cs          unchanged
│   ├── SshConnectionManager.cs       MODIFIED — fire ConnectionStateChanged, add BeginRetryLoopAsync
│   └── RenciSshClientAdapter.cs      unchanged
├── Hardware/
│   └── HardwareStartupValidator.cs   MODIFIED — call BeginRetryLoopAsync on SSH failure
├── Services/
│   └── MonitoringService.cs          MODIFIED — inject ISshConnectionManager, add pause guard
│       (constructor adds ISshConnectionManager parameter)
├── Pages/
│   └── Index.razor                   MODIFIED — subscribe ConnectionStateChanged, add reconnecting banner
└── (all other files)                 unchanged

tests/NasFanController.Tests/
├── Infrastructure/
│   └── SshConnectionManagerTests.cs  MODIFIED — add ConnectionStateChanged and BeginRetryLoopAsync tests
├── Hardware/
│   └── HardwareStartupValidatorSshTests.cs  MODIFIED — add retry delegation tests
├── Services/
│   └── MonitoringServiceTests.cs     MODIFIED — add SSH-paused tests
├── Components/
│   └── ConnectionStatusTests.cs      NEW — reconnecting banner rendering tests
└── (existing test files)             unchanged
```

---

## Architectural Patterns

### Pattern 1: Event-Driven Connection State (do not poll)

**What:** `SshConnectionManager` fires `ConnectionStateChanged` on every transition. Consumers (`Index.razor`, `MonitoringService`) subscribe and react. No component polls `IsConnected` on a timer.

**When to use:** Any time multiple consumers need to react to a shared state change. Polling creates lag and coupling to the polling interval.

**Trade-offs:** Events across thread boundaries require `InvokeAsync(StateHasChanged)` in Blazor components — already the established pattern in this codebase (see `OnReadingReceived`). The event must be unsubscribed in `Dispose` to avoid memory leaks.

**Pattern already established:** `DashboardNotificationService.OnReading` demonstrates exactly this pattern. `ConnectionStateChanged` follows the same structure.

### Pattern 2: Retry Loop Owned by Infrastructure Layer

**What:** The retry loop lives in `SshConnectionManager`, not in callers. `HardwareStartupValidator` delegates retry with one call (`BeginRetryLoopAsync`) and returns. The manager owns the loop, the state, and the fire-and-forget task.

**When to use:** When the retry behavior is identical regardless of why the disconnect happened (startup failure vs. mid-run error). Unifying avoids two divergent code paths that can drift.

**Trade-offs:** `BeginRetryLoopAsync` must be idempotent — calling it twice must not start two competing loops. Use a `_isRetrying` volatile bool guard inside `SshConnectionManager`.

**Example (pseudocode):**
```csharp
private volatile bool _isRetrying;

public Task BeginRetryLoopAsync(CancellationToken ct = default)
{
    if (_isRetrying || _isConnected) return Task.CompletedTask;
    _isRetrying = true;
    _ = ReconnectWithBackoffAsync(ct);  // existing method, extended to accept CT
    return Task.CompletedTask;
}
```

### Pattern 3: Testable Subclass Override (already established)

**What:** `MonitoringService.ReadCpuUsageAsync` is `protected virtual` so tests can subclass and override it without `/proc/stat`. Apply the same pattern to any new method that requires real SSH.

**When to use:** When a method is a narrow I/O seam and the surrounding logic (parsing, error handling) is the thing being tested.

**Trade-offs:** Subclassing for testing is a lighter-weight alternative to full mocking. The codebase uses both: NSubstitute mocks for interfaces (`ISysfsReader`, `ISshConnectionManager`), subclass overrides for protected methods on concrete classes. Keep them consistent — don't add new protected virtual methods where an interface mock would serve equally well.

### Pattern 4: FakeSshClientAdapter for Connection Manager Tests

**What:** `FakeSshClientAdapter` implements `ISshClientAdapter` and exposes `SimulateError(Exception)` to trigger `ErrorOccurred` in tests. This is the established seam for testing `SshConnectionManager` state machine without real SSH.

**When to use:** All `SshConnectionManager` tests use this. Any new behavior (e.g., `BeginRetryLoopAsync`, `ConnectionStateChanged`) should be tested via `FakeSshClientAdapter.SimulateError` or `FakeSshClientAdapter.Connect`.

**Extension for v1.1:** Add helpers to `FakeSshClientAdapter`:
```csharp
// Track how many reconnect attempts were initiated
public int ConnectCallCount { get; private set; }

// Allow Connect() to fail N times then succeed
public void FailNextConnects(int times, Exception ex) { ... }
```

---

## Data Flow

### Connection State Flow (New for v1.1)

```
SSH drops mid-run (or fails at startup)
    │
    ▼
SshConnectionManager.OnErrorOccurred (or ConnectAsync catch in HardwareStartupValidator)
    │
    ├─► _isConnected = false
    ├─► ConnectionStateChanged.Invoke(false)   ← NEW
    │       │
    │       ├─► Index.razor.OnConnectionStateChanged → _isConnected=false → StateHasChanged
    │       │     └─► dimmed stats, reconnecting banner appears
    │       │
    │       └─► MonitoringService._paused = true  (if subscribed — Approach B)
    │             or: next SampleAsync() checks IsConnected directly (Approach A)
    │
    └─► BeginRetryLoopAsync (background)
            │
            ▼  (backoff loop: 2s → 4s → 8s → 16s → 30s → 30s → …)
        ConnectAsync() attempt
            │
            ├── FAIL → wait, retry
            └── SUCCESS
                    │
                    ├─► _isConnected = true
                    ├─► ConnectionStateChanged.Invoke(true)   ← NEW
                    │       │
                    │       └─► Index.razor → _isConnected=true → StateHasChanged
                    │             └─► reconnecting banner removed, stats active
                    │
                    └─► MonitoringService resumes sampling (no restart needed —
                          next tick reads IsConnected=true, proceeds normally)
```

### Monitoring Pause Flow (v1.1 Approach A)

```
PeriodicTimer fires (3s)
    │
    ▼
MonitoringService.SampleAsync()
    │
    ├─ IsConnected == false?
    │   └─► _logger.LogDebug("SSH disconnected — skipping sample")
    │       return   ← no throw, no stale data written to buffer
    │
    └─ IsConnected == true
        └─► (existing read-parse-buffer-notify flow — unchanged)
```

### Test Data Flow for SSH-Dependent Services

```
Test
    │
    ▼
FakeSshClientAdapter
    │ .Connect()            → sets IsConnected=true, KeepAliveSetBeforeConnect flag
    │ .SimulateError(ex)    → fires ErrorOccurred, sets IsConnected=false
    │ .FailNextConnects(n)  → next N Connect() calls throw, then succeed
    │ .ConnectCallCount     → observable retry attempts
    │
    ▼
SshConnectionManager (real implementation under test)
    │ .IsConnected
    │ .ConnectionStateChanged event
    │ .BeginRetryLoopAsync()
    │
    ▼
NSubstitute mocks for ISshConnectionManager
    │ (used in HardwareStartupValidator, MonitoringService tests)
    │ substitute.ConnectionStateChanged += ...  supported natively by NSubstitute
    │
    ▼
bUnit for Blazor component tests (WarningBannerTests, ConnectionStatusTests)
    │ RegisterServices() wires mocks into DI
    │ InvokeAsync triggers lifecycle
    │ WaitForState polls rendered markup
```

---

## Build Order (Dependency Graph for v1.1)

Dependencies flow downward. Build in this order to avoid testing unfinished seams:

```
1. ISshConnectionManager interface additions
   (ConnectionStateChanged event, BeginRetryLoopAsync signature)
   ↓
2. SshConnectionManager implementation
   (fire ConnectionStateChanged, implement BeginRetryLoopAsync, idempotent guard)
   ↓
3. FakeSshClientAdapter extensions
   (ConnectCallCount, FailNextConnects — needed before tests can cover retry)
   ↓
4. SshConnectionManagerTests — NEW tests
   (ConnectionStateChanged fires on connect/error, BeginRetryLoopAsync retries until success)
   ↓
5. HardwareStartupValidator modification
   (call BeginRetryLoopAsync on SSH failure)
   ↓
6. HardwareStartupValidatorSshTests — NEW tests
   (verifies retry is delegated, verifies StartupStatus still set on first failure)
   ↓
7. MonitoringService modification
   (inject ISshConnectionManager, add pause guard in SampleAsync)
   ↓
8. MonitoringServiceTests — NEW tests
   (SampleAsync skips when IsConnected=false, resumes when true)
   ↓
9. Index.razor modification
   (subscribe ConnectionStateChanged, add reconnecting banner)
   ↓
10. ConnectionStatusTests (bUnit) — NEW
    (reconnecting banner appears/disappears on state change events)
```

**Critical ordering constraint:** Steps 1-4 must complete before 5-8. `SshConnectionManager` changes must compile and have passing tests before dependent services are modified — otherwise a bad `SshConnectionManager` breaks the entire test suite.

---

## Integration Points

### New Seams Introduced in v1.1

| Boundary | Type | Notes |
|----------|------|-------|
| `SshConnectionManager` → `Index.razor` | `event EventHandler<bool>` | Subscribe in `OnInitializedAsync`, unsubscribe in `Dispose`. Call `InvokeAsync(StateHasChanged)` — same pattern as `DashboardNotificationService.OnReading`. |
| `HardwareStartupValidator` → `SshConnectionManager` | Method call: `BeginRetryLoopAsync(ct)` | One call per SSH exception catch block. The manager must be idempotent. |
| `MonitoringService` → `SshConnectionManager` | Property read: `IsConnected` | Read at top of `SampleAsync`. No event subscription needed unless Approach B is chosen. |
| `SshConnectionManager` → host `CancellationToken` | `CancellationToken` parameter to `BeginRetryLoopAsync` | Passed from `HardwareStartupValidator.StartAsync(cancellationToken)`. The retry loop stops cleanly on host shutdown. |

### Existing Seams (unchanged)

| Boundary | Communication | Notes |
|----------|---------------|-------|
| `MonitoringService` → `DashboardNotificationService` | `Action<SystemReading>` event | Unchanged — notifications only sent when sample succeeds |
| `SshSysfsReader` → `SshConnectionManager` | `ISshConnectionManager.RunCommandAsync` | Unchanged — throws `InvalidOperationException` when disconnected |
| `FanControlService` → `ISysfsReader` | Interface method call | Unchanged — exception propagates to caller (Index.razor) |
| `HardwareStartupValidator` → `StartupStatus` | Direct write (`SetError`) | Unchanged — permanent error display |

---

## Anti-Patterns

### Anti-Pattern 1: Long-Running Retry Loop in HardwareStartupValidator.StartAsync

**What people do:** Put a `while (!connected) { await Task.Delay; try ConnectAsync; }` loop directly inside `HardwareStartupValidator.StartAsync`.

**Why it's wrong:** `IHostedService.StartAsync` is meant to complete quickly. Long-running work in `StartAsync` delays all other hosted services from starting and blocks the host startup pipeline. It also makes `StopAsync` and `CancellationToken` handling complex.

**Do this instead:** `StartAsync` catches the SSH exception, calls `_ssh.BeginRetryLoopAsync(ct)` (which returns immediately), and returns. The loop runs as a fire-and-forget background task inside `SshConnectionManager` which already manages this pattern.

### Anti-Pattern 2: Polling IsConnected in MonitoringService on a Separate Timer

**What people do:** Add a second `PeriodicTimer` inside `MonitoringService` that polls `IsConnected` every few seconds and resumes monitoring.

**Why it's wrong:** Two timers in one `BackgroundService` are harder to reason about and cancel cleanly. The existing 3s `PeriodicTimer` already provides the right cadence — just check `IsConnected` at the top of each tick.

**Do this instead:** Single `PeriodicTimer`. At the start of `SampleAsync`, check `_ssh.IsConnected`. If false, return. On reconnect, the next tick naturally proceeds. Zero additional timers.

### Anti-Pattern 3: Clearing StartupStatus on Reconnect

**What people do:** When `ConnectionStateChanged(true)` fires, call `startupStatus.ClearError()` to hide the initial error banner.

**Why it's wrong:** `StartupStatus` records a startup-time validation failure (bad credentials, wrong path). Clearing it on reconnect hides information the user needs to know their configuration had errors. The reconnection banner should be separate from the startup error banner. The startup error remains visible even after reconnect (since paths may still be wrong even if SSH recovers).

**Do this instead:** Show reconnecting state via `!_isConnected && !Startup.HasError`. The startup error banner (`Startup.HasError`) remains independently visible. Use CSS ordering/priority to show whichever is relevant.

### Anti-Pattern 4: Raising ConnectionStateChanged Redundantly

**What people do:** Fire `ConnectionStateChanged` on every call to `IsConnected` getter, or raise it even when state hasn't changed (e.g., `OnErrorOccurred` called twice in quick succession).

**Why it's wrong:** Redundant state-change events cause redundant `StateHasChanged` calls in Blazor, which re-renders the component unnecessarily and can cause visual flicker.

**Do this instead:** Guard the event fire with a state-change check:
```csharp
var wasConnected = _isConnected;
_isConnected = false;
if (wasConnected)  // only fire if state actually changed
    ConnectionStateChanged?.Invoke(this, false);
```

---

## Test Architecture Patterns

### Pattern A: `FakeSshClientAdapter` for SshConnectionManager Unit Tests

**Tool:** Hand-rolled fake (already exists in test project).
**Use for:** Testing `SshConnectionManager` state machine — connect, disconnect, retry, backoff, `ConnectionStateChanged` events.
**Do not use:** NSubstitute for `ISshClientAdapter` — the fake's `SimulateError` method (firing the `ErrorOccurred` event) is easier and more realistic than NSubstitute event raising.

### Pattern B: NSubstitute for ISshConnectionManager in Service Tests

**Tool:** NSubstitute (already a test dependency).
**Use for:** Testing `HardwareStartupValidator`, `MonitoringService` in isolation from real SSH.
**Setup for ConnectionStateChanged:**
```csharp
var ssh = Substitute.For<ISshConnectionManager>();
// To simulate connection drop in a test:
ssh.IsConnected.Returns(false);
// To raise the event from NSubstitute:
ssh.ConnectionStateChanged += Raise.EventWith(false);
```
NSubstitute supports `Raise.EventWith` for standard `EventHandler<T>` patterns.

### Pattern C: bUnit + NSubstitute for Blazor Component Tests

**Tool:** bUnit (already a test dependency).
**Use for:** Testing `Index.razor` renders the reconnecting banner, dims stats, disables buttons when `_isConnected = false`.
**Setup:**
```csharp
var ssh = Substitute.For<ISshConnectionManager>();
ssh.IsConnected.Returns(false);
Services.AddSingleton(ssh);
// Render, then raise the event to simulate reconnect:
await cut.InvokeAsync(() =>
    ssh.ConnectionStateChanged += Raise.EventWith(true));
```

### Pattern D: TestHostApplicationLifetime for Lifecycle Tests

**Tool:** `TestHostApplicationLifetime` (already exists in `SafetyLifecycleServiceTests`).
**Use for:** Any new test that needs to trigger `ApplicationStarted`/`Stopping` without a real host.
**Do not duplicate:** This helper is already in the test project. Import it via `internal sealed class` — it is already `internal` so accessible across test files in the same assembly.

---

## Scaling Considerations

This is a single-user homelab tool. Scaling is not a concern. The only relevant operational boundary:

| Concern | Current State | v1.1 Change |
|---------|---------------|-------------|
| SSH disconnect during homelab router reboot | Monitoring pauses, dashboard dims | Monitoring pauses cleanly, dashboard shows reconnecting, auto-resumes |
| SSH never connects (wrong credentials) | Dashboard shows startup error permanently | Same, plus retry loop runs in background (with correct credentials never provided, retry loop runs indefinitely but logs at warning — acceptable) |
| Multiple browser tabs open | Each tab is a separate Blazor circuit, each subscribes `OnReading` and `ConnectionStateChanged` | Each tab independently unsubscribes in `Dispose`. No shared tab state. |

---

## Sources

- Direct code inspection of `SshConnectionManager.cs`, `HardwareStartupValidator.cs`, `MonitoringService.cs`, `Index.razor`, `DashboardNotificationService.cs`, `StartupStatus.cs`, `SafetyLifecycleService.cs` (HIGH confidence — source of truth)
- Existing test patterns from `SshConnectionManagerTests.cs`, `HardwareStartupValidatorSshTests.cs`, `MonitoringServiceTests.cs`, `SafetyLifecycleServiceTests.cs`, `WarningBannerTests.cs` (HIGH confidence — live test suite)
- NSubstitute documentation: `Raise.EventWith` for event raising in substitutes (MEDIUM confidence — from training data, version 5.3.0 in use)
- bUnit documentation: `InvokeAsync` and `WaitForState` patterns (MEDIUM confidence — bUnit 2.5.3 in use, patterns confirmed in existing test suite)

---

*Architecture research for: NAS Fan Controller v1.1 — SSH Resilience and Test Coverage*
*Researched: 2026-04-12*
