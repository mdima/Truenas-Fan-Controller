namespace NasFanController.Detection;

/// <summary>
/// Hardware detection utility for hwmon chips in /sys/class/hwmon.
/// Invoked via the --detect command-line argument.
/// This is a one-shot CLI tool — uses synchronous I/O and has no DI dependencies.
/// </summary>
public static class HwmonDetector
{
    private const string HwmonBasePath = "/sys/class/hwmon";
    private const string FallbackThermalPath = "/sys/class/thermal/thermal_zone0/temp";

    /// <summary>
    /// Entry point for the --detect subcommand.
    /// Scans /sys/class/hwmon, probes all chips, scores them, tests write access,
    /// and prints a ready-to-paste .env configuration block.
    /// </summary>
    public static void RunDetect()
    {
        Console.WriteLine("=== TrueNAS Fan Controller — Hardware Detection ===");
        Console.WriteLine();

        // Step 2 — Check /sys/class/hwmon exists
        if (!Directory.Exists(HwmonBasePath))
        {
            Console.WriteLine("ERROR: /sys/class/hwmon not found. Is /sys mounted in the container?");
            Console.WriteLine("If running in Docker, ensure the container has access to /sys.");
            return;
        }

        // Step 3 — Enumerate chips
        var chipDirs = Directory.EnumerateDirectories(HwmonBasePath, "hwmon*").ToList();

        if (chipDirs.Count == 0)
        {
            Console.WriteLine("No hwmon chips found under /sys/class/hwmon/.");
            Console.WriteLine("The required kernel module (e.g., it87) may not be loaded.");
            Console.WriteLine("Try: modprobe it87");
            Console.WriteLine("On TrueNAS SCALE, the it87 module may need to be built from source.");
            return;
        }

        // Probe each chip
        var chips = chipDirs.Select(ProbeChip).ToList();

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
            TestWriteAccess(recommended.PwmPaths[0]);
        }

        // Step 7 — Print ready-to-paste .env block
        if (recommended != null)
        {
            PrintEnvBlock(recommended);
        }
        else
        {
            Console.WriteLine("WARNING: No chip with both PWM control and fan input found. Manual configuration required.");
        }
    }

    // -------------------------------------------------------------------------
    // Chip probing
    // -------------------------------------------------------------------------

    private static ChipInfo ProbeChip(string dirPath)
    {
        // Read chip name
        string name;
        var namePath = Path.Combine(dirPath, "name");
        try
        {
            name = File.Exists(namePath)
                ? File.ReadAllText(namePath).Trim()
                : Path.GetFileName(dirPath);
        }
        catch
        {
            name = Path.GetFileName(dirPath);
        }

        // Find temperature inputs
        var tempPaths = EnumerateSafe(dirPath, "temp*_input");

        // Find fan inputs
        var fanPaths = EnumerateSafe(dirPath, "fan*_input");

        // Find PWM controls — must be pwm followed by a single digit ONLY.
        // Use pwm? glob then filter out any path containing '_' to exclude pwm1_enable, pwm1_freq, etc.
        var pwmPaths = EnumerateSafe(dirPath, "pwm?")
            .Where(p => !Path.GetFileName(p).Contains('_'))
            .ToList();

        // Find PWM enable files
        var pwmEnablePaths = EnumerateSafe(dirPath, "pwm*_enable");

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

    private static List<string> EnumerateSafe(string dirPath, string pattern)
    {
        try
        {
            return Directory.EnumerateFiles(dirPath, pattern)
                            .OrderBy(p => p)
                            .ToList();
        }
        catch
        {
            return [];
        }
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

    private static void TestWriteAccess(string pwmPath)
    {
        try
        {
            string currentValue = File.ReadAllText(pwmPath).Trim();
            File.WriteAllText(pwmPath, currentValue);
            Console.WriteLine("Write test:   PASSED — sysfs is writable");
        }
        catch (UnauthorizedAccessException)
        {
            Console.WriteLine("Write test:   FAILED — sysfs is READ-ONLY");
            Console.WriteLine("  Enable 'Host Network Namespace' in TrueNAS app settings");
            Console.WriteLine("  or add 'privileged: true' to docker-compose.yml");
        }
        catch (IOException ex)
        {
            Console.WriteLine($"Write test:   FAILED — {ex.Message}");
        }

        Console.WriteLine();
    }

    private static void PrintEnvBlock(ChipInfo chip)
    {
        // Determine temperature path
        string tempPath;
        if (chip.TempPaths.Count > 0)
        {
            tempPath = chip.TempPaths[0];
        }
        else if (File.Exists(FallbackThermalPath))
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

        Console.WriteLine("=== Recommended Configuration ===");
        Console.WriteLine();
        Console.WriteLine("Copy the following into your .env file:");
        Console.WriteLine();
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
