# Stack Research

**Domain:** .NET 10 Blazor Server — SSH connection retry and test coverage additions
**Researched:** 2026-04-12
**Confidence:** HIGH — all versions verified against NuGet and official sources

## Context: What Already Exists

This milestone adds to an existing .NET 10 / Blazor Server project. The production stack
(.NET 10, Blazor Server, SSH.NET 2025.0.0, SignalR) is validated and not under review.
The test project already has: xUnit 2.9.3, NSubstitute 5.3.0, bUnit 2.5.3,
coverlet.collector 6.0.4, Microsoft.NET.Test.Sdk 17.14.1.

This document answers: what does the test toolchain need updating, and should Polly be
added for retry logic?

---

## Decision 1: Polly vs. Manual Retry Loop for SSH Startup Reconnect

**Verdict: Do NOT add Polly. Use a manual loop with PeriodicTimer / Task.Delay.**

The existing `SshConnectionManager.ReconnectWithBackoffAsync()` already implements
exponential backoff for mid-run disconnects using a `while (!_isConnected)` loop with
`Task.Delay`. The new startup retry need (retry ConnectAsync every 60-120s until
successful) is the same pattern: a long-running reconnect loop, not a transient HTTP
call.

Polly is designed for short-term transient fault handling — its primary use case is
retrying HTTP requests that fail due to brief network blips. It is not designed for
open-ended, indefinite reconnection loops that run for minutes or hours. The overhead
of adding the Polly dependency (3 NuGet packages: Polly.Core, Microsoft.Extensions.Http.Polly,
and optionally Polly.Extensions) is not justified when `while + Task.Delay` achieves the
same semantics with zero dependencies and is already the pattern used in
`ReconnectWithBackoffAsync`.

Concretely: the `HardwareStartupValidator.StartAsync()` already catches SSH exceptions
and writes to `StartupStatus`. The startup retry can be implemented by converting that
one-shot connect attempt into a loop that retries until connected or the host shuts down.
The `ISshConnectionManager` interface and `SshConnectionManager` need no structural
changes — only the retry loop around `ConnectAsync()` at startup.

**Only add Polly if:** The project later adopts `HttpClient`-based external calls
(e.g., a TrueNAS REST API). It is the standard for HttpClient resiliency via
`IHttpClientFactory`. That scenario does not apply here.

---

## Decision 2: Test Toolchain Updates

### What to update in NasFanController.Tests.csproj

The existing test packages are functional but several are behind current stable versions.

| Package | Current | Latest Stable | Action |
|---------|---------|--------------|--------|
| `Microsoft.NET.Test.Sdk` | 17.14.1 | **18.4.0** | Update — major version bump |
| `xunit.runner.visualstudio` | 3.1.4 | **3.1.5** | Update — minor, patch only |
| `coverlet.collector` | 6.0.4 | **8.0.1** | Update — major version, net10 improvements |
| `xunit` | 2.9.3 | 2.9.3 (v2) / v3 separate | Keep at 2.9.3 — see rationale below |
| `NSubstitute` | 5.3.0 | 5.3.0 | Already current |
| `bUnit` | 2.5.3 | **2.7.2** | Update — .NET 10 fixes |

**xUnit v2 vs v3:** xUnit v3 is recommended for new projects in 2025, but the project
already has a full xUnit v2 test suite. Migration to v3 is non-trivial (package names
change from `xunit.*` to `xunit.v3.*`, test project must become an executable). There is
also a confirmed ~80-90% performance regression running xUnit v3 on .NET 10 (open issue
in the dotnet/runtime repository). Staying on xUnit 2.9.3 is the correct decision for
this milestone. The v2 series receives security fixes. Migrate to v3 in a future
milestone when the .NET 10 regression is resolved.

**Microsoft.NET.Test.Sdk 18.x and coverlet.collector 8.0.1:** The test project uses
the VSTest infrastructure (not the newer Microsoft Testing Platform). This combination
is fully compatible: `coverlet.collector` 8.0.1 works with VSTest-based xUnit 2.x and
`dotnet test --collect:"XPlat Code Coverage"`. The newer `coverlet.MTP` package is only
needed when migrating to Microsoft Testing Platform (xUnit v3 MTP mode), which this
milestone does not do.

### New Tool: dotnet-reportgenerator-globaltool (developer machine only)

| Tool | Version | Purpose |
|------|---------|---------|
| `dotnet-reportgenerator-globaltool` | **5.5.4** | Converts Cobertura XML to HTML coverage report |

Install as a global dotnet tool on developer machines (not in the csproj). Used to
visualize which lines/branches are covered after running `dotnet test`. Not needed in
CI unless HTML reports are a requirement (Cobertura XML alone is enough for most pipelines).

---

## Recommended Stack Changes

### Test Project: NasFanController.Tests.csproj

#### Update existing packages

| Package | From | To | Why |
|---------|------|----|-----|
| `Microsoft.NET.Test.Sdk` | 17.14.1 | **18.4.0** | Latest stable; aligns with coverlet 8.0.1 requirements |
| `xunit.runner.visualstudio` | 3.1.4 | **3.1.5** | Bug fixes in Azure DevOps reporter, no breaking changes |
| `coverlet.collector` | 6.0.4 | **8.0.1** | Major version improves .NET 10 coverage accuracy; published 2026-03-17 |
| `bUnit` | 2.5.3 | **2.7.2** | Adds `InvokeConstructorAsync` support for .NET 10, drops pre-.NET 8 targets |

#### Keep as-is

| Package | Version | Why |
|---------|---------|-----|
| `xunit` | 2.9.3 | Migrating to v3 is out of scope; v2 is stable and receives security fixes |
| `NSubstitute` | 5.3.0 | Already current; community consensus is NSubstitute over Moq for new code |

### Production Project: NasFanController.csproj

No new packages needed. The SSH retry at startup is implemented with `while + Task.Delay`
inside the existing `HardwareStartupValidator` or a new `SshConnectionState` service.
No library dependency required.

### Developer Machine (global dotnet tool)

```bash
dotnet tool install -g dotnet-reportgenerator-globaltool --version 5.5.4
```

---

## Installation

```xml
<!-- NasFanController.Tests.csproj — updated package references -->
<PackageReference Include="Microsoft.NET.Test.Sdk" Version="18.4.0" />
<PackageReference Include="xunit.runner.visualstudio" Version="3.1.5" />
<PackageReference Include="coverlet.collector" Version="8.0.1" />
<PackageReference Include="bunit" Version="2.7.2" />

<!-- Unchanged -->
<PackageReference Include="xunit" Version="2.9.3" />
<PackageReference Include="NSubstitute" Version="5.3.0" />
```

```bash
# Run tests with coverage (VSTest / coverlet.collector integration)
dotnet test --collect:"XPlat Code Coverage"

# Generate HTML report from the coverage output (developer machine)
reportgenerator \
  -reports:"tests/NasFanController.Tests/TestResults/**/coverage.cobertura.xml" \
  -targetdir:"coveragereport" \
  -reporttypes:Html
```

---

## Alternatives Considered

| Recommended | Alternative | When to Use Alternative |
|-------------|-------------|-------------------------|
| Manual `while + Task.Delay` | Polly retry pipeline | Only if project adopts `HttpClient` for REST calls — Polly is the HttpClient standard. Not appropriate for long-running SSH reconnect loops. |
| `coverlet.collector` 8.0.1 | `coverlet.MTP` | Only if migrating to Microsoft Testing Platform (xUnit v3 MTP mode). Incompatible with VSTest infrastructure. |
| xUnit 2.9.3 (keep) | Upgrade to xUnit v3 | Future milestone, after the .NET 10 ~80-90% performance regression is resolved in the dotnet/runtime repository. |
| NSubstitute 5.3.0 (keep) | Moq | NSubstitute is already in use; do not mix frameworks. The 2023 Moq SponsorLink controversy damaged community trust; NSubstitute is the preferred choice for new .NET projects in 2025-2026. |
| `dotnet-reportgenerator-globaltool` | VS Code coverage extension | ReportGenerator produces standalone HTML readable anywhere; useful for CI artifacts too. VS extensions require IDE context. |

---

## What NOT to Add

| Avoid | Why | Use Instead |
|-------|-----|-------------|
| `Polly` / `Microsoft.Extensions.Http.Polly` | Designed for transient HTTP retries, not indefinite SSH reconnect loops. Adds 3 packages and `ResiliencePipelineBuilder` ceremony for what `while + Task.Delay` does in 10 lines. | Manual backoff loop with `Task.Delay` — already in `SshConnectionManager` |
| `Moq` | Already using NSubstitute; mixing frameworks creates confusion. Moq had a SponsorLink controversy in 2023 that damaged trust. | NSubstitute 5.3.0 (already present) |
| xUnit v3 packages (`xunit.v3.*`) | .NET 10 performance regression (~80-90% slowdown) is unresolved. Migration requires significant test project restructuring (executable model). | xUnit 2.9.3 until regression is fixed |
| `coverlet.MTP` | Only for Microsoft Testing Platform; breaks VSTest-based `dotnet test` workflow. | `coverlet.collector` 8.0.1 for the existing VSTest setup |
| `FluentAssertions` | xUnit's built-in assertions (`Assert.*`) are sufficient for this project's test patterns. Adding FluentAssertions is a style preference, not a capability gap. | xUnit built-in assertions |
| `AutoFixture` | Test data generation library. The existing tests use explicit test data, which is clearer for a domain with small, constrained input ranges (PWM 0-255, temps in millidegrees). | Manual test data in constructors / helper methods |

---

## Integration with Existing SshConnectionManager

The new startup retry logic requires no changes to `ISshConnectionManager` or
`SshConnectionManager`. The retry loop belongs in one of two places:

1. **Inside `HardwareStartupValidator.StartAsync()`** — wrap the existing `ConnectAsync`
   call in a `while` loop with `Task.Delay`. Simplest, colocated with startup logic.

2. **New `ConnectionStateService` singleton** — owns the retry loop and exposes
   `ConnectionState` (Connected / Connecting / Failed) as a Blazor-subscribable event.
   This is needed for the dashboard reconnection status indicator feature anyway.

Option 2 is recommended because the v1.1 milestone also requires a **dashboard
reconnection status indicator**, which means Blazor components need to observe
connection state. A `ConnectionStateService` that publishes state changes (analogous to
`DashboardNotificationService`) cleanly separates this concern from the validator.

The existing `FakeSshClientAdapter` in the test project (already implemented inline in
`SshConnectionManagerTests.cs`) remains the correct pattern for testing connection
manager behavior without real SSH. NSubstitute's `Substitute.For<ISshConnectionManager>()`
is sufficient for testing services that consume the connection manager.

---

## Version Compatibility Matrix

| Package | Compatible With | Notes |
|---------|----------------|-------|
| `coverlet.collector` 8.0.1 | `Microsoft.NET.Test.Sdk` >=17.x | Requires SDK 8.0.414 or newer; net10.0 computed compatible |
| `coverlet.collector` 8.0.1 | xUnit 2.9.3 via VSTest | Not compatible with MTP mode — this project does not use MTP |
| `bUnit` 2.7.2 | net10.0 | Explicitly adds net10.0 target; fixes `InvokeConstructorAsync` for .NET 10 |
| `xunit.runner.visualstudio` 3.1.5 | xUnit 2.9.3 | Backward-compatible; runs v1, v2, and v3 tests |
| `Microsoft.NET.Test.Sdk` 18.4.0 | `coverlet.collector` 8.0.1 | Released 2026-04-07; verified compatible with coverlet VSTest integration |

---

## Sources

- [NuGet — Microsoft.NET.Test.Sdk 18.4.0](https://www.nuget.org/packages/microsoft.net.test.sdk) — version verified 2026-04-12
- [NuGet — coverlet.collector 8.0.1](https://www.nuget.org/packages/coverlet.collector) — version verified 2026-04-12; net10.0 computed compatible confirmed
- [NuGet — xunit.runner.visualstudio 3.1.5](https://www.nuget.org/packages/xunit.runner.visualstudio) — version verified 2026-04-12
- [NuGet — bUnit 2.7.2](https://www.nuget.org/packages/bunit) — version verified 2026-04-12; .NET 10 support confirmed
- [NuGet — NSubstitute 5.3.0](https://www.nuget.org/packages/NSubstitute) — already current, verified 2026-04-12
- [NuGet — dotnet-reportgenerator-globaltool 5.5.4](https://www.nuget.org/packages/dotnet-reportgenerator-globaltool) — version verified 2026-04-12
- [xUnit.net — What's New in v3](https://xunit.net/docs/getting-started/v3/whats-new) — v2 vs v3 architectural differences; stay-on-v2 rationale
- [dotnet/runtime Issue #123124](https://github.com/dotnet/runtime/issues/123124) — xUnit v3 .NET 10 performance regression confirmed
- [Polly docs — retry strategy](https://www.pollydocs.org/strategies/retry.html) — design intent is transient faults, not long-running reconnect loops; MEDIUM confidence (official docs)
- [coverlet VSTestIntegration.md](https://github.com/coverlet-coverage/coverlet/blob/master/Documentation/VSTestIntegration.md) — VSTest vs MTP compatibility boundary confirmed

---
*Stack research for: Truenas-Fan-Controller v1.1 — SSH retry and test coverage*
*Researched: 2026-04-12*
