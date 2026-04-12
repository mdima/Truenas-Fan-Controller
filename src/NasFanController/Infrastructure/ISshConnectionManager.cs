namespace NasFanController.Infrastructure;

/// <summary>
/// Manages a persistent SSH connection to a remote host.
/// Provides connection lifecycle management and command execution.
/// </summary>
public interface ISshConnectionManager : IDisposable
{
    /// <summary>
    /// Returns true when the SSH connection is established and ready.
    /// </summary>
    bool IsConnected { get; }

    /// <summary>
    /// Establishes the SSH connection. Used by startup validation before Kestrel starts.
    /// </summary>
    Task ConnectAsync(CancellationToken ct = default);

    /// <summary>
    /// Runs a remote shell command and returns trimmed stdout.
    /// Throws <see cref="InvalidOperationException"/> if not connected or if the command exits non-zero.
    /// </summary>
    Task<string> RunCommandAsync(string command, CancellationToken ct = default);
}
