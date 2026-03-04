using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NasFanController.Hardware;

namespace NasFanController.Services;

/// <summary>
/// Hosted service that switches the fan to manual mode on startup and restores
/// automatic mode on shutdown. This is the safety boundary ensuring fans never
/// stay in manual mode when the application stops unexpectedly.
/// </summary>
public sealed class SafetyLifecycleService : IHostedService
{
    private readonly ISysfsReader _sysfs;
    private readonly HardwareOptions _hw;
    private readonly ILogger<SafetyLifecycleService> _logger;
    private readonly IHostApplicationLifetime _lifetime;

    public SafetyLifecycleService(
        ISysfsReader sysfs,
        IOptions<HardwareOptions> options,
        ILogger<SafetyLifecycleService> logger,
        IHostApplicationLifetime lifetime)
    {
        _sysfs = sysfs;
        _hw = options.Value;
        _logger = logger;
        _lifetime = lifetime;
    }

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        _lifetime.ApplicationStarted.Register(OnApplicationStarted);
        _lifetime.ApplicationStopping.Register(OnApplicationStopping);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private void OnApplicationStarted()
    {
        if (_hw.PwmEnablePath is null)
        {
            _logger.LogWarning("PwmEnablePath is not configured — skipping manual mode switch on startup");
            return;
        }

        try
        {
            // Use .GetAwaiter().GetResult() — Register takes Action, async void is dangerous (Pitfall 1 from research)
            _sysfs.WriteAsync(_hw.PwmEnablePath, "1").GetAwaiter().GetResult();
            _logger.LogInformation("Fan control set to manual mode (pwm1_enable=1)");
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to set fan to manual mode on startup");
        }
    }

    private void OnApplicationStopping()
    {
        if (_hw.PwmEnablePath is null)
        {
            _logger.LogWarning("PwmEnablePath is not configured — skipping automatic mode restore on shutdown");
            return;
        }

        try
        {
            // Use .GetAwaiter().GetResult() — sysfs writes are near-instant per locked decision
            _sysfs.WriteAsync(_hw.PwmEnablePath, "2").GetAwaiter().GetResult();
            _logger.LogInformation("Fan control restored to automatic mode (pwm1_enable=2)");
        }
        catch (Exception ex)
        {
            // Best-effort restore — log error but do NOT rethrow (fan will default to automatic after power cycle)
            _logger.LogError(ex, "Failed to restore fan to automatic mode on shutdown");
        }
    }
}
