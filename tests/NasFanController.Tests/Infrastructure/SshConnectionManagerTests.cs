using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NasFanController.Infrastructure;
using NasFanController.Hardware;
using Renci.SshNet.Common;

namespace NasFanController.Tests.Infrastructure;

/// <summary>
/// Tests for SshConnectionManager state machine behavior.
/// The actual SSH connection is abstracted via ISshClientAdapter to allow testing.
/// </summary>
public class SshConnectionManagerTests
{
    private static IOptions<SshOptions> CreateOptions(string host = "192.168.1.1", string username = "admin", string password = "secret", int port = 22)
    {
        return Options.Create(new SshOptions { Host = host, Username = username, Password = password, Port = port });
    }

    [Fact]
    public void IsConnected_IsFalse_BeforeConnectAsyncCalled()
    {
        var adapter = new FakeSshClientAdapter();
        var manager = new SshConnectionManager(CreateOptions(), NullLogger<SshConnectionManager>.Instance, adapter);

        Assert.False(manager.IsConnected);
    }

    [Fact]
    public async Task ConnectAsync_SetsIsConnectedTrue_WhenAdapterConnectsSuccessfully()
    {
        var adapter = new FakeSshClientAdapter();
        var manager = new SshConnectionManager(CreateOptions(), NullLogger<SshConnectionManager>.Instance, adapter);

        await manager.ConnectAsync();

        Assert.True(manager.IsConnected);
    }

    [Fact]
    public async Task ConnectAsync_SetsKeepAliveIntervalBeforeConnecting()
    {
        var adapter = new FakeSshClientAdapter();
        var manager = new SshConnectionManager(CreateOptions(), NullLogger<SshConnectionManager>.Instance, adapter);

        await manager.ConnectAsync();

        Assert.True(adapter.KeepAliveSetBeforeConnect, "KeepAliveInterval must be set before Connect() is called");
    }

    [Fact]
    public async Task RunCommandAsync_ReturnsResult_WhenConnected()
    {
        var adapter = new FakeSshClientAdapter();
        adapter.SetCommandResult("cat /path", exitStatus: 0, result: "42");
        var manager = new SshConnectionManager(CreateOptions(), NullLogger<SshConnectionManager>.Instance, adapter);
        await manager.ConnectAsync();

        var result = await manager.RunCommandAsync("cat /path");

        Assert.Equal("42", result);
    }

    [Fact]
    public async Task RunCommandAsync_ThrowsInvalidOperationException_WhenNotConnected()
    {
        var adapter = new FakeSshClientAdapter();
        var manager = new SshConnectionManager(CreateOptions(), NullLogger<SshConnectionManager>.Instance, adapter);
        // Not connected

        await Assert.ThrowsAsync<InvalidOperationException>(() => manager.RunCommandAsync("cat /path"));
    }

    [Fact]
    public async Task RunCommandAsync_Throws_WhenCommandExitStatusNonZero()
    {
        var adapter = new FakeSshClientAdapter();
        adapter.SetCommandResult("cat /bad", exitStatus: 1, result: "", error: "No such file");
        var manager = new SshConnectionManager(CreateOptions(), NullLogger<SshConnectionManager>.Instance, adapter);
        await manager.ConnectAsync();

        await Assert.ThrowsAsync<InvalidOperationException>(() => manager.RunCommandAsync("cat /bad"));
    }

    [Fact]
    public void ReconnectBackoff_ExponentialDelays_WithCap()
    {
        // Test the backoff calculation logic directly
        var delays = SshConnectionManager.ComputeBackoffDelays(5).ToList();

        Assert.Equal(TimeSpan.FromSeconds(2), delays[0]);
        Assert.Equal(TimeSpan.FromSeconds(4), delays[1]);
        Assert.Equal(TimeSpan.FromSeconds(8), delays[2]);
        Assert.Equal(TimeSpan.FromSeconds(16), delays[3]);
        Assert.Equal(TimeSpan.FromSeconds(30), delays[4]); // capped at 30s
    }

    [Fact]
    public async Task Dispose_DoesNotThrow()
    {
        var adapter = new FakeSshClientAdapter();
        var manager = new SshConnectionManager(CreateOptions(), NullLogger<SshConnectionManager>.Instance, adapter);
        await manager.ConnectAsync();

        var ex = Record.Exception(() => manager.Dispose());

        Assert.Null(ex);
    }

    [Fact]
    public async Task ConnectAsync_PreCancelledToken_ThrowsOperationCancelledAndIsNotConnected()
    {
        // Arrange — pre-cancelled token simulates shutdown before connect completes
        var adapter = new FakeSshClientAdapter();
        var manager = new SshConnectionManager(CreateOptions(), NullLogger<SshConnectionManager>.Instance, adapter);

        using var cts = new CancellationTokenSource();
        cts.Cancel(); // pre-cancelled

        // Act & Assert — ConnectAsync with a cancelled token should throw and leave IsConnected false
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => manager.ConnectAsync(cts.Token));
        Assert.False(manager.IsConnected);
    }

    // -----------------------------------------------------------------------
    // v1.2 RES-08 — per-command timeout / half-open connection detection
    // -----------------------------------------------------------------------

    [Fact]
    public async Task ConnectAsync_SetsCommandTimeout_ForHalfOpenDetection()
    {
        var adapter = new FakeSshClientAdapter();
        var manager = new SshConnectionManager(CreateOptions(), NullLogger<SshConnectionManager>.Instance, adapter);

        await manager.ConnectAsync();

        Assert.NotNull(adapter.CommandTimeoutSet);
        Assert.True(adapter.CommandTimeoutSet > TimeSpan.Zero);
    }

    [Fact]
    public async Task RunCommandAsync_WhenCommandTimesOut_SignalsDisconnect_AndThrows()
    {
        var adapter = new FakeSshClientAdapter();
        adapter.SetRunCommandException(new SshOperationTimeoutException("command timed out"));
        var manager = new SshConnectionManager(CreateOptions(), NullLogger<SshConnectionManager>.Instance, adapter);
        await manager.ConnectAsync();

        bool sawDisconnect = false;
        manager.ConnectionStateChanged += (_, connected) => { if (!connected) sawDisconnect = true; };

        // A half-open connection surfaces as InvalidOperationException to the caller...
        await Assert.ThrowsAsync<InvalidOperationException>(() => manager.RunCommandAsync("cat /proc/x"));

        // ...and the connection is flagged lost so the reconnect loop can recover.
        Assert.True(sawDisconnect, "a command timeout should signal the connection is lost");
    }
}

/// <summary>
/// Fake adapter for SshClient operations. Allows testing the manager state machine
/// without real SSH connections.
/// </summary>
internal class FakeSshClientAdapter : ISshClientAdapter
{
    private bool _isConnected;
    private bool _keepAliveSetBeforeConnect;
    private Exception? _runCommandException;
    private readonly Dictionary<string, (int exitStatus, string result, string error)> _commandResults = new();

    public bool KeepAliveSetBeforeConnect => _keepAliveSetBeforeConnect;
    public bool IsConnected => _isConnected;
    public TimeSpan? CommandTimeoutSet { get; private set; }

    public event EventHandler<Exception>? ErrorOccurred;

    public void SetKeepAliveInterval(TimeSpan interval)
    {
        if (!_isConnected)
            _keepAliveSetBeforeConnect = true;
    }

    public void SetCommandTimeout(TimeSpan timeout) => CommandTimeoutSet = timeout;

    public void Connect()
    {
        _isConnected = true;
    }

    public void Disconnect()
    {
        _isConnected = false;
    }

    public (int exitStatus, string result, string error) RunCommand(string command)
    {
        if (_runCommandException is not null)
            throw _runCommandException;
        if (_commandResults.TryGetValue(command, out var res))
            return res;
        return (0, "", "");
    }

    public void SetCommandResult(string command, int exitStatus, string result, string error = "")
    {
        _commandResults[command] = (exitStatus, result, error);
    }

    /// <summary>Makes every subsequent RunCommand throw — used to simulate a half-open connection timeout.</summary>
    public void SetRunCommandException(Exception ex) => _runCommandException = ex;

    public void SimulateError(Exception ex)
    {
        _isConnected = false;
        ErrorOccurred?.Invoke(this, ex);
    }

    public void Dispose()
    {
        _isConnected = false;
    }
}
