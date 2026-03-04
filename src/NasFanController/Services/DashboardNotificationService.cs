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
    /// Dispatches the reading to all subscribed Blazor components.
    /// Safe to call with no subscribers.
    /// </summary>
    public void NotifyReading(SystemReading reading) => OnReading?.Invoke(reading);
}
