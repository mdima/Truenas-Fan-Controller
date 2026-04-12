---
phase: 01-hardware-foundation
plan: 02
subsystem: infra
tags: [dotnet, sysfs, hwmon, cli, hardware-detection, env-config]

# Dependency graph
requires:
  - phase: 01-hardware-foundation
    plan: 01
    provides: "HardwareOptions with Hardware__* env var names; ISysfsReader abstraction; Program.cs DI setup"
provides:
  - "HwmonDetector static class with RunDetect() that scans /sys/class/hwmon and reports all hwmon chips"
  - "--detect CLI subcommand wired into Program.cs before WebApplication.CreateBuilder"
  - ".env.example documenting all four Hardware__* environment variables with descriptions and sample values"
affects:
  - 02-01-background-monitoring
  - 02-02-circular-buffer
  - 02-03-safety-lifecycle

# Tech tracking
tech-stack:
  added: []
  patterns:
    - "CLI subcommand pattern: check args before WebApplication.CreateBuilder so DI/Kestrel never start"
    - "Static detection class with no DI dependencies — one-shot CLI tool uses synchronous System.IO"
    - "PWM file disambiguation: glob pwm? then filter paths containing '_' to exclude pwm1_enable/pwm1_freq"
    - "Chip scoring: +2 PWM, +2 fan input, +1 temp; highest score with both PWM and fan input = RECOMMENDED"

key-files:
  created:
    - src/NasFanController/Detection/HwmonDetector.cs
    - .env.example
  modified:
    - src/NasFanController/Program.cs

key-decisions:
  - "--detect check placed before WebApplication.CreateBuilder in Program.cs — detection runs with no config required, no DI container, no Kestrel"
  - "HwmonDetector uses synchronous File/Directory APIs — one-shot CLI tool, not a hot path; avoids async complexity"
  - "PWM file matching: Directory.EnumerateFiles(dir, 'pwm?') then filter !Contains('_') — resolves the gotcha where pwm1_enable would match pwm*"
  - "Recommended chip fallback for temp: if chip has no temp sensors, use /sys/class/thermal/thermal_zone0/temp (CPU thermal zone)"

patterns-established:
  - "Detection output: always list actual file paths indented under each capability heading"
  - "Write test: read-then-write-same-value to verify sysfs write access without changing fan state"
  - ".env.example: one comment block per variable with units, valid values, and optional/required status"

requirements-completed: [CFG-02, CFG-03]

# Metrics
duration: 2min
completed: 2026-03-03
---

# Phase 1 Plan 02: Hardware Detection Utility Summary

**Synchronous /sys/class/hwmon scanner with chip scoring, write-access test, and ready-to-paste .env block — invoked via `dotnet run -- --detect` before the web host starts**

## Performance

- **Duration:** ~2 min
- **Started:** 2026-03-03T17:18:38Z
- **Completed:** 2026-03-03T17:20:18Z
- **Tasks:** 2
- **Files modified:** 3 created/modified

## Accomplishments

- Created HwmonDetector static class that enumerates all hwmon* directories under /sys/class/hwmon, probes each chip for temp sensors, fan inputs, PWM controls, and PWM enable files, scores and sorts by capability, marks the best chip RECOMMENDED, tests sysfs write access, and prints a ready-to-paste .env block
- Wired --detect flag into Program.cs at the very top before WebApplication.CreateBuilder so the detection utility runs without starting Kestrel, DI container, or HardwareStartupValidator
- Created .env.example in the project root documenting all four Hardware__* environment variables with descriptions, units, valid values, and instructions for running the detection utility

## Task Commits

Each task was committed atomically:

1. **Task 1: Implement HwmonDetector with chip discovery, scoring, write test, and .env output** - `68d6644` (feat)
2. **Task 2: Wire --detect flag into Program.cs and create .env.example** - `6186194` (feat)

## Files Created/Modified

- `src/NasFanController/Detection/HwmonDetector.cs` - Static detection utility: RunDetect() scans hwmon, probes chips, scores, recommends, tests write access, prints .env block
- `src/NasFanController/Program.cs` - Added --detect check before builder creation with using NasFanController.Detection
- `.env.example` - Documents Hardware__TempInputPath, Hardware__FanInputPath, Hardware__PwmPath, Hardware__PwmEnablePath with descriptions and sample values

## Decisions Made

- `--detect` check placed before `WebApplication.CreateBuilder(args)` so HardwareStartupValidator (which requires Hardware__* env vars) never runs during detection mode. Detection works with zero configuration.
- Used synchronous File.ReadAllText / Directory APIs throughout — this is a one-shot CLI utility, not a hot path. Avoids async complexity and the need for async Main.
- PWM file disambiguation implemented as: `Directory.EnumerateFiles(dir, "pwm?")` then filter `.Where(p => !Path.GetFileName(p).Contains('_'))`. This handles the key gotcha from research: `pwm?` would normally match `pwm1_enable` on some file systems depending on glob behavior; the underscore filter makes it precise.
- Temperature fallback: if the recommended fan chip (selected for PWM + fan input) has no temperature sensors, use `/sys/class/thermal/thermal_zone0/temp` as the CPU temperature path. Existence of this path is checked and noted to the user.

## Deviations from Plan

None - plan executed exactly as written.

## Issues Encountered

None.

## User Setup Required

None — the detection utility itself IS the setup experience. Users run `dotnet run -- --detect` once to discover their hardware and get the .env block to paste.

## Next Phase Readiness

- `--detect` subcommand is complete and ready for users to run on their TrueNAS/QNAP hardware
- .env.example documents all environment variables that Phase 2 services will consume via IOptions<HardwareOptions>
- The ISysfsReader interface and HardwareOptions IOptions binding from Plan 01 remain unchanged and ready for Phase 2

## Self-Check: PASSED

- FOUND: src/NasFanController/Detection/HwmonDetector.cs
- FOUND: src/NasFanController/Program.cs (contains --detect check)
- FOUND: .env.example (contains Hardware__TempInputPath)
- Commit 68d6644 verified in git log
- Commit 6186194 verified in git log

---
*Phase: 01-hardware-foundation*
*Completed: 2026-03-03*
