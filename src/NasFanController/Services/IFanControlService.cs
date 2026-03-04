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

    /// <summary>
    /// Restores automatic fan control by writing pwm1_enable=2.
    /// </summary>
    /// <param name="ct">Cancellation token.</param>
    /// <exception cref="InvalidOperationException">Thrown when PwmEnablePath is not configured.</exception>
    Task RestoreAutoAsync(CancellationToken ct = default);

    /// <summary>
    /// Switches fan to manual control by writing pwm1_enable=1.
    /// </summary>
    /// <param name="ct">Cancellation token.</param>
    /// <exception cref="InvalidOperationException">Thrown when PwmEnablePath is not configured.</exception>
    Task SetManualAsync(CancellationToken ct = default);

    /// <summary>
    /// Reads the current pwm1_enable value from sysfs.
    /// </summary>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The current pwm1_enable value as an integer (1=manual, 2=automatic).</returns>
    /// <exception cref="InvalidOperationException">Thrown when PwmEnablePath is not configured.</exception>
    Task<int> GetPwmEnableAsync(CancellationToken ct = default);
}
