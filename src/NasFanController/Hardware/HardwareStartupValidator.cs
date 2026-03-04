using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NasFanController.Infrastructure;
using System.Net.Sockets;

namespace NasFanController.Hardware;

/// <summary>
/// Hosted service that checks SSH connectivity FIRST, then probes all configured sysfs paths
/// at startup on the remote TrueNAS host. If SSH fails or any required path is missing or
/// unreadable, all errors are collected and reported together in a single diagnostic block,
/// then the application is stopped before Kestrel accepts any requests (fail-fast).
///
/// Validation order:
///   1. SSH connectivity — actionable error messages for key missing, auth failed, connection refused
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

    public HardwareStartupValidator(
        IOptions<HardwareOptions> options,
        IHostApplicationLifetime lifetime,
        ILogger<HardwareStartupValidator> logger,
        ISysfsReader sysfs,
        ISshConnectionManager ssh,
        IOptions<SshOptions> sshOptions)
    {
        _options    = options.Value;
        _sshOptions = sshOptions.Value;
        _lifetime   = lifetime;
        _logger     = logger;
        _sysfs      = sysfs;
        _ssh        = ssh;
    }

    public async Task StartAsync(CancellationToken cancellationToken)
    {
        // --- Step 1: Check SSH connectivity FIRST ---
        // The app cannot function without a valid SSH connection to the remote TrueNAS host.
        // All sysfs operations go through SSH, so we fail-fast here with actionable messages.
        try
        {
            await _ssh.ConnectAsync(cancellationToken);
        }
        catch (FileNotFoundException)
        {
            _logger.LogError(
                "SSH key file not found at '{KeyPath}'.",
                _sshOptions.KeyPath);
            _logger.LogError(
                "Generate a key: ssh-keygen -t ed25519 -f ~/.ssh/truenas_key");
            _logger.LogError(
                "Copy to TrueNAS: ssh-copy-id -i ~/.ssh/truenas_key.pub user@host");
            _logger.LogError(
                "Mount in Docker: - ~/.ssh/truenas_key:/app/ssh/key:ro");
            _lifetime.StopApplication();
            return;
        }
        catch (Renci.SshNet.Common.SshAuthenticationException)
        {
            _logger.LogError(
                "SSH authentication failed. Verify username '{Username}' and key at '{KeyPath}' are correct.",
                _sshOptions.Username,
                _sshOptions.KeyPath);
            _lifetime.StopApplication();
            return;
        }
        catch (SocketException)
        {
            _logger.LogError(
                "SSH connection refused to {Host}:{Port}. Verify TrueNAS is reachable and SSH service is enabled.",
                _sshOptions.Host,
                _sshOptions.Port);
            _lifetime.StopApplication();
            return;
        }

        // --- Step 2: Probe remote sysfs paths ---
        var errors = new List<string>();

        // --- Probe TempInputPath (required) ---
        await ProbeReadablePath(
            _options.TempInputPath,
            $"TEMP: path '{_options.TempInputPath}' does not exist or is unreadable — check the Hardware__TempInputPath env var",
            errors,
            cancellationToken);

        // --- Probe FanInputPath (required) ---
        await ProbeReadablePath(
            _options.FanInputPath,
            $"FAN: path '{_options.FanInputPath}' does not exist or is unreadable — check the Hardware__FanInputPath env var",
            errors,
            cancellationToken);

        // --- Probe PwmPath (required — existence, readability, and write access) ---
        await ProbePwmPath(_options.PwmPath, errors, cancellationToken);

        // --- Probe PwmEnablePath (optional — warn only, never fail) ---
        if (!string.IsNullOrWhiteSpace(_options.PwmEnablePath))
        {
            if (!_sysfs.Exists(_options.PwmEnablePath))
            {
                _logger.LogWarning(
                    "pwm1_enable not found at {Path} — manual mode switching unavailable, PWM writes will still work",
                    _options.PwmEnablePath);
            }
        }

        // --- Report all errors at once or confirm success ---
        if (errors.Count > 0)
        {
            _logger.LogError("Hardware validation failed. {Count} error(s):", errors.Count);
            foreach (var error in errors)
            {
                _logger.LogError("  {Error}", error);
            }
            _logger.LogError(
                "Ensure SSH is configured correctly, then run '--detect' to discover available paths and update your .env file.");

            _lifetime.StopApplication();
            return;
        }

        _logger.LogInformation("Hardware validation passed — all configured paths verified");
    }

    public Task StopAsync(CancellationToken cancellationToken)
        => Task.CompletedTask;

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
