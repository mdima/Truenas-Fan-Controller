using System.ComponentModel.DataAnnotations;

namespace NasFanController.Hardware;

/// <summary>
/// Strongly-typed configuration for sysfs hardware paths.
/// All paths are loaded from environment variables via the Hardware__ prefix:
///   Hardware__TempInputPath  → /sys/class/thermal/thermal_zone0/temp
///   Hardware__FanInputPath   → /sys/class/hwmon/hwmon0/fan1_input
///   Hardware__PwmPath        → /sys/class/hwmon/hwmon0/pwm1
///   Hardware__PwmEnablePath  → /sys/class/hwmon/hwmon0/pwm1_enable  (optional)
/// </summary>
public class HardwareOptions
{
    public const string Section = "Hardware";

    /// <summary>
    /// Absolute sysfs path to the CPU temperature sensor (millidegrees Celsius).
    /// Example: /sys/class/thermal/thermal_zone0/temp
    /// </summary>
    [Required]
    public string TempInputPath { get; set; } = string.Empty;

    /// <summary>
    /// Absolute sysfs path to the fan RPM input.
    /// Example: /sys/class/hwmon/hwmon0/fan1_input
    /// </summary>
    [Required]
    public string FanInputPath { get; set; } = string.Empty;

    /// <summary>
    /// Absolute sysfs path to the PWM output (0-255).
    /// Example: /sys/class/hwmon/hwmon0/pwm1
    /// </summary>
    [Required]
    public string PwmPath { get; set; } = string.Empty;

    /// <summary>
    /// Absolute sysfs path to the PWM enable control (optional).
    /// Writing 1 = manual mode, 2 = automatic mode.
    /// If absent or not configured, PWM writes still work but mode switching is unavailable.
    /// Example: /sys/class/hwmon/hwmon0/pwm1_enable
    /// </summary>
    public string? PwmEnablePath { get; set; }
}
