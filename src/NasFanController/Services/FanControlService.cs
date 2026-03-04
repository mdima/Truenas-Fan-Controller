using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NasFanController.Hardware;

namespace NasFanController.Services;

/// <summary>
/// Fan control service that enforces PWM floor/ceiling and logs every speed change.
/// Writes the clamped PWM value to the configured sysfs path via ISysfsReader.
/// </summary>
public sealed class FanControlService : IFanControlService
{
    private const int PwmFloor = 30;
    private const int PwmCeiling = 255;

    private readonly ISysfsReader _sysfs;
    private readonly HardwareOptions _hw;
    private readonly ILogger<FanControlService> _logger;

    public FanControlService(
        ISysfsReader sysfs,
        IOptions<HardwareOptions> options,
        ILogger<FanControlService> logger)
    {
        _sysfs = sysfs;
        _hw = options.Value;
        _logger = logger;
    }

    /// <inheritdoc/>
    public async Task<int> SetPwmAsync(int requestedValue, CancellationToken ct = default)
    {
        int clamped = Math.Clamp(requestedValue, PwmFloor, PwmCeiling);

        if (clamped != requestedValue)
        {
            _logger.LogDebug("PWM {Requested} clamped to {Clamped}", requestedValue, clamped);
        }

        // Read current value for logging (best-effort — parse failure uses -1)
        int currentPwm = -1;
        try
        {
            string raw = await _sysfs.ReadAsync(_hw.PwmPath, ct);
            currentPwm = int.Parse(raw.Trim());
        }
        catch
        {
            // Non-fatal — logging will show -1 as old value
        }

        await _sysfs.WriteAsync(_hw.PwmPath, clamped.ToString(), ct);

        _logger.LogInformation("Fan speed changed: PWM {Old} -> {New}", currentPwm, clamped);

        return clamped;
    }

    /// <inheritdoc/>
    public async Task<int> GetCurrentPwmAsync(CancellationToken ct = default)
    {
        string raw = await _sysfs.ReadAsync(_hw.PwmPath, ct);
        return int.Parse(raw.Trim());
    }

    /// <inheritdoc/>
    public async Task RestoreAutoAsync(CancellationToken ct = default)
    {
        if (_hw.PwmEnablePath is null)
            throw new InvalidOperationException("PwmEnablePath is not configured");

        await _sysfs.WriteAsync(_hw.PwmEnablePath, "2", ct);
        _logger.LogInformation("Fan control restored to automatic mode");
    }

    /// <inheritdoc/>
    public async Task SetManualAsync(CancellationToken ct = default)
    {
        if (_hw.PwmEnablePath is null)
            throw new InvalidOperationException("PwmEnablePath is not configured");

        await _sysfs.WriteAsync(_hw.PwmEnablePath, "1", ct);
        _logger.LogInformation("Fan control set to manual mode");
    }

    /// <inheritdoc/>
    public async Task<int> GetPwmEnableAsync(CancellationToken ct = default)
    {
        if (_hw.PwmEnablePath is null)
            throw new InvalidOperationException("PwmEnablePath is not configured");

        string raw = await _sysfs.ReadAsync(_hw.PwmEnablePath, ct);
        return int.Parse(raw.Trim());
    }
}
