using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NasFanController.Data;
using NasFanController.Hardware;
using NasFanController.Infrastructure;

namespace NasFanController.Services;

/// <summary>
/// Background service that polls hardware readings every 3 seconds and writes them to the circular buffer.
/// Uses PeriodicTimer for clean cancellation and avoids Task.Run wrappers (not needed in .NET 10).
/// </summary>
public class MonitoringService : BackgroundService
{
    private readonly ISysfsReader _sysfs;
    private readonly ISshConnectionManager _connectionManager;
    private readonly HardwareOptions _hw;
    private readonly CircularBuffer<SystemReading> _buffer;
    private readonly DashboardNotificationService _notification;
    private readonly ILogger<MonitoringService> _logger;

    // CPU delta state — stored across sample cycles
    private double _prevIdle;
    private double _prevTotal;

    // RES-09: consecutive-failure tracking so repeated sampling faults (while SSH is up)
    // surface a distinct dashboard state instead of being silently swallowed.
    private const int SamplingFailureThreshold = 3;
    private int _consecutiveFailures;
    private bool _samplingDegraded;

    public MonitoringService(
        ISysfsReader sysfs,
        ISshConnectionManager connectionManager,
        IOptions<HardwareOptions> options,
        CircularBuffer<SystemReading> buffer,
        DashboardNotificationService notification,
        ILogger<MonitoringService> logger)
    {
        _sysfs             = sysfs;
        _connectionManager = connectionManager;
        _hw                = options.Value;
        _buffer            = buffer;
        _notification      = notification;
        _logger            = logger;
    }

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("MonitoringService started — polling every 3 seconds.");

        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(3));
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken))
            {
                await SampleAsync(stoppingToken);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on host shutdown — clean exit
        }

        _logger.LogInformation("MonitoringService stopped.");
    }

    /// <summary>
    /// Reads one sample from hardware and appends it to the circular buffer.
    /// On any exception the sample is skipped and a warning is logged (no crash).
    /// Internal for testability — tests create a subclass that overrides ReadCpuUsageAsync.
    /// </summary>
    internal async Task SampleAsync(CancellationToken ct)
    {
        if (!_connectionManager.IsConnected)
        {
            _logger.LogDebug("SSH disconnected — skipping monitoring sample");
            // The reconnect banner already covers disconnects; drop any sampling-degraded
            // state so the two states don't both show, and don't count skips as failures.
            ResetSamplingHealth();
            return;
        }

        try
        {
            // Read temperature (millidegrees → Celsius)
            var tempRaw = await _sysfs.ReadAsync(_hw.TempInputPath, ct);
            var tempCelsius = double.Parse(tempRaw.Trim()) / 1000.0;

            // Read fan RPM
            var fanRaw = await _sysfs.ReadAsync(_hw.FanInputPath, ct);
            var fanRpm = int.Parse(fanRaw.Trim());

            // Read current PWM value
            var pwmRaw = await _sysfs.ReadAsync(_hw.PwmPath, ct);
            var pwmValue = int.Parse(pwmRaw.Trim());

            // Read CPU usage via protected virtual method (tests override this to avoid /proc/stat)
            var cpuUsage = await ReadCpuUsageAsync(ct);

            var reading = new SystemReading(
                Timestamp:       DateTimeOffset.UtcNow,
                CpuTempCelsius:  tempCelsius,
                CpuUsagePercent: cpuUsage,
                FanRpm:          fanRpm,
                PwmValue:        pwmValue);

            _buffer.Add(reading);
            _notification.NotifyReading(reading);

            _logger.LogDebug("Sample: temp={Temp}°C cpu={Cpu}% fan={Fan}rpm pwm={Pwm}",
                tempCelsius, cpuUsage, fanRpm, pwmValue);

            // Successful sample — clear any prior degraded state.
            ResetSamplingHealth();
        }
        catch (Exception ex)
        {
            _consecutiveFailures++;
            _logger.LogWarning("Failed to sample hardware: {Message}", ex.Message);

            if (_consecutiveFailures >= SamplingFailureThreshold && !_samplingDegraded)
            {
                _samplingDegraded = true;
                _logger.LogError(
                    "Hardware sampling has failed {Count} times in a row while SSH is connected — surfacing degraded state",
                    _consecutiveFailures);
                _notification.NotifySamplingHealth(true);
            }
        }
    }

    /// <summary>
    /// Resets the consecutive-failure counter and, if a degraded state was previously
    /// surfaced, notifies the dashboard that sampling has recovered.
    /// </summary>
    private void ResetSamplingHealth()
    {
        _consecutiveFailures = 0;
        if (_samplingDegraded)
        {
            _samplingDegraded = false;
            _notification.NotifySamplingHealth(false);
        }
    }

    /// <summary>
    /// Reads CPU usage from /proc/stat using the idle-delta method.
    /// Returns 0.0 on the first call (no previous delta available).
    /// Protected virtual so tests can override without requiring /proc/stat.
    /// </summary>
    protected virtual async Task<double> ReadCpuUsageAsync(CancellationToken ct)
    {
        // Read the first line of /proc/stat via SSH (remote host)
        // Format: cpu  user nice system idle iowait irq softirq steal guest guest_nice
        string line;
        try
        {
            line = await _sysfs.ReadAsync("/proc/stat", ct);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("Failed to read /proc/stat: {Message}", ex.Message);
            return 0.0;
        }

        // Take only the first line
        var firstLine = line.Split('\n', StringSplitOptions.RemoveEmptyEntries)[0];

        // Parse columns: skip "cpu" label
        var parts = firstLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 5)
        {
            _logger.LogWarning("Unexpected /proc/stat format: {Line}", firstLine);
            return 0.0;
        }

        // columns: user=1, nice=2, system=3, idle=4, iowait=5, ...
        var user    = double.Parse(parts[1]);
        var nice    = double.Parse(parts[2]);
        var system  = double.Parse(parts[3]);
        var idle    = double.Parse(parts[4]);
        var iowait  = parts.Length > 5 ? double.Parse(parts[5]) : 0.0;

        var totalIdle  = idle + iowait;
        var totalAll   = user + nice + system + idle + iowait
                         + (parts.Length > 6 ? double.Parse(parts[6]) : 0.0)   // irq
                         + (parts.Length > 7 ? double.Parse(parts[7]) : 0.0)   // softirq
                         + (parts.Length > 8 ? double.Parse(parts[8]) : 0.0);  // steal

        // First reading — no delta available
        if (_prevTotal == 0.0)
        {
            _prevIdle  = totalIdle;
            _prevTotal = totalAll;
            return 0.0;
        }

        var deltaIdle  = totalIdle - _prevIdle;
        var deltaTotal = totalAll  - _prevTotal;

        _prevIdle  = totalIdle;
        _prevTotal = totalAll;

        if (deltaTotal == 0.0) return 0.0;

        var usage = (1.0 - deltaIdle / deltaTotal) * 100.0;
        return Math.Round(Math.Max(0.0, usage), 1);
    }
}
