---
phase: 01-hardware-foundation
plan: 01
subsystem: infra
tags: [dotnet, blazor-server, sysfs, hardware-abstraction, options-pattern, hosted-service]

# Dependency graph
requires: []
provides:
  - ".NET 10 Blazor Server project scaffold targeting net10.0"
  - "ISysfsReader interface for testable sysfs file I/O (ReadAsync, WriteAsync, Exists)"
  - "SysfsReader production implementation via System.IO"
  - "HardwareOptions with three Required string properties and one optional nullable PwmEnablePath"
  - "HardwareStartupValidator IHostedService with fail-fast diagnostics and StopApplication on failure"
  - "IOptions<HardwareOptions> bound to Hardware__ environment variables with ValidateOnStart"
affects:
  - 01-02-hardware-detection
  - 02-01-background-monitoring
  - 02-02-circular-buffer
  - 02-03-safety-lifecycle

# Tech tracking
tech-stack:
  added:
    - ".NET 10 SDK (net10.0 target framework)"
    - "Blazor Server (blazorserver template, net7.0 upgraded to net10.0)"
    - "Microsoft.Extensions.Options (built-in, ValidateDataAnnotations + ValidateOnStart)"
    - "Microsoft.Extensions.Hosting (IHostedService, IHostApplicationLifetime)"
  patterns:
    - "IOptions<T> pattern with ValidateDataAnnotations + ValidateOnStart for environment-variable-driven config"
    - "ISysfsReader abstraction over System.IO for testable hardware I/O"
    - "IHostedService for startup validation with fail-fast + StopApplication()"
    - "Collect-all-errors-then-report pattern for startup diagnostics"

key-files:
  created:
    - src/NasFanController/Hardware/HardwareOptions.cs
    - src/NasFanController/Hardware/ISysfsReader.cs
    - src/NasFanController/Hardware/SysfsReader.cs
    - src/NasFanController/Hardware/HardwareStartupValidator.cs
  modified:
    - src/NasFanController/NasFanController.csproj
    - src/NasFanController/Program.cs

key-decisions:
  - "Used blazorserver template (net7.0) then manually upgraded TargetFramework to net10.0 in csproj — dotnet new blazorserver -f net10.0 not supported by the template"
  - "PwmEnablePath is nullable string (string?) with no [Required] attribute — missing at runtime logs a warning and continues, never fails"
  - "HardwareStartupValidator write-back test: reads current PWM value then writes same value back — verifies write access without changing fan state"
  - "Collect-all-errors pattern: all required path failures accumulated in List<string> before any are reported, so user sees complete picture in one pass"

patterns-established:
  - "Hardware paths: always absolute sysfs file paths stored as string in HardwareOptions"
  - "Error messages: always include what is wrong, what was expected, and a concrete fix command"
  - "Optional sysfs paths: nullable string property with no [Required], handled with warn-and-continue"

requirements-completed: [CFG-01]

# Metrics
duration: 3min
completed: 2026-03-03
---

# Phase 1 Plan 01: Hardware Foundation - Project Scaffold Summary

**.NET 10 Blazor Server project with ISysfsReader abstraction, HardwareOptions IOptions binding to Hardware__ env vars, and HardwareStartupValidator hosted service that probes all sysfs paths at startup and stops the app with actionable error messages if any required path is missing or unreadable**

## Performance

- **Duration:** 3 min
- **Started:** 2026-03-03T17:12:15Z
- **Completed:** 2026-03-03T17:15:29Z
- **Tasks:** 2
- **Files modified:** 6 created/modified (31 total including scaffolded assets)

## Accomplishments

- Scaffolded .NET 10 Blazor Server project and upgraded target framework from net7.0 to net10.0
- Created ISysfsReader interface and SysfsReader production implementation, registered as singleton
- Created HardwareOptions with three [Required] properties (TempInputPath, FanInputPath, PwmPath) and one optional nullable property (PwmEnablePath), bound to Hardware__ environment variables with ValidateOnStart
- Created HardwareStartupValidator that probes all configured sysfs paths, collects all errors into a single diagnostic block, and calls StopApplication() if any required path fails

## Task Commits

Each task was committed atomically:

1. **Task 1: Create .NET project with hardware abstractions and configuration** - `f8db3dc` (feat)
2. **Task 2: Implement HardwareStartupValidator with fail-fast diagnostics** - `55ddb9f` (feat)

## Files Created/Modified

- `src/NasFanController/NasFanController.csproj` - .NET 10 Blazor Server project file (TargetFramework: net10.0)
- `src/NasFanController/Program.cs` - DI registrations: HardwareOptions (ValidateOnStart), ISysfsReader (singleton), HardwareStartupValidator (hosted service)
- `src/NasFanController/Hardware/HardwareOptions.cs` - Strongly-typed config with TempInputPath, FanInputPath, PwmPath ([Required]) and PwmEnablePath (optional nullable)
- `src/NasFanController/Hardware/ISysfsReader.cs` - Abstraction interface: ReadAsync, WriteAsync, Exists
- `src/NasFanController/Hardware/SysfsReader.cs` - Production System.IO implementation of ISysfsReader
- `src/NasFanController/Hardware/HardwareStartupValidator.cs` - IHostedService: probes all paths, collects errors, calls StopApplication on failure, warns on missing optional PwmEnablePath

## Decisions Made

- Used `dotnet new blazorserver` (net7.0 template) then manually upgraded `TargetFramework` to `net10.0` in the csproj, because the template does not accept `-f net10.0`. This produced a clean build with zero warnings on .NET 10.
- PwmEnablePath uses `string?` (nullable) with no `[Required]` attribute — the plan's locked decision is that missing pwm1_enable must warn and continue, never fail, because PWM writes work without mode control.
- Write-back test for PwmPath: reads current value then writes same value back to verify write access without changing the actual fan speed.
- Removed default Blazor template pages (Counter.razor, FetchData.razor, WeatherForecastService, SurveyPrompt) to keep the project shell clean for downstream phases.

## Deviations from Plan

### Auto-fixed Issues

**1. [Rule 3 - Blocking] Removed -f net10.0 flag from dotnet new blazorserver**
- **Found during:** Task 1 (project scaffold)
- **Issue:** `dotnet new blazorserver -f net10.0` failed — the template only supports net6.0 and net7.0 as -f options
- **Fix:** Scaffolded with default (net7.0) then manually updated `<TargetFramework>net7.0</TargetFramework>` to `<TargetFramework>net10.0</TargetFramework>` in the .csproj. Build succeeds with zero warnings on .NET 10 SDK 10.0.103.
- **Files modified:** src/NasFanController/NasFanController.csproj
- **Verification:** `dotnet build` reported "Build succeeded. 0 Warning(s). 0 Error(s)."
- **Committed in:** f8db3dc (Task 1 commit)

---

**Total deviations:** 1 auto-fixed (blocking - template incompatibility)
**Impact on plan:** No scope creep. The fix achieves the exact outcome specified in the plan (net10.0 target) via a manual csproj edit instead of a template flag.

## Issues Encountered

- The `blazorserver` template does not support `-f net10.0` as a framework option — only net6.0 and net7.0 are accepted by the template's `-f` parameter. Resolved by scaffolding with defaults and manually patching the csproj.

## User Setup Required

None - no external service configuration required. Hardware paths are configured via environment variables (Hardware__TempInputPath, Hardware__FanInputPath, Hardware__PwmPath, Hardware__PwmEnablePath) which are validated at startup.

## Next Phase Readiness

- ISysfsReader is available via DI for all downstream services (Phase 2 fan control and monitoring services)
- HardwareOptions is available via IOptions<HardwareOptions> for all downstream services
- HardwareStartupValidator is active and will fail fast with actionable diagnostics if sysfs paths are wrong
- Ready for Plan 01-02: Hardware detection utility (--detect subcommand)

## Self-Check: PASSED

- FOUND: src/NasFanController/Hardware/HardwareOptions.cs
- FOUND: src/NasFanController/Hardware/ISysfsReader.cs
- FOUND: src/NasFanController/Hardware/SysfsReader.cs
- FOUND: src/NasFanController/Hardware/HardwareStartupValidator.cs
- FOUND: src/NasFanController/Program.cs
- FOUND: src/NasFanController/NasFanController.csproj
- FOUND: .planning/phases/01-hardware-foundation/01-01-SUMMARY.md
- Commit f8db3dc verified in git log
- Commit 55ddb9f verified in git log

---
*Phase: 01-hardware-foundation*
*Completed: 2026-03-03*
