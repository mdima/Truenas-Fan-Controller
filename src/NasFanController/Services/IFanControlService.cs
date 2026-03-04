namespace NasFanController.Services;

/// <summary>
/// Abstraction for controlling fan PWM speed with floor/ceiling enforcement.
/// </summary>
public interface IFanControlService
{
    /// <summary>
    /// Sets the fan PWM to the requested value, clamped to [30, 255].
    /// </summary>
    /// <param name="requestedValue">Desired PWM value (0–255 typical).</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The actual PWM value written (after clamping).</returns>
    Task<int> SetPwmAsync(int requestedValue, CancellationToken ct = default);

    /// <summary>
    /// Reads the current PWM value from sysfs.
    /// </summary>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The current PWM value as an integer.</returns>
    Task<int> GetCurrentPwmAsync(CancellationToken ct = default);
}
