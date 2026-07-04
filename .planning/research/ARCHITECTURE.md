# Architecture Research: v1.2 Startup Reliability & Power-Cycle Survival

**Domain:** ASP.NET Core / Blazor Server hosted-service lifecycle, integrated fix (not a rewrite)
**Researched:** 2026-07-04
**Confidence:** MEDIUM (hosted-service ordering facts cross-checked against two independent search passes converging on Microsoft Learn / dotnet-runtime source behavior; codebase facts are HIGH — read directly from source)

> Note: this file supersedes the 2026-03-03 ARCHITECTURE.md written for v1.0, which described a FastAPI-based design that was superseded by the current ASP.NET Core / Blazor Server + SSH.NET stack shipped in v1.0–v1.1. This revision is scoped to the v1.2 reliability fix and reflects the actual, current codebase.

## Summary

The crash loop has one root cause with two blast-radius points, plus one coverage gap:

1. **Root cause:** `HardwareStartupValidator.StartAsync` (registered 1st) writes back the PWM value to verify write access *before* anything has put the fan into manual mode. `SafetyLifecycleService.StartAsync` (registered 2nd) only *registers* an `ApplicationStarted` callback — it does not itself set `pwm_enable=1`. `IHostApplicationLifetime.ApplicationStarted` fires **only after every hosted service's `StartAsync` has returned**, i.e. strictly after the validator's probe already ran. So the probe always executes while the fan is still in automatic mode (`pwm_enable=2`) → the kernel driver rejects the PWM write → EBUSY.
2. **Blast radius #1 (crash):** the EBUSY write surfaces from `SshConnectionManager.RunCommandAsync` as `InvalidOperationException` (non-zero exit code). `HardwareStartupValidator.ProbePwmPath` only catches `UnauthorizedAccessException` and `IOException` — types the SSH-backed reader never actually throws. The `InvalidOperationException` is uncaught, escapes `StartAsync`, and (per Generic Host semantics) aborts host startup → Docker restarts the container → same sequence repeats → crash loop.
3. **Coverage gap (power-cycle):** `HardwareStartupValidator` subscribes to `ISshConnectionManager.ConnectionStateChanged` **only** inside the two initial-connect-failure `catch` blocks, and unsubscribes itself the first time it observes `connected == true`. If SSH connects fine at startup and later drops/reconnects (NAS reboot, QNAP power cycle) — or if the container itself is what restarts on power-on (co-located deployment) — nothing re-enables manual mode or re-validates paths on that reconnect. hwmon indices (`/sys/class/hwmon/hwmonN`) are not guaranteed stable across a reboot, so a configured path can silently point at the wrong chip, or simply vanish, after power-on.

The fix does not require new hosted services, new DI wiring order, or a rewrite. It requires: (a) moving "enable manual mode" to execute synchronously, in-line, *before* the probe, inside the same `StartAsync` that will use it; (b) widening/hardening the validator's exception handling so failures are recorded to `StartupStatus` instead of escaping; (c) making the existing reconnect-notification path permanent and re-entrant so it also triggers the same "enable manual mode + re-probe" routine.

## Lifecycle Ordering Facts (verified)

- `Host.StartAsync` awaits every registered `IHostedService.StartAsync` **sequentially, in registration order**. In this project that order is: `HardwareStartupValidator` → `SafetyLifecycleService` → `MonitoringService` (Program.cs lines 123, 131, 137).
- `IHostApplicationLifetime.ApplicationStarted` fires **only after all `StartAsync` calls have returned** — including ones registered after the callback owner. This means `SafetyLifecycleService`'s `ApplicationStarted` callback is *guaranteed* to run after `HardwareStartupValidator.StartAsync` has already finished (or crashed). It can never be the mechanism that makes manual mode precede the validator's probe. This is a structural fact, not a timing race — reordering hosted-service registration cannot fix it either, because the callback is deferred by design regardless of registration order.
- `BackgroundService.StartAsync` (used by `MonitoringService`) is the one exception to "await before returning": it starts `ExecuteAsync` and returns without awaiting the loop. That loop can therefore begin running while later `StartAsync` calls (or `ApplicationStarted` callbacks) are still pending. This is safe here because `MonitoringService.SampleAsync` only *reads* sysfs and already catches all exceptions — it does not write PWM.
- An unhandled exception thrown from any `IHostedService.StartAsync` (not `BackgroundService.ExecuteAsync` — a different, unrelated exception-handling path) aborts the Generic Host's startup sequence. There is no separate "policy" governing this the way `BackgroundServiceExceptionBehavior` governs post-startup `ExecuteAsync` exceptions; `StartAsync` exceptions always propagate.
- Consequence for this codebase: `HardwareStartupValidator` is the *only* place structurally guaranteed to run before its own probe and before `ApplicationStarted`. It is therefore the correct — and only reliable — place to both enable manual mode and to guarantee it never crashes the host.

Sources: [Background tasks with hosted services in ASP.NET Core — Microsoft Learn](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/host/hosted-services), [.NET Generic Host — Microsoft Learn](https://learn.microsoft.com/en-us/dotnet/core/extensions/generic-host), [Controlling IHostedService execution order in ASP.NET Core 3.x — Andrew Lock](https://andrewlock.net/controlling-ihostedservice-execution-order-in-aspnetcore-3/), [BackgroundService.StartAsync() should await ApplicationStarted — dotnet/runtime#61967](https://github.com/dotnet/runtime/issues/61967), [Don't swallow IHostedService.StartAsync exceptions — dotnet/aspnetcore#5900](https://github.com/dotnet/aspnetcore/issues/5900).

## Recommended Integration

Single guiding principle: **`HardwareStartupValidator` becomes the one place that both "ensures manual mode" and "validates hardware", and it is invoked both at startup and on every SSH reconnect.** `SafetyLifecycleService` keeps its existing, unrelated responsibility (restore automatic mode on shutdown) unchanged.

### Modified: `src/NasFanController/Hardware/HardwareStartupValidator.cs`

- **New constructor dependency:** `IFanControlService` (already registered as a singleton in `Program.cs`, no DI ordering change needed — singleton *registration* order does not affect resolvability, only `IHostedService.StartAsync` *execution* order is registration-order-sensitive). Reuses the existing `SetManualAsync()` method instead of writing sysfs a third time.
- **New method `EnsureHardwareReadyAsync(CancellationToken)`** — extracted from the current `StartAsync` body, containing, in order:
  1. **Step 0 (new): enable manual mode.** Call `_fanControl.SetManualAsync(ct)` wrapped in its own `try/catch (Exception)`. On failure: log a warning and continue to probing anyway (the probe's own EBUSY-aware catch, below, will then surface a clear "fan is in automatic mode" message instead of crashing) — do not treat this as fatal on its own, since `PwmEnablePath` is documented as optional.
  2. **Step 1 (existing, unchanged): the sysfs path probes** (`ProbeReadablePath` for temp/fan, `ProbePwmPath` for PWM, existence-only check for `PwmEnablePath`).
  3. Existing aggregation of `errors` into `StartupStatus.SetError(...)` / clear, unchanged.
- **Exception-surface fix in `ProbeReadablePath` and `ProbePwmPath`:** add `catch (InvalidOperationException ex)` alongside the existing `UnauthorizedAccessException`/`IOException` catches. This is the exception type `SshConnectionManager.RunCommandAsync` actually throws for a non-zero remote exit code (`printf ... > path` failing) and the one `SshSysfsReader` throws when SSH is disconnected — the two exception types currently caught are never thrown by the SSH-backed reader, so today's catch clauses are effectively dead code for this transport. In `ProbePwmPath`'s write-back catch specifically, pattern-match `ex.Message` for `"busy"` (case-insensitive) to emit the actionable message: *"PWM write rejected — fan appears to be in automatic mode (pwm_enable=2). Enable manual mode or check Hardware__PwmEnablePath."* Any other `InvalidOperationException` message falls through to the existing generic "IO error writing PWM path" wording extended to name the exception.
- **Top-level safety net in `StartAsync`:** wrap the call to `EnsureHardwareReadyAsync` in one more `catch (Exception ex)` that records to `StartupStatus` and returns normally instead of rethrowing. This is the concrete, minimal guarantee that *no* exception type — anticipated or not — can ever again abort the host from this service. Specific catches (auth failure, socket failure, EBUSY, permission-denied) remain for good messages; the top-level catch is the backstop for everything else, satisfying "non-fatal probe/command failures, but genuine misconfiguration stays visible" (visible = still logged + shown in `StartupStatus`, just not fatal).
- **Reconnect wiring:** subscribe `_ssh.ConnectionStateChanged += OnSshConnectionStateChanged` **unconditionally**, once, near the top of `StartAsync` (before calling `ConnectAsync`) — not only inside the two failure `catch` blocks as today. Never unsubscribe. Change `OnSshConnectionStateChanged` to, on `connected == true`, `await EnsureHardwareReadyAsync(CancellationToken.None)` inside a try/catch (it is an event handler — effectively `async void` — so an unhandled exception here would crash the process the same way; this must never rethrow), then update `StartupStatus` based on the outcome. This makes every future reconnect — whether from the initial-failure retry loop or from a later `SshConnectionManager.OnErrorOccurred`-triggered mid-run retry loop — re-run the exact same "enable manual mode, then re-probe" sequence used at cold start. This is what closes the "survive QNAP power cycle" gap: today nothing re-validates or re-enables manual mode after a successful mid-run reconnect at all.

### Unmodified: `src/NasFanController/Services/SafetyLifecycleService.cs`

No change required. Its `ApplicationStarted` write of `pwm_enable=1` becomes a harmless, idempotent duplicate of the validator's Step 0 (defense in depth) — it can never run early enough to prevent the validator's own probe, per the lifecycle facts above, so it must not be relied on as the primary fix. Its `ApplicationStopping` restore-to-automatic responsibility is untouched and orthogonal to this bug.

### Unmodified: `src/NasFanController/Infrastructure/SshConnectionManager.cs`

No change required. `ConnectionStateChanged` already fires correctly on both the initial-failure retry path and the mid-run `OnErrorOccurred` path; the gap was entirely on the subscriber side (`HardwareStartupValidator` only listening in two of its branches and unsubscribing after one use).

### Unmodified: `src/NasFanController/Detection/HwmonDetector.cs`, `Program.cs` hosted-service registration order

No reordering of `AddHostedService<...>()` calls is needed — the fix is inside `HardwareStartupValidator`, not in the sequence between services. Add the one new constructor parameter (`IFanControlService`) to the existing `AddHostedService<HardwareStartupValidator>()` registration; DI resolves it regardless of line position since `IFanControlService` is already registered as a singleton before `builder.Build()`.

## Reconnect / Power-Cycle Recovery

Two distinct recovery scenarios, both handled by the same `EnsureHardwareReadyAsync` entry point:

1. **Container restarts fresh** (crash-loop today, or a co-located TrueNAS-App deployment where the container dies when the NAS powers off and starts fresh when it powers back on). `HardwareStartupValidator.StartAsync` runs from scratch — same code path as first-ever startup. Fixed by Step 0 + the exception-surface fix above; no separate "restart" logic needed.
2. **Container stays up, only the SSH session drops** (NAS reboots while the app runs on a separate LAN machine — the deployment PROJECT.md describes as the default). `SshConnectionManager.OnErrorOccurred` → `BeginRetryLoopAsync` → on success, `ConnectionStateChanged(true)`. Fixed by making `HardwareStartupValidator` listen to that event permanently and re-run `EnsureHardwareReadyAsync` on every occurrence, not just the first.

**hwmon renumbering:** do **not** add automatic path re-detection/remapping as part of this milestone — that would require persisting original chip identity (e.g. the `name` file content read by `HwmonDetector.ProbeChip`) and re-running chip-scoring heuristics live inside the web app, which is a materially larger, separate feature (effectively embedding `HwmonDetector`'s logic into the running service) and conflicts with the "no rewrite, minimal change" constraint. The milestone requirement is to **tolerate** renumbering, i.e. not crash — which the existing `_sysfs.Exists()` check plus the non-fatal `StartupStatus` reporting already achieves once the crash bug above is fixed. The only recommended addition is a wording improvement: when `EnsureHardwareReadyAsync` runs from the *reconnect* path (as opposed to cold start) and a previously-known-good path now fails `Exists()`, append a note to the error text that hwmon indices can shift across a reboot and point at re-running `--detect`. This can be done by passing a `bool isReconnect` flag into `EnsureHardwareReadyAsync` purely for message wording — no behavioral branching required. Treat true automatic re-detection as a candidate for a future milestone, not v1.2.

## Non-Fatal Probe Strategy

| Failure | Exception type actually thrown (SSH transport) | Today caught? | Action |
|---|---|---|---|
| SSH auth failure at connect | `Renci.SshNet.Common.SshAuthenticationException` | Yes (`StartAsync`) | Unchanged — already non-fatal, sets `StartupStatus` |
| SSH connection refused at connect | `SocketException` | Yes (`StartAsync`) | Unchanged — already non-fatal, starts retry loop |
| Sysfs path missing | n/a (`_sysfs.Exists()` returns `false`, never throws) | Yes | Unchanged — already non-fatal |
| Remote read/write command fails (permission denied, EBUSY, bad path) | `InvalidOperationException` (from `SshConnectionManager.RunCommandAsync` on non-zero exit) | **No — this is the bug** | Add `catch (InvalidOperationException)` in `ProbeReadablePath`/`ProbePwmPath`; pattern-match message for `"busy"` to give the EBUSY/automatic-mode-specific actionable text |
| SSH disconnects between the `Exists()` check and the read/write call | `InvalidOperationException` ("SSH disconnected") from `SshSysfsReader` | **No** | Same catch as above handles this uniformly |
| Anything unanticipated | any `Exception` | No | Add one outer `catch (Exception)` around the call to `EnsureHardwareReadyAsync` in `StartAsync` as a backstop — logs and records to `StartupStatus`, never rethrows |

Genuine misconfiguration stays visible because every branch still writes a specific, descriptive message to `StartupStatus` (shown in the dashboard) and to the logger — "non-fatal" here means "does not throw out of `StartAsync`", not "silently ignored".

## Suggested Build Order

1. **Exception-surface fix in `HardwareStartupValidator`** (`ProbeReadablePath`, `ProbePwmPath`): catch `InvalidOperationException`, add EBUSY-specific message, add the outer `catch (Exception)` backstop around Step 2. This alone stops the crash loop even before the ordering fix lands, and is independently testable (mock `ISysfsReader`/`IFanControlService` to throw `InvalidOperationException`, assert `StartAsync` completes and `StartupStatus.HasError` is set).
2. **Move manual-mode enablement into the validator**: add `IFanControlService` constructor dependency, extract `EnsureHardwareReadyAsync`, call `SetManualAsync()` before the probes. Test: mock `IFanControlService`, assert `SetManualAsync` is invoked before any `ISysfsReader` probe call (verify call ordering with a sequence/mock).
3. **Permanent reconnect subscription**: subscribe to `ConnectionStateChanged` unconditionally at the top of `StartAsync`, never unsubscribe, re-run `EnsureHardwareReadyAsync` on `connected == true`. Test: simulate `ConnectionStateChanged` firing twice (initial connect + a later mid-run reconnect) and assert `EnsureHardwareReadyAsync`'s effects (manual-mode write, re-probe) happen both times.
4. **Reconnect-vs-coldstart message wording** for hwmon-renumbering tolerance (optional polish): thread an `isReconnect` flag through to the error text. Low priority, can be folded into step 3's tests.
5. **Coverage pass**: this cluster of changes (validator, exception handling, reconnect path) is exactly the kind of branch-heavy logic that raises coverage toward the ≥85% goal already in scope for v1.2 — sequence the new unit tests for steps 1–3 as their own PLAN.md items rather than a separate bolt-on phase.

## Sources

- [Background tasks with hosted services in ASP.NET Core — Microsoft Learn](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/host/hosted-services) — MEDIUM confidence (official docs, cross-checked)
- [.NET Generic Host — Microsoft Learn](https://learn.microsoft.com/en-us/dotnet/core/extensions/generic-host) — MEDIUM confidence
- [Controlling IHostedService execution order in ASP.NET Core 3.x — Andrew Lock](https://andrewlock.net/controlling-ihostedservice-execution-order-in-aspnetcore-3/) — MEDIUM confidence (well-known .NET community reference, corroborates ordering facts)
- [BackgroundService.StartAsync() should await ApplicationStarted — dotnet/runtime#61967](https://github.com/dotnet/runtime/issues/61967) — MEDIUM confidence (primary source repo issue confirming BackgroundService's non-awaited StartAsync)
- [Don't swallow IHostedService.StartAsync exceptions — dotnet/aspnetcore#5900](https://github.com/dotnet/aspnetcore/issues/5900) — MEDIUM confidence (primary source repo issue confirming StartAsync exceptions abort startup)
- Direct source reads (HIGH confidence): `Program.cs`, `HardwareStartupValidator.cs`, `SafetyLifecycleService.cs`, `FanControlService.cs`, `MonitoringService.cs`, `SshConnectionManager.cs`, `SshSysfsReader.cs`, `HwmonDetector.cs`, `.planning/PROJECT.md`

---
*Architecture research for: TrueNAS Fan Controller v1.2 (startup reliability & power-cycle survival)*
*Researched: 2026-07-04*
