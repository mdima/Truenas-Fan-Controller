---
phase: 07
status: findings
severity_counts:
  critical: 0
  high: 0
  medium: 3
  low: 0
  info: 3
reviewed_files: 7
reviewed_at: 2026-04-12T00:00:00Z
---

# Phase 7: Code Review Report — Dashboard Reconnect UI

**Reviewed:** 2026-04-12
**Depth:** standard
**Files Reviewed:** 7
**Status:** findings

## Summary

Seven files were reviewed covering the SSH connection manager interface and implementation,
dashboard layout and index page components, CSS styles, and two bUnit test suites.

The overall implementation is solid. The reconnect banner lifecycle (retrying / connected
confirmation / auth-failed), the connection-dot third state in the header, the card dimming,
and the 2.5-second confirmation timer all follow established project patterns correctly.
Event subscription and disposal are properly paired in both components. The CSS animations
are scoped and self-contained.

Three medium-severity issues were found — two are thread-safety/Blazor-context concerns
and one is a resource lifecycle problem. Three informational items cover dead code and
silent error swallowing. No critical or high-severity issues were found.

---

## Medium Issues

### MD-01: `StateHasChanged()` called without synchronization context after `await`

**File:** `src/NasFanController/Pages/Index.razor:258`

**Issue:**
In `OnSliderInput`, line 247 calls `StateHasChanged()` synchronously — that is safe because
execution is still on Blazor's synchronization context at that point. However, after
`await Task.Delay(500, ct)` on line 256, the continuation may resume on a thread-pool thread
(Blazor Server does not guarantee that the synchronization context is preserved across all
`await` points inside event handlers). The call to `StateHasChanged()` on line 258 and the
call at line 261 via `await InvokeAsync(StateHasChanged)` — the latter is already correct,
but line 258 is bare.

**Fix:** Wrap the bare `StateHasChanged()` at line 258 in `InvokeAsync`:

```csharp
// Before (line 258):
StateHasChanged();

// After:
await InvokeAsync(StateHasChanged);
```

The same applies to the implicit continuation at line 264 in the catch block if
`_isApplying = false` ever needs a UI refresh (currently the flag is unused — see IN-01).

---

### MD-02: Timer callback mutates component field on thread-pool thread

**File:** `src/NasFanController/Pages/Index.razor:153-157`

**Issue:**
The `System.Threading.Timer` callback fires on a thread-pool thread. Inside the callback,
`_reconnectedConfirmation = false` is written on line 155 directly, outside Blazor's
synchronization context, before `InvokeAsync` is entered. This is a data race: the Blazor
render loop could be reading `_reconnectedConfirmation` at the same time the timer fires
and sets it to `false`.

```csharp
_confirmationTimer = new Timer(_ =>
{
    _reconnectedConfirmation = false;          // line 155 — off-context write
    InvokeAsync(StateHasChanged);              // line 156 — correct dispatch
}, null, Timeout.Infinite, Timeout.Infinite);
```

**Fix:** Move the field mutation inside the `InvokeAsync` lambda so it executes on the
Blazor synchronization context:

```csharp
_confirmationTimer = new Timer(_ =>
{
    InvokeAsync(() =>
    {
        _reconnectedConfirmation = false;
        StateHasChanged();
    });
}, null, Timeout.Infinite, Timeout.Infinite);
```

---

### MD-03: `BeginRetryLoopAsync` launched with `CancellationToken.None` in error handler

**File:** `src/NasFanController/Infrastructure/SshConnectionManager.cs:179`

**Issue:**
`OnErrorOccurred` calls `BeginRetryLoopAsync(CancellationToken.None)`. This means the
retry loop is not tied to the application's lifetime. When the host begins graceful shutdown
and cancels the hosted service token, this background loop will continue attempting
reconnection until the process is forcibly terminated. On a fast machine this may be benign,
but on a slow connection with a long `RetryDelay` (default 60 seconds) the shutdown stalls
for up to 60 seconds.

```csharp
private void OnErrorOccurred(object? sender, Exception ex)
{
    _isConnected = false;
    _logger.LogWarning(ex, "SSH connection error — scheduling reconnect");
    ConnectionStateChanged?.Invoke(this, false);
    _ = BeginRetryLoopAsync(CancellationToken.None);   // line 179 — ignores app lifetime
}
```

**Fix:** Store the application lifetime cancellation token (passed to `BeginRetryLoopAsync`
by the hosted service) and use it here:

```csharp
// Add a field:
private CancellationToken _appLifetime = CancellationToken.None;

// In BeginRetryLoopAsync, capture it:
public async Task BeginRetryLoopAsync(CancellationToken ct)
{
    _appLifetime = ct;
    // ... existing body unchanged
}

// In OnErrorOccurred:
_ = BeginRetryLoopAsync(_appLifetime);
```

Alternatively, inject `IHostApplicationLifetime` and use
`_appLifetime.ApplicationStopping` directly.

---

## Info Items

### IN-01: `_isApplying` flag is set but never consumed by the template

**File:** `src/NasFanController/Pages/Index.razor:144, 257, 260, 264`

**Issue:**
`_isApplying` is declared (line 144), set to `true` before `SetPwmAsync` (line 257), set
back to `false` after (line 260), and reset in the catch (line 264). `StateHasChanged()` is
called after each transition. However, no element in the template reads or uses
`_isApplying` — no button is disabled, no spinner is shown, no CSS class is toggled based
on it. The flag and the `StateHasChanged()` calls that are solely for its benefit are dead
code.

**Fix:** Either wire `_isApplying` into the template (e.g., disable the slider and apply
button during an in-flight write, which would also prevent concurrent writes), or remove the
field entirely. Removing it also eliminates the unnecessary `StateHasChanged()` call at
line 258.

---

### IN-02: `ComputeBackoffDelays` is a dead public method

**File:** `src/NasFanController/Infrastructure/SshConnectionManager.cs:164-172`

**Issue:**
`ComputeBackoffDelays` is a `public static` method that generates an exponential backoff
sequence (2s, 4s, 8s... capped at 30s). It is never called anywhere in the production code —
`RetryDelay` is a fixed `TimeSpan` of 60 seconds (line 50). The method appears to be a
precursor to a variable-backoff implementation that was not completed or was superseded.

**Fix:** If variable backoff is not planned, remove the method. If it is intended for a
future iteration, mark it `internal` (it should not be part of the public API surface) and
add a comment tying it to the backlog item, or add a `// TODO:` note referencing when it
will be wired in.

---

### IN-03: Silent swallowing of initial PWM and fan-mode read failures

**File:** `src/NasFanController/Pages/Index.razor:172-188`

**Issue:**
Two bare `catch {}` blocks in `OnInitializedAsync` swallow exceptions from
`GetPwmEnableAsync` and `GetCurrentPwmAsync` with no logging. If the SSH session is
unexpectedly in a bad state at startup, the component silently defaults to
`_isAutoMode = false` and `_sliderValue = 128`. A user debugging a startup anomaly will
find no trace of what went wrong.

```csharp
catch
{
    _isAutoMode = false;    // line 178 — no log
}
// ...
catch { }                   // line 187 — completely silent
```

**Fix:** Log the exception at `Warning` or `Debug` level. Blazor components can use
`ILogger` via `[Inject]`, or the existing pattern of ignoring transient SSH errors during
initialization is acceptable if `Information`-level suppression is intentional — but the
intent should be documented with a comment:

```csharp
catch (Exception ex)
{
    _logger.LogWarning(ex, "Could not read initial fan mode; defaulting to manual");
    _isAutoMode = false;
}
```

---

## Out of Scope (noted for awareness)

- **CSS accessibility:** The pulse animation on `.reconnect-pulse-dot` and
  `.dot-reconnecting` has no `prefers-reduced-motion` media query guard. This is a
  UX/accessibility consideration, not a bug, and is out of v1 scope.

- **`_isConnected` initialized to `true` (line 134):** Index.razor initializes
  `_isConnected = true` unconditionally, then reads `SshManager.IsConnected` at the end of
  `OnInitializedAsync` (line 168). If the component renders before `OnInitializedAsync`
  completes, there is a brief window where the UI shows "connected" even if the service
  is not. This is cosmetic and self-corrects within one render cycle.

---

_Reviewed: 2026-04-12_
_Reviewer: Claude (gsd-code-reviewer)_
_Depth: standard_
