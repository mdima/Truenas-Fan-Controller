# Phase 6: Service Resilience - Research

**Researched:** 2026-04-12
**Domain:** .NET BackgroundService disconnect handling, ISshConnectionManager integration
**Confidence:** HIGH

## Summary

Phase 6 is a focused, surgical change to two existing services: MonitoringService and FanControlService.
The infrastructure that enables graceful disconnect handling already exists — `ISshConnectionManager.IsConnected`
(a `volatile bool` checked before every SSH command in `SshSysfsReader`) and `ConnectionStateChanged` (an event
raised by `SshConnectionManager` on both disconnect and reconnect). This phase makes the service layer react
to disconnect conditions rather than letting the existing `InvalidOperationException` propagate to the generic
catch block that logs `LogWarning`.

The auto-resume requirement (RES-05) is already satisfied by the PeriodicTimer architecture: when SSH reconnects,
the next 3-second tick of `ExecuteAsync` calls `SampleAsync`, which calls `ISysfsReader.ReadAsync`, which succeeds
because `SshSysfsReader` checks `IsConnected` — which is now `true`. No subscription to `ConnectionStateChanged`
is required to resume monitoring. The same tick-based auto-resume applies to `FanControlService`: it is stateless
and simply works again on the next user-initiated call after reconnect.

The primary code change is: inject `ISshConnectionManager` into `MonitoringService` and add a guard at the top of
`SampleAsync` that checks `IsConnected` — if false, log at `Debug` level and return without entering the sysfs
read block. This prevents the 3-second warning flood. `FanControlService` already propagates
`InvalidOperationException` to its caller (the Blazor component); that boundary handles the error, so no change to
`FanControlService` is required unless the calling code logs warnings on each UI interaction while disconnected.

**Primary recommendation:** Inject `ISshConnectionManager` into `MonitoringService`, add a `!IsConnected` early-exit
at the top of `SampleAsync` that logs at Debug and returns — this is the entirety of the production code change.
`FanControlService` requires no change; it already rejects writes gracefully via `SshSysfsReader`.

---

<user_constraints>
## User Constraints (from CONTEXT.md)

### Locked Decisions
All implementation choices are at Claude's discretion — pure infrastructure phase. Use ROADMAP phase goal,
success criteria, and codebase conventions to guide decisions.

Key research findings to incorporate:
- MonitoringService.SampleAsync should check ISshConnectionManager.IsConnected at the top; if false, log at Debug level and return (no exception, no warning spam)
- FanControlService already throws InvalidOperationException when SSH is disconnected (via SshSysfsReader) — this needs to be handled gracefully at the UI boundary or caught silently
- Monitoring and fan control resume automatically because the 3s PeriodicTimer keeps ticking — when SSH reconnects, the next tick succeeds
- No new interfaces needed — ISshConnectionManager.IsConnected already exists from v1.0
- MonitoringService needs ISshConnectionManager injected (currently only has ISysfsReader)

### Claude's Discretion
All implementation choices are at Claude's discretion.

### Deferred Ideas (OUT OF SCOPE)
- MonitoringService CPU delta reset on reconnect (minor correctness issue — _prevIdle/_prevTotal persist across disconnects)
- Fan mode restore after SSH reconnect (product decision deferred)
</user_constraints>

---

<phase_requirements>
## Phase Requirements

| ID | Description | Research Support |
|----|-------------|------------------|
| RES-04 | MonitoringService skips samples silently (debug-level log) when SSH is disconnected, instead of logging warnings every 3 seconds | Inject ISshConnectionManager into MonitoringService; check IsConnected at top of SampleAsync; log Debug and return early |
| RES-05 | When SSH reconnects after a transient failure, monitoring and fan control resume automatically without user intervention | PeriodicTimer architecture provides this for free — no code change needed beyond RES-04's guard |
</phase_requirements>

---

## Standard Stack

No new libraries required. [VERIFIED: csproj inspection]

### Core (existing — no additions needed)
| Library | Version | Purpose | Why Standard |
|---------|---------|---------|--------------|
| Microsoft.Extensions.Logging | .NET 10 built-in | ILogger<T> for Debug/Warning logging | Project-wide logging standard |
| NSubstitute | 5.3.0 | Mocking ISshConnectionManager in tests | Already used throughout test suite |
| xunit | 2.9.3 | Test framework | Already used throughout test suite |

**No new packages to install.** [VERIFIED: NasFanController.Tests.csproj — all needed packages present]

## Architecture Patterns

### Established Patterns in This Codebase

**Guard-at-top pattern (already used in SshSysfsReader):** [VERIFIED: SshSysfsReader.cs lines 22-26]
```csharp
// Source: src/NasFanController/Hardware/SshSysfsReader.cs
public async Task<string> ReadAsync(string path, CancellationToken ct = default)
{
    if (!_ssh.IsConnected)
        throw new InvalidOperationException("SSH disconnected -- cannot read sysfs");
    // ...
}
```

The Phase 6 pattern mirrors this but returns silently instead of throwing:

```csharp
// Proposed pattern for MonitoringService.SampleAsync
internal async Task SampleAsync(CancellationToken ct)
{
    if (!_connectionManager.IsConnected)
    {
        _logger.LogDebug("SSH disconnected — skipping monitoring sample");
        return;
    }
    try
    {
        // ... existing sysfs reads ...
    }
    catch (Exception ex)
    {
        _logger.LogWarning("Failed to sample hardware: {Message}", ex.Message);
    }
}
```

**Constructor injection pattern (established in MonitoringService):** [VERIFIED: MonitoringService.cs lines 25-37]

The existing constructor takes 5 parameters. Adding `ISshConnectionManager` as a 6th follows the same pattern. Program.cs already registers `ISshConnectionManager` as a singleton (line 115), so no DI registration change is needed.

**TestableMonitoringService subclass pattern:** [VERIFIED: MonitoringServiceTests.cs lines 14-32]

The existing `TestableMonitoringService` subclass overrides `ReadCpuUsageAsync`. The Phase 6 tests need to pass an `ISshConnectionManager` mock to the constructor — the `TestableMonitoringService` constructor must be extended to accept `ISshConnectionManager`.

### Recommended Project Structure

No new files required. Changes are confined to:
```
src/NasFanController/Services/
└── MonitoringService.cs          # add ISshConnectionManager ctor param + IsConnected guard

tests/NasFanController.Tests/Services/
└── MonitoringServiceTests.cs     # extend TestableMonitoringService + add disconnect tests
```

### Anti-Patterns to Avoid

- **Subscribing to ConnectionStateChanged to resume monitoring:** Not needed. The PeriodicTimer keeps ticking regardless of SSH state. Resume is automatic. Subscribing would add complexity with no benefit.
- **Catching InvalidOperationException in SampleAsync specifically for disconnect:** Fragile — catches string-matched exceptions. Use the `IsConnected` guard instead.
- **Changing FanControlService:** `FanControlService.SetPwmAsync` propagates `InvalidOperationException` to its caller (the Blazor UI component). The UI component is responsible for handling that. Catching it silently inside `FanControlService` would suppress legitimate errors.
- **Logging at Warning level on disconnect inside SampleAsync:** This is exactly the warning spam RES-04 is removing. Use Debug.

## Don't Hand-Roll

| Problem | Don't Build | Use Instead | Why |
|---------|-------------|-------------|-----|
| Disconnect detection | Custom polling loop or event subscription | `ISshConnectionManager.IsConnected` volatile bool | Already updated by `SshConnectionManager.OnErrorOccurred`; zero latency check |
| Reconnect triggering | Subscribe to ConnectionStateChanged and restart polling | PeriodicTimer keeps ticking | Timer never stops; next tick after reconnect simply succeeds |
| Warning suppression | Exception filter or log filter middleware | Early-return guard in SampleAsync | Simpler, testable, no cross-cutting concerns |

## Common Pitfalls

### Pitfall 1: Leaving the Warning log path active for non-SSH exceptions
**What goes wrong:** The IsConnected guard skips the try/catch block when disconnected — but if both IsConnected is checked AND the try/catch logs Warning for other exceptions, existing non-SSH exceptions (e.g., parse errors) still log correctly. The guard must be before the try block, not replacing it.

**Why it happens:** Misreading the requirement — RES-04 says "when SSH is disconnected" should be Debug. Other failures should still be Warning.

**How to avoid:** Place the `!IsConnected` guard before the try/catch block. The try/catch stays intact for genuine hardware read failures. [VERIFIED: current SampleAsync structure at MonitoringService.cs lines 66-101]

**Warning signs:** All hardware errors silently swallowed — test that a parse error still logs Warning.

### Pitfall 2: TestableMonitoringService constructor mismatch
**What goes wrong:** After adding `ISshConnectionManager` to `MonitoringService`'s constructor, `TestableMonitoringService` must also pass it through to `base(...)`. If forgotten, compilation fails or mock is not injected.

**Why it happens:** The subclass constructor is in the test project, not automatically updated.

**How to avoid:** Update both `MonitoringService` constructor and `TestableMonitoringService` in the same task.

**Warning signs:** CS1503 compile error on `new TestableMonitoringService(...)`.

### Pitfall 3: Checking IsConnected after OperationCanceledException is suppressed
**What goes wrong:** `OperationCanceledException` from a cancelled `CancellationToken` might reach the `catch (Exception ex)` block since it is a subtype of Exception. Current code already has this — the outer `ExecuteAsync` handles `OperationCanceledException` from the timer, but `SampleAsync`'s catch could potentially catch a cancellation thrown by an awaited sysfs read.

**Why it happens:** `catch (Exception)` catches `OperationCanceledException` unless explicitly excluded.

**How to avoid:** The current SampleAsync catch block does not rethrow or check for `OperationCanceledException`. This is pre-existing behavior and out of scope for Phase 6 — note it as a known issue but do not change it.

**Warning signs:** Tests observing cancellation-related warnings.

### Pitfall 4: DI registration order not changed
**What goes wrong:** `MonitoringService` is already registered as `AddHostedService<MonitoringService>()`. Adding `ISshConnectionManager` to its constructor requires no DI change because `ISshConnectionManager` is already a singleton (Program.cs line 115). No registration change needed.

**How to avoid:** Verify the constructor parameter is already registered — no Program.cs change required. [VERIFIED: Program.cs line 115]

## Code Examples

### Pattern 1: IsConnected early-return guard (what to implement)
```csharp
// Source: informed by SshSysfsReader.cs guard pattern (lines 22-26) and MonitoringService.cs (lines 65-101)
internal async Task SampleAsync(CancellationToken ct)
{
    if (!_connectionManager.IsConnected)
    {
        _logger.LogDebug("SSH disconnected — skipping monitoring sample");
        return;
    }

    try
    {
        // ... existing body unchanged ...
    }
    catch (Exception ex)
    {
        _logger.LogWarning("Failed to sample hardware: {Message}", ex.Message);
    }
}
```

### Pattern 2: Constructor extension
```csharp
// Source: MonitoringService.cs constructor at lines 25-37
public MonitoringService(
    ISysfsReader sysfs,
    ISshConnectionManager connectionManager,   // ADD THIS
    IOptions<HardwareOptions> options,
    CircularBuffer<SystemReading> buffer,
    DashboardNotificationService notification,
    ILogger<MonitoringService> logger)
{
    _sysfs             = sysfs;
    _connectionManager = connectionManager;    // ADD THIS
    _hw                = options.Value;
    _buffer            = buffer;
    _notification      = notification;
    _logger            = logger;
}
```

### Pattern 3: TestableMonitoringService extension (test project)
```csharp
// Source: MonitoringServiceTests.cs TestableMonitoringService at lines 14-32
internal sealed class TestableMonitoringService : MonitoringService
{
    public TestableMonitoringService(
        ISysfsReader sysfs,
        ISshConnectionManager connectionManager,   // ADD THIS
        IOptions<HardwareOptions> options,
        CircularBuffer<SystemReading> buffer,
        DashboardNotificationService notification,
        ILogger<MonitoringService> logger,
        double cpuUsageToReturn = 25.0)
        : base(sysfs, connectionManager, options, buffer, notification, logger)  // ADD connectionManager
    { ... }
}
```

### Pattern 4: Test for disconnect skip (NSubstitute pattern consistent with existing tests)
```csharp
// Source: pattern consistent with existing NSubstitute usage in MonitoringServiceTests.cs
[Fact]
public async Task SampleAsync_WhenDisconnected_SkipsBufferAndLogsDebug()
{
    var connectionManager = Substitute.For<ISshConnectionManager>();
    connectionManager.IsConnected.Returns(false);

    var sut = CreateService(connectionManager: connectionManager);

    await sut.SampleAsync(CancellationToken.None);

    Assert.Equal(0, _buffer.Count);
    _logger.Received(1).Log(
        LogLevel.Debug,
        Arg.Any<EventId>(),
        Arg.Any<object>(),
        Arg.Any<Exception?>(),
        Arg.Any<Func<object, Exception?, string>>());
}
```

## State of the Art

| Old Behavior | New Behavior | When Changed | Impact |
|--------------|------------------|--------------|--------|
| SampleAsync catch block logs Warning on any exception (including SSH disconnects) | IsConnected guard at top of SampleAsync returns early with Debug log when disconnected | Phase 6 | Eliminates 3-second warning spam during SSH outage |
| FanControlService propagates InvalidOperationException on disconnect (unchanged) | No change — UI boundary handles it | n/a | No log spam from fan control because fan writes are user-initiated, not polled |

**Nothing deprecated in Phase 6** — this is additive behavior only.

## Validation Architecture

### Test Framework
| Property | Value |
|----------|-------|
| Framework | xunit 2.9.3 + NSubstitute 5.3.0 |
| Config file | none — default xunit discovery |
| Quick run command | `dotnet test tests/NasFanController.Tests/ --filter "FullyQualifiedName~MonitoringService"` |
| Full suite command | `dotnet test tests/NasFanController.Tests/` |

**Baseline:** 129 tests passing as of research date. [VERIFIED: dotnet test output]

### Phase Requirements to Test Map
| Req ID | Behavior | Test Type | Automated Command | File Exists? |
|--------|----------|-----------|-------------------|-------------|
| RES-04 | SampleAsync when disconnected: buffer empty, Debug logged, no Warning | unit | `dotnet test --filter "FullyQualifiedName~MonitoringService"` | Partially — new test cases needed |
| RES-04 | SampleAsync when disconnected: sysfs.ReadAsync never called | unit | same | New test case needed |
| RES-05 | SampleAsync after reconnect (IsConnected=true): buffer populated normally | unit | same | New test case needed |
| RES-05 | FanControlService resumes: SetPwmAsync succeeds after reconnect | unit | `dotnet test --filter "FullyQualifiedName~FanControlService"` | New test case needed |

### Sampling Rate
- **Per task commit:** `dotnet test tests/NasFanController.Tests/ --filter "FullyQualifiedName~MonitoringService"`
- **Per wave merge:** `dotnet test tests/NasFanController.Tests/`
- **Phase gate:** Full suite green (must still be 129+ passing, 0 failing)

### Wave 0 Gaps
- [ ] New test cases in `MonitoringServiceTests.cs` — covers RES-04 (disconnect skip) and RES-05 (auto-resume)
- [ ] New test cases in `FanControlServiceTests.cs` — covers RES-05 (FanControlService resumes after reconnect)
- [ ] `TestableMonitoringService` constructor update — required before any new monitoring tests compile

*(No new test files required — all additions go into existing test files)*

## Environment Availability

Step 2.6: SKIPPED (no external dependencies — pure code change to existing services, no new tools or services required)

## Security Domain

Step skipped — Phase 6 contains no authentication, session management, input handling, or cryptography changes. The change is a log-level adjustment and a constructor injection. No ASVS categories apply.

## Assumptions Log

| # | Claim | Section | Risk if Wrong |
|---|-------|---------|---------------|
| A1 | FanControlService.SetPwmAsync does not need a disconnect guard because it is user-initiated (not polled) and its callers handle InvalidOperationException at the UI boundary | Don't Hand-Roll / Anti-Patterns | If the Blazor UI component does not catch the exception, the user would see an unhandled exception UI. However, this is out of Phase 6 scope per CONTEXT.md. |

**Note on A1:** The CONTEXT.md explicitly states "this needs to be handled gracefully at the UI boundary or caught silently" — confirming the UI boundary is the correct handling location. The assumption is consistent with locked decisions.

## Open Questions

1. **Should ISshConnectionManager parameter position in MonitoringService constructor match a convention?**
   - What we know: Existing constructor has `ISysfsReader` first, then options/buffer/notification/logger
   - What's unclear: No stated convention for where infrastructure dependencies go vs hardware dependencies
   - Recommendation: Place `ISshConnectionManager` second (after `ISysfsReader`, before options) since both are hardware/infrastructure dependencies

2. **Should `ReadCpuUsageAsync`'s internal Warning on /proc/stat failure become Debug when disconnected?**
   - What we know: `ReadCpuUsageAsync` has its own `catch` that logs Warning for /proc/stat read failures
   - What's unclear: With the top-level IsConnected guard in place, `ReadCpuUsageAsync` is never called when disconnected — so this is moot
   - Recommendation: No change to `ReadCpuUsageAsync` needed; the top-level guard prevents it from being called when disconnected

## Sources

### Primary (HIGH confidence)
- `[VERIFIED: src/NasFanController/Infrastructure/ISshConnectionManager.cs]` — IsConnected property and ConnectionStateChanged event confirmed present
- `[VERIFIED: src/NasFanController/Infrastructure/SshConnectionManager.cs]` — volatile bool _isConnected, OnErrorOccurred sets to false, BeginRetryLoopAsync sets back to true and raises ConnectionStateChanged(true)
- `[VERIFIED: src/NasFanController/Services/MonitoringService.cs]` — PeriodicTimer architecture, SampleAsync catch block logs Warning, constructor takes 5 params
- `[VERIFIED: src/NasFanController/Hardware/SshSysfsReader.cs]` — throws InvalidOperationException("SSH disconnected") before any SSH call
- `[VERIFIED: src/NasFanController/Services/FanControlService.cs]` — no disconnect guard, relies on SshSysfsReader to throw
- `[VERIFIED: src/NasFanController/Program.cs line 115]` — ISshConnectionManager already registered as singleton, no DI change needed
- `[VERIFIED: tests/.../MonitoringServiceTests.cs]` — TestableMonitoringService pattern, NSubstitute usage style
- `[VERIFIED: dotnet test output]` — 129 tests passing, green baseline confirmed

### Secondary (MEDIUM confidence)
None required — all findings are from direct codebase inspection.

## Metadata

**Confidence breakdown:**
- Production code change: HIGH — ISshConnectionManager.IsConnected is exactly what's needed, its behavior verified in SshConnectionManager.cs
- Auto-resume (RES-05): HIGH — PeriodicTimer never stops; verified in MonitoringService.cs ExecuteAsync
- Test changes: HIGH — TestableMonitoringService pattern clearly understood; NSubstitute mock pattern verified
- FanControlService: HIGH — verified no change required; UI boundary handles InvalidOperationException

**Research date:** 2026-04-12
**Valid until:** Stable — no external dependencies. Valid until MonitoringService or SshConnectionManager are structurally refactored.
