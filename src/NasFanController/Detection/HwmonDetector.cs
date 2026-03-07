using NasFanController.Infrastructure;

namespace NasFanController.Detection;

/// <summary>
/// Hardware detection utility for hwmon chips in /sys/class/hwmon on a remote TrueNAS host.
/// Invoked via the --detect command-line argument.
/// This is a one-shot CLI tool — uses synchronous SSH commands (GetAwaiter().GetResult()) and
/// has no DI dependencies beyond the SSH connection manager.
/// </summary>
public static class HwmonDetector
{
    private const string HwmonBasePath = "/sys/class/hwmon";
    private const string FallbackThermalPath = "/sys/class/thermal/thermal_zone0/temp";

    /// <summary>
    /// Entry point for the --detect subcommand.
    /// Scans /sys/class/hwmon on the remote host via SSH, probes all chips, scores them,
    /// tests write access, and prints a ready-to-paste .env configuration block including
    /// SSH connection variables.
    /// </summary>
    public static void RunDetect(ISshConnectionManager ssh)
    {
        Console.WriteLine("=== TrueNAS Fan Controller — Hardware Detection ===");
        Console.WriteLine();

        // Step 2 — Check /sys/class/hwmon exists on remote host
        if (!RemoteDirExists(ssh, HwmonBasePath))
        {
            Console.WriteLine("ERROR: /sys/class/hwmon not found on remote TrueNAS host.");
            Console.WriteLine("Verify SSH connectivity and that the hwmon subsystem is available.");
            return;
        }

        // Step 3 — Enumerate chips on remote host
        var chipDirs = RemoteListDirs(ssh, HwmonBasePath, "hwmon*");

        if (chipDirs.Count == 0)
        {
            Console.WriteLine("No hwmon chips found under /sys/class/hwmon/ on remote host.");
            Console.WriteLine("The required kernel module (e.g., it87) may not be loaded.");
            Console.WriteLine("Try: modprobe it87");
            Console.WriteLine("On TrueNAS SCALE, the it87 module may need to be built from source.");
            return;
        }

        // Probe each chip
        var chips = chipDirs.Select(dir => ProbeChip(ssh, dir)).ToList();

        // Step 4 — Score and sort chips (descending by score)
        chips = chips.OrderByDescending(c => c.Score).ToList();

        // Identify recommended chip (highest score with both PWM and fan input)
        var recommended = chips.FirstOrDefault(c => c.PwmPaths.Count > 0 && c.FanInputPaths.Count > 0);

        // Step 5 — Print chip report for all chips
        foreach (var chip in chips)
        {
            bool isRecommended = recommended != null && chip.DirPath == recommended.DirPath;
            PrintChipReport(chip, isRecommended);
        }

        // Step 6 — Test sysfs write access on recommended chip
        if (recommended != null && recommended.PwmPaths.Count > 0)
        {
            TestWriteAccess(ssh, recommended.PwmPaths[0]);
        }

        // Step 7 — Print ready-to-paste .env block
        if (recommended != null)
        {
            PrintEnvBlock(ssh, recommended);
        }
        else
        {
            Console.WriteLine("WARNING: No chip with both PWM control and fan input found. Manual configuration required.");
        }
    }

    // -------------------------------------------------------------------------
    // Remote filesystem helpers (SSH-based replacements for File/Directory)
    // -------------------------------------------------------------------------

    private static bool RemoteDirExists(ISshConnectionManager ssh, string path)
    {
        try
        {
            var result = ssh.RunCommandAsync($"test -d {path} && echo 1 || echo 0")
                            .GetAwaiter().GetResult();
            return result.Trim() == "1";
        }
        catch
        {
            return false;
        }
    }

    private static bool RemoteFileExists(ISshConnectionManager ssh, string path)
    {
        try
        {
            var result = ssh.RunCommandAsync($"test -f {path} && echo 1 || echo 0")
                            .GetAwaiter().GetResult();
            return result.Trim() == "1";
        }
        catch
        {
            return false;
        }
    }

    private static string RemoteReadFile(ISshConnectionManager ssh, string path)
    {
        return ssh.RunCommandAsync($"cat {path}")
                  .GetAwaiter().GetResult();
    }

    private static void RemoteWriteFile(ISshConnectionManager ssh, string path, string value)
    {
        ssh.RunCommandAsync($"printf '%s' '{value}' > {path}")
           .GetAwaiter().GetResult();
    }

    /// <summary>
    /// Lists paths matching a glob pattern under <paramref name="baseDir"/> on the remote host.
    /// Returns an empty list when no matches found (ls exits non-zero, so we catch the exception).
    /// </summary>
    private static List<string> RemoteListDirs(ISshConnectionManager ssh, string baseDir, string pattern)
    {
        try
        {
            var raw = ssh.RunCommandAsync($"ls -d {baseDir}/{pattern} 2>/dev/null")
                         .GetAwaiter().GetResult();
            return raw.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                      .Select(p => p.Trim())
                      .Where(p => !string.IsNullOrEmpty(p))
                      .OrderBy(p => p)
                      .ToList();
        }
        catch
        {
            return [];
        }
    }

    /// <summary>
    /// Lists files matching a glob pattern in a directory on the remote host.
    /// Returns an empty list when no matches found.
    /// </summary>
    private static List<string> RemoteEnumerateFiles(ISshConnectionManager ssh, string dir, string pattern)
    {
        try
        {
            var raw = ssh.RunCommandAsync($"ls {dir}/{pattern} 2>/dev/null")
                         .GetAwaiter().GetResult();
            return raw.Split('\n', StringSplitOptions.RemoveEmptyEntries)
                      .Select(p => p.Trim())
                      .Where(p => !string.IsNullOrEmpty(p))
                      .OrderBy(p => p)
                      .ToList();
        }
        catch
        {
            return [];
        }
    }

    // -------------------------------------------------------------------------
    // Chip probing
    // -------------------------------------------------------------------------

    private static ChipInfo ProbeChip(ISshConnectionManager ssh, string dirPath)
    {
        // Read chip name
        string name;
        var namePath = $"{dirPath}/name";
        try
        {
            name = RemoteFileExists(ssh, namePath)
                ? RemoteReadFile(ssh, namePath).Trim()
                : Path.GetFileName(dirPath);
        }
        catch
        {
            name = Path.GetFileName(dirPath);
        }

        // Find temperature inputs
        var tempPaths = RemoteEnumerateFiles(ssh, dirPath, "temp*_input");

        // Find fan inputs
        var fanPaths = RemoteEnumerateFiles(ssh, dirPath, "fan*_input");

        // Find PWM controls — must be pwm followed by a single digit ONLY.
        // Use pwm? glob then filter out any path containing '_' to exclude pwm1_enable, pwm1_freq, etc.
        var pwmPaths = RemoteEnumerateFiles(ssh, dirPath, "pwm?")
            .Where(p => !Path.GetFileName(p).Contains('_'))
            .ToList();

        // Find PWM enable files
        var pwmEnablePaths = RemoteEnumerateFiles(ssh, dirPath, "pwm*_enable");

        // Score: +2 for PWM, +2 for fan input, +1 for temp
        int score = (pwmPaths.Count > 0 ? 2 : 0)
                  + (fanPaths.Count > 0 ? 2 : 0)
                  + (tempPaths.Count > 0 ? 1 : 0);

        return new ChipInfo
        {
            DirPath = dirPath,
            Name = name,
            TempPaths = tempPaths,
            FanInputPaths = fanPaths,
            PwmPaths = pwmPaths,
            PwmEnablePaths = pwmEnablePaths,
            Score = score,
        };
    }

    // -------------------------------------------------------------------------
    // Output formatting
    // -------------------------------------------------------------------------

    private static void PrintChipReport(ChipInfo chip, bool isRecommended)
    {
        string dirName = Path.GetFileName(chip.DirPath);
        string recommendedTag = isRecommended ? " [RECOMMENDED]" : string.Empty;
        Console.WriteLine($"--- {dirName}: {chip.Name}{recommendedTag} ---");
        Console.WriteLine($"Path:         {chip.DirPath}");
        Console.WriteLine($"Driver/Chip:  {chip.Name}");

        // Temperature
        PrintCapability("Temperature", chip.TempPaths, "sensor");

        // Fan Input
        PrintCapability("Fan Input", chip.FanInputPaths, "sensor");

        // PWM Control
        PrintCapability("PWM Control", chip.PwmPaths, "output");

        // PWM Enable
        PrintCapability("PWM Enable", chip.PwmEnablePaths, "file");

        Console.WriteLine();
    }

    private static void PrintCapability(string label, List<string> paths, string unit)
    {
        string paddedLabel = (label + ":").PadRight(14);
        if (paths.Count == 0)
        {
            Console.WriteLine($"{paddedLabel}NO");
        }
        else
        {
            string plural = paths.Count == 1 ? unit : unit + "s";
            Console.WriteLine($"{paddedLabel}YES ({paths.Count} {plural})");
            foreach (var path in paths)
            {
                Console.WriteLine($"                {path}");
            }
        }
    }

    private static void TestWriteAccess(ISshConnectionManager ssh, string pwmPath)
    {
        try
        {
            string currentValue = RemoteReadFile(ssh, pwmPath).Trim();
            RemoteWriteFile(ssh, pwmPath, currentValue);
            Console.WriteLine("Write test:   PASSED — sysfs is writable");
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("Permission denied") || ex.Message.Contains("read-only"))
        {
            Console.WriteLine("Write test:   FAILED — sysfs is READ-ONLY");
            Console.WriteLine("  Enable 'Host Network Namespace' in TrueNAS app settings");
            Console.WriteLine("  or add 'privileged: true' to docker-compose.yml");
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Write test:   FAILED — {ex.Message}");
        }

        Console.WriteLine();
    }

    private static void PrintEnvBlock(ISshConnectionManager ssh, ChipInfo chip)
    {
        // Determine temperature path
        string tempPath;
        if (chip.TempPaths.Count > 0)
        {
            tempPath = chip.TempPaths[0];
        }
        else if (RemoteFileExists(ssh, FallbackThermalPath))
        {
            tempPath = FallbackThermalPath;
            Console.WriteLine($"Note: Recommended chip has no temperature sensors. Using CPU thermal zone: {FallbackThermalPath}");
            Console.WriteLine();
        }
        else
        {
            tempPath = FallbackThermalPath;
            Console.WriteLine($"Note: Recommended chip has no temperature sensors. Defaulting to {FallbackThermalPath} (may not exist — verify on your system).");
            Console.WriteLine();
        }

        string fanPath = chip.FanInputPaths[0];
        string pwmPath = chip.PwmPaths[0];
        string pwmEnableLine = chip.PwmEnablePaths.Count > 0
            ? $"Hardware__PwmEnablePath={chip.PwmEnablePaths[0]}"
            : $"# Hardware__PwmEnablePath=  (no pwm*_enable file found — optional, comment out if not needed)";

        // Read SSH connection vars from environment (set when running --detect)
        string sshHost     = Environment.GetEnvironmentVariable("SSH__Host")     ?? "truenas.local";
        string sshPort     = Environment.GetEnvironmentVariable("SSH__Port")     ?? "22";
        string sshUsername = Environment.GetEnvironmentVariable("SSH__Username") ?? "root";

        Console.WriteLine("=== Recommended Configuration ===");
        Console.WriteLine();
        Console.WriteLine("Copy the following into your .env file:");
        Console.WriteLine();

        // SSH connection variables
        Console.WriteLine($"SSH__Host={sshHost}");
        Console.WriteLine($"SSH__Port={sshPort}");
        Console.WriteLine($"SSH__Username={sshUsername}");
        Console.WriteLine($"SSH__Password=<your-password>");
        Console.WriteLine();

        // Hardware path variables
        Console.WriteLine($"Hardware__TempInputPath={tempPath}");
        Console.WriteLine($"Hardware__FanInputPath={fanPath}");
        Console.WriteLine($"Hardware__PwmPath={pwmPath}");
        Console.WriteLine(pwmEnableLine);
    }

    // -------------------------------------------------------------------------
    // Data model
    // -------------------------------------------------------------------------

    private sealed class ChipInfo
    {
        public string DirPath { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public List<string> TempPaths { get; init; } = [];
        public List<string> FanInputPaths { get; init; } = [];
        public List<string> PwmPaths { get; init; } = [];
        public List<string> PwmEnablePaths { get; init; } = [];
        public int Score { get; init; }
    }
}
