# Phase 1: Hardware Foundation - Research

**Researched:** 2026-03-03
**Domain:** Linux sysfs/hwmon, .NET 10 IConfiguration, startup validation, hardware detection CLI
**Confidence:** HIGH (sysfs spec, .NET patterns) / MEDIUM (TrueNAS-specific QNAP behavior)

---

<user_constraints>
## User Constraints (from CONTEXT.md)

### Locked Decisions
- Detection utility is an app subcommand (`--detect` flag), not a separate console project — one binary, different mode
- Output: structured human-readable report of all discovered hwmon chips (name, driver, capabilities: has PWM? has fan input? has temp?) followed by a ready-to-paste .env block for the recommended fan-capable chip
- Show all discovered chips, highlight/recommend the one with PWM control capability
- Full probe mode: reads chip names and paths AND attempts a test write to verify sysfs is writable, reporting clearly if read-only (TrueNAS namespace issue)
- Fail fast: if required sysfs paths are missing or unreadable, the app refuses to start — no web server starts
- Diagnostic error messages with fix suggestions: each error includes what's wrong, what was expected, and a concrete fix (e.g., "Run `dotnet run -- --detect` to discover available paths, then update your .env file")
- Report all validation errors at once: check every configured path, collect all failures, print them in one diagnostic block — user can fix everything in one pass
- Missing pwm1_enable: warn and continue — log a warning that mode-switching isn't available on this chip, but proceed normally since PWM writes still work (pwm1_enable is optional per hwmon spec)

### Claude's Discretion
- Exact env var naming convention (HWMON_PWM_PATH, HWMON_FAN_INPUT_PATH, etc.)
- Internal service/interface structure for the hardware abstraction layer
- sysfs read implementation details (sync vs async file I/O)
- Test project structure and approach
- Detection utility report formatting details

### Deferred Ideas (OUT OF SCOPE)
None — discussion stayed within phase scope
</user_constraints>

---

<phase_requirements>
## Phase Requirements

| ID | Description | Research Support |
|----|-------------|-----------------|
| CFG-01 | Hardware paths (temp, fan input, PWM, PWM enable) are configurable via environment variables | IConfiguration + IOptions pattern with ValidateOnStart; env var naming section below |
| CFG-02 | A hardware detection utility scans /sys/class/hwmon/ and prints available paths for temperature, fan input, and PWM control | Directory.EnumerateDirectories + File.ReadAllText pattern; chip discovery section below |
| CFG-03 | An .env.example file documents all required environment variables with sample values | Env var table in Standard Stack section; formatting guidance in Code Examples |
</phase_requirements>

---

## Summary

Phase 1 establishes the hardware abstraction layer and detection utility for a .NET 10 Blazor Server application running on TrueNAS SCALE (Docker container). The core technical challenge is reading and writing Linux sysfs files under `/sys/class/hwmon/` from inside a privileged Docker container, and building a detection utility that discovers chips, maps their capabilities, and generates ready-to-paste configuration.

The Linux hwmon sysfs interface is stable and well-specified: temperature in millidegrees Celsius from `temp*_input`, fan RPM from `fan*_input`, PWM write to `pwm*` (0-255), and mode control via `pwm*_enable` (1=manual, 2=auto). The `name` file under each `hwmon*` directory identifies the chip. The QNAP TS-469L uses the ITE IT8721F SuperIO chip via the `it87` kernel driver. A key deployment risk is that the `it87` module is confirmed on TrueNAS SCALE Dragonfish (24.04) but NOT on Electric Eel (24.10) — and sysfs writes require either `privileged: true` plus the "host network namespace" option in TrueNAS apps, or a plain `docker-compose.yml` with `privileged: true`.

On the .NET side, the standard pattern for fail-fast startup validation is `IOptions<T>.ValidateDataAnnotations().ValidateOnStart()`, but for sysfs path existence/readability checks (which cannot use data annotations alone), the correct approach is an `IHostedService` that attempts to read each configured path in `StartAsync()`, collects all failures, logs them as a diagnostic block, then calls `IHostApplicationLifetime.StopApplication()` to abort before Kestrel accepts requests.

**Primary recommendation:** Use `IOptions<HardwareOptions>` with `ValidateOnStart` for null/empty checks, plus a dedicated `HardwareStartupValidator` hosted service for live sysfs path probing. Register hardware services before the hosted service to ensure DI is ready.

---

## Standard Stack

### Core
| Library | Version | Purpose | Why Standard |
|---------|---------|---------|--------------|
| Microsoft.Extensions.Options | (in-box .NET 10) | Strongly-typed env var binding with validation | Standard .NET pattern, no extra packages for web SDK |
| Microsoft.Extensions.Hosting | (in-box .NET 10) | IHostedService for startup/shutdown hooks | Native lifecycle management |
| System.IO (BCL) | (in-box .NET 10) | sysfs file reads/writes | Direct file I/O to /sys virtual filesystem |

### Supporting
| Library | Version | Purpose | When to Use |
|---------|---------|---------|-------------|
| Microsoft.Extensions.Logging | (in-box .NET 10) | Structured logging to stdout | All error/warning output in startup validator |
| Microsoft.Extensions.DependencyInjection | (in-box .NET 10) | DI container | Service registration |

### Alternatives Considered
| Instead of | Could Use | Tradeoff |
|------------|-----------|----------|
| System.IO direct reads | LibreHardwareMonitor / lm-sensors CLI | librehardware is Windows-only; lm-sensors is Linux but adds process-spawn complexity and Python dependency risk |
| IHostedService validator | Middleware pipeline checks | Middleware runs after Kestrel starts; IHostedService runs before |
| IOptions ValidateOnStart | Manual IConfiguration.GetValue checks | Options pattern is more structured, reusable, testable |

**Installation:**
```bash
# No extra packages needed — all in Microsoft.NET.Sdk.Web for .NET 10
dotnet new blazorserver -f net10.0
```

---

## Architecture Patterns

### Recommended Project Structure
```
src/
├── Hardware/
│   ├── HardwareOptions.cs       # IOptions config record
│   ├── ISysfsReader.cs          # Interface: ReadAsync, WriteAsync, Exists
│   ├── SysfsReader.cs           # Implementation: File.ReadAllTextAsync / WriteAllTextAsync
│   ├── IFanService.cs           # Interface: GetFanRpm, GetTemp, SetPwm
│   ├── FanService.cs            # Implementation using ISysfsReader
│   └── HardwareStartupValidator.cs  # IHostedService: probe all paths on startup
├── Detection/
│   └── HwmonDetector.cs         # --detect mode: enumerate /sys/class/hwmon/*
├── Program.cs                   # DI registration, --detect arg routing
└── .env.example                 # All env vars with sample values
```

### Pattern 1: IOptions with ValidateOnStart (env var null/empty checks)
**What:** Bind all hardware paths from environment variables into a strongly-typed record, validate non-null at startup before any service starts.
**When to use:** For all required string env vars (paths, thresholds). Fails app before Kestrel starts if any are missing.
**Example:**
```csharp
// Source: https://learn.microsoft.com/en-us/aspnet/core/fundamentals/configuration/options?view=aspnetcore-10.0

// HardwareOptions.cs
public class HardwareOptions
{
    public const string Section = "Hardware";

    [Required]
    public string TempInputPath { get; set; } = null!;

    [Required]
    public string FanInputPath { get; set; } = null!;

    [Required]
    public string PwmPath { get; set; } = null!;

    // Optional — warn and continue if missing
    public string? PwmEnablePath { get; set; }
}

// Program.cs
builder.Services
    .AddOptions<HardwareOptions>()
    .Bind(builder.Configuration.GetSection(HardwareOptions.Section))
    .ValidateDataAnnotations()
    .ValidateOnStart();
```

**Environment variable naming:** ASP.NET Core maps double underscore `__` to section separator `:`. For the Section-based bind above, env vars are:
```
Hardware__TempInputPath=/sys/class/thermal/thermal_zone0/temp
Hardware__FanInputPath=/sys/class/hwmon/hwmon0/fan1_input
Hardware__PwmPath=/sys/class/hwmon/hwmon0/pwm1
Hardware__PwmEnablePath=/sys/class/hwmon/hwmon0/pwm1_enable
```

Alternatively, use a flat prefix (`HWMON_`) with a custom `AddEnvironmentVariables("HWMON_")` provider for Docker-friendly naming — then bind manually or with flat property names.

### Pattern 2: IHostedService Startup Validator (live sysfs probing)
**What:** An `IHostedService` that in `StartAsync()` attempts to read every configured path, collects errors, prints diagnostic block, then calls `IHostApplicationLifetime.StopApplication()` if any required path fails.
**When to use:** Always register this after IOptions validation. Catches paths that are configured but don't exist on this specific hardware.
**Example:**
```csharp
// Source: ASP.NET Core IHostedService + IHostApplicationLifetime pattern
// https://andrewlock.net/introducing-ihostlifetime-and-untangling-the-generic-host-startup-interactions/

public class HardwareStartupValidator(
    IOptions<HardwareOptions> options,
    IHostApplicationLifetime lifetime,
    ILogger<HardwareStartupValidator> logger) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        var opts = options.Value;
        var errors = new List<string>();

        await ProbeReadAsync(opts.TempInputPath, "TEMP_INPUT", errors, cancellationToken);
        await ProbeReadAsync(opts.FanInputPath, "FAN_INPUT", errors, cancellationToken);
        await ProbeReadAsync(opts.PwmPath, "PWM", errors, cancellationToken);
        await ProbePwmWriteAsync(opts.PwmPath, errors, cancellationToken);

        // Optional path — warn, don't fail
        if (!string.IsNullOrEmpty(opts.PwmEnablePath) && !File.Exists(opts.PwmEnablePath))
            logger.LogWarning("pwm1_enable not found at {Path} — manual mode switching unavailable, PWM writes will still work", opts.PwmEnablePath);

        if (errors.Count > 0)
        {
            logger.LogError("Hardware validation failed. {Count} error(s):", errors.Count);
            foreach (var err in errors)
                logger.LogError("  {Error}", err);
            logger.LogError("Run 'dotnet run -- --detect' to discover available paths, then update your .env file.");
            lifetime.StopApplication();
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private static async Task ProbeReadAsync(string path, string varName, List<string> errors, CancellationToken ct)
    {
        if (!File.Exists(path))
        {
            errors.Add($"{varName}: path '{path}' does not exist — check Hardware__{varName}Path env var");
            return;
        }
        try { await File.ReadAllTextAsync(path, ct); }
        catch (UnauthorizedAccessException)
        {
            errors.Add($"{varName}: path '{path}' exists but is not readable — check container permissions");
        }
        catch (IOException ex)
        {
            errors.Add($"{varName}: path '{path}' read failed — {ex.Message}");
        }
    }

    private static async Task ProbePwmWriteAsync(string pwmPath, List<string> errors, CancellationToken ct)
    {
        if (!File.Exists(pwmPath)) return; // already caught above
        try
        {
            string current = (await File.ReadAllTextAsync(pwmPath, ct)).Trim();
            // Write back the same value — verifies write access without changing state
            await File.WriteAllTextAsync(pwmPath, current, ct);
        }
        catch (UnauthorizedAccessException)
        {
            errors.Add($"PWM write failed: '{pwmPath}' is read-only. " +
                       "Enable 'Host Network Namespace' in TrueNAS app settings or add 'privileged: true' to docker-compose.yml");
        }
        catch (IOException ex)
        {
            errors.Add($"PWM write test failed: {ex.Message}");
        }
    }
}
```

### Pattern 3: hwmon Detection Utility (--detect mode)
**What:** Enumerate `/sys/class/hwmon/hwmon*`, read `name`, probe for `temp*_input`, `fan*_input`, `pwm*`, `pwm*_enable` files. Score each chip, recommend the one with PWM + fan input. Output human-readable report + ready-to-paste .env block.
**When to use:** Run once at setup to discover hardware paths.
**Example:**
```csharp
// Source: .NET Directory API + hwmon sysfs spec
// https://docs.kernel.org/hwmon/sysfs-interface.html

public static class HwmonDetector
{
    const string HwmonBase = "/sys/class/hwmon";

    public static void RunDetect()
    {
        Console.WriteLine("=== TrueNAS Fan Controller — Hardware Detection ===\n");

        if (!Directory.Exists(HwmonBase))
        {
            Console.WriteLine($"ERROR: {HwmonBase} not found. Is /sys mounted?");
            return;
        }

        var chips = Directory.EnumerateDirectories(HwmonBase, "hwmon*")
            .Select(ProbeChip)
            .OrderByDescending(c => c.Score)
            .ToList();

        if (chips.Count == 0)
        {
            Console.WriteLine("No hwmon chips found.");
            return;
        }

        foreach (var chip in chips)
            PrintChipReport(chip);

        var recommended = chips.FirstOrDefault(c => c.HasPwm && c.HasFanInput);
        if (recommended is not null)
            PrintEnvBlock(recommended);
        else
            Console.WriteLine("WARNING: No chip with both PWM control and fan input found.");
    }

    private static HwmonChip ProbeChip(string dir)
    {
        string name = ReadTrimmed(Path.Combine(dir, "name")) ?? Path.GetFileName(dir);
        var tempPaths = Glob(dir, "temp*_input");
        var fanPaths = Glob(dir, "fan*_input");
        var pwmPaths = Glob(dir, "pwm[0-9]");  // bare pwm1, pwm2 — not pwm1_enable
        var pwmEnablePaths = Glob(dir, "pwm*_enable");

        return new HwmonChip(
            Dir: dir,
            Name: name,
            TempPaths: tempPaths,
            FanPaths: fanPaths,
            PwmPaths: pwmPaths,
            PwmEnablePaths: pwmEnablePaths);
    }
}
```

**Critical gotcha:** hwmon directory numbering (`hwmon0`, `hwmon1`) is NOT stable across reboots. Always detect by chip `name`, never hard-code the index. The detection utility resolves this by writing the full path (e.g., `/sys/class/hwmon/hwmon2/pwm1`) into the .env block at detection time — the user re-runs `--detect` if paths change after a reboot.

### Pattern 4: ISysfsReader abstraction
**What:** An interface over `File.ReadAllTextAsync` / `File.WriteAllTextAsync` that makes downstream services testable without live sysfs.
**When to use:** Always — lets Phase 2 fan service and Phase 3 monitoring work in unit tests with a mock/stub.
```csharp
public interface ISysfsReader
{
    Task<string> ReadAsync(string path, CancellationToken ct = default);
    Task WriteAsync(string path, string value, CancellationToken ct = default);
    bool Exists(string path);
}

public sealed class SysfsReader : ISysfsReader
{
    public Task<string> ReadAsync(string path, CancellationToken ct = default)
        => File.ReadAllTextAsync(path, ct);

    public Task WriteAsync(string path, string value, CancellationToken ct = default)
        => File.WriteAllTextAsync(path, value, ct);

    public bool Exists(string path) => File.Exists(path);
}
```

### Anti-Patterns to Avoid
- **Hard-coding hwmon index:** `/sys/class/hwmon/hwmon0/pwm1` in code. The index changes across reboots. Env vars hold the full path, resolved at detection time.
- **Synchronous File.ReadAllText in async context:** Blocks a thread pool thread. Use `File.ReadAllTextAsync` everywhere in async service methods.
- **Throwing on pwm1_enable absence:** The spec defines it as optional on some chips. Log a warning, don't fail startup.
- **Lazy IOptions validation only:** Without `ValidateOnStart`, a missing env var won't fail until the first request hits the service.
- **Parsing temperature without dividing by 1000:** sysfs temp values are in millidegrees Celsius (e.g., `47000` = 47°C). Divide by 1000 before display.
- **Glob patterns matching pwm1_enable as a PWM output:** The pwm control file is bare `pwm1` (no underscore), not `pwm1_enable`. Filter with `!path.Contains('_')` or regex `pwm\d+$`.

---

## Don't Hand-Roll

| Problem | Don't Build | Use Instead | Why |
|---------|-------------|-------------|-----|
| Env var binding + validation | Custom config parsing + manual null checks | IOptions + ValidateDataAnnotations + ValidateOnStart | Handles type conversion, section hierarchy, Docker env var naming, eager failure |
| Startup abort on missing config | Thread.Sleep + Environment.Exit | IHostApplicationLifetime.StopApplication() | Graceful shutdown, respects IHostedService ordering |
| Hardware path discovery logic | Custom kernel interface wrappers | Direct sysfs file I/O (System.IO) | sysfs is a stable virtual filesystem — no library needed on Linux |

**Key insight:** The sysfs interface is intentionally minimal — every sensor attribute is a single plain-text file. The complexity is in discovery (which hwmon index, which pwm number) and deployment (read-only namespace), not in the I/O itself.

---

## Common Pitfalls

### Pitfall 1: sysfs is Read-Only in Docker on TrueNAS SCALE
**What goes wrong:** Writing to `/sys/class/hwmon/hwmonX/pwm1` throws `IOException` ("Read-only file system"). Reads work fine. This causes the startup write-test to fail with a confusing error.
**Why it happens:** TrueNAS SCALE (since 23.10 Cobia) mounts the sysfs namespace as read-only inside Docker containers by default. The container sees the files but cannot write them.
**How to avoid:**
- In TrueNAS Electric Eel (24.10): use a Docker Compose YAML with `privileged: true` and optionally `network_mode: host`. Electric Eel supports full custom YAML deployment.
- The TrueNAS UI setting name varies by version — the startup write-test error message should say exactly: "Enable 'Host Network Namespace' in TrueNAS app settings or add `privileged: true` to your docker-compose.yml".
- In `docker-compose.yml`: `privileged: true` is required. `/sys` does not need an explicit bind mount when privileged mode is used.
**Warning signs:** `IOException: Read-only file system` on pwm write. Reads of `pwm1` succeed but writes fail.

### Pitfall 2: hwmon Directory Index Changes After Reboot
**What goes wrong:** `/sys/class/hwmon/hwmon0` on one boot becomes `/sys/class/hwmon/hwmon2` on the next boot, breaking hard-coded paths.
**Why it happens:** Kernel modules load in non-deterministic order; each loaded hwmon driver claims the next available index.
**How to avoid:** The detection utility writes the full resolved path into the .env block. Documented in README: "Re-run `--detect` if hwmon paths change after a system reboot."
**Warning signs:** App starts fine after reboot but fans report 0 RPM, or startup validation fails citing a path that existed yesterday.

### Pitfall 3: it87 Module Unavailable on Electric Eel
**What goes wrong:** `/sys/class/hwmon/` has no chip with the `it87` name, or is empty. The IT8721F SuperIO chip in the QNAP TS-469L is not exposed.
**Why it happens:** The `it87` kmod build was confirmed working on TrueNAS SCALE Dragonfish (24.04) but NOT on Electric Eel (24.10) — the build toolchain (`make`, `gcc`) is no longer available without enabling developer mode, which iXSystems does not support.
**How to avoid:** The detection utility handles this gracefully by showing "No chips found" with a clear message. The `--detect` output should include the TrueNAS version and a note about kernel module availability. This is a deployment blocker that must be tested on live hardware — it cannot be resolved at the code level.
**Warning signs:** Empty `/sys/class/hwmon/` directory or only non-fan chips (e.g., `acpitz` for CPU thermal but no `it87`).

### Pitfall 4: Temperature Unit Confusion
**What goes wrong:** App displays `47000°C` instead of `47°C`.
**Why it happens:** hwmon `temp*_input` values are in millidegrees Celsius.
**How to avoid:** Always divide by 1000: `int tempC = int.Parse(raw.Trim()) / 1000;`
**Warning signs:** Temperature readings 1000x expected values.

### Pitfall 5: pwm1_enable Absent Causes Startup Failure
**What goes wrong:** App fails to start because `pwm1_enable` is missing.
**Why it happens:** Some hwmon drivers (particularly for chips that only support manual PWM) don't expose `pwm1_enable`. The LOCKED DECISION is: warn and continue.
**How to avoid:** `PwmEnablePath` is optional in `HardwareOptions`. Only log a warning if it's configured but missing. Don't include `[Required]` annotation on this field.
**Warning signs:** App fails to start on hardware where PWM writes work fine.

---

## Code Examples

Verified patterns from official sources:

### Read temperature from sysfs
```csharp
// Source: https://docs.kernel.org/hwmon/sysfs-interface.html
// temp*_input = millidegrees Celsius
string raw = await File.ReadAllTextAsync("/sys/class/thermal/thermal_zone0/temp", ct);
int tempMilliC = int.Parse(raw.Trim());
int tempC = tempMilliC / 1000;
```

### Read fan RPM from sysfs
```csharp
// Source: https://docs.kernel.org/hwmon/sysfs-interface.html
// fan*_input = RPM
string raw = await File.ReadAllTextAsync("/sys/class/hwmon/hwmon0/fan1_input", ct);
int rpm = int.Parse(raw.Trim());
```

### Write PWM value to sysfs
```csharp
// Source: https://docs.kernel.org/hwmon/sysfs-interface.html
// pwm* = 0-255, requires privileged container
await File.WriteAllTextAsync("/sys/class/hwmon/hwmon0/pwm1", pwmValue.ToString(), ct);
```

### Set manual PWM mode
```csharp
// pwm*_enable = 1 (manual), 2 (auto/automatic)
await File.WriteAllTextAsync("/sys/class/hwmon/hwmon0/pwm1_enable", "1", ct);
```

### Enumerate hwmon chips for detection
```csharp
// Source: https://docs.kernel.org/hwmon/sysfs-interface.html + .NET Directory API
var chips = Directory.EnumerateDirectories("/sys/class/hwmon", "hwmon*")
    .Select(dir => new {
        Dir = dir,
        Name = File.Exists(Path.Combine(dir, "name"))
               ? File.ReadAllText(Path.Combine(dir, "name")).Trim()
               : Path.GetFileName(dir),
        HasPwm  = Directory.EnumerateFiles(dir, "pwm?")
                           .Any(),  // bare pwm1, pwm2, etc.
        HasFan  = Directory.EnumerateFiles(dir, "fan*_input").Any(),
        HasTemp = Directory.EnumerateFiles(dir, "temp*_input").Any()
    })
    .ToList();
```

### .env.example format
```bash
# Hardware paths — discovered by running: dotnet run -- --detect
# Temperature source (millidegrees Celsius, divide by 1000 for display)
Hardware__TempInputPath=/sys/class/thermal/thermal_zone0/temp

# Fan speed source (RPM)
Hardware__FanInputPath=/sys/class/hwmon/hwmon0/fan1_input

# PWM control (0-255, requires privileged container)
Hardware__PwmPath=/sys/class/hwmon/hwmon0/pwm1

# PWM mode control (optional — warn if missing, not required for PWM writes)
# 1 = manual mode, 2 = automatic mode
Hardware__PwmEnablePath=/sys/class/hwmon/hwmon0/pwm1_enable
```

### IOptions registration with ValidateOnStart
```csharp
// Source: https://learn.microsoft.com/en-us/aspnet/core/fundamentals/configuration/options?view=aspnetcore-10.0
builder.Services
    .AddOptions<HardwareOptions>()
    .Bind(builder.Configuration.GetSection(HardwareOptions.Section))
    .ValidateDataAnnotations()
    .ValidateOnStart();

// Register the sysfs reader abstraction
builder.Services.AddSingleton<ISysfsReader, SysfsReader>();

// Register startup validator — runs before Kestrel accepts requests
builder.Services.AddHostedService<HardwareStartupValidator>();
```

---

## State of the Art

| Old Approach | Current Approach | When Changed | Impact |
|--------------|------------------|--------------|--------|
| Kubernetes-based apps (TrueNAS SCALE 22.12–24.04) | Docker Compose with `privileged: true` (24.10+) | TrueNAS Electric Eel 24.10 (Oct 2024) | Simpler `docker-compose.yml`; no more Helm chart; custom YAML apps fully supported |
| Eager validation via custom IHostedService only | `ValidateOnStart()` built into IOptions (since .NET 6) | .NET 6 (2021), stable in .NET 10 | Official mechanism for fail-fast options validation; no custom hosted service needed just for null checks |
| Hard-coded hwmon paths in fancontrol config | Env-var configured paths with detection utility | Community best practice since lm-sensors 3.0 | Required because hwmon index is non-deterministic |

**Deprecated/outdated:**
- `/proc/sys` temperature paths: sysfs (`/sys/class/`) replaced procfs for hardware monitoring in kernel 2.6+
- `pwm1_enable=0` for full speed: value `0` means "no fan speed control (fan at full speed)" — do not use for "manual mode"; use `1` for manual

---

## Open Questions

1. **it87 module availability on Electric Eel (24.10)**
   - What we know: Confirmed broken on Electric Eel-RC.2; asustor-it87 kmod worked on Dragonfish (24.04) but not Electric Eel; iXSystems closed the feature request to include a newer it87 module
   - What's unclear: Whether TrueNAS SCALE Electric Eel GA (24.10.x latest) restored any kmod build capability, or if the QNAP-EC module approach works for the TS-469L's IT8721F chip
   - Recommendation: The `--detect` mode must handle empty /sys/class/hwmon gracefully with a specific message about kernel module requirements. Real hardware testing is mandatory before Phase 1 is considered complete. Document this in `.env.example` and README.

2. **QNAP TS-469L: it87 vs qnap-mcu-hwmon**
   - What we know: TS-469L uses IT8721F SuperIO (confirmed from firmware analysis); `it87` is the correct kernel driver. The new `qnap-mcu-hwmon` driver (merged to kernel in late 2024) targets newer QNAP MCU-based NAS devices, NOT the older EC/SuperIO architecture used in TS-469L.
   - What's unclear: Whether a pre-built it87 kmod package exists for the specific kernel version shipped with Electric Eel
   - Recommendation: Log the kernel version and available hwmon chip names during `--detect` to aid debugging. Detection output should advise loading `it87` module if no suitable chip found.

3. **File.EnumerateFiles glob patterns on Linux**
   - What we know: `Directory.EnumerateFiles(dir, "pwm?")` matches single-character suffixes (pwm1, pwm2) but the pattern behavior for `?` in System.IO on Linux is identical to Windows (single wildcard char) — confirmed standard behavior
   - What's unclear: Whether `pwm?` correctly excludes `pwm1_enable` (it should — `_enable` is more than one char after `pwm`)
   - Recommendation: Use `pwm?` for bare PWM files, `pwm*_enable` for enable files. Add a regression test if behavior differs on Linux.

---

## Sources

### Primary (HIGH confidence)
- [docs.kernel.org/hwmon/sysfs-interface.html](https://docs.kernel.org/hwmon/sysfs-interface.html) — temp/fan/pwm file naming, units, pwm_enable values
- [learn.microsoft.com — Options pattern in ASP.NET Core (.NET 10)](https://learn.microsoft.com/en-us/aspnet/core/fundamentals/configuration/options?view=aspnetcore-10.0) — IOptions, ValidateDataAnnotations, ValidateOnStart
- [docs.kernel.org/hwmon/it87.html](https://docs.kernel.org/hwmon/it87.html) — IT8721F chip support confirmed in it87 driver

### Secondary (MEDIUM confidence)
- [andrewlock.net — Introducing IHostLifetime](https://andrewlock.net/introducing-ihostlifetime-and-untangling-the-generic-host-startup-interactions/) — IHostApplicationLifetime.StopApplication() pattern
- [forums.truenas.com — it87 feature request (closed)](https://forums.truenas.com/t/closed-include-more-up-to-date-it87-module/23861) — confirms it87 not bundled in TrueNAS SCALE
- [truenas.com docs — Electric Eel 24.10](https://www.truenas.com/docs/scale/24.10/) — Docker Compose privileged support confirmed
- [wiki.archlinux.org — Fan speed control](https://wiki.archlinux.org/title/Fan_speed_control) — pwm_enable semantics, hwmon index instability

### Tertiary (LOW confidence — flag for validation)
- Community reports that it87 kmod breaks on Electric Eel RC.2 — needs verification against GA release (24.10.x)
- Reports that "Host Network Namespace" option enables sysfs writes in TrueNAS app UI — TrueNAS version-specific, verify on target system

---

## Metadata

**Confidence breakdown:**
- Standard stack (.NET IOptions, IHostedService): HIGH — verified against official Microsoft docs
- sysfs hwmon interface (paths, units, pwm_enable values): HIGH — verified against kernel.org official documentation
- it87 / IT8721F on QNAP TS-469L: HIGH for chip identity, MEDIUM for TrueNAS SCALE availability
- Electric Eel sysfs write / privileged mode: MEDIUM — Docker Compose privileged confirmed; UI setting name is LOW (varies by version)
- it87 module on Electric Eel GA: LOW — only community reports, no official source

**Research date:** 2026-03-03
**Valid until:** 2026-04-03 (30 days) — TrueNAS SCALE release cadence means Electric Eel specifics may change sooner; re-verify it87 module status if implementation is delayed
