# Phase 5: SSH Resilience Core - Research

**Researched:** 2026-04-12
**Domain:** .NET SSH reconnection state machine, IHostedService lifecycle, C# async retry patterns
**Confidence:** HIGH

## Summary

Phase 5 grafts a startup retry loop and an auth-failure guard onto the existing `SshConnectionManager`. The codebase already contains a mid-run reconnect path (`ReconnectWithBackoffAsync`) and backoff math (`ComputeBackoffDelays`). This phase adds two missing capabilities: (1) a startup retry loop that HardwareStartupValidator fires instead of giving up permanently, and (2) auth-failure detection that stops retry immediately and sets a permanent error.

All three requirements (RES-01, RES-02, RES-06) are satisfied by four surgical changes: add `BeginRetryLoopAsync` and `ConnectionStateChanged` to `ISshConnectionManager`, implement both in `SshConnectionManager`, add `ClearError()` to `StartupStatus`, and update `HardwareStartupValidator.StartAsync` to catch SSH errors, call `BeginRetryLoopAsync`, and return (non-blocking). No new libraries are needed — the existing SSH.NET `SshAuthenticationException`/`SocketException` catch pattern already covers the exception taxonomy.

The single highest-risk decision is the Interlocked guard on `_isReconnecting`. The existing `ReconnectWithBackoffAsync` is a fire-and-forget task launched from `OnErrorOccurred` with no duplicate-suppression guard. Phase 5 must unify startup retry and mid-run retry into one guarded loop to prevent concurrent loops.

**Primary recommendation:** Implement `BeginRetryLoopAsync` as the single retry entry point. Both `HardwareStartupValidator` (startup failure) and `OnErrorOccurred` (mid-run failure) call it. Guard with `Interlocked.CompareExchange` on `_isReconnecting` (0→1). On successful reconnect: fire `ConnectionStateChanged(true)`, call `_startupStatus.ClearError()`.

---

<user_constraints>
## User Constraints (from CONTEXT.md)

### Locked Decisions
All implementation choices are at Claude's discretion — pure infrastructure phase. Use ROADMAP phase goal, success criteria, and codebase conventions to guide decisions.

Key research findings to incorporate:
- Retry state belongs in SshConnectionManager, not HardwareStartupValidator
- ISshConnectionManager needs: `event EventHandler<bool>? ConnectionStateChanged` and `Task BeginRetryLoopAsync(CancellationToken ct)`
- HardwareStartupValidator catches SSH exception → SetError → calls BeginRetryLoopAsync → returns (does not block host startup)
- Auth failures (SshAuthenticationException) must NOT be retried — permanent error
- Transient failures (SocketException, timeout) retry on 60-120s cycle
- StartupStatus needs ClearError() method for reconnect flow
- Use Interlocked.CompareExchange on _isReconnecting int field to prevent concurrent loops
- Pass CancellationToken to Task.Delay in retry loops (prevent shutdown hang)
- Do NOT add Polly — existing hand-rolled pattern is correct

### Claude's Discretion
All implementation choices are at Claude's discretion — pure infrastructure phase.

### Deferred Ideas (OUT OF SCOPE)
- Fan mode restore after SSH reconnect (product decision deferred to future milestone)
- MonitoringService CPU delta reset on reconnect (minor correctness issue, track for Phase 6)
</user_constraints>

---

<phase_requirements>
## Phase Requirements

| ID | Description | Research Support |
|----|-------------|------------------|
| RES-01 | App retries SSH connection on a 60-120s cycle when TrueNAS is offline at container startup, instead of giving up permanently | `BeginRetryLoopAsync` with 60-120s backoff (extending existing `ComputeBackoffDelays` 2s→30s cap to 60-120s range per requirement) |
| RES-02 | App distinguishes auth failures from transient failures — auth failures are permanent, not retried | `SshAuthenticationException` catch inside retry loop exits without retry; transient exceptions continue loop |
| RES-06 | StartupStatus can be cleared on successful reconnect so the dashboard transitions from error state to normal | `StartupStatus.ClearError()` method; called from `BeginRetryLoopAsync` on successful `ConnectAsync` |
</phase_requirements>

---

## Standard Stack

### Core (already installed — no new packages)

| Library | Version | Purpose | Why Standard |
|---------|---------|---------|--------------|
| SSH.NET | 2025.0.0 | SSH connection, `SshAuthenticationException` | Already in project [VERIFIED: NasFanController.csproj] |
| xUnit | 2.9.3 | Test framework | Already in project [VERIFIED: NasFanController.Tests.csproj] |
| NSubstitute | 5.3.0 | Mocking in tests | Already in project [VERIFIED: NasFanController.Tests.csproj] |

### No new packages required

All needed types exist in the current dependency set:
- `System.Threading.Interlocked` — in-process BCL, no package
- `System.Net.Sockets.SocketException` — BCL
- `Renci.SshNet.Common.SshAuthenticationException` — SSH.NET 2025.0.0

**Installation:** None required.

---

## Architecture Patterns

### Existing Code Structure to Modify

```
src/NasFanController/
├── Infrastructure/
│   ├── ISshConnectionManager.cs       ← ADD: ConnectionStateChanged event, BeginRetryLoopAsync method
│   └── SshConnectionManager.cs        ← ADD: _isReconnecting int, BeginRetryLoopAsync impl, unify mid-run retry
├── Services/
│   └── StartupStatus.cs               ← ADD: ClearError() method
└── Hardware/
    └── HardwareStartupValidator.cs    ← CHANGE: catch SSH exception → SetError → BeginRetryLoopAsync → return
```

### Pattern 1: Interlocked Guard (Duplicate-Loop Prevention)

**What:** `int _isReconnecting = 0` field. `Interlocked.CompareExchange(ref _isReconnecting, 1, 0)` at entry of `BeginRetryLoopAsync`. If it returns 1 (already set), return immediately — loop is already running. Reset to 0 in `finally` block.

**When to use:** Any time two callers might trigger a retry concurrently — `OnErrorOccurred` event (which fires from the SSH.NET background thread) and `HardwareStartupValidator.StartAsync` can both call `BeginRetryLoopAsync` if mid-run disconnect races with late startup.

**Why `int` not `bool`:** `Interlocked.CompareExchange` works on `int`/`long`/object — there is no overload for `bool`. [VERIFIED: BCL documentation pattern]

```csharp
// Source: BCL Interlocked.CompareExchange pattern [ASSUMED from training — standard .NET pattern]
private int _isReconnecting = 0;

public async Task BeginRetryLoopAsync(CancellationToken ct)
{
    // 0 = idle, 1 = running. Only proceed if we transition 0→1.
    if (Interlocked.CompareExchange(ref _isReconnecting, 1, 0) != 0)
        return; // loop already in progress

    try
    {
        await RetryLoopInternalAsync(ct);
    }
    finally
    {
        Interlocked.Exchange(ref _isReconnecting, 0);
    }
}
```

### Pattern 2: Startup Retry Loop (RES-01)

**What:** Loop that calls `ConnectAsync`, delays on failure, exits on auth error or successful connect or cancellation. The existing `ComputeBackoffDelays` starts at 2s and caps at 30s — for startup retry (offline NAS), the requirement says 60-120s. The loop should use a longer delay schedule for startup context. Implementation options:

- **Option A:** Extend `ComputeBackoffDelays` with a configurable cap parameter.
- **Option B:** Use a fixed 60s delay for startup retries (simpler, matches requirement wording).

Option B is simpler and matches the requirement exactly. The backoff progression for startup is less important than for mid-run reconnect (where exponential backoff is needed to avoid hammering a briefly-flapping connection).

```csharp
// Source: codebase pattern + BCL [ASSUMED from training — standard async retry loop]
private async Task RetryLoopInternalAsync(CancellationToken ct)
{
    while (!ct.IsCancellationRequested)
    {
        try
        {
            await ConnectAsync(ct);
            _isConnected = true;
            _logger.LogInformation("SSH reconnected successfully");
            ConnectionStateChanged?.Invoke(this, true);
            // Clear startup error so dashboard transitions to normal state
            // (StartupStatus reference needed — see DI wiring below)
            return;
        }
        catch (Renci.SshNet.Common.SshAuthenticationException ex)
        {
            // Auth failure is permanent — do NOT retry
            _logger.LogError(ex, "SSH authentication failed — retry loop stopped (permanent error)");
            ConnectionStateChanged?.Invoke(this, false);
            return;
        }
        catch (OperationCanceledException)
        {
            // Shutdown — exit cleanly
            return;
        }
        catch (Exception ex)
        {
            // Transient failure — wait and retry
            _logger.LogWarning(ex, "SSH transient failure — retrying in 60s");
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(60), ct);
            }
            catch (OperationCanceledException)
            {
                return; // shutdown during delay
            }
        }
    }
}
```

### Pattern 3: ConnectionStateChanged Event (RES-06 enabler)

**What:** `event EventHandler<bool>? ConnectionStateChanged` on `ISshConnectionManager`. `true` = connected, `false` = disconnected or auth failure. Fired on state change. Consumers in Phase 7 (dashboard banner) subscribe. In Phase 5, the primary consumer is internal — `BeginRetryLoopAsync` fires it on reconnect to signal `StartupStatus.ClearError()`.

**Where the event is fired:**
- On successful `ConnectAsync` inside the retry loop → `ConnectionStateChanged?.Invoke(this, true)`
- On `OnErrorOccurred` → `ConnectionStateChanged?.Invoke(this, false)`
- On auth failure inside the retry loop → `ConnectionStateChanged?.Invoke(this, false)`

**DI wiring concern:** `SshConnectionManager` needs access to `StartupStatus` to call `ClearError()` on reconnect. Two options:

- **Option A:** Inject `StartupStatus` into `SshConnectionManager` via constructor. Clean but adds coupling between infrastructure and service layer.
- **Option B:** `BeginRetryLoopAsync` does NOT call `ClearError()` directly. Instead, `HardwareStartupValidator` subscribes to `ConnectionStateChanged` and calls `ClearError()` when it receives `true`. Keeps layers clean.
- **Option C:** Caller (`HardwareStartupValidator`) passes an `Action` callback to invoke on reconnect.

Option B is cleanest for the existing architecture — `HardwareStartupValidator` already holds a `StartupStatus` reference and already has the SSH failure context. It subscribes once in `StartAsync` and handles both directions.

### Pattern 4: HardwareStartupValidator Changes

Current behavior: `ConnectAsync` throws → set error → `return` (permanent failure).

New behavior:
1. `ConnectAsync` throws `SshAuthenticationException` → `SetError` → `return` (permanent — no retry)
2. `ConnectAsync` throws transient exception → `SetError` → subscribe to `ConnectionStateChanged` → `_ = ssh.BeginRetryLoopAsync(ct)` → `return` (non-blocking — host starts, dashboard shows error, retry continues in background)
3. On `ConnectionStateChanged(true)` → `_startupStatus.ClearError()` → unsubscribe

The fire-and-forget `_ = ssh.BeginRetryLoopAsync(ct)` is intentional — `HardwareStartupValidator.StartAsync` must return quickly so the host continues startup (Kestrel, Blazor hub). If it awaited the retry loop, the application would hang indefinitely during startup while TrueNAS is offline.

**CancellationToken threading:** The `ct` passed to `StartAsync` is the "startup" cancellation token and may be short-lived. For the long-running retry loop, a better token source is `IHostApplicationLifetime.ApplicationStopping`. `HardwareStartupValidator` already receives `IHostApplicationLifetime`. The fire-and-forget call should use `_lifetime.ApplicationStopping` not the startup `ct`.

### Pattern 5: StartupStatus.ClearError()

Simple addition — resets `HasError = false`, `ErrorTitle = ""`, `ErrorDetail = ""`. No thread-safety concern because `StartupStatus` is a singleton and mutations happen on a single task context (the retry loop callback).

```csharp
public void ClearError()
{
    HasError = false;
    ErrorTitle = string.Empty;
    ErrorDetail = string.Empty;
}
```

### Anti-Patterns to Avoid

- **Awaiting `BeginRetryLoopAsync` in `HardwareStartupValidator.StartAsync`:** Blocks host startup indefinitely when TrueNAS is offline. Use fire-and-forget with `_lifetime.ApplicationStopping`.
- **Using startup CancellationToken for the retry loop:** The startup `ct` expires after startup completes. The loop needs `ApplicationStopping` for clean shutdown.
- **Using `bool` field with `Interlocked`:** No `Interlocked` overload exists for `bool`. Use `int` (0/1).
- **Calling `ConnectAsync()` without `ct` in the retry loop:** Prevents clean shutdown — the blocking `Task.Run(() => _client.Connect())` inside `ConnectAsync` will not honor cancellation until the TCP timeout expires (up to 30s).
- **Unifying startup retry and mid-run retry into separate loop implementations:** Creates two code paths with different behaviors. One `BeginRetryLoopAsync` method handles both callers.
- **Retrying `SshAuthenticationException`:** Wrong credentials will never become correct without user action. Retry is waste and noise.

---

## Don't Hand-Roll

| Problem | Don't Build | Use Instead | Why |
|---------|-------------|-------------|-----|
| Retry library | Polly | Hand-rolled loop | Polly designed for HTTP transient faults with finite retries — SSH needs indefinite retry; confirmed out-of-scope in REQUIREMENTS.md |
| Thread-safety for bool flag | lock() | `Interlocked.CompareExchange` | Interlocked is lock-free, correct for this single-flag pattern, no deadlock risk |
| Exception discrimination | Custom exception hierarchy | Existing `SshAuthenticationException` catch | SSH.NET already provides the right exception type at the right granularity |

---

## Common Pitfalls

### Pitfall 1: Startup CancellationToken vs Application Stopping Token

**What goes wrong:** `BeginRetryLoopAsync` is fired with the `StartAsync(CancellationToken ct)` token. That token is cancelled when startup completes — not when the application stops. The retry loop stops immediately after host startup finishes.

**Why it happens:** `IHostedService.StartAsync` receives a startup-scoped token, not a lifetime token. Developers assume it's a general-purpose cancellation token.

**How to avoid:** Fire `BeginRetryLoopAsync(_lifetime.ApplicationStopping)`. `HardwareStartupValidator` already holds `IHostApplicationLifetime`.

**Warning signs:** Retry loop stops working after a few seconds. `OperationCanceledException` logged at host startup completion.

### Pitfall 2: Concurrent Retry Loops from OnErrorOccurred

**What goes wrong:** SSH.NET's `ErrorOccurred` event fires on its own background thread. If the connection drops and reconnects quickly, multiple `OnErrorOccurred` calls can arrive before the first loop iteration completes. Without the Interlocked guard, N loops run concurrently — all trying to call `ConnectAsync` simultaneously, corrupting `_client`.

**Why it happens:** `OnErrorOccurred` is a thin event handler that currently calls `_ = ReconnectWithBackoffAsync()` with no guard. Each call spawns a new independent task.

**How to avoid:** Interlocked guard at `BeginRetryLoopAsync` entry. Once the guard is in place, both the startup caller and `OnErrorOccurred` share one loop.

**Warning signs:** Multiple "SSH reconnected" log messages in rapid succession. `_isConnected` oscillates unexpectedly.

### Pitfall 3: ConnectAsync Disposing and Re-Creating _client Inside an Active Loop

**What goes wrong:** `ConnectAsync` disposes `_client` and assigns a new adapter. If `RunCommandAsync` is executing concurrently (held in `_semaphore`) while the retry loop calls `ConnectAsync`, the disposed `_client` is used mid-command.

**Why it happens:** `_client?.Dispose()` at the top of `ConnectAsync` does not check whether a command is in flight.

**How to avoid:** The existing `_semaphore` in `SshConnectionManager` already serializes `RunCommandAsync`. `ConnectAsync` should also acquire the semaphore before disposing/replacing `_client`, or — simpler — accept that `RunCommandAsync` will throw `InvalidOperationException` ("SSH disconnected — command rejected") when `_isConnected = false` and the calling service (MonitoringService) already handles that with a catch-all.

**Warning signs:** `ObjectDisposedException` from within `RunCommandAsync` during reconnect.

### Pitfall 4: Auth Error Inside the Retry Loop Does Not Surface to StartupStatus

**What goes wrong:** If mid-run reconnect (after a session disconnect) encounters an auth error — which can happen if credentials change at runtime — the loop exits silently without updating `StartupStatus`. The dashboard shows "reconnecting" indefinitely.

**Why it happens:** The `ConnectionStateChanged(false)` event fires, but `StartupStatus` only knows about the original startup error, not mid-run auth failures.

**How to avoid:** Inside the retry loop's `SshAuthenticationException` catch, explicitly call `_startupStatus.SetError(...)` (if `HardwareStartupValidator` wires this via the subscription) or add a permanent-error event signal distinct from transient disconnect. For Phase 5, the `HardwareStartupValidator` subscription to `ConnectionStateChanged` handles this — when the event fires `false` after an auth error, the subscriber can set an appropriate error.

**Warning signs:** Retry loop exits, `IsConnected` stays false, no error visible in dashboard.

### Pitfall 5: Task.Delay Without CancellationToken Hangs Shutdown

**What goes wrong:** `await Task.Delay(TimeSpan.FromSeconds(60))` — without `ct` — blocks the shutdown sequence for up to 60 seconds.

**Why it happens:** `Task.Delay` without a token is not cancellable.

**How to avoid:** Always `await Task.Delay(delay, ct)` inside the retry loop. Wrap in try/catch for `OperationCanceledException` and return cleanly.

**Warning signs:** Container takes >60s to stop. Docker `stop` times out and sends `SIGKILL`.

---

## Code Examples

### Interlocked Guard Pattern (verified BCL pattern)

```csharp
// Source: System.Threading.Interlocked BCL — standard CAS pattern [ASSUMED]
private int _isReconnecting = 0; // 0=idle, 1=running

public async Task BeginRetryLoopAsync(CancellationToken ct)
{
    // Only the first caller enters; subsequent callers return immediately
    if (Interlocked.CompareExchange(ref _isReconnecting, 1, 0) != 0)
        return;
    try
    {
        await RunRetryLoopAsync(ct);
    }
    finally
    {
        Interlocked.Exchange(ref _isReconnecting, 0);
    }
}
```

### ConnectionStateChanged Event Declaration

```csharp
// ISshConnectionManager.cs addition
/// <summary>
/// Raised when connection state changes.
/// true = connected (reconnect successful), false = disconnected.
/// </summary>
event EventHandler<bool>? ConnectionStateChanged;
```

### HardwareStartupValidator: Non-blocking Startup with Retry

```csharp
// HardwareStartupValidator.StartAsync — transient failure branch
catch (Exception ex) when (ex is not Renci.SshNet.Common.SshAuthenticationException)
{
    var msg = $"SSH connection error ({ex.GetType().Name}): {ex.Message}";
    _logger.LogError(ex, "SSH connection error — starting retry loop");
    _startupStatus.SetError("SSH Connection Failed", msg);

    // Subscribe to clear error on reconnect
    _ssh.ConnectionStateChanged += OnSshConnectionStateChanged;

    // Fire-and-forget with ApplicationStopping token (not startup ct)
    _ = _ssh.BeginRetryLoopAsync(_lifetime.ApplicationStopping);
    return; // host continues startup; dashboard shows error banner
}

private void OnSshConnectionStateChanged(object? sender, bool connected)
{
    if (connected)
    {
        _startupStatus.ClearError();
        _ssh.ConnectionStateChanged -= OnSshConnectionStateChanged;
        _logger.LogInformation("SSH reconnected — startup error cleared");
    }
}
```

### StartupStatus.ClearError()

```csharp
// StartupStatus.cs addition
public void ClearError()
{
    HasError = false;
    ErrorTitle = string.Empty;
    ErrorDetail = string.Empty;
}
```

---

## State of the Art

| Old Approach | Current Approach | When Changed | Impact |
|--------------|------------------|--------------|--------|
| `async void` event handlers | `_ = Task.Run(...)` or fire-and-forget named task | .NET 6+ | `async void` silently swallows exceptions — fire-and-forget with discard is explicit |
| Polly for all retry | Hand-rolled loops for indefinite/infrastructure retry | N/A for this project | Polly is designed for finite HTTP retries, not indefinite SSH reconnect |
| `lock` for single bool flag | `Interlocked.CompareExchange` | Always recommended | Lock-free, no deadlock risk, correct for single-flag CAS |

---

## Assumptions Log

| # | Claim | Section | Risk if Wrong |
|---|-------|---------|---------------|
| A1 | `Interlocked.CompareExchange` on `int` is the standard CAS guard pattern for preventing duplicate background loops in .NET | Architecture Patterns — Pattern 1 | Low — this is a well-documented BCL primitive; risk is only cosmetic (alternative: `SemaphoreSlim(1,1)` also works) |
| A2 | `HardwareStartupValidator` subscribing to `ConnectionStateChanged` and calling `ClearError()` is cleaner than injecting `StartupStatus` into `SshConnectionManager` | Architecture Patterns — Pattern 3 | Low — both approaches work; the architectural preference is an opinion |
| A3 | 60s fixed retry delay for startup retry is appropriate for RES-01 ("60-120s cycle") | Architecture Patterns — Pattern 2 | Low — could use 60-120s random jitter instead; either satisfies the requirement |
| A4 | The startup `CancellationToken` passed to `StartAsync` is short-lived and not suitable for the retry loop | Common Pitfalls — Pitfall 1 | Low — this is documented .NET hosting behavior; `IHostApplicationLifetime.ApplicationStopping` is the correct long-lived token |

---

## Open Questions

1. **Retry delay for startup vs mid-run**
   - What we know: Existing `ComputeBackoffDelays` caps at 30s (good for mid-run). RES-01 says 60-120s cycle for startup.
   - What's unclear: Should the same `BeginRetryLoopAsync` use a single delay strategy, or distinguish startup vs mid-run context with different delay parameters?
   - Recommendation: Use a single loop with a `TimeSpan retryInterval` parameter (default 60s for startup, 2-30s exponential for mid-run). Or simplify: a single 60s fixed delay for all retry — simpler, meets the requirement, loses exponential backoff for mid-run. The existing `OnErrorOccurred → ReconnectWithBackoffAsync` must be unified into `BeginRetryLoopAsync` to avoid dual loops.

2. **Exception filter for transient vs unknown**
   - What we know: `SshAuthenticationException` = permanent. `SocketException` = transient. Generic `Exception` is currently caught as transient in `HardwareStartupValidator`.
   - What's unclear: Should `Exception` catch in the retry loop retry indefinitely, or should unknown exceptions be capped at N retries?
   - Recommendation: Retry all non-auth exceptions indefinitely (consistent with existing codebase philosophy — the NAS may be powered down for days). Log the exception type on each retry.

3. **`_client` disposal safety in ConnectAsync during retry**
   - What we know: `ConnectAsync` disposes `_client` at the top. `RunCommandAsync` uses `_semaphore`. If a command is inflight when the loop retries `ConnectAsync`, the disposed client is used.
   - What's unclear: Is this a real race or is `_isConnected = false` before the loop starts, causing `RunCommandAsync` to throw early?
   - Recommendation: Since `_isConnected = false` is set before `BeginRetryLoopAsync` is called (in `OnErrorOccurred`), `RunCommandAsync` rejects all commands with `InvalidOperationException("SSH disconnected")`. No commands reach the disposed client. Verify this assumption in the implementation.

---

## Environment Availability

Step 2.6: SKIPPED — Phase 5 is purely code changes within the existing .NET 10 project. No new external tools, databases, or CLI utilities are required.

---

## Validation Architecture

### Test Framework

| Property | Value |
|----------|-------|
| Framework | xUnit 2.9.3 |
| Config file | None — convention-based discovery |
| Quick run command | `dotnet test tests/NasFanController.Tests/ --filter "FullyQualifiedName~Infrastructure.SshConnectionManager"` |
| Full suite command | `dotnet test tests/NasFanController.Tests/` |

Current baseline: 118 tests passing [VERIFIED: live test run].

### Phase Requirements → Test Map

| Req ID | Behavior | Test Type | Automated Command | File Exists? |
|--------|----------|-----------|-------------------|-------------|
| RES-01 | Retry loop retries on transient failure (SocketException) | unit | `dotnet test --filter "FullyQualifiedName~Infrastructure.SshConnectionManager"` | ❌ Wave 0 |
| RES-01 | Retry loop cancels cleanly on ApplicationStopping | unit | same filter | ❌ Wave 0 |
| RES-01 | Second call to BeginRetryLoopAsync is no-op (Interlocked guard) | unit | same filter | ❌ Wave 0 |
| RES-02 | Auth failure (SshAuthenticationException) stops retry immediately | unit | same filter | ❌ Wave 0 |
| RES-02 | Auth failure sets ConnectionStateChanged(false) | unit | same filter | ❌ Wave 0 |
| RES-06 | Successful reconnect fires ConnectionStateChanged(true) | unit | same filter | ❌ Wave 0 |
| RES-06 | HardwareStartupValidator clears StartupStatus on ConnectionStateChanged(true) | unit | `dotnet test --filter "FullyQualifiedName~Hardware.HardwareStartupValidator"` | ❌ Wave 0 |
| RES-06 | StartupStatus.ClearError() resets HasError to false | unit | `dotnet test --filter "FullyQualifiedName~Services"` | ❌ Wave 0 |

### Sampling Rate

- **Per task commit:** `dotnet test tests/NasFanController.Tests/ --filter "FullyQualifiedName~Infrastructure.SshConnectionManager"`
- **Per wave merge:** `dotnet test tests/NasFanController.Tests/`
- **Phase gate:** Full suite green (118 + new tests) before `/gsd-verify-work`

### Wave 0 Gaps

All new test methods will be added to existing test files — no new test file infrastructure needed:
- [ ] New test methods in `tests/NasFanController.Tests/Infrastructure/SshConnectionManagerTests.cs` — covers RES-01, RES-02, RES-06 (ConnectionStateChanged)
- [ ] New test methods in `tests/NasFanController.Tests/Hardware/HardwareStartupValidatorSshTests.cs` — covers RES-06 (ClearError via subscription)
- [ ] New test methods in existing or inline `StartupStatusTests` — covers `ClearError()` method

`FakeSshClientAdapter` (in `SshConnectionManagerTests.cs`) needs extension to support `BeginRetryLoopAsync` and `ConnectionStateChanged`. The existing fake already fires `ErrorOccurred` — extend it with:
- `SimulateConnectSuccess()` / `SimulateConnectFailure(Exception)` for controlling `ConnectAsync` behavior across retry attempts
- `ConnectionStateChanged` event pass-through or capture

---

## Security Domain

This phase adds no authentication logic, credential handling, or new network surface. SSH.NET 2025.0.0 handles all cryptographic operations. ASVS categories do not add new controls for this phase.

| ASVS Category | Applies | Standard Control |
|---------------|---------|-----------------|
| V2 Authentication | no — no auth logic added | SSH.NET PasswordAuthenticationMethod (unchanged) |
| V3 Session Management | no — connection lifecycle is reconnect, not session token | existing keep-alive pattern |
| V4 Access Control | no | N/A |
| V5 Input Validation | no — retry loop takes no external input | N/A |
| V6 Cryptography | no — no new crypto | SSH.NET handles transport |

---

## Sources

### Primary (HIGH confidence)

- `src/NasFanController/Infrastructure/SshConnectionManager.cs` — full source read [VERIFIED: codebase]
- `src/NasFanController/Infrastructure/ISshConnectionManager.cs` — full source read [VERIFIED: codebase]
- `src/NasFanController/Infrastructure/ISshClientAdapter.cs` — full source read [VERIFIED: codebase]
- `src/NasFanController/Hardware/HardwareStartupValidator.cs` — full source read [VERIFIED: codebase]
- `src/NasFanController/Services/StartupStatus.cs` — full source read [VERIFIED: codebase]
- `src/NasFanController/Program.cs` — DI registrations confirmed [VERIFIED: codebase]
- `tests/NasFanController.Tests/Infrastructure/SshConnectionManagerTests.cs` — existing test patterns [VERIFIED: codebase]
- `tests/NasFanController.Tests/Hardware/HardwareStartupValidatorSshTests.cs` — existing test patterns [VERIFIED: codebase]
- `tests/NasFanController.Tests/Services/SafetyLifecycleServiceTests.cs` — TestHostApplicationLifetime helper [VERIFIED: codebase]
- `.planning/phases/05-ssh-resilience-core/05-CONTEXT.md` — locked decisions [VERIFIED: codebase]
- `.planning/REQUIREMENTS.md` — RES-01, RES-02, RES-06 requirements [VERIFIED: codebase]
- `dotnet test` live run — 118 tests passing [VERIFIED: live run 2026-04-12]

### Secondary (MEDIUM confidence)

- `System.Threading.Interlocked` BCL documentation — CompareExchange(ref int, int, int) signature [ASSUMED from training — extremely stable API]

---

## Metadata

**Confidence breakdown:**
- Standard stack: HIGH — all packages verified from csproj; no new packages
- Architecture: HIGH — patterns derive directly from codebase reading; no external speculation
- Pitfalls: HIGH — derived from direct code analysis of the existing implementation's gaps

**Research date:** 2026-04-12
**Valid until:** 2026-05-12 (stable .NET BCL patterns; SSH.NET 2025.0.0 version locked)
