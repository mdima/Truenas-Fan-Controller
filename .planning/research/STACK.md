# Stack Research — v1.2 Startup Reliability & Test Coverage

**Domain:** .NET 10 / Blazor Server test-coverage tooling + SSH/sysfs error classification
**Researched:** 2026-07-04
**Confidence:** MEDIUM (Context7 unavailable this session; all findings from WebSearch, cross-checked against direct NuGet.org package pages via WebFetch — see Sources)

> Note: this file supersedes the previous version of `STACK.md` (dated 2026-03-03), which researched a Python/FastAPI concept that was never shipped. The actual, validated production stack is .NET 10 + Blazor Server + SSH.NET + SignalR + xUnit/bUnit/NSubstitute/coverlet (see `.planning/PROJECT.md`). This research covers only the additions needed for the v1.2 milestone (startup reliability + coverage) and does not revisit that validated core stack.

## Summary

Both thrusts of v1.2 can be satisfied with **one package swap, one new dev-only local tool, and zero new production dependencies**:

1. **Coverage gate:** `coverlet.collector` (the package currently referenced) cannot enforce a threshold — that is a documented VSTest-integration limitation, not a bug. Swap it for `coverlet.msbuild` (same project, same total package count, same underlying coverlet engine) which supports `/p:Threshold` / `/p:ThresholdType` natively via `dotnet test`. Do **not** reference both packages in the same test project (coverlet's own guidance).
2. **Human-readable report:** add `dotnet-reportgenerator-globaltool` as a **local dotnet tool** (`.config/dotnet-tools.json`), not a `PackageReference` — it never ships with the app, only used by developers to turn the cobertura XML into HTML.
3. **Test libraries:** no new NuGet package is justified. The project already has NSubstitute + a hand-rolled `ISshClientAdapter` fake; the retry-loop timing problem is already solved via the existing internal `RetryDelay` setter. Extend the fake, don't add a library.
4. **Sysfs error classification (EBUSY/EACCES/ENOENT):** SSH.NET exposes only `ExitStatus` + `Error` (raw stderr) — there is no errno-aware .NET SSH library. Classification is a ~20-line internal string-matcher against standard POSIX `strerror` text, not a package.

No changes are proposed to .NET 10, Blazor Server, SSH.NET, SignalR, xUnit, or bUnit.

## Recommended Tooling

| Technology | Version | Purpose | Why Recommended |
|------------|---------|---------|-----------------|
| `coverlet.msbuild` | 10.0.1 (2026-05-18) | Coverage collection **with** native threshold gate | `coverlet.collector`'s own docs state VSTest integration "doesn't support... threshold validation" — only the MSBuild flavor does (`/p:Threshold`, `/p:ThresholdType`). Same coverlet engine, same maintainers; this is a flavor swap, not a new dependency family. |
| `dotnet-reportgenerator-globaltool` | 5.5.10 (2026-05-10), installed as **local tool** | Converts cobertura XML into HTML / Markdown / TextSummary for humans | Confirmed net10.0-compatible on nuget.org. Local-tool manifest (`dotnet tool install` + committed `.config/dotnet-tools.json`) pins the version in source control without adding a `PackageReference` — it never touches the shipped app or test assembly. |

### Explicitly not changed

| Existing package | Version | Status |
|---|---|---|
| xunit | 2.9.3 | Keep — classic VSTest runner, fully compatible with coverlet.msbuild |
| xunit.runner.visualstudio | 3.1.5 | Keep |
| bunit | 2.7.2 | Keep |
| NSubstitute | 5.3.0 | Keep |
| Microsoft.NET.Test.Sdk | 18.4.0 | Keep |
| SSH.NET | 2025.0.0 | Keep |

## Coverage Gate Setup

### 1. Swap the coverage package in the test project

In `tests/NasFanController.Tests/NasFanController.Tests.csproj`, replace:

```xml
<PackageReference Include="coverlet.collector" Version="8.0.1">
  ...
</PackageReference>
```

with:

```xml
<PackageReference Include="coverlet.msbuild" Version="10.0.1">
  <IncludeAssets>runtime; build; native; contentfiles; analyzers; buildtransitive</IncludeAssets>
  <PrivateAssets>all</PrivateAssets>
</PackageReference>
```

Add default coverage settings to the same csproj so a bare `dotnet test` already applies exclusions and format, and the threshold can be overridden per invocation:

```xml
<PropertyGroup>
  <CollectCoverage>true</CollectCoverage>
  <CoverletOutputFormat>cobertura</CoverletOutputFormat>
  <CoverletOutput>./TestResults/coverage/</CoverletOutput>
  <ExcludeByFile>**/Program.cs</ExcludeByFile>
  <ExcludeByAttribute>Obsolete,GeneratedCodeAttribute,CompilerGeneratedAttribute</ExcludeByAttribute>
  <Threshold>85</Threshold>
  <ThresholdType>line,branch</ThresholdType>
  <ThresholdStat>total</ThresholdStat>
</PropertyGroup>
```

### 2. Run the gate

```bash
dotnet test tests/NasFanController.Tests/NasFanController.Tests.csproj
```

This single command now fails (non-zero exit) if total line **or** branch coverage drops below 85%, and writes `TestResults/coverage/coverage.cobertura.xml`. No CI pipeline exists in this repo (no `.github/workflows`), so this command *is* the gate — run it locally before merging/tagging a release, or wire it into a pre-push hook later if desired.

To override the threshold ad hoc (e.g. checking current numbers without failing the build):

```bash
dotnet test /p:Threshold=0
```

### 3. Human-readable report

One-time setup:

```bash
dotnet new tool-manifest            # if .config/dotnet-tools.json doesn't exist yet
dotnet tool install dotnet-reportgenerator-globaltool --version 5.5.10
```

After each `dotnet test` run:

```bash
dotnet tool run reportgenerator \
  -reports:tests/NasFanController.Tests/TestResults/coverage/coverage.cobertura.xml \
  -targetdir:TestResults/coverage-report \
  -reporttypes:Html;TextSummary
```

Open `TestResults/coverage-report/index.html` for the browsable report, or read `Summary.txt` for a quick line/branch % check.

### Excluding Program.cs and generated code from the denominator

- `ExcludeByFile="**/Program.cs"` removes the top-level-statement bootstrap file by path glob. `[ExcludeFromCodeCoverage]` cannot be applied to the compiler-synthesized top-level `Program` class directly, so file-based exclusion is the correct mechanism (confirmed pattern across coverlet issue tracker and MSBuildIntegration docs).
- `ExcludeByAttribute="Obsolete,GeneratedCodeAttribute,CompilerGeneratedAttribute"` additionally drops Razor `.g.cs`/designer code and anything marked `[GeneratedCode]`, keeping the 85% denominator fair (hand-written service/component code only).
- Do **not** exclude entire folders like `Components/` — Blazor component code-behind is hand-written business logic in this app and should count toward coverage; only exclude genuinely generated/bootstrap files.

## Integration Notes

- **Why not keep coverlet.collector and add coverlet.msbuild side by side:** coverlet's own guidance is explicit — don't reference both in the same test project; pick one. Since a threshold gate is now a hard requirement (`>=85%`) and only the MSBuild flavor supports it, `coverlet.msbuild` is the correct single choice.
- **IDE impact:** this repo's `TestResults/.../fine-code-coverage/` build output shows the developer already uses the "Fine Code Coverage" Visual Studio extension. FCC bundles its own coverlet console runner and does not depend on which coverlet `PackageReference` is in the csproj, so this swap does not change the Visual Studio inner-loop experience.
- **No xUnit v3 migration:** xUnit v3 (Microsoft Testing Platform-native) is not backward-compatible with classic xUnit 2.x, and `coverlet.collector`/`coverlet.msbuild` (both VSTest/MSBuild-based) do not work under the Microsoft Testing Platform runner xUnit v3 uses — that would require `Microsoft.Testing.Extensions.CodeCoverage` or `coverlet.MTP` instead. This project stays on classic xunit 2.9.3, so the coverage tooling above is fully compatible; do not combine an xUnit v3 upgrade with this milestone's coverage work.
- **Test libraries for time/async control:** `Microsoft.Extensions.TimeProvider.Testing` (`FakeTimeProvider`, latest 10.7.0) exists and gives deterministic `Advance()`/`SetUtcNow()` control, but it only pays off if production code is refactored to accept `TimeProvider`. `SshConnectionManager.RetryDelay` is already an internal settable property overridden in tests to avoid real 60-second waits — the problem this package solves is already solved. Do not add it for this milestone; revisit only if a future phase needs to unit-test wall-clock-sensitive interleaving that the current override can't express.
- **Fake SSH command sequencing:** no new library needed. The codebase already has a hand-rolled `ISshClientAdapter` fake (referenced in `.planning/PROJECT.md`/`MILESTONES.md` v1.1 known gaps as needing an `EnqueueConnectBehavior` addition). Extend it with a small queue of canned `(exitStatus, stdout, stderr)` tuples keyed by command pattern, so tests can simulate a `pwm1_enable` write returning exit 1 + `"sh: echo: write error: Device or resource busy"` without touching real hardware or SSH. This is ordinary test-double code, not a package.

## Sysfs Error Classification (EBUSY / EACCES / ENOENT)

**Finding:** SSH.NET's `SshCommand` (surfaced through `RunCommand`, which `SshConnectionManager.RunCommandAsync` already destructures into `(exitStatus, result, error)`) exposes only `ExitStatus` (int), `Result` (stdout), and `Error` (stderr) — there is no structured errno property, and no SSH.NET or third-party NuGet package parses POSIX errno out of shell output. Today `RunCommandAsync` discards this distinction entirely, wrapping any non-zero exit in a generic `InvalidOperationException` with the raw command + stderr text.

**Recommended zero-dependency approach:**

1. Add an internal enum, e.g. `SysfsErrorKind { Unknown, Busy, PermissionDenied, NotFound }`.
2. Add a small static classifier that pattern-matches the stderr text SSH.NET already returns:

   | stderr substring (case-insensitive) | errno | Kind |
   |---|---|---|
   | `device or resource busy` | EBUSY | `Busy` |
   | `permission denied` | EACCES | `PermissionDenied` |
   | `no such file or directory` | ENOENT | `NotFound` |

   These are standard glibc `strerror()` strings emitted by `sh`/`bash` when a redirect (`echo 1 > /sys/.../pwm1_enable`) fails — OS-level behavior, not SSH.NET-specific, so this table is stable across TrueNAS SCALE releases.
3. Replace (or wrap) the generic `InvalidOperationException` thrown in `RunCommandAsync` with a typed exception, e.g. `SysfsWriteException(SysfsErrorKind Kind, string Command, string RawError)`, so the startup validator and dashboard can branch on `Kind` to produce the actionable EBUSY/"fan is in automatic mode" message the milestone requires, instead of string-matching in multiple call sites.
4. This is pure C# added to `Infrastructure/`/`Hardware/` — no NuGet package, and it is trivially unit-testable (feed canned stderr strings through the classifier) which also contributes directly toward the coverage target.

## What NOT to Add

| Avoid | Why | Use Instead |
|-------|-----|--------------|
| Referencing `coverlet.collector` **and** `coverlet.msbuild` together | Coverlet's own docs say not to combine them in one test project — same purpose, can conflict/duplicate instrumentation | Pick `coverlet.msbuild` only (see above) |
| Migrating to `xunit.v3` / Microsoft Testing Platform as part of this milestone | Breaks compatibility with both coverlet.collector and coverlet.msbuild; would force an unplanned second migration (to `coverlet.MTP` or `Microsoft.Testing.Extensions.CodeCoverage`) with no benefit to the two v1.2 goals | Stay on xunit 2.9.3 + VSTest runner |
| `Microsoft.Extensions.TimeProvider.Testing` | Solves a problem (deterministic delay testing) the codebase doesn't currently have, since `RetryDelay` is already test-overridable | Keep the existing internal settable `RetryDelay` pattern |
| A dedicated errno/POSIX-parsing NuGet package (e.g. wrapping `Mono.Unix` or similar) for sysfs error classification | Heavyweight for parsing 3 known stderr substrings; the commands run over SSH on a remote host, not locally, so native errno interop libraries don't even apply | Internal string-matching classifier (above) |
| A global machine install of `dotnet-reportgenerator-globaltool` | Not reproducible across machines/CI, version drifts silently | Local tool via `dotnet new tool-manifest` + committed `.config/dotnet-tools.json` |
| Excluding entire folders (e.g. all of `Components/`) to hit 85% faster | Defeats the purpose of the coverage requirement — hand-written business logic would be undercounted for reasons unrelated to "generated code" | Exclude only `Program.cs` and attribute-marked/generated code |

## Version Compatibility

| Package | Version | Compatible With | Notes |
|---|---|---|---|
| coverlet.msbuild | 10.0.1 | net10.0, Microsoft.NET.Test.Sdk 18.4.0, xunit 2.9.3 | No dependencies of its own per nuget.org; drop-in replacement for coverlet.collector 8.0.1 in the same csproj slot |
| dotnet-reportgenerator-globaltool | 5.5.10 | net10.0 (confirmed on nuget.org) | Installed as local tool, not a csproj package reference |

## Sources

- WebSearch: coverlet.collector / coverlet.msbuild threshold and VSTest-integration limitations — cross-checked against coverlet-coverage/coverlet GitHub docs (`Documentation/MSBuildIntegration.md`, `Documentation/VSTestIntegration.md`) — MEDIUM confidence
- WebFetch (nuget.org/packages/coverlet.msbuild, nuget.org/packages/coverlet.collector): version 10.0.1, released 2026-05-18 — MEDIUM confidence
- WebFetch (nuget.org/packages/dotnet-reportgenerator-globaltool): version 5.5.10, released 2026-05-10, net10.0-compatible — MEDIUM confidence
- WebSearch: ExcludeByFile/ExcludeByAttribute exclusion patterns for top-level-statement Program.cs — MEDIUM confidence
- WebSearch: xUnit v3 / Microsoft Testing Platform incompatibility with coverlet.collector — MEDIUM confidence
- WebSearch: Microsoft.Extensions.TimeProvider.Testing (FakeTimeProvider) — version 10.7.0 — MEDIUM confidence
- WebSearch: SSH.NET `SshCommand` exposes `ExitStatus`/`Result`/`Error` only, no errno property — MEDIUM confidence (general POSIX `strerror` text mapping is standard systems knowledge, not SSH.NET-specific)
- Direct read: `src/NasFanController/Infrastructure/SshConnectionManager.cs`, `src/NasFanController/NasFanController.csproj`, `tests/NasFanController.Tests/NasFanController.Tests.csproj`, `.planning/PROJECT.md`, `.planning/MILESTONES.md` — HIGH confidence (primary source, this repo)
- Note: Context7 MCP was not available in this session; all package-version claims were independently verified against the vendor's own NuGet.org package page via WebFetch rather than relying on WebSearch snippets alone.

---
*Stack research for: TrueNAS Fan Controller v1.2 — startup reliability + test coverage*
*Researched: 2026-07-04*
