# Feature Research

**Domain:** SSH connection retry resilience + test coverage for a .NET 10 Blazor Server hardware-control app
**Researched:** 2026-04-12
**Confidence:** HIGH (codebase fully read; patterns verified against official .NET docs and community practice)

---

## Feature Landscape

### Table Stakes (Users Expect These)

Features users assume exist. Missing these = product feels incomplete.

| Feature | Why Expected | Complexity | Notes |
|---------|--------------|------------|-------|
| SSH retry on startup failure | Any production app that depends on a remote service must survive a cold-start race (NAS boots slower than the container). A permanent error banner requiring a manual container restart is not acceptable for a 24/7 homelab device | MEDIUM | Currently `HardwareStartupValidator` sets `StartupStatus.HasError` on first failure and returns — no retry. Must become a loop on a 60–120s cycle |
| Dashboard reconnection status indicator | Users need to know whether silence is "connected and quiet" vs "disconnected and dead" — without it they cannot distinguish working from broken | LOW | `ISshConnectionManager.IsConnected` exists; `Index.razor` already reads it and applies `disconnected-dimmed` CSS class and disables controls. The gap is a visible human-readable banner when SSH is down, distinct from the startup error banner |
| Automatic control re-enable on reconnect | If SSH reconnects but the UI never refreshes, controls remain disabled and data stays stale. Users expect the app to recover transparently | MEDIUM | `ReconnectWithBackoffAsync` in `SshConnectionManager` already reconnects mid-run disconnects; but it emits no event. `Index.razor` updates `_isConnected` only inside `OnReadingReceived` — if monitoring is paused, the UI never transitions back to connected |
| Unit tests for retry state machine | Retry logic with backoff, state transitions, and concurrency must have deterministic tests — it is easy to introduce a silent race or an infinite loop | MEDIUM | `SshConnectionManagerTests` covers `IsConnected` state and backoff math (`ComputeBackoffDelays`); gap is testing that a reconnect event propagates to re-enable the UI |
| Unit tests for `HardwareStartupValidator` retry path | Any new startup retry behavior must have explicit test coverage; the validator already has good coverage of the no-retry failure modes | MEDIUM | `HardwareStartupValidatorSshTests` has 6 tests covering SSH-first ordering and failure modes; new retry loop needs matching tests before the code ships |

### Differentiators (Competitive Advantage)

Features that set the product apart. Not required, but valuable.

| Feature | Value Proposition | Complexity | Notes |
|---------|-------------------|------------|-------|
| Reconnect attempt counter / countdown in UI | Users see "Retrying SSH connection... attempt 3 of N" or "Retry in 8s" rather than a static "Disconnected" message — actionable and reassuring | LOW | Requires exposing retry metadata from `SshConnectionManager` (attempt count, next-retry delay); `DashboardNotificationService` already has the event pattern to propagate it |
| `OnReconnected` / `OnDisconnected` events on `ISshConnectionManager` | A push-based event lets `MonitoringService` and `Index.razor` react immediately without polling `IsConnected` every 3 seconds | LOW | Currently `Index.razor` reads `SshManager.IsConnected` only inside `OnReadingReceived`. If monitoring is paused during a disconnect, the UI never updates. An event on `DashboardNotificationService` (e.g., `OnConnectionChanged`) is the right integration layer — matches the existing `OnReading` pattern |
| bUnit tests for connected→disconnected→reconnected state transitions | Tests that verify the reconnect banner appears when `IsConnected` is false, disappears on reconnect, and re-enables controls — currently absent from the test suite | LOW | `FanModeTests` already has `AllControls_AreDisabled_WhenDisconnected`; the gap is testing the transition back to connected after a simulated `OnConnectionChanged` event |
| Clearable `StartupStatus` / `ConnectionStatus` singleton | Startup retry on success must be able to clear the error banner; currently `StartupStatus.HasError` is one-way (set to true, never reset) | LOW | Needs either `StartupStatus.ClearError()` or a new `ConnectionStatus` service that distinguishes startup errors (permanent) from connection state (transient) |

### Anti-Features (Commonly Requested, Often Problematic)

Features that seem good but create problems.

| Feature | Why Requested | Why Problematic | Alternative |
|---------|---------------|-----------------|-------------|
| Polly integration for SSH retry | Polly is the standard .NET resilience library and feels like the correct tool | Polly is optimized for HTTP/gRPC pipelines via `IHttpClientFactory`. Wiring it to a raw `SshClient` requires building a custom `ResiliencePipeline` with no meaningful gain over the hand-rolled backoff already in `ReconnectWithBackoffAsync`. Adds a NuGet dependency and indirection for zero net benefit | Keep the hand-rolled exponential backoff already in `ComputeBackoffDelays` — it is simple, deterministic, and already tested |
| Blazor SignalR reconnect UI (`components-reconnect-*`) | Blazor ships a built-in reconnect overlay; might seem like it covers SSH disconnect too | Blazor SignalR reconnect and SSH reconnect are orthogonal: the SignalR circuit can be alive while SSH is down, and vice versa. Conflating them will mislead users (the app appears "connected" via SignalR but cannot read hardware) | Keep them separate: Blazor manages its own circuit; `SshConnectionManager` manages SSH; `DashboardNotificationService` propagates SSH state to the UI via `OnConnectionChanged` |
| Integration tests that open a real SSH connection | True end-to-end confidence seems to require a live NAS target | Requires a live TrueNAS host with known credentials — not repeatable in CI, slow, and inherently flaky | Keep all SSH interaction behind `ISshClientAdapter` and `ISshConnectionManager`; mock at the boundary; label any tests that need live hardware as manual smoke tests |
| 100% code coverage as a target | Coverage metrics look good and encourage thorough testing | Pursuing 100% forces testing trivial property getters, framework-generated code, and error paths that cannot be exercised without heroic faking. It inflates test suite size without improving confidence | Target meaningful behavior coverage: every branch in retry logic, every state transition in `SshConnectionManager`, every rendering condition in `Index.razor` that changes visible output |
| Exposing retry state via a REST endpoint | Operator tooling (health checks, external dashboards) might want SSH status | Adds an API surface the project explicitly ruled out (PROJECT.md: "No REST API — Blazor DI sufficient") | Expose retry state as a Blazor-injectable singleton; `Index.razor` subscribes directly via DI |

---

## Feature Dependencies

```
[SSH startup retry (HardwareStartupValidator loop)]
    └──requires──> [Clearable StartupStatus or new ConnectionStatus singleton]
                       └──enables──> [Dashboard error banner clears on reconnect]

[OnReconnected / OnDisconnected events on SshConnectionManager]
    └──enables──> [DashboardNotificationService.OnConnectionChanged event]
                       └──enables──> [Dashboard reconnect status indicator (push-based, not polled)]
                       └──enables──> [Automatic control re-enable on reconnect]
                       └──enables──> [bUnit reconnect-state component tests (need markup to assert against)]

[HardwareStartupValidator retry tests]
    └──requires──> [HardwareStartupValidator retry feature (code must exist before tests)]

[bUnit reconnect-state component tests]
    └──requires──> [Dashboard reconnect status indicator (markup must exist before assertions)]
```

### Dependency Notes

- **Startup retry requires clearable error state:** `StartupStatus.HasError` is currently one-way. If `HardwareStartupValidator` retries and succeeds, the error banner must disappear. Either add `ClearError()` to `StartupStatus` or introduce a `ConnectionStatus` service that tracks transient vs. permanent errors distinctly.
- **UI reconnect update requires a push event, not polling:** `Index.razor` currently reads `SshManager.IsConnected` only inside `OnReadingReceived`. If monitoring is paused while SSH is down, that handler never fires, so the UI never transitions to disconnected. An `OnConnectionChanged` event on `DashboardNotificationService` is the correct fix — it mirrors the existing `OnReading` pattern and requires no new infrastructure.
- **Monitoring resume is implicit:** `MonitoringService` uses a `PeriodicTimer` that keeps ticking through disconnects, logging a warning per failed sample. When SSH reconnects, the next tick succeeds automatically. The UI re-enable is the actual gap, not the monitoring logic itself.
- **bUnit reconnect tests require markup first:** Cannot write assertions against a reconnect indicator banner that does not yet exist. These tests must come after the UI feature lands.

---

## MVP Definition

### Launch With (v1.1)

Minimum set to make the app production-resilient as defined in PROJECT.md v1.1 goals.

- [ ] **SSH retry on startup failure (60–120s cycle)** — Core v1.1 goal; without it, any network hiccup at container start requires manual user intervention
- [ ] **Clearable error state** — Required by startup retry; `StartupStatus.ClearError()` or equivalent
- [ ] **Dashboard reconnection status indicator** — Without visible state, users cannot distinguish "monitoring paused" from "app broken"
- [ ] **Automatic control re-enable on reconnect** — Controls locked forever after any disconnect is a usability regression; reconnect must restore full interactivity
- [ ] **Unit tests for `SshConnectionManager` retry-on-startup path** — Retry loops with backoff are too risky to ship without deterministic tests
- [ ] **Unit tests for `HardwareStartupValidator` retry path** — New startup behavior needs matching coverage

### Add After Validation (v1.1+)

- [ ] **Reconnect attempt counter / countdown in UI** — Add after basic indicator is confirmed useful; requires retry metadata on `SshConnectionManager`
- [ ] **bUnit tests for connected→disconnected→reconnected transitions** — Valuable; write after the indicator markup exists

### Future Consideration (v2+)

- [ ] **Structured health check endpoint** — Only if the project ever exposes an API layer; ruled out in current scope
- [ ] **Configurable retry intervals via env var** — 60–120s is appropriate for homelab; add only if users report it is too long/short

---

## Feature Prioritization Matrix

| Feature | User Value | Implementation Cost | Priority |
|---------|------------|---------------------|----------|
| SSH startup retry (60–120s) | HIGH | HIGH | P1 |
| Clearable error state (`StartupStatus.ClearError`) | HIGH | LOW | P1 — required by startup retry |
| Dashboard reconnect status indicator | HIGH | LOW | P1 |
| Automatic control re-enable on reconnect | HIGH | MEDIUM | P1 |
| Unit tests: `SshConnectionManager` retry path | HIGH | MEDIUM | P1 |
| Unit tests: `HardwareStartupValidator` retry path | HIGH | MEDIUM | P1 |
| `OnConnectionChanged` event on `DashboardNotificationService` | HIGH | LOW | P1 — required by indicator and re-enable |
| Reconnect attempt counter in UI | MEDIUM | LOW | P2 |
| bUnit: connected→disconnected→reconnected transitions | MEDIUM | LOW | P2 |

**Priority key:**
- P1: Must have for v1.1 launch
- P2: Should have, add when possible
- P3: Nice to have, future consideration

---

## Implementation Context (Integration Points in the Existing Codebase)

| Integration Point | Current State | What v1.1 Must Change |
|-------------------|--------------|----------------------|
| `SshConnectionManager.ReconnectWithBackoffAsync` | Handles mid-run disconnects; no event emitted on reconnect or disconnect | Emit an event (or call a `DashboardNotificationService` method) on both disconnect and successful reconnect |
| `HardwareStartupValidator.StartAsync` | Calls `ConnectAsync` once; sets `StartupStatus.HasError` on failure and returns | Wrap in a retry loop; clear error state on success; respect cancellation token for graceful shutdown |
| `StartupStatus` | One-way: `HasError` goes true, never resets | Add `ClearError()` method |
| `DashboardNotificationService` | Single event: `OnReading`; no connection-state event | Add `OnConnectionChanged(bool isConnected)` event; `SshConnectionManager` fires it; `Index.razor` subscribes |
| `Index.razor` `_isConnected` field | Updated from `SshManager.IsConnected` only inside `OnReadingReceived` | Subscribe to `DashboardNotificationService.OnConnectionChanged` so the UI updates even when monitoring is paused |
| `ISshConnectionManager` interface | `IsConnected`, `ConnectAsync`, `RunCommandAsync` | May need a way to register a disconnect/reconnect callback; or route through `DashboardNotificationService` to keep the interface minimal |
| `FakeSshClientAdapter` (test double) | Supports `SimulateError` to trigger disconnect | May need `SimulateReconnect` to trigger a reconnect path for new test scenarios |

---

## Sources

- Codebase read directly: `SshConnectionManager.cs`, `HardwareStartupValidator.cs`, `DashboardNotificationService.cs`, `MonitoringService.cs`, `StartupStatus.cs`, `Index.razor`, `ISshConnectionManager.cs`, all test files under `tests/NasFanController.Tests/`
- Microsoft Learn: [ASP.NET Core Blazor SignalR guidance](https://learn.microsoft.com/en-us/aspnet/core/blazor/fundamentals/signalr) — confirmed Blazor SignalR reconnect and SSH reconnect are orthogonal; do not conflate
- Microsoft Learn: [Host ASP.NET Core SignalR in background services](https://learn.microsoft.com/en-us/aspnet/core/signalr/background-services) — push-from-BackgroundService-to-UI event propagation pattern
- [bUnit documentation](https://bunit.dev/) — confirmed bUnit supports testing component state transitions on injected service events
- [Polly retry strategy docs](https://www.pollydocs.org/strategies/retry.html) — confirmed Polly adds no value over hand-rolled backoff for raw SSH connections; HTTP/gRPC-centric
- [Azure Architecture Center: Retry pattern](https://learn.microsoft.com/en-us/azure/architecture/patterns/retry) — confirmed exponential backoff with cap is the correct pattern; already correctly implemented in `ComputeBackoffDelays`

---

*Feature research for: SSH connection retry resilience and test coverage — TrueNAS Fan Controller v1.1*
*Researched: 2026-04-12*
