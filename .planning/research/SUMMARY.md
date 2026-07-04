# Project Research Summary

**Project:** TrueNAS Fan Controller — v1.2 Startup Reliability & Coverage
**Domain:** .NET 10 / Blazor Server hardware-control app (SSH/sysfs/hwmon PWM fan control)
**Researched:** 2026-07-04
**Confidence:** MEDIUM-HIGH (codebase facts HIGH — read directly from source; hosting/kernel-driver semantics MEDIUM, cross-checked against official docs)

## Executive Summary

The v1.2 EBUSY crash-loop has a single, fully root-caused cause and a single reliable fix location. `HardwareStartupValidator.StartAsync` writes back the PWM value to verify write access *before* anything has put the fan into manual mode — `SafetyLifecycleService`'s manual-mode write only fires on `IHostApplicationLifetime.ApplicationStarted`, which is structurally guaranteed to run *after* every hosted service's `StartAsync` has returned, including the validator's own probe. This is not a race and cannot be fixed by reordering hosted-service registration; the only place structurally guaranteed to run before the probe is inside `HardwareStartupValidator.StartAsync` itself. On top of the ordering bug, the probe's catch clauses (`UnauthorizedAccessException`, `IOException`) never match what the app's SSH transport actually throws (`InvalidOperationException`), so the EBUSY failure propagates unhandled out of `StartAsync` and — per .NET Generic Host semantics — kills the whole process, which Docker then restarts into the identical failure: a genuine crash loop, not a one-off crash.

The recommended fix is additive, not a rewrite: fold "set manual mode" into a new `EnsureHardwareReadyAsync` step inside `HardwareStartupValidator`, called both at cold start (before the probe) and — critically for the power-cycle requirement — every time `ConnectionStateChanged` fires `true`. Today that event is only listened to inside two initial-connect failure branches and the subscription is dropped after first use, so a mid-run SSH reconnect after a QNAP power cycle never re-asserts manual mode or re-validates hwmon paths (which are not stable across host reboots). Widening the exception catch to a project-wide "no hosted service `StartAsync` may ever let an exception escape" rule closes both this bug and the general class of pitfall it represents.

The coverage requirement (75% to at least 85%) is achievable with a package flavor swap (`coverlet.collector` to `coverlet.msbuild`, since only the MSBuild flavor supports a native `/p:Threshold` gate) and zero new production dependencies — but the STACK.md research assumed the project is still on xUnit v2.9.3. A chore/dependency-updates branch has already moved to xUnit v3 3.2.2 plus coverlet.collector 10.0.1 and verified coverage collection works there — this directly contradicts STACK.md's "stay on xUnit 2.9.3, don't combine with coverage work" recommendation and must be reconciled by the roadmapper/coverage-phase planner before committing to a specific coverage-tooling path; do not assume xUnit v2 is still current. The main risk to the coverage goal is not tooling but test quality: several existing/lost tests (retry-loop, idempotency, `ComputeBackoffDelays`) either don't exist or test code paths production never calls, which would let the milestone hit 85% while leaving the exact risk areas (`SshConnectionManager`, `HardwareStartupValidator`) under-tested.

## Key Findings

### Recommended Stack

No new production dependencies. Swap `coverlet.collector` to `coverlet.msbuild` (10.0.1) to get a native coverage threshold gate (`/p:Threshold`, `/p:ThresholdType`) via a bare `dotnet test`; add `dotnet-reportgenerator-globaltool` as a local dotnet tool (not a PackageReference) for human-readable HTML reports. Sysfs error classification (EBUSY/EACCES/ENOENT) needs no library — SSH.NET exposes only `ExitStatus`/`Error` text, so a small internal string-matcher against standard POSIX `strerror` substrings (`device or resource busy`, `permission denied`, `no such file or directory`) is the correct, testable approach, wrapped in a typed exception (e.g. `SysfsWriteException(SysfsErrorKind, Command, RawError)`).

**Core technologies (unchanged from v1.1):** .NET 10, Blazor Server, SSH.NET 2025.0.0, SignalR, NSubstitute 5.3.0 — no changes proposed.

**Open question — flag for coverage phase, do not assume:** STACK.md's research (dated 2026-07-04, before the branch existed or was checked) assumes xUnit stays at 2.9.3 and explicitly warns against combining an xUnit v3 migration with coverage work, since classic `coverlet.collector`/`coverlet.msbuild` don't work under xUnit v3's Microsoft Testing Platform runner (would need `coverlet.MTP` or `Microsoft.Testing.Extensions.CodeCoverage` instead). However, a chore/dependency-updates branch has already upgraded to xUnit v3 3.2.2 plus coverlet.collector 10.0.1, with coverage collection reportedly verified working there. The roadmapper/coverage-phase planner must reconcile this before choosing a tooling path — either (a) merge/rebase onto that branch and use xUnit v3's native coverage story, or (b) confirm the branch's approach and supersede STACK.md's coverlet.msbuild recommendation. This is a real fork in the technical approach, not a minor detail.

### Expected Features (v1.2 scope)

**Must have (table stakes):**
- Set `pwm_enable=1` (manual mode) before any `pwmN` write, including the startup probe's write-access check
- Catch/handle all sysfs-write failure exception types in `HardwareStartupValidator` (not just `UnauthorizedAccessException`/`IOException`) so no hardware probe failure is ever fatal to the host
- Actionable, specific error message when a `pwmN` write is rejected for the automatic-mode/EBUSY reason
- Reconnect handler re-applies manual mode and re-validates configured hwmon paths on every `ConnectionStateChanged(true)`, not just at cold start
- Process never exits/crashes due to a hardware or SSH fault, ever (applies to startup and steady-state)

**Should have / defer within v1.2:**
- Distinct named UI states across the reconnect lifecycle (reconnecting to hardware re-validating to manual mode restored / hardware invalid) — nice-to-have polish
- Automatic re-resolution of a stale hwmon path by chip name (not just detect + error) — explicitly larger scope; treat as tolerate-don't-crash for v1.2, defer active re-detection

**Defer to v2+:** exact-value restoration of a pre-outage automatic-mode number (matters only for multi-mode drivers like nct6775, not the it87-only current scope).

### Architecture Approach

Single guiding principle: `HardwareStartupValidator` becomes the one place that both "ensures manual mode" and "validates hardware," invoked at startup and on every SSH reconnect. No new hosted services, no DI reordering, no rewrite.

**Major components (modified/unmodified):**
1. `HardwareStartupValidator` (modified) — new `IFanControlService` constructor dependency; new `EnsureHardwareReadyAsync` extracted from `StartAsync` (Step 0: call `SetManualAsync()` in its own try/catch; Step 1: existing probes; outer catch-all backstop so no exception ever escapes `StartAsync`); permanent, non-unsubscribing `ConnectionStateChanged` subscription that re-runs `EnsureHardwareReadyAsync` on every `connected == true`.
2. `SafetyLifecycleService` (unmodified) — keeps shutdown-restore-to-automatic responsibility; its startup manual-mode write becomes a harmless idempotent duplicate, not the primary fix.
3. `SshConnectionManager` (unmodified logic, but two pitfalls live here) — already fires `ConnectionStateChanged` correctly on both initial-failure and mid-run paths; needs a command timeout (`SshCommand.CommandTimeout`) to detect half-open connections faster, and a shutdown-token fix so `OnErrorOccurred`'s fire-and-forget retry loop doesn't outlive host shutdown.
4. `HwmonDetector` (unmodified, reused) — its existing chip-name-based probing logic is what "tolerate renumbering" leans on; full automatic re-detection on every reconnect is out of scope for v1.2 (materially larger feature).

### Critical Pitfalls

1. **Startup PWM write-back probe runs before manual mode is enabled (root cause)** — fold manual-mode-set into `HardwareStartupValidator.StartAsync` as Step 0, before the probe; do not rely on hosted-service registration order.
2. **Too-narrow exception catch on the probe lets EBUSY crash the host** — add `catch (InvalidOperationException)` (the actual type the SSH transport throws for a non-zero exit) with EBUSY-specific messaging, plus an outer `catch (Exception)` backstop in every hosted-service `StartAsync`.
3. **Reconnect success never re-validates hardware or re-asserts manual mode** — the central power-cycle-survival requirement; `OnSshConnectionStateChanged` today only clears the error banner and unsubscribes after first use; must instead re-run the full `EnsureHardwareReadyAsync` sequence every time.
4. **Half-open SSH connection hangs all commands** — no explicit `CommandTimeout` set on SSH.NET commands; a dead-but-not-yet-detected connection blocks the single command semaphore for every subsequent read/write. Fix with an explicit per-command timeout (10-15s) and proactive `_isConnected = false` on timeout.
5. **Over-mocking and dead-code tests give false confidence** — existing exception-path tests only throw `UnauthorizedAccessException`/`IOException`, never the real `InvalidOperationException`; `ComputeBackoffDelays` has a passing test but is never called by the actual retry loop (which uses a fixed `RetryDelay`, not exponential backoff). These give a false sense of both correctness and coverage quality.

## Test Gaps to Close (explicit milestone requirement)

- **TEST-02 (retry-loop tests)** and **TEST-03 (idempotency guard test)** were lost during a v1.1 Windows-worktree divergence and never recovered. No test currently drives `BeginRetryLoopAsync` through multiple failures plus a final success, and no test proves the `Interlocked` guard prevents two concurrent retry-loop invocations. Needs a new `FakeSshClientAdapter.EnqueueConnectBehavior(...)` helper to make this testable at all — its absence is a large part of why these tests are hard to write and easy to lose again.
- **`ComputeBackoffDelays` is dead code with a passing test giving false confidence** — production's `BeginRetryLoopAsync` never calls it; it always waits the fixed `RetryDelay` (60s default). Either wire it into the retry loop for real (if exponential backoff is actually intended — check against `PROJECT.md`'s "60-120s cycle" language) or delete/relabel it and stop treating its test as reconnect-timing coverage.
- **D1/D2 (regression tests for the headline bug):** no test currently throws `InvalidOperationException` from a mocked `ISysfsReader.WriteAsync` and asserts `StartupStatus.HasError` behaves correctly; no test constructs `HardwareStartupValidator` plus `SafetyLifecycleService` together and asserts write order. Both must land with the ordering fix itself (TDD-style), not deferred to a later "coverage phase."
- **Per-file coverage floors, not just an 85% aggregate** — the milestone's riskiest files (`HardwareStartupValidator`, `SafetyLifecycleService`, `SshConnectionManager`, `MonitoringService`) must individually clear a high bar; an aggregate 85% can hide a poorly-covered `SshConnectionManager` if other files are near 100%. Watch for coverage gamed via new `[ExcludeFromCodeCoverage]`/exclusion-filter entries on exactly these files.

## Implications for Roadmap

### Phase 1: Startup-Ordering Fix (the headline bug)
**Rationale:** Root cause and fix location are fully identified with HIGH confidence (direct source read); this is the smallest, most isolated, most urgent change and should ship first, independent of the broader power-cycle work.
**Delivers:** `HardwareStartupValidator` sets manual mode (via `IFanControlService.SetManualAsync()`) as Step 0 inside `StartAsync`, before any `pwmN` probe write; widened exception handling (`catch (InvalidOperationException)` with EBUSY-specific actionable messaging) plus an outer catch-all backstop so no exception escapes `StartAsync`.
**Addresses:** "Enable manual mode before startup PWM probe," "Actionable EBUSY / automatic-mode error messaging" from PROJECT.md Active requirements.
**Avoids:** Pitfalls A1, A2, B3 (sync-over-async in lifetime callbacks resolved by moving logic into `StartAsync`).
**Must include (not deferrable to a later phase):** the D1/D2 regression tests — a test that throws `InvalidOperationException` from `ISysfsReader.WriteAsync` and asserts non-fatal handling, and a test asserting manual-mode-write happens before the PWM probe write. These are the milestone's acceptance criteria for this bug, not general test-coverage backfill.

### Phase 2: Non-Fatal Probe Failures & Power-Cycle Survival
**Rationale:** Both share the same underlying mechanism (`EnsureHardwareReadyAsync` extracted and reused) and the same event source (`ConnectionStateChanged`); splitting them into separate phases would mean touching the same method twice. Depends on Phase 1's exception-handling groundwork.
**Delivers:** Extraction of `EnsureHardwareReadyAsync`; permanent (non-unsubscribing) `ConnectionStateChanged` subscription that re-runs manual-mode-set plus re-probe on every reconnect; explicit SSH command timeout (`SshCommand.CommandTimeout`) to detect half-open connections faster; shutdown-token fix for the fire-and-forget retry loop; consecutive-sample-failure tracking in `MonitoringService` surfaced to a dashboard state (closes "non-fatal becomes invisible" gap).
**Addresses:** "Non-fatal hardware probe failures reported to dashboard," "Survive QNAP power cycles without crashing" from PROJECT.md Active requirements.
**Avoids:** Pitfalls A3, B1, B2, C1, C2, C3, C4.
**Research flag:** the hwmon-renumbering tolerance boundary needs care during planning — the correct scope is "don't crash, report clearly" (using existing `HwmonDetector`/`Exists()` logic), not active re-detection/remapping, which ARCHITECTURE.md explicitly calls a materially larger separate feature.

### Phase 3: Test Coverage to at least 85%
**Rationale:** Sequenced last so it can both backfill the specific regression tests generated by Phases 1-2 and independently close the known TEST-02/TEST-03 gaps and the `ComputeBackoffDelays` dead-test issue — but the coverage tooling decision (xUnit v2 plus coverlet.msbuild vs. the already-upgraded xUnit v3 plus coverlet.collector 10.0.1 branch) should be resolved as this phase's first step, not assumed.
**Delivers:** Coverage tooling reconciled and threshold gate wired into `dotnet test`; `FakeSshClientAdapter.EnqueueConnectBehavior` helper added; retry-loop and idempotency-guard tests restored (TEST-02/TEST-03); `ComputeBackoffDelays` either wired into the real retry loop or removed/relabeled with its test replaced by a behavioral `RetryDelay`-driven test; per-file coverage floors tracked for the four risk files; review gate against exclusion-filter gaming and loose `Arg.Any<>()` assertions.
**Uses:** `coverlet.msbuild` 10.0.1 (STACK.md) or the xUnit v3 branch's already-verified coverage path — reconcile first.
**Research flag:** this is the phase most likely to need `--research-phase` during planning, specifically to settle the xUnit v2-vs-v3 fork before writing any new test infrastructure, since the two paths use different coverage collector packages entirely.

### Phase Ordering Rationale

- Phase 1 before Phase 2: the power-cycle reconnect handler is explicitly designed to reuse the same `EnsureHardwareReadyAsync` sequence Phase 1 creates — building it first avoids duplicating the manual-mode-set/probe logic.
- Phase 2 before Phase 3: the regression tests for reconnect/non-fatal behavior are new test surface area that the coverage phase should build on, not race against — writing coverage tests against not-yet-final production code risks throwaway work.
- Phase 3 last: it depends on a settled xUnit version decision, which is an open cross-cutting question independent of the reliability fixes and best resolved once the fixes it needs to cover (Phases 1-2) already exist.

### Research Flags

Needs research/reconciliation before planning: **Phase 3** (xUnit v2-vs-v3 plus coverlet package fork — a real, unresolved technical decision, not a detail to sort out ad hoc during execution).

Standard patterns (skip research-phase, plan directly from this research): **Phase 1** (root cause, fix location, and test strategy are all already fully specified with HIGH-confidence source reads) and **Phase 2** (mechanism — extract-and-reuse `EnsureHardwareReadyAsync`, add a command timeout, track consecutive failures — is well-understood ASP.NET Core hosted-service and SSH.NET pattern work).

## Confidence Assessment

| Area | Confidence | Notes |
|------|------------|-------|
| Stack | MEDIUM | Context7 unavailable this session; package versions cross-checked directly against NuGet.org pages. The xUnit v2-vs-v3 fork discovered outside STACK.md's own research (via the dependency-updates branch) is the main confidence-lowering factor — flagged explicitly above, must be resolved before Phase 3 planning. |
| Features | HIGH | Root cause and control-sequence semantics verified against official Linux kernel hwmon/it87/nct6775 documentation and upstream driver source code (`it87.c`), cross-corroborated by a second independent source. |
| Architecture | HIGH (codebase facts) / MEDIUM (hosting semantics) | Lifecycle-ordering facts read directly from `Program.cs`/`HardwareStartupValidator.cs`/`SafetyLifecycleService.cs`; ASP.NET Core Generic Host ordering guarantees cross-checked against Microsoft Learn and two dotnet-runtime/aspnetcore GitHub issues. |
| Pitfalls | HIGH | Nearly every pitfall is marked [CODE-CONFIRMED] — verified by reading the actual v1.1 source and existing tests, not inferred. General ASP.NET Core hosting pitfalls (B1-B3) cross-checked against Microsoft Learn; generic Linux hwmon pitfalls carried forward at LOW/MEDIUM confidence. |

**Overall confidence:** MEDIUM-HIGH — the reliability fix (Phases 1-2) is HIGH confidence end-to-end; the coverage-tooling question (Phase 3) is the one open item pulling overall confidence down from HIGH.

### Gaps to Address

- **xUnit v2 vs. v3 plus coverlet package choice:** STACK.md recommends staying on xUnit 2.9.3 plus coverlet.msbuild; a chore/dependency-updates branch has already moved to xUnit v3 3.2.2 plus coverlet.collector 10.0.1 with coverage reportedly verified working. The coverage phase must explicitly reconcile these (merge the branch and adopt its approach, or consciously supersede it) before writing new coverage-dependent test infrastructure — do not let the phase planner silently assume either path.
- **Whether `BeginRetryLoopAsync` should actually use exponential backoff:** `ComputeBackoffDelays` exists and is tested but unused; `PROJECT.md` mentions a "60-120s cycle" for retry, which may indicate the fixed-delay behavior is intentional rather than a bug. Confirm intent before deciding whether to wire it in or remove it, during Phase 3 planning.
- **Exact scope boundary for hwmon-renumbering tolerance:** "tolerate" (don't crash, report clearly) vs. "actively re-resolve" is an explicit scope line drawn in ARCHITECTURE.md/FEATURES.md; confirm this boundary holds during Phase 2 planning rather than scope-creeping into full re-detection.

## Sources

### Primary (HIGH confidence)
- Direct code review: `src/NasFanController/Hardware/HardwareStartupValidator.cs`, `src/NasFanController/Hardware/SshSysfsReader.cs`, `src/NasFanController/Infrastructure/SshConnectionManager.cs`, `src/NasFanController/Services/SafetyLifecycleService.cs`, `src/NasFanController/Services/MonitoringService.cs`, `src/NasFanController/Services/FanControlService.cs`, `src/NasFanController/Detection/HwmonDetector.cs`, `src/NasFanController/Program.cs`
- Direct test review: `tests/NasFanController.Tests/Infrastructure/SshConnectionManagerTests.cs`, `tests/NasFanController.Tests/Hardware/HardwareStartupValidatorSshTests.cs`, `tests/NasFanController.Tests/Services/SafetyLifecycleServiceTests.cs`, `tests/NasFanController.Tests/Components/ReconnectBannerTests.cs`
- `.planning/PROJECT.md`, `.planning/MILESTONES.md` (v1.1 known gaps TEST-02/TEST-03)
- Linux kernel hwmon sysfs-interface documentation, it87 driver documentation, it87.c driver source (torvalds/linux), nct6775 driver documentation
- Background tasks with hosted services in ASP.NET Core (Microsoft Learn), .NET Generic Host (Microsoft Learn)

### Secondary (MEDIUM confidence)
- WebFetch (nuget.org): `coverlet.msbuild` 10.0.1, `dotnet-reportgenerator-globaltool` 5.5.10 — version/compatibility confirmation
- Controlling IHostedService execution order (Andrew Lock), dotnet/runtime#61967, dotnet/aspnetcore#5900
- Stable device path for Linux hwmon interfaces (joonas.fi), Gentoo Forums hwmon symlink renumbering thread
- Stryker.NET mutation testing — recommended for verifying resilience-critical test quality in Phase 3

### Tertiary (LOW confidence)
- Controlling fan speed the right way (wejn.org) — single-source practitioner write-up, used only for general pwm_enable-then-pwm pattern confirmation
- User-reported: chore/dependency-updates branch already on xUnit v3 3.2.2 plus coverlet.collector 10.0.1 with coverage "verified working" — not independently verified in this research pass; must be confirmed directly by the coverage-phase planner against that branch before relying on it

---
*Research completed: 2026-07-04*
*Ready for roadmap: yes*
