# Pitfalls Research — v1.2 Startup Reliability & Coverage

**Domain:** .NET 10 Blazor Server app controlling TrueNAS fan hardware over SSH via sysfs/hwmon; targeted fixes are startup-ordering (EBUSY), non-fatal hardware probing, QNAP power-cycle survival, and raising test coverage from ~75% to ≥85%.
**Researched:** 2026-07-04
**Confidence:** HIGH for pitfalls grounded directly in the current codebase (verified by reading source); MEDIUM for general ASP.NET Core hosting semantics (cross-checked against Microsoft Learn + community sources); LOW/MEDIUM for generic Linux hwmon driver behavior (driver-specific, not uniformly documented).

Every pitfall below marked **[CODE-CONFIRMED]** was verified by reading the actual v1.1 source in this repo (`src/NasFanController/Hardware/HardwareStartupValidator.cs`, `src/NasFanController/Infrastructure/SshConnectionManager.cs`, `src/NasFanController/Services/SafetyLifecycleService.cs`, `src/NasFanController/Hardware/SshSysfsReader.cs`, `src/NasFanController/Program.cs`) and the existing tests in `tests/NasFanController.Tests/`. These are not hypothetical — they are the actual defects v1.2 must fix, plus the actual test gaps that let them ship.

---

## Critical Pitfalls

### A. Sysfs / hwmon / PWM Traps

### Pitfall A1: Startup PWM Write-Back Probe Runs Before Manual Mode Is Enabled (the EBUSY bug) [CODE-CONFIRMED]

**What goes wrong:**
`HardwareStartupValidator` (an `IHostedService`) reads the PWM path and writes the same value back to verify write access (`ProbePwmPath`, `HardwareStartupValidator.cs:181-220`). `SafetyLifecycleService` (also an `IHostedService`) sets `pwm1_enable=1` (manual mode), but only inside a callback registered on `IHostApplicationLifetime.ApplicationStarted` (`SafetyLifecycleService.cs:35,43-61`). In the ASP.NET Core Generic Host, all registered `IHostedService.StartAsync` methods run sequentially in DI registration order, and `ApplicationStarted` fires only after every `StartAsync` has returned. `Program.cs` registers `HardwareStartupValidator` (line 123) *before* `SafetyLifecycleService` (line 131). So the write-back probe executes and completes *before* manual mode is ever set — while the fan is still under automatic/firmware control — and the write is rejected.

**Why it happens:**
Two independent hosted-service lifecycle hooks (`StartAsync` vs. `ApplicationStarted.Register`) look like they run "at startup" but fire at two different points in the host's sequential startup pipeline, and DI registration order silently decides which "startup" logic wins. Nothing in either class signals this dependency to the reader.

**How to avoid:**
Either (a) set manual mode as the *first* step inside `HardwareStartupValidator.StartAsync`, before `ProbePwmPath` runs (folding the mode switch into the same hosted service that does the probe), or (b) re-register `SafetyLifecycleService` before `HardwareStartupValidator` in `Program.cs` AND change its manual-mode write to occur in `StartAsync` itself rather than deferred to `ApplicationStarted` (since `ApplicationStarted` fires too late for this purpose regardless of registration order). Do not rely on registration order alone as the only signal of this dependency — add an explicit code comment and an integration test that fails if the order regresses.

**Warning signs:**
- PWM write-back probe fails intermittently only on a cold container start, but a manual PWM write from the dashboard (post-startup) succeeds.
- Logs show `PWM write failed` / IO error immediately after `SSH connected` but before `Fan control set to manual mode`.
- `docker logs` shows a crash-restart loop correlated with `Fan control set to manual mode` appearing *after* the PWM-probe failure line, not before.

**Phase to address:** Startup-ordering fix phase (the first v1.2 phase — this is the headline defect).

---

### Pitfall A2: Too-Narrow Exception Catch on the PWM Write-Back Probe Lets EBUSY Crash the Host [CODE-CONFIRMED]

**What goes wrong:**
`SshSysfsReader.WriteAsync` runs `printf '%s' 'value' > path` over SSH and calls `RunCommandAsync`, which throws `InvalidOperationException` when the remote shell command exits non-zero (`SshConnectionManager.cs:99-101`) — this is exactly what happens when the shell redirect fails with `EBUSY` while the fan is in automatic mode. But `HardwareStartupValidator.ProbePwmPath` only catches `UnauthorizedAccessException` and `IOException` (`HardwareStartupValidator.cs:211-219`) — never `InvalidOperationException`. When the EBUSY write-back fails, the `InvalidOperationException` propagates unhandled out of `HardwareStartupValidator.StartAsync`. An exception thrown from `IHostedService.StartAsync` fails host startup entirely (not just this one service) — under Docker this manifests as the exact crash-restart loop described in the milestone goal, with **no** actionable message ever reaching `StartupStatus`/the dashboard, because the code path that would set `StartupStatus.SetError(...)` is never reached.
This is a textbook case of "SSH failures surface as a different exception type than the code expects" — nothing in this app's transport layer throws `IOException` for a failed *remote* command; `IOException`/`UnauthorizedAccessException` are what a *local* filesystem would throw, but the app talks to sysfs exclusively through SSH shell commands that fail via `InvalidOperationException`.

**Why it happens:**
The catch clauses were written assuming local-filesystem-style exceptions (a natural assumption given the method names like "PWM write failed: is read-only"), but the actual I/O path is `SshSysfsReader` over SSH, which deliberately normalizes every failure — auth, disconnect, non-zero exit — into `InvalidOperationException`. The exception vocabulary of the transport layer was never reconciled with the exception vocabulary the caller catches.

**How to avoid:**
Catch `InvalidOperationException` explicitly wherever `ISysfsReader` calls are made from a hosted service `StartAsync`/`ExecuteAsync`, or (better) have `SshSysfsReader` throw purpose-built exception types (e.g. a `SysfsWriteException` carrying the exit code and stderr) so callers don't have to guess the transport's exception taxonomy. At minimum, add a final `catch (Exception ex)` fallback in every hosted-service `StartAsync` path that would otherwise let an exception propagate and crash the host — log it and report to `StartupStatus` rather than letting the host die. Never let any hosted-service `StartAsync` throw silently past its own try/catch; a hosted service crashing at startup is a full-application-restart event, not a per-service failure.

**Warning signs:**
- Grep for `catch (IOException)` / `catch (UnauthorizedAccessException)` anywhere the call underneath goes through `ISshConnectionManager`/`SshSysfsReader` — these will never trigger on the real transport's failure mode.
- Container restarts (`docker ps` shows restart count climbing) with no corresponding entry in the dashboard's `StartupStatus`.
- Unit tests exist for the `UnauthorizedAccessException` and `IOException` branches of `ProbePwmPath` but none for `InvalidOperationException` — a red flag that the exception vocabulary was tested against the wrong contract (see Pitfall D2).

**Phase to address:** Startup-ordering fix phase (fix the catch clause and, ideally, the exception vocabulary) — this pitfall and A1 are two sides of the same bug and should be fixed and tested together.

---

### Pitfall A3: Fan Reasserts Automatic Mode at Runtime, Not Just at Startup

**What goes wrong:**
`SafetyLifecycleService` sets manual mode once at `ApplicationStarted` and restores automatic mode once at `ApplicationStopping`. Nothing re-asserts manual mode during the running lifetime of the app. If TrueNAS's own thermal daemon, a firmware watchdog, or a QNAP EC power event resets `pwm1_enable` back to automatic while the app is running (a documented behavior on some embedded-controller/`qnap-*` drivers, and also expected any time the physical host power-cycles while the container survives — see Pitfall C3), subsequent PWM writes from `FanControlService.SetPwmAsync` will silently succeed or silently fail depending on driver semantics, with no user-visible indication that manual control has been lost.

**Why it happens:**
The mental model "set manual mode once at startup, restore automatic once at shutdown" assumes the mode is sticky for the life of the process. On real hardware, and especially across a host power event that the *app container* does not itself restart through, that assumption does not hold.

**How to avoid:**
Before (or alongside) each `SetPwmAsync` write, check `GetPwmEnableAsync()` and re-assert manual mode if it has drifted back to automatic, or at minimum log a warning and surface a dashboard flag ("Fan reverted to automatic mode externally") so the discrepancy isn't silently swallowed. Re-run the manual-mode-set step as part of the SSH-reconnect success path (see Pitfall C3), not only once at process start.

**Warning signs:**
- Fan slider changes in the dashboard appear to succeed (`SetPwmAsync` returns) but RPM doesn't track the change.
- `GetPwmEnableAsync()` returns `2` (or another automatic-mode value) sometime after startup without any code path having written it.

**Phase to address:** Power-cycle-survival phase (the recovery/reconnect path is exactly where this needs to be re-asserted).

---

### B. ASP.NET Core / .NET Hosting Traps

### Pitfall B1: `IHostedService.StartAsync` Throwing Kills the Whole Host, Not Just That Service [CODE-CONFIRMED — see A2]

**What goes wrong:** Covered in detail in A2; stated generically here because it is a pattern, not a one-off bug. Any future hosted service added to this app (there are already three: `HardwareStartupValidator`, `SafetyLifecycleService`, `MonitoringService`) that lets an exception escape `StartAsync` will produce the exact same Docker crash-restart-loop symptom, regardless of which sysfs path or SSH call triggered it.

**Prevention:** Adopt a project-wide rule: every `IHostedService.StartAsync` body must be wrapped so that *no* exception can escape it — catch broadly at the outer boundary (after handling specific cases for good error messages), log, and record to `StartupStatus`, then return normally so the host keeps running and the dashboard can display the problem (this is literally the "non-fatal hardware probe failures" requirement in the v1.2 goal, generalized to a coding standard rather than a one-time fix).

**Warning signs:** Any hosted-service `StartAsync` method whose outermost statement is not inside a try/catch, or whose catch list doesn't end in a catch-all before rethrow/return.

**Phase to address:** Non-fatal probe failures phase.

---

### Pitfall B2: Fire-and-Forget Reconnect Loop Started with `CancellationToken.None` Ignores Shutdown [CODE-CONFIRMED]

**What goes wrong:**
`SshConnectionManager.OnErrorOccurred` reacts to a dropped connection by calling `_ = BeginRetryLoopAsync(CancellationToken.None)` (`SshConnectionManager.cs:174-180`). If the SSH connection drops *while the application is shutting down* (e.g. mid-`docker stop`, or exactly during a QNAP power-off event that also happens to coincide with a container restart), this spawns a retry loop that has no way to observe `IHostApplicationLifetime.ApplicationStopping` and will keep retrying — and keep calling `Task.Delay(RetryDelay, CancellationToken.None)`, which also never cancels — for up to the full `RetryDelay` (60 s in production) after the host has otherwise finished stopping. This is a background task leak: nothing awaits it, nothing can cancel it, and it holds a reference to `_client`/`_semaphore`, which may already be disposed by the time it runs (`SshConnectionManager.Dispose()` disposes `_client` and `_semaphore` — a `RunCommandAsync`/`ConnectAsync` racing against `Dispose()` during shutdown, from an unreferenced retry task, is an unguarded object-disposal race).

**Why it happens:**
`OnErrorOccurred` is an event handler with no access to `IHostApplicationLifetime` (it's on `SshConnectionManager`, a plain singleton, not a hosted service), so `CancellationToken.None` was presumably used because "there's nothing else available." The correct token needs to be threaded in.

**How to avoid:**
Give `SshConnectionManager` a way to observe the host's stopping token — either inject `IHostApplicationLifetime` directly, or have the singleton expose a `SetShutdownToken(CancellationToken)` called once from a hosted service's `StartAsync`, and use that token (not `CancellationToken.None`) in `OnErrorOccurred`'s call to `BeginRetryLoopAsync`. Guard `Dispose()` so it doesn't race a concurrently-running retry attempt (e.g. via `Interlocked` state or a `CancellationTokenSource` cancelled and awaited before disposal).

**Warning signs:**
- `docker stop` takes close to the full grace period, or log lines appear *after* "Application is shutting down" mentioning "SSH reconnected" or "retrying in".
- `ObjectDisposedException` in logs around shutdown time, originating from `RunCommandAsync`/`ConnectAsync`.

**Phase to address:** Power-cycle-survival phase (this is specifically triggered by connection loss, which is what that phase is about) — and should be covered by a dedicated shutdown-during-reconnect test (see D6).

---

### Pitfall B3: Sync-Over-Async (`.GetAwaiter().GetResult()`) in Lifetime Callbacks [CODE-CONFIRMED, self-flagged in code]

**What goes wrong:**
`SafetyLifecycleService.OnApplicationStarted`/`OnApplicationStopping` are synchronous `Action` callbacks registered via `IHostApplicationLifetime.ApplicationStarted.Register(...)` and call `_sysfs.WriteAsync(...).GetAwaiter().GetResult()` (`SafetyLifecycleService.cs:53-54, 73-74`). The existing code comment acknowledges this ("Register takes Action, async void is dangerous"). In ASP.NET Core there is no `SynchronizationContext` by default, so this specific call site is unlikely to deadlock today — but it is fragile: it blocks a thread-pool thread for the duration of a full SSH round-trip (network + remote shell exec), and if the underlying `RunCommandAsync`'s `Task.Run(...)` needs a free thread-pool thread while the pool is starved (e.g. many hosted services + Blazor Server circuits all competing under load), the block can extend arbitrarily. It also means `OnApplicationStopping`'s cleanup write has no explicit timeout — if the SSH connection is half-open (Pitfall C1), `GetResult()` can block shutdown indefinitely, working against graceful shutdown rather than for it.

**Why it happens:** `IHostApplicationLifetime.ApplicationStarted`/`ApplicationStopping` are `CancellationToken`s whose registered callbacks are `Action`, not `Func<Task>` — there's no first-class async hook for these specific events, which pushes developers toward sync-over-async.

**How to avoid:**
Bound the blocking call with a timeout (e.g. wrap the awaited task with `Task.WaitAsync(TimeSpan)` before calling `.GetAwaiter().GetResult()`, or run the write on `Task.Run(...).Wait(timeout)`), so a half-open SSH connection can't hang the whole shutdown sequence. Prefer implementing the manual-mode-set logic inside `StartAsync` itself (which is legitimately `async Task`) rather than in an `ApplicationStarted` callback — this also resolves Pitfall A1's ordering problem in the same change.

**Warning signs:** `docker stop` timing out and being SIGKILLed (exit code 137) instead of exiting cleanly within the grace period; a single slow/hung SSH write blocking unrelated shutdown work.

**Phase to address:** Startup-ordering fix phase (fold into the A1 fix, since moving this logic into `StartAsync` addresses both issues at once).

---

### C. Host Power-Cycle Traps

### Pitfall C1: Half-Open SSH Connection Hangs All Fan Control and Monitoring Commands [CODE-CONFIRMED]

**What goes wrong:**
`SshConnectionManager.RunCommandAsync` serializes every command through a single `SemaphoreSlim(1,1)` (`SshConnectionManager.cs:20, 94-108`) and calls `_client!.RunCommand(command)` with no explicit per-command timeout. `SetKeepAliveInterval(30s)` is configured, but SSH.NET keepalive detection requires one or more missed keepalive round-trips before it declares the connection dead and raises `ErrorOccurred` — meaning detection latency after an abrupt host power-off (no TCP FIN, no RST — just silence) can be tens of seconds to minutes depending on the OS-level TCP timeout stack, well beyond the 30 s interval alone. During that entire detection window, any in-flight or newly-issued `RunCommandAsync` call blocks on the semaphore/the underlying blocking `RunCommand`, and — because the semaphore only allows one command at a time — *every* subsequent command (`MonitoringService`'s next poll, a dashboard fan-speed change) queues up behind the hung one. The app looks "connected" (`_isConnected` stays true until `OnErrorOccurred` eventually fires) while being functionally dead.

**Why it happens:**
TCP alone cannot distinguish "host is gone" from "host is just slow" without either an explicit request timeout or a sufficiently aggressive keepalive; SSH.NET's `RunCommand` synchronous call has no timeout set, so it inherits whatever the OS socket timeout eventually does (which can be very long, or in some NAT/firewall setups, indefinite).

**How to avoid:**
Set an explicit command timeout via SSH.NET's `SshCommand.CommandTimeout` (exposed through `ISshClientAdapter`) so a hung command fails fast (e.g. 10-15 s) rather than blocking the shared semaphore indefinitely. On timeout, proactively mark `_isConnected = false` and trigger the retry loop rather than waiting for keepalive to notice. Consider lowering the keepalive interval and/or tracking consecutive keepalive failures explicitly so "host went dark mid power-off" is detected close to the interval, not several intervals later.

**Warning signs:**
- Dashboard readings freeze (last-updated timestamp stops advancing) for much longer than the 3-second poll interval, with no "reconnecting" banner shown yet.
- `MonitoringService.SampleAsync` calls pile up waiting on the semaphore (visible via a timeout/stopwatch instrumented in tests, or by observing that a single slow command blocks unrelated commands in an integration test).

**Phase to address:** Power-cycle-survival phase — this is the core mechanism by which "connection appears up but commands fail" needs to be fixed, not just detected in the UI.

---

### Pitfall C2: Reconnecting Too Early After Power-On Races the Host's Own Boot Sequence

**What goes wrong:**
When the QNAP host powers back on, its SSH daemon may accept TCP connections and authenticate before TrueNAS's own services (midclt, sysfs device nodes, the `it87`/hwmon driver load) have finished initializing. `BeginRetryLoopAsync`'s `ConnectAsync` only verifies the *SSH transport* connects — it does not verify that the *remote hardware* is ready. If reconnect succeeds while hwmon paths are not yet populated, whatever probe runs immediately after reconnect (see C3) will get spurious "path does not exist" failures that look like a persistent hardware problem rather than a transient one, and the fixed 60-second `RetryDelay` (`SshConnectionManager.cs:50`) is a coarse, non-adaptive interval that is not tuned to how long TrueNAS actually takes to finish booting.

**Why it happens:** SSH availability and application-level readiness are different signals; treating "TCP+auth succeeded" as "hardware is ready" conflates transport-layer and hardware-layer readiness.

**How to avoid:**
After SSH reconnects, re-run the same sysfs existence/readability probe used at startup (see C3) with its own short retry/backoff before declaring hardware validation failed — don't treat a single post-reconnect probe failure as final. Surface "SSH connected, waiting for hardware" as a distinct dashboard state from "hardware validation failed" so a slow boot doesn't look identical to a permanently broken path.

**Warning signs:** Immediately after a power-on, the dashboard briefly shows a hardware error that clears itself a few seconds later without any user or code intervention — a sign the probe ran too early rather than that hardware is actually broken.

**Phase to address:** Power-cycle-survival phase.

---

### Pitfall C3: Reconnect Success Never Re-Validates Hardware or Re-Asserts Manual Mode [CODE-CONFIRMED]

**What goes wrong:**
`HardwareStartupValidator.OnSshConnectionStateChanged` only does two things on reconnect: clear `StartupStatus`'s error and unsubscribe itself (`HardwareStartupValidator.cs:132-140`). It never re-runs `ProbeReadablePath`/`ProbePwmPath`. Meanwhile `SafetyLifecycleService`'s manual-mode-set logic is wired to `ApplicationStarted`, which fires exactly once per process lifetime — it never fires again on reconnect. So after a QNAP power-cycle where the *container itself* stays up and merely reconnects over SSH (the scenario the v1.2 goal explicitly calls out — "host on → graceful re-probe, tolerate hwmon renumbering and automatic mode"), the app will: (1) clear the error banner as if everything is fine, (2) keep using the exact same configured `HardwareOptions` paths even if the resolved `hwmonN` index has shifted after the host's reboot, and (3) never re-issue the `pwm1_enable=1` write, so the fan may silently sit in whatever mode the host booted into (per Pitfall A3). This is precisely the gap the v1.2 goal names ("tolerate hwmon renumbering and automatic mode") but the current reconnect path has *no* mechanism to do either.

**Why it happens:** The reconnect success handler was written to solve v1.1's problem (clear the "SSH is down" banner) and was never extended to also solve v1.2's problem (re-validate hardware state), because at the time it was written hardware re-validation wasn't in scope.

**How to avoid:**
On `ConnectionStateChanged(true)`, re-run the same probe/manual-mode-set sequence used at cold startup (ideally by extracting that sequence into a single reusable method called both from `StartAsync` and from the reconnect handler), rather than only clearing the error flag. If a probed path is missing post-reconnect (hwmon renumbered), report it distinctly (e.g. "Hardware path changed after reconnect — run --detect again") rather than silently clearing the banner as if nothing happened.

**Warning signs:** After simulating a power-cycle in a test (disconnect, then reconnect with a different mocked hwmon path result), the dashboard shows "connected, no errors" even though the configured PWM path is now wrong.

**Phase to address:** Power-cycle-survival phase — this is the phase's central requirement, not a side effect of it.

---

### Pitfall C4: Monitoring Failures Are Logged, Never Surfaced — "Non-Fatal" Silently Becomes "Invisible" [CODE-CONFIRMED]

**What goes wrong:**
`MonitoringService.SampleAsync` catches all exceptions and only calls `_logger.LogWarning` (`MonitoringService.cs:107-110`) — there is no path from a sampling failure to `StartupStatus` or any other dashboard-visible state. Combined with Pitfall C3 (reconnect clears the error banner unconditionally), a real ongoing hardware problem discovered only during monitoring (e.g. a path that exists but returns garbage after a driver reload) can persist indefinitely with the dashboard showing "connected, no errors" while every sample silently fails and the UI shows stale/no data.

**Why it happens:** "Don't crash on a bad sample" was the right instinct for resilience, but was implemented as "don't tell anyone either," which satisfies availability at the cost of observability — exactly the "non-fatal probe failures reported to dashboard" requirement the v1.2 goal calls for, but only half-built (the non-crashing half, not the reporting half).

**How to avoid:**
Track consecutive sample failures in `MonitoringService`; after N consecutive failures, push a distinct "hardware unreachable" state into `StartupStatus` (or a new dedicated status object) so the dashboard reflects it, and clear it on the next successful sample — don't rely solely on the SSH-connection-state signal, since a sample can fail for hardware reasons while SSH itself stays up.

**Warning signs:** Log file shows a string of `LogWarning("Failed to sample hardware...")` lines with no corresponding dashboard change; sparkline data goes flat/stale with no visual indicator that data is stale rather than genuinely steady.

**Phase to address:** Non-fatal probe failures phase.

---

### D. Test-Coverage Traps

### Pitfall D1: Over-Mocking `ISysfsReader` Hides the Exact Bug This Milestone Exists to Fix [CODE-CONFIRMED]

**What goes wrong:**
Every existing test around `HardwareStartupValidator` and `SafetyLifecycleService` mocks `ISysfsReader` directly with NSubstitute (`HardwareStartupValidatorSshTests.cs`, `SafetyLifecycleServiceTests.cs`). The mock is configured to return `Task.CompletedTask`/canned strings by default, and the exception-path tests only ever throw `UnauthorizedAccessException` or `IOException` (`HardwareStartupValidatorSshTests.cs:250-273`) — never `InvalidOperationException`, which is what the *real* implementation (`SshSysfsReader`) actually throws on a non-zero-exit remote command (the EBUSY case). Because the test suite mocks out the exact seam where the real transport's exception vocabulary diverges from what the caller expects, 100% "coverage" of `ProbePwmPath`'s catch blocks can be achieved while the actual production bug (A1/A2) is completely invisible to the suite — the mock simply never produces the failure mode that breaks production.

**Why it happens:** Mocking at the `ISysfsReader` interface boundary is the right level of abstraction for *most* tests (fast, no real SSH needed), but it means the interface's exception contract has to be tested against the real implementation somewhere, or the contract itself silently drifts from what callers assume.

**How to avoid:**
Add at least one test class that exercises `SshSysfsReader` + `SshConnectionManager` together against a `FakeSshClientAdapter` configured to return a non-zero exit status for the PWM write command (as `SshConnectionManagerTests.RunCommandAsync_Throws_WhenCommandExitStatusNonZero` already does at the `SshConnectionManager` level) and assert the exception type is `InvalidOperationException` — then add the missing test at `HardwareStartupValidatorSshTests` level: mock `ISysfsReader.WriteAsync` to throw `InvalidOperationException` for the PWM path and assert `StartupStatus.HasError` becomes true (currently this test does not exist — see D3). Document `ISysfsReader`'s exception contract explicitly (XML doc already states `InvalidOperationException` on the interface's `ReadAsync`/`WriteAsync` — `ISysfsReader.cs` doesn't currently declare this, only `SshSysfsReader`'s implementation does) so future callers know which exception types to expect regardless of implementation.

**Warning signs:** Any exception-path test that only ever throws types different from what the production implementation actually throws; 100% branch coverage on a catch block whose exception type is never triggered by the real code path being simulated.

**Phase to address:** Test-coverage phase, but the missing test case must be written as part of the startup-ordering fix phase (a regression test for A1/A2), not deferred.

---

### Pitfall D2: No Test Verifies Manual Mode Is Set *Before* the PWM Probe Runs [CODE-CONFIRMED]

**What goes wrong:**
`HardwareStartupValidatorSshTests` tests `HardwareStartupValidator` in isolation with a fully-mocked `ISysfsReader`/`ISshConnectionManager`; `SafetyLifecycleServiceTests` tests `SafetyLifecycleService` in isolation the same way. No test constructs both services together (as `Program.cs` does) and asserts the *order* of `_sysfs.WriteAsync(PwmEnablePath, "1", ...)` relative to the PWM write-back probe. Because each hosted service is unit-tested in isolation, the ordering bug that only exists at the *composition* level (both services registered in the same host, in a specific order) is structurally invisible to the current suite — it's not that the tests are wrong, it's that no test exists at the right level of granularity.

**Why it happens:** Ordering-dependent bugs across two `IHostedService` implementations require an integration-style test that constructs the host (or at least both services sharing one mocked `ISysfsReader`) — a level between "pure unit test" and "full Docker/SSH integration test" that the current suite skips entirely.

**How to avoid:**
Add a test that builds a minimal `IHost`/`WebApplicationFactory` (or, more cheaply, directly instantiates both services against one shared `ISysfsReader` mock recording call order) and asserts that a `WriteAsync(PwmEnablePath, "1", ...)` call is observed before any `WriteAsync`/`ReadAsync` call against `PwmPath`. This test should fail against the pre-fix v1.1 code and pass once A1 is fixed — that's the acceptance criterion for the whole milestone's headline bug.

**Warning signs:** Grep the test suite for any test with both `HardwareStartupValidator` and `SafetyLifecycleService` in the same test method — if none exists, this gap is present.

**Phase to address:** Startup-ordering fix phase (write this test as the primary success-criterion verification, ideally before implementing the fix — TDD-style regression test).

---

### Pitfall D3: Testing a Helper That Production Code Doesn't Actually Call — False Confidence in Backoff Behavior [CODE-CONFIRMED]

**What goes wrong:**
`SshConnectionManagerTests.ReconnectBackoff_ExponentialDelays_WithCap` asserts that `SshConnectionManager.ComputeBackoffDelays(5)` produces `2s, 4s, 8s, 16s, 30s` (`SshConnectionManagerTests.cs:84-95`). But `BeginRetryLoopAsync`'s actual retry loop (`SshConnectionManager.cs:112-158`) never calls `ComputeBackoffDelays` — it always waits the fixed `RetryDelay` (production default 60 s, `SshConnectionManager.cs:50`) between attempts. `ComputeBackoffDelays` is dead code from the production retry path's point of view. This test passes, contributes to line/branch coverage, and gives the impression that reconnect uses exponential backoff — but the app actually reconnects on a flat 60-second interval regardless of how many attempts have failed, which has real behavioral implications for Pitfall C2 (fixed interval isn't adaptive to how long a host takes to boot) that the test suite is blind to because it's testing a static helper, not the retry loop's actual behavior.

**Why it happens:** It's easier to unit-test a small pure function (`ComputeBackoffDelays`) than the actual async retry loop with real timing, so the pure function got tested and the actual loop's timing behavior did not — a classic "testing what's easy to test" substitution for "testing what the code actually does."

**How to avoid:**
Either wire `BeginRetryLoopAsync` to actually use `ComputeBackoffDelays` (if exponential backoff is the intended behavior — worth confirming against the "60-120s cycle" language in `PROJECT.md`'s validated requirements, which suggests the fixed-delay behavior may in fact be intentional), or delete/relabel `ComputeBackoffDelays` as an unused utility and stop treating its test as coverage of reconnect timing. Add a behavioral test that overrides `RetryDelay` to a short value (as the `internal` setter already allows) and asserts `BeginRetryLoopAsync` actually waits between the *specific* delay value used by the retry loop, on real (or `FakeTimeProvider`-driven) elapsed time — not a static helper.

**Warning signs:** Any test asserting behavior of a `public static`/pure helper method whose name suggests it drives runtime behavior (`ComputeBackoffDelays`, `Calculate*`, `Compute*`) without a companion test proving the async loop actually calls it.

**Phase to address:** Test-coverage phase — this is exactly the "testing implementation vs. behavior" trap named in the milestone's test-coverage goal.

---

### Pitfall D4: Losing Retry-Loop Tests to Tooling/Environment Divergence Without Anyone Noticing (v1.1's TEST-02/TEST-03) [CODE-CONFIRMED — known gap]

**What goes wrong:**
`MILESTONES.md` records that v1.1 lost `BeginRetryLoopAsync` retry-loop unit tests and an `Interlocked` idempotency-guard test during a "Windows worktree divergence," and both gaps (TEST-02, TEST-03) shipped unresolved. Looking at the current `SshConnectionManagerTests.cs`, there is still no test that: (a) drives `BeginRetryLoopAsync` through multiple failed attempts and a final success using `FakeSshClientAdapter`, or (b) proves the `Interlocked.CompareExchange` guard actually prevents two concurrent callers from both running the retry loop (which is exactly the situation `OnErrorOccurred` + an explicit external caller could create). `FakeSshClientAdapter.SimulateError` and `SetCommandResult` exist, but there's no `EnqueueConnectBehavior`-style helper to make `Connect()` fail N times then succeed — the missing helper is a large part of *why* these tests are hard to write and easy to lose again.

**Why it happens:** A test suite's gaps caused by tooling/merge issues, rather than a deliberate decision, are especially easy to silently reintroduce — there's no structural signal (a failing test, a coverage threshold on this specific file) that says "this used to be tested and no longer is."

**How to avoid:**
1. Add `EnqueueConnectBehavior(params (bool succeeds, Exception? ex)[] behaviors)` to `FakeSshClientAdapter` so `Connect()` can be scripted to fail N times then succeed, or fail permanently with a specific exception type.
2. Write the retry-loop test: assert `BeginRetryLoopAsync` retries on transient failure (using a short `RetryDelay` override), stops permanently on `SshAuthenticationException` (setting `IsAuthFailed`), and honors cancellation.
3. Write the idempotency test: call `BeginRetryLoopAsync` twice concurrently (or once directly and once via `OnErrorOccurred`) and assert only one actual reconnect attempt sequence runs (e.g. by counting `Connect()` invocations).
4. Set a per-file/per-class coverage floor for `SshConnectionManager` specifically (not just an overall 85% target) so a regression in this one file's coverage fails CI even if the aggregate number still clears 85% — the aggregate number is exactly what let this gap ship silently in v1.1.

**Warning signs:** `git log`/`git blame` shows test files with fewer test methods after a merge than before; coverage reports show `SshConnectionManager.cs`'s `BeginRetryLoopAsync` method at a lower per-method coverage percentage than the file/class average.

**Phase to address:** Test-coverage phase — treat this as the top-priority backfill, not incidental cleanup, since it directly covers the power-cycle-survival phase's core mechanism (C1/C2/C3 all run through `BeginRetryLoopAsync`).

---

### Pitfall D5: Chasing 85% in Aggregate While Excluding the Riskiest Files From the Denominator

**What goes wrong:**
A straightforward way to hit an 85% aggregate coverage target without doing the hard work above is to add `[ExcludeFromCodeCoverage]` (or coverlet's exclude filters) to files that are annoying to test — `Program.cs`'s composition root, `RenciSshClientAdapter` (the thin real-SSH wrapper), or even `HardwareStartupValidator`/`SafetyLifecycleService` themselves if their hosted-service lifecycle is deemed "too hard to unit test." Every pitfall in this document (A1-A3, B1-B3, C1-C4) lives in exactly the files most tempting to exclude, because they involve hosted-service lifecycle timing and SSH transport behavior. Excluding them would let the project hit 85% while covering none of the actual risk this milestone exists to address.

**Why it happens:** Coverage percentage is an aggregate metric; it cannot distinguish "85% of trivial getters/DTOs" from "85% including the exact ordering-dependent, exception-vocabulary-dependent code this milestone is fixing."

**How to avoid:**
Audit any existing coverlet exclusion filters (`ExcludeByFile`, `ExcludeByAttribute`) in the test `.csproj`/`runsettings` before this milestone starts, and require that any new exclusion added during this milestone be justified in review (e.g. "this file only wraps the third-party `SshClient` type and cannot be exercised without a live SSH server" is a legitimate reason for `RenciSshClientAdapter`; "this hosted service is annoying to test" is not). Track coverage per the specific files this milestone touches (`HardwareStartupValidator`, `SafetyLifecycleService`, `SshConnectionManager`, `MonitoringService`), not just the project aggregate.

**Warning signs:** `coverlet.runsettings`/`.csproj` gains new `<ExcludeByFile>`/`[ExcludeFromCodeCoverage]` entries during this milestone; the files this milestone is fixing have lower per-file coverage than the project average even after the aggregate hits 85%.

**Phase to address:** Test-coverage phase (as a review gate applied throughout, not a one-time check at the end).

---

### Pitfall D6: Assertion-Light Tests and Overly Generic Matchers Inflate Coverage Without Verifying Behavior

**What goes wrong:**
NSubstitute's `Arg.Any<T>()` (used pervasively and correctly in most existing tests, e.g. `Arg.Any<CancellationToken>()` for tokens that genuinely don't matter) can also be misused to make a test pass regardless of *which* value was actually written — e.g. asserting `_sysfs.Received().WriteAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())` instead of the precise path and value (`PwmEnablePath`, `"1"`) the existing `SafetyLifecycleServiceTests` correctly asserts today. As new tests are added to close the 75%→85% gap, the risk is that speed pressure produces tests that call the method under test and assert only "it didn't throw" or "some write happened," which increases the coverage percentage line-by-line without proving the write went to the right place with the right value — exactly the kind of test that would not have caught A1 even if it existed, because it wouldn't check *order* or *value*, only *occurrence*.

**How to avoid:**
Code-review new tests specifically for assertion precision: prefer asserting exact arguments (`Received(1).WriteAsync(SpecificPath, "1", Arg.Any<CancellationToken>())`) over `Arg.Any<>()` on values that matter to correctness. Where feasible, run Stryker.NET (or another .NET mutation-testing tool) against the resilience-critical files (`SshConnectionManager`, `HardwareStartupValidator`, `SafetyLifecycleService`) — mutation testing specifically surfaces tests that pass despite a logic mutation, which is the sharpest available signal that a passing/covering test isn't actually verifying behavior.

**Warning signs:** New tests with a single loose assertion (`Assert.True(_startupStatus.HasError)` with no check on *which* error) where the old tests in the same file assert specific content (`Assert.Contains("PWM write failed", ...)`, as `HardwareStartupValidatorSshTests` already does well); a coverage increase in a PR with no corresponding increase in the number of distinct `Assert.*`/`Received(specific-args)` calls.

**Phase to address:** Test-coverage phase.

---

### Pitfall D7: Brittle bUnit Tests Coupled to Markup/CSS Strings Rather Than Semantic State

**What goes wrong:**
Existing bUnit tests (`ReconnectBannerTests.cs`) assert on raw rendered markup and CSS class strings, e.g. `Assert.DoesNotContain("reconnect-banner", cut.Markup)` and `cut.Find(".reconnect-banner--retrying")`. This is a reasonable and common bUnit pattern, but it means a purely cosmetic refactor (renaming a CSS class, restructuring a wrapping `<div>`) breaks tests with zero behavioral change, and — inversely — a test using `cut.Markup.Contains(...)` can pass even if the banner is rendered in the wrong location or duplicated, since it only checks substring presence, not structure. As more UI-state tests are added to raise coverage on the reconnect/dashboard-error components introduced by this milestone (the non-fatal-probe-failure and power-cycle dashboard states), this pattern will be copied forward.

**How to avoid:**
Prefer `cut.Find(selector)` (structural, throws if absent/ambiguous) over `cut.Markup.Contains(...)` (substring, silently tolerant of duplication) wherever a single, specific element is being asserted on, as the existing suite already does in most places. Where a CSS class *is* the contract being tested (e.g. "the retrying state must apply this exact class for styling"), keep the class-name assertion but pair it with a semantic content assertion (as `ReconnectBannerTests` already does: `banner.TextContent` contains "Connection lost") so a class rename alone doesn't fully invalidate the test's intent — only its brittle implementation detail.

**Warning signs:** A component test that only asserts a CSS class is present/absent with no check on visible text or ARIA semantics; multiple tests breaking simultaneously from a single unrelated CSS rename.

**Phase to address:** Test-coverage phase (applies to any new dashboard-state tests written for this milestone's non-fatal-probe and power-cycle UI states).

---

## Technical Debt Patterns

| Shortcut | Immediate Benefit | Long-term Cost | When Acceptable |
|----------|-------------------|----------------|-----------------|
| Fix A1/A2 by swallowing the `InvalidOperationException` in `ProbePwmPath` with a broad `catch (Exception)` and moving on, without also fixing the ordering | Ships fast, host no longer crashes | The probe will now *always* report "PWM write failed" at every cold start (since automatic mode is still active when it runs), permanently showing a false error even after the real fix ships elsewhere | Never — the ordering fix (A1) is required; the catch-clause fix (A2) is a necessary complement, not a substitute |
| Add `[ExcludeFromCodeCoverage]` to `Program.cs` or hosted-service classes to hit 85% faster | Immediate coverage number improvement | Excludes exactly the composition-root ordering bug (A1) and hosted-service exception-swallowing bug (B1) this milestone exists to prevent regressing | Never for the files this milestone touches; acceptable only for thin third-party wrappers with no branching logic (e.g. `RenciSshClientAdapter`) |
| Use a fixed `Task.Delay(60_000)` sleep in a new integration test to "wait for reconnect" instead of overriding `RetryDelay` | Simple to write | Test suite becomes slow (minutes) and flaky under CI load; likely to be skipped/ignored over time | Never — `RetryDelay` is already `internal` and settable for exactly this reason; use it |
| Re-run the full startup probe on every reconnect without any backoff/guard | Simple fix for C3 | Under a flapping connection (host rebooting repeatedly, or a marginal network link), this could hammer the remote host with probe commands on every reconnect attempt | Acceptable short-term for MVP of the power-cycle fix, but should gain a minimum interval between re-probes if flapping is observed in practice |

---

## Integration Gotchas

| Integration | Common Mistake | Correct Approach |
|-------------|----------------|-------------------|
| ASP.NET Core `IHostedService` ordering | Assuming two independently-registered hosted services' "startup" logic runs in a mutually-safe order by default | Registration order is significant and must be treated as a documented dependency; prefer folding cross-cutting startup order requirements into a single service or an explicit ordering test |
| SSH.NET (`RunCommand`) | Assuming a remote command failure surfaces the same exception type as a local file I/O failure | This app's `SshSysfsReader`/`SshConnectionManager` normalize all remote-command failures to `InvalidOperationException`; callers must catch that type, not `IOException`/`UnauthorizedAccessException` |
| SSH.NET keepalive | Assuming `SetKeepAliveInterval` alone gives fast, reliable dead-connection detection | Pair keepalive with an explicit per-command timeout (`SshCommand.CommandTimeout`) so a half-open connection fails fast instead of hanging the shared command semaphore |
| `IHostApplicationLifetime.ApplicationStarted`/`Stopping` | Using these as a general-purpose "do async setup/teardown here" hook via `.GetAwaiter().GetResult()` | Prefer doing setup/teardown logic inside a hosted service's `StartAsync`/`StopAsync` (already `async Task`) where possible; only use lifetime callbacks for logic that must react to the *host's* transition, not the service's own initialization |

---

## "Looks Done But Isn't" Checklist

- [ ] **EBUSY fix:** Verify the fix by simulating the *real* failure mode — mock `ISysfsReader.WriteAsync` to throw `InvalidOperationException` (not `IOException`) for the PWM path, and confirm `StartupStatus.HasError` stays false because manual mode was set first, not because the exception was merely caught more broadly.
- [ ] **Non-fatal probe failures:** Verify a hardware probe failure is visible in the *dashboard*, not just the log — grep tests for an assertion against `StartupStatus`/rendered markup, not only `_logger.Received()`.
- [ ] **Power-cycle survival:** Verify reconnect re-runs hardware validation and manual-mode-set, not just clears the error banner — write a test that reconnects with a *different* mocked hwmon path result and confirms the app reports the change rather than silently accepting it.
- [ ] **85% coverage target:** Verify the specific files this milestone touches (`HardwareStartupValidator`, `SafetyLifecycleService`, `SshConnectionManager`, `MonitoringService`) individually clear a high bar, not just the aggregate — a project-wide 85% can hide a 40%-covered `SshConnectionManager` if other files are near 100%.
- [ ] **Retry-loop tests (TEST-02/TEST-03):** Verify `BeginRetryLoopAsync`'s multi-attempt behavior and the `Interlocked` idempotency guard both have dedicated, currently-passing tests — not just that the overall suite passes.
- [ ] **Shutdown during reconnect:** Verify `docker stop` completes promptly even if `OnErrorOccurred` just started a retry loop — this is not covered by any existing test.

---

## Recovery Strategies

| Pitfall | Recovery Cost | Recovery Steps |
|---------|---------------|-----------------|
| EBUSY crash loop already shipped to production | LOW | Manually SSH into the host and `echo 1 > pwm1_enable` before restarting the container, or downgrade to a pre-affected image, while the ordering fix is deployed |
| Fan stuck in automatic mode after a missed re-assert (A3) | LOW | `FanControlService.SetManualAsync()` can be triggered again from a dashboard action if exposed, or via `echo 1 > pwm1_enable` on the host directly |
| Half-open connection hangs all commands (C1) | MEDIUM | Restart the container to force a fresh SSH connection; until the timeout fix ships, this is the only reliable recovery |
| Coverage target hit via exclusions/weak assertions (D5/D6) | MEDIUM | Requires a follow-up audit pass: review the diff for new `[ExcludeFromCodeCoverage]`/exclusion-filter entries and any test with only loose `Arg.Any<>` assertions, then backfill precise tests |

---

## Pitfall-to-Phase Mapping

| Pitfall | Prevention Phase | Verification |
|---------|-------------------|---------------|
| A1: probe-before-manual-mode ordering | Startup-ordering fix | Integration-style test (D2) fails pre-fix, passes post-fix |
| A2: too-narrow exception catch | Startup-ordering fix | New test throwing `InvalidOperationException` from PWM write-back passes without crashing the host |
| A3: fan reasserts automatic mode at runtime | Power-cycle-survival | Test that `SetPwmAsync`/reconnect path re-asserts manual mode after simulated external mode drift |
| B1: `StartAsync` exceptions crash the host | Non-fatal probe failures | Every hosted-service `StartAsync` has a catch-all path tested to not propagate |
| B2: fire-and-forget retry loop ignores shutdown token | Power-cycle-survival | Shutdown-during-reconnect test confirms `docker stop`-equivalent host shutdown isn't blocked/leaked |
| B3: sync-over-async in lifetime callbacks | Startup-ordering fix | Manual-mode-set logic moved into `StartAsync`; timeout added if callback retained |
| C1: half-open connection hangs commands | Power-cycle-survival | Command-timeout test: a hung `RunCommand` fails within a bounded time instead of blocking the semaphore indefinitely |
| C2: reconnect races host boot sequence | Power-cycle-survival | Post-reconnect probe has its own short retry before declaring hardware failure |
| C3: reconnect never re-validates hardware/mode | Power-cycle-survival | Reconnect-with-changed-path test (checklist item above) |
| C4: monitoring failures invisible to dashboard | Non-fatal probe failures | Consecutive-failure counter surfaces a dashboard state; test asserts `StartupStatus`/equivalent changes after N failures |
| D1/D2: over-mocking hides the real bug | Test-coverage (but must land with the ordering fix, not after) | New `HardwareStartupValidatorSshTests` case with `InvalidOperationException` from PWM write-back |
| D3: testing unused backoff helper | Test-coverage | Either wire `ComputeBackoffDelays` into the retry loop, or replace its test with a behavioral test of the actual `RetryDelay`-driven loop |
| D4: lost retry-loop/idempotency tests (TEST-02/TEST-03) | Test-coverage | `FakeSshClientAdapter.EnqueueConnectBehavior` added; both tests re-added and passing; per-file coverage floor set for `SshConnectionManager` |
| D5: coverage gamed via exclusions | Test-coverage | Review gate: no new exclusion filters on milestone-touched files without justification |
| D6: assertion-light/loose-matcher tests | Test-coverage | Review gate + optional Stryker.NET run on resilience-critical files |
| D7: brittle bUnit markup-string tests | Test-coverage | New dashboard-state tests use `cut.Find` + semantic content assertions, not bare `cut.Markup.Contains` |

---

## Sources

- Direct code review (HIGH confidence, primary source): `src/NasFanController/Hardware/HardwareStartupValidator.cs`, `src/NasFanController/Hardware/SshSysfsReader.cs`, `src/NasFanController/Hardware/ISysfsReader.cs`, `src/NasFanController/Hardware/HardwareOptions.cs`, `src/NasFanController/Infrastructure/SshConnectionManager.cs`, `src/NasFanController/Services/SafetyLifecycleService.cs`, `src/NasFanController/Services/FanControlService.cs`, `src/NasFanController/Services/MonitoringService.cs`, `src/NasFanController/Services/StartupStatus.cs`, `src/NasFanController/Program.cs`
- Direct test review (HIGH confidence): `tests/NasFanController.Tests/Infrastructure/SshConnectionManagerTests.cs`, `tests/NasFanController.Tests/Hardware/HardwareStartupValidatorSshTests.cs`, `tests/NasFanController.Tests/Services/SafetyLifecycleServiceTests.cs`, `tests/NasFanController.Tests/Components/ReconnectBannerTests.cs`
- Project history (HIGH confidence, primary source): `.planning/PROJECT.md` (v1.2 goal/target features), `.planning/MILESTONES.md` (v1.1 known gaps TEST-02/TEST-03)
- [Background tasks with hosted services in ASP.NET Core — Microsoft Learn](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/host/hosted-services?view=aspnetcore-10.0) — MEDIUM confidence, cross-checked
- [Controlling IHostedService execution order in ASP.NET Core 3.x — Andrew Lock](https://andrewlock.net/controlling-ihostedservice-execution-order-in-aspnetcore-3/) — MEDIUM confidence, cross-checked
- [.NET Generic Host in ASP.NET Core — Microsoft Learn](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/host/generic-host?view=aspnetcore-10.0) — MEDIUM confidence
- [Kernel driver pwm-fan — Linux Kernel documentation](https://docs.kernel.org/hwmon/pwm-fan.html) — LOW/MEDIUM confidence (driver-specific behavior, generalization only)
- [Auto Fan Control Assumes PWM Enable SysFS Attribute Exists — Unraid forums](https://forums.unraid.net/bug-reports/stable-releases/692-auto-fan-control-assumes-pwm-enable-sysfs-attribute-exists-r1617/) — carried forward from prior milestone's PITFALLS.md research, HIGH confidence per that research's own sourcing
- [Mutation testing — .NET | Microsoft Learn](https://learn.microsoft.com/en-us/dotnet/core/testing/mutation-testing) — MEDIUM confidence
- [Stryker.NET — GitHub](https://github.com/stryker-mutator/stryker-net) and [Enhance Testing with Stryker Mutation Analysis](https://brokenintellisense.com/stop-trusting-code-coverage-mutation-testing-with-stryker-will-change-how-you-write-unit-tests) — MEDIUM confidence, cross-checked (over-mocked/loose-matcher tests surviving mutation is a documented Stryker.NET finding)
- Prior milestone research carried forward for context (see full prior file for hwmon-index-stability, sysfs read-only namespace, and SIGKILL-cleanup pitfalls not repeated here since v1.1/v1.2 already address them structurally): `.planning/research/PITFALLS.md` (dated 2026-03-03, pre-existing in this repo)

---
*Pitfalls research for: TrueNAS Fan Controller v1.2 (Startup Reliability & Coverage)*
*Researched: 2026-07-04*
