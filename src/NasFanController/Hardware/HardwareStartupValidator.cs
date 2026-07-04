using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NasFanController.Infrastructure;
using NasFanController.Services;
using System.Net.Sockets;

namespace NasFanController.Hardware;

/// <summary>
/// Hosted service that checks SSH connectivity FIRST, then probes all configured sysfs paths
/// at startup on the remote TrueNAS host. If SSH fails or any required path is missing or
/// unreadable, errors are reported to the StartupStatus service and displayed in the UI.
/// The application keeps running so the user can see the error in the dashboard.
///
/// Validation order:
///   1. SSH connectivity — actionable error messages for auth failed, connection refused
///   2. TempInputPath + FanInputPath readability
///   3. Manual mode — set pwm_enable=1 BEFORE the PWM probe. hwmon rejects writes to
///      pwmN with EBUSY while the fan is under automatic control, and
///      SafetyLifecycleService's ApplicationStarted hook runs too late (after every
///      hosted service's StartAsync, i.e. after this probe).
///   4. PwmPath read + write-access probe
///
/// No probe failure is fatal: every failure is recorded to StartupStatus and shown in
/// the dashboard while the host keeps running. A hosted-service StartAsync that lets an
/// exception escape would fail host startup and send Docker into a restart loop, so the
/// probing is wrapped in a catch-all backstop.
///
/// pwm_enable is optional: if not configured/absent a warning is logged and the app
/// continues (mode switching unavailable; PWM writes still work if already in manual mode).
/// </summary>
public class HardwareStartupValidator : IHostedService
{
    private readonly HardwareOptions _options;
    private readonly SshOptions _sshOptions;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly ILogger<HardwareStartupValidator> _logger;
    private readonly ISysfsReader _sysfs;
    private readonly ISshConnectionManager _ssh;
    private readonly StartupStatus _startupStatus;

    public HardwareStartupValidator(
        IOptions<HardwareOptions> options,
        IHostApplicationLifetime lifetime,
        ILogger<HardwareStartupValidator> logger,
        ISysfsReader sysfs,
        ISshConnectionManager ssh,
        IOptions<SshOptions> sshOptions,
        StartupStatus startupStatus)
    {
        _options       = options.Value;
        _sshOptions    = sshOptions.Value;
        _lifetime      = lifetime;
        _logger        = logger;
        _sysfs         = sysfs;
        _ssh           = ssh;
        _startupStatus = startupStatus;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        // Subscribe once, permanently: every reconnect must re-assert manual mode and
        // re-validate hardware. A QNAP power cycle drops SSH mid-run and the fan returns
        // in automatic mode (often with renumbered hwmon paths); without this the app
        // would keep running but silently lose manual fan control until a restart.
        _ssh.ConnectionStateChanged += OnSshConnectionStateChanged;

        // --- Step 1: Check SSH connectivity FIRST ---
        try
        {
            await _ssh.ConnectAsync(cancellationToken);
        }
        catch (Renci.SshNet.Common.SshAuthenticationException)
        {
            var msg = $"SSH authentication failed for user '{_sshOptions.Username}'. Verify username and password are correct.";
            _logger.LogError(msg);
            _startupStatus.SetError("SSH Authentication Failed", msg);
            return;
        }
        catch (SocketException sex)
        {
            var msg = $"SSH connection refused to {_sshOptions.Host}:{_sshOptions.Port}. SocketError={sex.SocketErrorCode}, Message={sex.Message}";
            _logger.LogError(sex, "SSH SocketException — starting retry loop");
            _startupStatus.SetError("SSH Connection Failed", msg);

            _ = _ssh.BeginRetryLoopAsync(_lifetime.ApplicationStopping);
            return;
        }
        catch (Exception ex)
        {
            var msg = $"SSH connection error ({ex.GetType().Name}): {ex.Message}";
            if (ex.InnerException is not null)
                msg += $"\nInner: ({ex.InnerException.GetType().Name}): {ex.InnerException.Message}";
            _logger.LogError(ex, "SSH connection error — starting retry loop");
            _startupStatus.SetError("SSH Connection Error", msg);

            _ = _ssh.BeginRetryLoopAsync(_lifetime.ApplicationStopping);
            return;
        }

        // --- Step 2: Ensure manual mode + probe hardware (also re-run on every reconnect) ---
        await EnsureHardwareReadyAsync(cancellationToken);
    }

    /// <summary>
    /// Ensures the fan is in manual mode and all configured sysfs paths are valid, then
    /// records the outcome to <see cref="StartupStatus"/>. Runs at cold start and again on
    /// every SSH reconnect (a host power cycle drops SSH mid-run and the fan returns in
    /// automatic mode, often with renumbered hwmon paths). Never throws — an
    /// IHostedService.StartAsync that lets an exception escape would fail host startup and
    /// send Docker into a restart loop.
    /// </summary>
    internal async Task EnsureHardwareReadyAsync(CancellationToken ct)
    {
        var errors = new List<string>();

        try
        {
            await ProbeReadablePath(
                _options.TempInputPath,
                $"TEMP: path '{_options.TempInputPath}' does not exist or is unreadable — check the Hardware__TempInputPath env var",
                errors,
                ct);

            await ProbeReadablePath(
                _options.FanInputPath,
                $"FAN: path '{_options.FanInputPath}' does not exist or is unreadable — check the Hardware__FanInputPath env var",
                errors,
                ct);

            // Switch to manual mode BEFORE probing the PWM write path. hwmon drivers
            // reject writes to pwmN with EBUSY while the channel is under automatic
            // control, so the write-access probe below only succeeds once pwm_enable=1.
            await EnsureManualMode(errors, ct);

            await ProbePwmPath(_options.PwmPath, errors, ct);
        }
        catch (Exception ex)
        {
            // Backstop — the probe helpers catch their own faults, but this guarantees
            // no exception ever escapes (StartAsync or the reconnect handler).
            _logger.LogError(ex, "Unexpected error during hardware validation — reported, not fatal");
            errors.Add($"Unexpected hardware validation error ({ex.GetType().Name}): {ex.Message}");
        }

        if (errors.Count > 0)
        {
            var detail = string.Join("\n", errors)
                + "\n\nRun '--detect' to discover available paths and update your .env file.";
            _logger.LogError("Hardware validation failed. {Count} error(s):", errors.Count);
            foreach (var error in errors)
                _logger.LogError("  {Error}", error);
            _startupStatus.SetError("Hardware Validation Failed", detail);
        }
        else
        {
            // Clears any error from a prior failed attempt (e.g. before a reconnect).
            _startupStatus.ClearError();
            _logger.LogInformation("Hardware validation passed — all configured paths verified");
        }
    }

    public Task StopAsync(CancellationToken cancellationToken)
        => Task.CompletedTask;

    private void OnSshConnectionStateChanged(object? sender, bool connected)
    {
        // Disconnects are handled by the SSH retry loop + the dashboard reconnect banner.
        if (!connected)
            return;

        // On every reconnect, re-assert manual mode and re-validate hardware. Fire-and-
        // forget: EnsureHardwareReadyAsync never throws; it stops on app shutdown. The
        // subscription is permanent (not removed after first use) so repeated power
        // cycles keep recovering.
        _logger.LogInformation("SSH reconnected — re-asserting manual mode and re-validating hardware");
        _ = EnsureHardwareReadyAsync(_lifetime.ApplicationStopping);
    }

    // -------------------------------------------------------------------------
    // Private helpers
    // -------------------------------------------------------------------------

    /// <summary>
    /// Switches the fan to manual mode (pwm_enable=1) before the PWM write probe.
    /// hwmon rejects writes to pwmN with EBUSY while the channel is under automatic
    /// control, so this must run before <see cref="ProbePwmPath"/>. A missing/unset
    /// pwm_enable path is a warning (writes still work if the fan is already manual);
    /// a failed write is recorded as a validation error rather than thrown.
    /// </summary>
    private async Task EnsureManualMode(List<string> errors, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_options.PwmEnablePath))
        {
            _logger.LogWarning(
                "pwm_enable not configured (Hardware__PwmEnablePath) — cannot switch to manual mode before the PWM probe. "
                + "If the fan is in automatic mode the write test may fail; run '--detect' to find the pwm*_enable path.");
            return;
        }

        if (!_sysfs.Exists(_options.PwmEnablePath))
        {
            _logger.LogWarning(
                "pwm_enable not found at {Path} — manual mode switching unavailable; PWM writes may be rejected if the fan is in automatic mode",
                _options.PwmEnablePath);
            return;
        }

        try
        {
            await _sysfs.WriteAsync(_options.PwmEnablePath, "1", ct);
            _logger.LogInformation("Fan set to manual mode (pwm_enable=1) before PWM probe");
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or InvalidOperationException)
        {
            errors.Add(
                $"Could not switch fan to manual mode via '{_options.PwmEnablePath}': {ex.Message}. "
                + "The PWM write test will likely fail while the fan is in automatic mode.");
        }
    }

    /// <summary>
    /// Probes a sysfs path for existence and readability.
    /// Adds a descriptive error to <paramref name="errors"/> on failure.
    /// </summary>
    private async Task ProbeReadablePath(
        string path,
        string missingErrorMessage,
        List<string> errors,
        CancellationToken ct)
    {
        if (!_sysfs.Exists(path))
        {
            errors.Add(missingErrorMessage);
            return;
        }

        try
        {
            await _sysfs.ReadAsync(path, ct);
        }
        catch (UnauthorizedAccessException)
        {
            errors.Add($"Read access denied: '{path}' is not readable. Enable 'Host Network Namespace' in TrueNAS app settings or add 'privileged: true' to docker-compose.yml");
        }
        catch (IOException ex)
        {
            errors.Add($"IO error reading '{path}': {ex.Message}");
        }
        catch (InvalidOperationException ex)
        {
            // The SSH transport surfaces a non-zero command exit (or a disconnect) as
            // InvalidOperationException — record it instead of letting it crash startup.
            errors.Add($"Command failed reading '{path}': {ex.Message}");
        }
    }

    /// <summary>
    /// Probes the PWM path for existence, readability, and write access.
    /// The write test reads the current value and writes it back — verifies write
    /// permission without changing state.
    /// </summary>
    private async Task ProbePwmPath(string path, List<string> errors, CancellationToken ct)
    {
        if (!_sysfs.Exists(path))
        {
            errors.Add($"PWM: path '{path}' does not exist — check the Hardware__PwmPath env var");
            return;
        }

        string currentValue;
        try
        {
            currentValue = await _sysfs.ReadAsync(path, ct);
        }
        catch (UnauthorizedAccessException)
        {
            errors.Add(
                $"PWM read failed: '{path}' is not readable. Enable 'Host Network Namespace' in TrueNAS app settings or add 'privileged: true' to docker-compose.yml");
            return;
        }
        catch (IOException ex)
        {
            errors.Add($"IO error reading PWM path '{path}': {ex.Message}");
            return;
        }
        catch (InvalidOperationException ex)
        {
            errors.Add($"PWM read failed for '{path}': {ex.Message}");
            return;
        }

        // Write back the same value to verify write access without changing state.
        try
        {
            await _sysfs.WriteAsync(path, currentValue, ct);
        }
        catch (UnauthorizedAccessException)
        {
            errors.Add(
                $"PWM write failed: '{path}' is read-only. Enable 'Host Network Namespace' in TrueNAS app settings or add 'privileged: true' to docker-compose.yml");
        }
        catch (IOException ex)
        {
            errors.Add($"IO error writing PWM path '{path}': {ex.Message}");
        }
        catch (InvalidOperationException ex)
        {
            // EBUSY here means the fan is still under automatic control and the driver
            // refuses manual pwm writes. This is the headline v1.2 failure — give the
            // user the specific cause and remedy instead of a raw command error.
            if (ex.Message.Contains("busy", StringComparison.OrdinalIgnoreCase))
            {
                errors.Add(
                    $"PWM write rejected as busy: '{path}' — the fan appears to be in automatic mode and won't accept manual PWM writes. "
                    + "Set Hardware__PwmEnablePath so the app can switch it to manual mode, then re-run '--detect' to confirm the paths.");
            }
            else
            {
                errors.Add($"PWM write failed for '{path}': {ex.Message}");
            }
        }
    }
}
