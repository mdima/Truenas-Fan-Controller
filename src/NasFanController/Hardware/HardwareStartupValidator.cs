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
///   2. Remote sysfs path probing — TempInputPath, FanInputPath, PwmPath (required); PwmEnablePath (optional)
///
/// pwm1_enable is treated as optional: if configured but absent, a warning is logged
/// and the application continues normally (PWM writes still work without mode control).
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

            _ssh.ConnectionStateChanged += OnSshConnectionStateChanged;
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

            _ssh.ConnectionStateChanged += OnSshConnectionStateChanged;
            _ = _ssh.BeginRetryLoopAsync(_lifetime.ApplicationStopping);
            return;
        }

        // --- Step 2: Probe remote sysfs paths ---
        var errors = new List<string>();

        await ProbeReadablePath(
            _options.TempInputPath,
            $"TEMP: path '{_options.TempInputPath}' does not exist or is unreadable — check the Hardware__TempInputPath env var",
            errors,
            cancellationToken);

        await ProbeReadablePath(
            _options.FanInputPath,
            $"FAN: path '{_options.FanInputPath}' does not exist or is unreadable — check the Hardware__FanInputPath env var",
            errors,
            cancellationToken);

        await ProbePwmPath(_options.PwmPath, errors, cancellationToken);

        if (!string.IsNullOrWhiteSpace(_options.PwmEnablePath))
        {
            if (!_sysfs.Exists(_options.PwmEnablePath))
            {
                _logger.LogWarning(
                    "pwm1_enable not found at {Path} — manual mode switching unavailable, PWM writes will still work",
                    _options.PwmEnablePath);
            }
        }

        if (errors.Count > 0)
        {
            var detail = string.Join("\n", errors)
                + "\n\nRun '--detect' to discover available paths and update your .env file.";
            _logger.LogError("Hardware validation failed. {Count} error(s):", errors.Count);
            foreach (var error in errors)
                _logger.LogError("  {Error}", error);
            _startupStatus.SetError("Hardware Validation Failed", detail);
            return;
        }

        _logger.LogInformation("Hardware validation passed — all configured paths verified");
    }

    public Task StopAsync(CancellationToken cancellationToken)
        => Task.CompletedTask;

    private void OnSshConnectionStateChanged(object? sender, bool connected)
    {
        if (connected)
        {
            _startupStatus.ClearError();
            _ssh.ConnectionStateChanged -= OnSshConnectionStateChanged;
            _logger.LogInformation("SSH reconnected — startup error cleared");
        }
    }

    // -------------------------------------------------------------------------
    // Private helpers
    // -------------------------------------------------------------------------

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
    }
}
