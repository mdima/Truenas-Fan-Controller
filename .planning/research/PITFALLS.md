# Pitfalls Research

**Domain:** SSH connection retry and test coverage — .NET 10 Blazor Server fan controller (v1.1 milestone)
**Researched:** 2026-04-12
**Confidence:** HIGH (codebase read directly; specific SSH.NET GitHub issues verified; .NET BackgroundService shutdown behavior verified via official docs and authoritative blog posts)

---

## Critical Pitfalls

### Pitfall 1: Unguarded Concurrent Reconnect Loops

**What goes wrong:**
`ReconnectWithBackoffAsync` is triggered by the `ErrorOccurred` event via fire-and-forget (`_ = ReconnectWithBackoffAsync()`). If SSH.NET fires `ErrorOccurred` multiple times in rapid succession — which SSH.NET issue #881 confirms it can do on Linux, where keep-alive timeouts and disconnect notifications overlap — two or more reconnect loops start simultaneously. Both detect `_isConnected == false`, both call `ConnectAsync()`, and both race to set `_isConnected = true`. Whichever wins leaves a second stale reconnect loop alive that will repeatedly call `ConnectAsync()` on the already-connected client, disposing and re-creating the connection in a loop.

**Why it happens:**
The guard condition `while (!_isConnected)` is not atomic. Between the `!_isConnected` check and the `ConnectAsync()` call, a second loop can pass the same check. `volatile bool` prevents CPU caching but does NOT prevent two threads from simultaneously reading `false` and both entering the reconnect path. The current `SshConnectionManager` has no mechanism to detect that a reconnect is already in progress.

**How to avoid:**
Use `Interlocked.CompareExchange` on a dedicated `_isReconnecting` flag (int, not bool — `Interlocked` works on int):

```csharp
private int _isReconnecting; // 0 = idle, 1 = in progress

private void OnErrorOccurred(object? sender, Exception ex)
{
    _isConnected = false;
    _logger.LogWarning(ex, "SSH connection error — scheduling reconnect");
    // Only ONE reconnect loop allowed — discard if already running
    if (Interlocked.CompareExchange(ref _isReconnecting, 1, 0) == 0)
    {
        _ = ReconnectWithBackoffAsync();
    }
}

private async Task ReconnectWithBackoffAsync()
{
    try
    {
        // ... existing backoff loop ...
    }
    finally
    {
        Interlocked.Exchange(ref _isReconnecting, 0);
    }
}
```

**Warning signs:**
- Log shows "SSH reconnected successfully" appearing twice within seconds of each other
- `IsConnected` flips true then immediately false after a reconnect entry in the log
- `RunCommandAsync` throws `InvalidOperationException("SSH disconnected")` seconds after a successful reconnect log entry

**Phase to address:**
Phase implementing SSH reconnect resilience (first SSH-related phase of v1.1).

---

### Pitfall 2: ReconnectWithBackoffAsync Blocks Application Shutdown

**What goes wrong:**
`ReconnectWithBackoffAsync` contains `await Task.Delay(delay)` with no `CancellationToken`. When the application shuts down, the host's stopping token fires, but the reconnect loop is unaware and continues sleeping. The host waits up to 30 seconds (the default `HostOptions.ShutdownTimeout`) then forcibly aborts the process. `SafetyLifecycleService.OnApplicationStopping` — which restores the fan to automatic mode — may be killed before it can write to sysfs. The fan stays in manual mode.

**Why it happens:**
`ReconnectWithBackoffAsync` is launched from `OnErrorOccurred` as fire-and-forget — no `CancellationToken` is passed to that call site. `Task.Delay(delay)` without a token runs for the full delay regardless of host state. A 30-second max backoff delay means shutdown can hang for the full 30 seconds if a reconnect attempt is in progress.

**How to avoid:**
Store the host's stopping token at construction time (inject `IHostApplicationLifetime`) and pass it to `Task.Delay`:

```csharp
// In constructor:
_stoppingToken = lifetime.ApplicationStopping;

// In ReconnectWithBackoffAsync loop:
try
{
    await Task.Delay(delay, _stoppingToken);
}
catch (OperationCanceledException)
{
    _logger.LogInformation("SSH reconnect loop cancelled — host shutting down");
    return;
}
```

**Warning signs:**
- `docker stop` takes 5-30 seconds instead of under 1 second
- Log shows "SSH reconnect attempt failed; retrying" entries AFTER "Application is shutting down"
- Fan remains in manual mode after a container restart that was preceded by a reconnect event

**Phase to address:**
Phase implementing SSH reconnect resilience (first SSH-related phase of v1.1).

---

### Pitfall 3: HardwareStartupValidator Gives Up Permanently on SSH Failure

**What goes wrong:**
`HardwareStartupValidator.StartAsync` calls `_ssh.ConnectAsync()` once. If SSH fails (NAS still booting, network blip, container starts before NAS is ready), it sets `_startupStatus.SetError(...)` and returns. The error is shown permanently on the dashboard. The app never retries. The only recovery is to restart the Docker container manually.

This is the largest gap in the current codebase for the v1.1 goal. The most common homelab failure mode — container starts before the NAS finishes booting — permanently bricks the session until a manual restart.

**Why it happens:**
`HardwareStartupValidator` was designed for v1.0's "validate then proceed or show error" model. Adding retry directly inside `StartAsync` is wrong: `StartAsync` must return promptly or the host delays Kestrel from starting. Blocking `StartAsync` for 2 minutes while the NAS boots would freeze the entire web server.

**How to avoid:**
Separate validation from startup. Convert to a `BackgroundService` (or add a companion `BackgroundService`) whose `ExecuteAsync` runs the retry loop concurrently with the running Kestrel instance. `StartupStatus` gains a "connecting" state that the dashboard displays while retrying. `MonitoringService` checks `startupStatus.IsReady` before sampling:

```csharp
// New: SshStartupConnector : BackgroundService
protected override async Task ExecuteAsync(CancellationToken stoppingToken)
{
    _startupStatus.SetConnecting("Waiting for SSH connection...");
    var delay = TimeSpan.FromSeconds(2);
    while (!stoppingToken.IsCancellationRequested)
    {
        try
        {
            await _ssh.ConnectAsync(stoppingToken);
            await ValidatePaths(stoppingToken);
            _startupStatus.SetReady();
            return;
        }
        catch (OperationCanceledException) { return; }
        catch (SshAuthenticationException ex)
        {
            _startupStatus.SetError("SSH Authentication Failed", ex.Message);
            return; // Auth failure is not transient — don't retry
        }
        catch (Exception ex)
        {
            _startupStatus.SetRetrying(ex.Message, delay);
            await Task.Delay(delay, stoppingToken);
            delay = TimeSpan.FromSeconds(Math.Min(delay.TotalSeconds * 2, 60));
        }
    }
}
```

Note: authentication failures are NOT transient — do not retry them, as repeated failed auth may lock the account.

**Warning signs:**
- Dashboard shows "SSH Connection Failed" permanently after container starts before NAS is ready
- No retry log entries appear after initial connection failure
- Manual container restart is the only recovery path

**Phase to address:**
Phase implementing SSH startup retry (likely Phase 1 of v1.1).

---

### Pitfall 4: MonitoringService Hammers SSH During the Reconnect Window

**What goes wrong:**
`MonitoringService.SampleAsync` has a catch-all that logs a warning and skips the sample. During a 30-second SSH outage, this means 10 warning log entries at 3-second intervals, and 10 SSH command attempts that all throw `InvalidOperationException("SSH disconnected — command rejected.")`. The problem is worse if SSH is mid-handshake: `IsConnected` may have been set to `true` by the reconnect loop but the SSH.NET internal session is not yet ready, so `RunCommand` throws `SshConnectionException`. This can interfere with the reconnect handshake itself (SSH.NET issue #996 pattern).

**Why it happens:**
`MonitoringService` depends on `ISysfsReader`, not `ISshConnectionManager` directly. It has no way to observe SSH connection state. The catch-all was designed for individual sysfs errors, not for extended outage periods.

**How to avoid:**
Add connection awareness to `ISshConnectionManager` — either a `WaitForConnectionAsync` method that `SampleAsync` calls before reading, or expose a `ConnectionStateChanged` event that sets a flag `MonitoringService` can check:

```csharp
// Simple approach: check before sampling
if (!_sshManager.IsConnected)
{
    _logger.LogDebug("SSH disconnected — skipping sample");
    return; // exits SampleAsync silently, not at Warning level
}
```

For full resilience, expose `WaitForConnectionAsync` that blocks until `IsConnected` or cancellation, using a `SemaphoreSlim` or `TaskCompletionSource` that the reconnect loop signals on success.

**Warning signs:**
- During a reconnect period, logs are flooded with "Failed to sample hardware" at Warning every 3 seconds
- After reconnect, the first sample produces a parse error or stale delta for CPU usage
- Reconnect takes longer than the calculated backoff delays (possible interference with SSH.NET handshake)

**Phase to address:**
Phase implementing reconnect-aware services (Phase 2 of v1.1, after SSH retry).

---

### Pitfall 5: Fan Mode Restore Fails Silently When SSH is Mid-Reconnect at Shutdown

**What goes wrong:**
`OnApplicationStopping` writes `"2"` to `pwm1_enable` via `.GetAwaiter().GetResult()`. If SSH is mid-reconnect when shutdown begins, `SshSysfsReader.WriteAsync` → `SshConnectionManager.RunCommandAsync` throws `InvalidOperationException("SSH disconnected — command rejected.")`. The exception is caught and logged once. No retry is attempted. The fan stays in manual mode.

**Why it happens:**
The shutdown window is brief and synchronous (the `Register` callback takes `Action`, not `Func<Task>`). The current implementation makes exactly one attempt with no retry. A reconnect might complete within 500ms, but `OnApplicationStopping` has already given up.

**How to avoid:**
Add a brief linear retry inside `OnApplicationStopping`. The retry must use `.GetAwaiter().GetResult()` (synchronous constraint of the callback) but a short `Task.Delay(400)` between attempts is acceptable:

```csharp
private void OnApplicationStopping()
{
    if (_hw.PwmEnablePath is null) return;
    
    const int maxAttempts = 3;
    for (int i = 0; i < maxAttempts; i++)
    {
        try
        {
            _sysfs.WriteAsync(_hw.PwmEnablePath, "2").GetAwaiter().GetResult();
            _logger.LogInformation("Fan restored to automatic mode");
            return;
        }
        catch (Exception ex) when (i < maxAttempts - 1)
        {
            _logger.LogWarning(ex, "Fan restore attempt {N}/{Max} failed — retrying", i + 1, maxAttempts);
            Task.Delay(400).GetAwaiter().GetResult();
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "All fan restore attempts failed");
        }
    }
}
```

**Warning signs:**
- Log shows "Failed to restore fan to automatic mode on shutdown" during any test that involves a reconnect scenario
- Fan noise does not change after `docker stop` (audible indicator on a physical NAS)
- Shutdown log shows an SSH-related warning immediately before the stopping callback fires

**Phase to address:**
Phase implementing reconnect-aware services (Phase 2 of v1.1).

---

### Pitfall 6: Dashboard Connection Status Lags Behind Actual SSH State

**What goes wrong:**
The dashboard reads `SshConnectionManager.IsConnected` to decide whether to show a reconnection banner. But the dashboard only updates when `DashboardNotificationService.NotifyReading` fires — which only happens when `MonitoringService` successfully publishes a sample. If `MonitoringService` pauses during a disconnect (correct behavior per Pitfall 4), the dashboard shows the last-known readings with no indication of the outage. The banner appears only after the first successful sample post-reconnect.

**Why it happens:**
Connection state changes are not propagated as explicit events. Only reading events flow through `DashboardNotificationService`. There is no "SSH state changed" notification path separate from the sample cycle.

**How to avoid:**
Add a `ConnectionStateChanged` event to `ISshConnectionManager` (or a new method on `DashboardNotificationService`) that fires immediately when `_isConnected` changes:

```csharp
// In ISshConnectionManager:
event Action<bool>? ConnectionStateChanged;

// In SshConnectionManager, when state changes:
private void SetConnected(bool value)
{
    _isConnected = value;
    ConnectionStateChanged?.Invoke(value);
}
```

The dashboard subscribes to this event and updates the banner immediately, independent of the sample cycle.

**Warning signs:**
- Dashboard shows stale readings for 30+ seconds during a reconnect without any banner
- Connection banner appears at the same time as a new reading (showing they are coupled)
- UI reports "connected" for several seconds after an SSH error appears in logs

**Phase to address:**
Phase implementing dashboard reconnection status indicator (UI phase of v1.1).

---

## Testing Anti-Patterns

### Anti-Pattern 1: `await Task.Delay(50)` to Wait for Async Side Effects

**What goes wrong:**
`SshConnectionManagerTests.OnErrorOccurred_SetsIsConnectedFalse` uses `await Task.Delay(50)` to give the event handler time to process. This is timing-dependent and will flake under CI load or slow environments. As the reconnect loop becomes more complex (with the Interlocked guard and cancellation token checks), 50ms may not be enough on slow runners, or may be too long on fast ones causing the reconnect loop to have already started a reconnect attempt.

**Prevention:**
Use a `TaskCompletionSource` in `FakeSshClientAdapter` that signals when `ErrorOccurred` has been fully processed. Tests `await` the signal instead of sleeping:

```csharp
// In test:
var errorProcessed = new TaskCompletionSource();
adapter.OnErrorProcessed = () => errorProcessed.TrySetResult();

adapter.SimulateError(new Exception("network failure"));
await errorProcessed.Task.WaitAsync(TimeSpan.FromSeconds(1));

Assert.False(manager.IsConnected);
```

**Phase to address:** Phase adding test coverage improvements.

---

### Anti-Pattern 2: Testing Backoff Timing with Real `Task.Delay`

**What goes wrong:**
If tests for `ReconnectWithBackoffAsync` use the real `Task.Delay`, a test that covers 3 retry attempts takes 2s + 4s + 8s = 14 real seconds. A full test suite covering several retry scenarios becomes minutes-long. Developers stop running tests locally.

**Prevention:**
Inject a delay function through the testable constructor:

```csharp
internal SshConnectionManager(
    IOptions<SshOptions> options,
    ILogger<SshConnectionManager> logger,
    ISshClientAdapter? adapter,
    Func<TimeSpan, CancellationToken, Task>? delayFactory = null)
{
    _delay = delayFactory ?? Task.Delay;
}
```

Tests pass `(d, ct) => Task.CompletedTask` — retry sequence tests then complete in under 100ms and can assert on the delay values that were requested.

**Phase to address:** Phase adding test coverage improvements.

---

### Anti-Pattern 3: Not Asserting Retry Count in Startup Retry Tests

**What goes wrong:**
Tests for the new startup retry behavior (Pitfall 3) only assert "eventually connects" without verifying that the correct number of retries occurred. A bug that retries 0 times (immediately gives up) or retries infinitely (infinite loop) would both pass a test that only checks the final connection state.

**Prevention:**
Use NSubstitute's call counting to assert the exact number of `ConnectAsync` calls:

```csharp
int callCount = 0;
_ssh.ConnectAsync(Arg.Any<CancellationToken>())
    .Returns(_ =>
    {
        if (++callCount < 3)
            throw new SocketException((int)SocketError.ConnectionRefused);
        return Task.CompletedTask;
    });

await sut.ExecuteAsync(cts.Token);

await _ssh.Received(3).ConnectAsync(Arg.Any<CancellationToken>());
Assert.True(_startupStatus.IsReady);
```

**Phase to address:** Phase adding test coverage improvements.

---

### Anti-Pattern 4: Testing SafetyLifecycleService by Calling Callbacks Directly

**What goes wrong:**
When adding retry logic to `OnApplicationStopping`, a developer might write a new test that calls `OnApplicationStopping()` directly (bypassing the `Register` callback chain) to simplify test setup. This misses the timing constraint: the real code runs via `.GetAwaiter().GetResult()` inside a registered `Action`. Direct calls hide any blocking-behavior issues.

**Prevention:**
Always test through `TriggerApplicationStopping()` on `TestHostApplicationLifetime` — the existing helper is correct. Never add direct invocations of private/internal lifecycle callbacks in tests. This ensures the test exercises the exact call path production uses.

**Phase to address:** Phase adding test coverage improvements.

---

### Anti-Pattern 5: FakeSshClientAdapter Returns Success When Disconnected

**What goes wrong:**
The current `FakeSshClientAdapter.RunCommand` returns `(0, "", "")` when no result is configured, regardless of `_isConnected`. After `SimulateError` sets `_isConnected = false`, subsequent `RunCommand` calls still return a default success. Tests for "MonitoringService rejects reads during disconnect" silently pass with incorrect behavior because the fake does not enforce the disconnected state — the real SSH.NET client would throw `SshConnectionException`.

**Prevention:**
`FakeSshClientAdapter.RunCommand` must check `_isConnected` and throw when disconnected:

```csharp
public (int exitStatus, string result, string error) RunCommand(string command)
{
    if (!_isConnected)
        throw new Renci.SshNet.Common.SshConnectionException("Client not connected");
    if (_commandResults.TryGetValue(command, out var res))
        return res;
    return (0, "", "");
}
```

**Phase to address:** Phase adding test coverage improvements.

---

## Technical Debt Patterns

| Shortcut | Immediate Benefit | Long-term Cost | When Acceptable |
|----------|-------------------|----------------|-----------------|
| `_ = ReconnectWithBackoffAsync()` fire-and-forget | Simple, no plumbing needed | Exceptions from the reconnect loop itself are permanently swallowed; a bug that crashes the loop leaves SSH permanently disconnected with no log entry | Acceptable only if the loop body has its own top-level try-catch that logs all exceptions before re-throwing |
| `volatile bool _isConnected` as sole connection guard | Trivial to read | Not sufficient for concurrent reconnect scenarios; two threads can simultaneously read `false` and both enter the reconnect path | Acceptable only when combined with the `Interlocked.CompareExchange` reconnect guard (Pitfall 1) |
| `.GetAwaiter().GetResult()` in `Register` callbacks | Avoids `async void` danger | Blocks a threadpool thread during SSH I/O; can cause 30-second shutdown hang if the SSH call stalls with no timeout | Acceptable in .NET Core (no SynchronizationContext deadlock risk) only when the async operation completes quickly — add a timeout via `WaitAsync` if SSH latency is a concern |
| Per-sample catch-all in `SampleAsync` | Prevents crashes on transient errors | Hides SSH disconnect state from the rest of the system; dashboard goes stale without explanation | Acceptable only when combined with a connection-state check before sampling (Pitfall 4) |

---

## Integration Gotchas

| Integration | Common Mistake | Correct Approach |
|-------------|----------------|------------------|
| SSH.NET `ErrorOccurred` event | Treating one event per disconnect as guaranteed — SSH.NET fires multiple events on Linux during keep-alive timeout (issue #881) | Guard with `Interlocked.CompareExchange`; secondary: probe connectivity on a heartbeat to detect disconnects the event misses |
| SSH.NET `IsConnected` property | Using as a "safe to send command" gate — the property reads stale socket state; `IsConnected` can be `true` while the socket is no longer writable (issue #996) | Treat as advisory only; always catch `SshConnectionException` in `RunCommandAsync` and trigger reconnect on that exception too, not only from `ErrorOccurred` |
| SSH.NET client instance reuse | Calling `Connect()` on a disposed client after `Dispose()` — SSH.NET does not support reconnecting the same instance | Always dispose the old client and construct a new one in `ConnectAsync`; current code does this correctly with `_client?.Dispose()` before reassigning |
| `PeriodicTimer` and SSH outage | `WaitForNextTickAsync` respects `stoppingToken` but the body does not pause on disconnect | Check `IsConnected` at the start of each tick; log skipped samples at Debug, not Warning, to avoid log spam during extended outages |
| `DashboardNotificationService` and reconnect | Only fires when a `SystemReading` is published — no mechanism for connection state changes | Add a separate notification method for connection state so the UI updates immediately on disconnect/reconnect |
| SSH authentication failure and retry | Retrying on auth failure (wrong password) causes account lockout on some SSH servers | Detect `SshAuthenticationException` specifically and treat it as a permanent failure; display the error and do not retry |

---

## Performance Traps

| Trap | Symptoms | Prevention | When It Breaks |
|------|----------|------------|----------------|
| Log spam during extended SSH outage | "Failed to sample hardware" at Warning every 3 seconds = 20 Warning entries per minute during an outage | Log at Debug for repeated skipped samples; log one Warning when outage begins, one Info when it ends | Immediately on first extended outage |
| SSH semaphore queuing during reconnect | Commands queue behind `_semaphore`, each holding a threadpool thread | Check `_isConnected` before `await _semaphore.WaitAsync` — current code does this correctly | At 3-second sample rate over a 30-second outage: 10 queued threads |
| `Task.Run(() => _client.Connect())` without timeout | SSH.NET `Connect()` can hang indefinitely on a filtered port (issue #798) — no RST packet means no timeout | Wrap with `.WaitAsync(TimeSpan.FromSeconds(15), ct)` to bound the connect attempt | Whenever NAS port 22 is firewalled rather than refused |
| Real `Task.Delay` in retry tests | Test suite takes minutes to run | Inject a delay factory (Anti-Pattern 2 above) | As soon as retry tests are added |

---

## "Looks Done But Isn't" Checklist

- [ ] **SSH startup retry:** Verify the dashboard shows "Connecting..." (not "Error") while retrying, and that monitoring resumes automatically after connect — not only on manual container restart
- [ ] **Reconnect guard:** Verify that simulating two rapid `ErrorOccurred` events produces exactly ONE reconnect loop in the logs, not two
- [ ] **Shutdown + reconnect interaction:** Verify that triggering a disconnect then immediately stopping the host does NOT cause a 30-second shutdown delay
- [ ] **Fan restore during reconnect window:** Verify that `OnApplicationStopping` succeeds even when SSH is mid-reconnect at shutdown time (retry logic fires)
- [ ] **Dashboard banner timing:** Verify that the reconnection banner appears within one sample cycle (3 seconds) of SSH disconnect, NOT only after the next successful reading
- [ ] **Backoff test speed:** Verify that all retry-sequence tests complete in under 500ms each (confirms `Task.Delay` is mocked, not real)
- [ ] **FakeSshClientAdapter disconnected enforcement:** Verify that `RunCommand` on a disconnected fake throws `SshConnectionException`, not silently returns empty strings
- [ ] **Auth failure no-retry:** Verify that `SshAuthenticationException` results in a permanent error state with no retry attempts (check log for absence of "retrying" entries after auth failure)

---

## Recovery Strategies

| Pitfall | Recovery Cost | Recovery Steps |
|---------|---------------|----------------|
| Concurrent reconnect loops found in production | LOW | Add `Interlocked` guard; no data loss — `_isConnected` stabilizes to `true` once both loops complete their current `ConnectAsync` calls |
| Shutdown hangs 30 seconds (missing CancellationToken) | LOW | Pass `_stoppingToken` to `Task.Delay` in reconnect loop; restart container once to apply fix |
| Startup validator gives up permanently | MEDIUM | Convert validation to `BackgroundService`; add "connecting" and "retrying" states to `StartupStatus`; existing test coverage of `HardwareStartupValidator` needs updating to cover retry paths |
| `FakeSshClientAdapter` returns success when disconnected | LOW | Add `if (!_isConnected) throw` to `RunCommand`; re-run test suite to surface tests that passed incorrectly |
| Flaky `Task.Delay(50)` timing test | LOW | Replace with `TaskCompletionSource` signaling; fix is purely in the test, no production code change |
| Dashboard does not show disconnect banner | LOW | Add `ConnectionStateChanged` event to `ISshConnectionManager`; wire up dashboard subscription |

---

## Pitfall-to-Phase Mapping

| Pitfall | Prevention Phase | Verification |
|---------|------------------|--------------|
| Concurrent reconnect loops (Pitfall 1) | Phase: SSH reconnect resilience | Test: simulate two rapid `ErrorOccurred` events, assert `ConnectAsync` called exactly once per reconnect cycle |
| Reconnect loop blocks shutdown (Pitfall 2) | Phase: SSH reconnect resilience | Test: trigger reconnect, cancel host CancellationToken, assert loop exits within 200ms |
| Startup validator no retry (Pitfall 3) | Phase: SSH startup retry | Test: fail SSH 3 times then succeed, assert `_startupStatus.IsReady == true` and monitoring resumes |
| MonitoringService hammers during reconnect (Pitfall 4) | Phase: Reconnect-aware services | Test: trigger disconnect, assert SampleAsync logs at Debug (not Warning) for skipped samples; assert no `RunCommand` calls during disconnect |
| Fan restore fails mid-reconnect shutdown (Pitfall 5) | Phase: Reconnect-aware services | Test: simulate SSH disconnected during `OnApplicationStopping`, assert retry succeeds on second attempt |
| Dashboard status lags behind SSH state (Pitfall 6) | Phase: Dashboard reconnection indicator | Test: trigger disconnect event, assert `ConnectionStateChanged` fires before next sample cycle completes |
| Anti-Pattern: `Task.Delay(50)` timing test | Phase: Test coverage improvements | Verification: test suite total runtime under 5 seconds; no `Task.Delay` in test assertions |
| Anti-Pattern: real `Task.Delay` in backoff tests | Phase: Test coverage improvements | Verification: all retry-sequence tests complete under 500ms each |
| Anti-Pattern: FakeSshClientAdapter silent success when disconnected | Phase: Test coverage improvements | Verification: "reject command when disconnected" tests pass; remove any test that mocked `IsConnected` as workaround |
| Anti-Pattern: auth failure should not retry | Phase: SSH startup retry | Verification: test with `SshAuthenticationException` confirms `ConnectAsync` called exactly once and status is permanent error |

---

## Sources

- SSH.NET GitHub issue #996: IsConnected returns true but RunCommand throws — [https://github.com/sshnet/SSH.NET/issues/996](https://github.com/sshnet/SSH.NET/issues/996)
- SSH.NET GitHub issue #881: ErrorOccurred different behaviour on Windows vs Linux — [https://github.com/sshnet/SSH.NET/issues/881](https://github.com/sshnet/SSH.NET/issues/881)
- SSH.NET GitHub issue #798: Connect hangs forever — [https://github.com/sshnet/SSH.NET/issues/798](https://github.com/sshnet/SSH.NET/issues/798)
- SSH.NET GitHub issue #355: SshClient deadlock/freeze on disconnect — [https://github.com/sshnet/SSH.NET/issues/355](https://github.com/sshnet/SSH.NET/issues/355)
- SSH.NET GitHub issue #843: How to reliably detect if SftpClient is still connected — [https://github.com/sshnet/SSH.NET/discussions/843](https://github.com/sshnet/SSH.NET/discussions/843)
- Andrew Lock: Extending the shutdown timeout — [https://andrewlock.net/extending-the-shutdown-timeout-setting-to-ensure-graceful-ihostedservice-shutdown/](https://andrewlock.net/extending-the-shutdown-timeout-setting-to-ensure-graceful-ihostedservice-shutdown/)
- Andrew Lock: Just because you stopped waiting doesn't mean the Task stopped running — [https://andrewlock.net/just-because-you-stopped-waiting-for-it-doesnt-mean-the-task-stopped-running/](https://andrewlock.net/just-because-you-stopped-waiting-for-it-doesnt-mean-the-task-stopped-running/)
- Stephen Cleary: BackgroundService Gotcha Silent Failures — [https://blog.stephencleary.com/2020/05/backgroundservice-gotcha-silent-failure.html](https://blog.stephencleary.com/2020/05/backgroundservice-gotcha-silent-failure.html)
- dotnet/extensions issue #1245: Confusing Cancellation in BackgroundService — [https://github.com/dotnet/extensions/issues/1245](https://github.com/dotnet/extensions/issues/1245)
- Code Maze: Volatile vs Interlocked vs lock in C# — [https://code-maze.com/csharp-volatile-interlocked-lock/](https://code-maze.com/csharp-volatile-interlocked-lock/)
- Direct codebase analysis: `SshConnectionManager.cs`, `SafetyLifecycleService.cs`, `MonitoringService.cs`, `HardwareStartupValidator.cs`, `ISshConnectionManager.cs`, `ISshClientAdapter.cs`, `SshConnectionManagerTests.cs`, `SafetyLifecycleServiceTests.cs`, `MonitoringServiceTests.cs`

---
*Pitfalls research for: SSH connection retry + test coverage, .NET 10 Blazor Server NAS fan controller (v1.1 milestone)*
*Researched: 2026-04-12*
