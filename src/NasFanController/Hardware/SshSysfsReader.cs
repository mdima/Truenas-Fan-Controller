using NasFanController.Infrastructure;

namespace NasFanController.Hardware;

/// <summary>
/// Implements <see cref="ISysfsReader"/> over SSH, translating each operation into
/// a remote shell command executed via <see cref="ISshConnectionManager"/>.
///
/// Used in production when the app runs in Docker and reads sysfs on a remote TrueNAS host.
/// </summary>
public sealed class SshSysfsReader : ISysfsReader
{
    private readonly ISshConnectionManager _ssh;

    public SshSysfsReader(ISshConnectionManager ssh)
    {
        _ssh = ssh;
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">Thrown when SSH is disconnected.</exception>
    public async Task<string> ReadAsync(string path, CancellationToken ct = default)
    {
        if (!_ssh.IsConnected)
            throw new InvalidOperationException("SSH disconnected -- cannot read sysfs");

        return await _ssh.RunCommandAsync($"cat {path}", ct);
    }

    /// <inheritdoc/>
    /// <exception cref="InvalidOperationException">Thrown when SSH is disconnected — fan control rejected.</exception>
    public async Task WriteAsync(string path, string value, CancellationToken ct = default)
    {
        if (!_ssh.IsConnected)
            throw new InvalidOperationException("SSH disconnected -- fan control rejected");

        var trimmed = value.Trim();
        await _ssh.RunCommandAsync($"printf '%s' '{trimmed}' > {path}", ct);
    }

    /// <inheritdoc/>
    /// <remarks>
    /// Returns false (never throws) when disconnected or if the command fails.
    /// This method is only called during startup validation — not in hot loops.
    /// Uses .GetAwaiter().GetResult() which is acceptable in this context.
    /// </remarks>
    public bool Exists(string path)
    {
        if (!_ssh.IsConnected)
            return false;

        try
        {
            var result = _ssh.RunCommandAsync($"test -e {path} && echo 1 || echo 0")
                             .GetAwaiter()
                             .GetResult();
            return result.Trim() == "1";
        }
        catch
        {
            return false;
        }
    }
}
