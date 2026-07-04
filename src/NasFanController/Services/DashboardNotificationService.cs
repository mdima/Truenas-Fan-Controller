using NasFanController.Data;

namespace NasFanController.Services;

/// <summary>
/// Singleton service that bridges MonitoringService readings to Blazor components.
/// Components subscribe to OnReading to receive real-time system readings.
/// This is intentionally simple — a conduit, not a service with logic.
/// </summary>
public sealed class DashboardNotificationService
{
    /// <summary>
    /// Raised each time MonitoringService writes a new reading to the buffer.
    /// </summary>
    public event Action<SystemReading>? OnReading;

    /// <summary>
    /// Raised when sampling health changes: true = readings are failing repeatedly while
    /// the SSH connection is up (degraded); false = readings recovered / healthy.
    /// Lets the dashboard surface a distinct banner instead of silently swallowing faults.
    /// </summary>
    public event Action<bool>? OnSamplingHealthChanged;

    /// <summary>
    /// Dispatches the reading to all subscribed Blazor components.
    /// Safe to call with no subscribers.
    /// </summary>
    public void NotifyReading(SystemReading reading) => OnReading?.Invoke(reading);

    /// <summary>
    /// Signals a change in sampling health to subscribed components.
    /// Safe to call with no subscribers.
    /// </summary>
    public void NotifySamplingHealth(bool degraded) => OnSamplingHealthChanged?.Invoke(degraded);
}
