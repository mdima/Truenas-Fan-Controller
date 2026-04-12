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
    /// True when the most recent connection failure was an authentication error.
    /// Set permanently when SshAuthenticationException is caught in BeginRetryLoopAsync.
    /// </summary>
    bool IsAuthFailed { get; }

    /// <summary>
    /// Raised when connection state changes.
    /// true = connected (reconnect successful), false = disconnected or auth failure.
    /// </summary>
    event EventHandler<bool>? ConnectionStateChanged;

    /// <summary>
    /// Establishes the SSH connection. Used by startup validation before Kestrel starts.
    /// </summary>
    Task ConnectAsync(CancellationToken ct = default);

    /// <summary>
    /// Runs a remote shell command and returns trimmed stdout.
    /// Throws <see cref="InvalidOperationException"/> if not connected or if the command exits non-zero.
    /// </summary>
    Task<string> RunCommandAsync(string command, CancellationToken ct = default);

    /// <summary>
    /// Starts a retry loop that attempts to reconnect on transient failures.
    /// Auth failures (SshAuthenticationException) stop the loop immediately.
    /// Only one loop runs at a time (concurrent calls are no-ops).
    /// </summary>
    Task BeginRetryLoopAsync(CancellationToken ct);
}
