using Renci.SshNet;

namespace NasFanController.Infrastructure;

/// <summary>
/// Production adapter that wraps SSH.NET's SshClient.
/// Created by SshConnectionManager for real connections.
/// </summary>
internal sealed class RenciSshClientAdapter : ISshClientAdapter
{
    private readonly SshClient _client;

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

    public void Connect() => _client.Connect();

    public void Disconnect() => _client.Disconnect();

    public (int exitStatus, string result, string error) RunCommand(string command)
    {
        using var cmd = _client.RunCommand(command);
        return (cmd.ExitStatus ?? 0, cmd.Result, cmd.Error);
    }

    public void Dispose() => _client.Dispose();
}
