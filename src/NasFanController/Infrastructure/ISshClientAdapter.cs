namespace NasFanController.Infrastructure;

/// <summary>
/// Thin adapter over SshClient from SSH.NET. Extracted to enable unit testing of
/// SshConnectionManager's state machine without real SSH connections.
/// </summary>
public interface ISshClientAdapter : IDisposable
{
    /// <summary>Whether the underlying client reports a live connection.</summary>
    bool IsConnected { get; }

    /// <summary>Event raised when the underlying client detects a connection error.</summary>
    event EventHandler<Exception>? ErrorOccurred;

    /// <summary>Sets the keep-alive interval. Must be called before <see cref="Connect"/>.</summary>
    void SetKeepAliveInterval(TimeSpan interval);

    /// <summary>
    /// Sets the per-command timeout applied to every subsequent <see cref="RunCommand"/>.
    /// A command that exceeds it throws so a half-open connection is detected instead of
    /// blocking the caller indefinitely.
    /// </summary>
    void SetCommandTimeout(TimeSpan timeout);

    /// <summary>Opens the SSH connection (blocking).</summary>
    void Connect();

    /// <summary>Closes the SSH connection.</summary>
    void Disconnect();

    /// <summary>Runs a remote command and returns (exitStatus, stdout, stderr).</summary>
    (int exitStatus, string result, string error) RunCommand(string command);
}
