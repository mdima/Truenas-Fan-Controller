using System.Diagnostics.CodeAnalysis;
using Renci.SshNet;

namespace NasFanController.Infrastructure;

/// <summary>
/// Production adapter that wraps SSH.NET's SshClient.
/// Created by SshConnectionManager for real connections.
///
/// Excluded from coverage: this is the thin, untestable pass-through to SSH.NET that
/// requires a live SSH connection. The <see cref="ISshClientAdapter"/> abstraction exists
/// precisely so the testable state machine (SshConnectionManager) can be exercised via a
/// fake, leaving this humble-object boundary as the only untested surface.
/// </summary>
[ExcludeFromCodeCoverage]
internal sealed class RenciSshClientAdapter : ISshClientAdapter
{
    private readonly SshClient _client;
    private TimeSpan _commandTimeout = TimeSpan.FromSeconds(15);

    public RenciSshClientAdapter(SshClient client)
    {
        _client = client;
        _client.ErrorOccurred += (sender, e) => ErrorOccurred?.Invoke(this, e.Exception);
    }

    public bool IsConnected => _client.IsConnected;

    public event EventHandler<Exception>? ErrorOccurred;

    public void SetKeepAliveInterval(TimeSpan interval)
    {
        _client.KeepAliveInterval = interval;
    }

    public void SetCommandTimeout(TimeSpan timeout)
    {
        _commandTimeout = timeout;
    }

    public void Connect() => _client.Connect();

    public void Disconnect() => _client.Disconnect();

    public (int exitStatus, string result, string error) RunCommand(string command)
    {
        // CreateCommand (not RunCommand) so the per-command timeout can be applied.
        // Execute() throws SshOperationTimeoutException if the command exceeds it —
        // that's how a half-open connection gets detected.
        using var cmd = _client.CreateCommand(command);
        if (_commandTimeout > TimeSpan.Zero)
            cmd.CommandTimeout = _commandTimeout;
        var result = cmd.Execute();
        return (cmd.ExitStatus ?? 0, result, cmd.Error);
    }

    public void Dispose() => _client.Dispose();
}
