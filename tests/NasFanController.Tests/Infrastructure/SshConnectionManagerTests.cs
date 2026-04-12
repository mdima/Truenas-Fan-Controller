using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NasFanController.Infrastructure;
using NasFanController.Hardware;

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
    public async Task OnErrorOccurred_SetsIsConnectedFalse_AndFiresConnectionStateChangedFalse()
    {
        var adapter = new FakeSshClientAdapter();
        var manager = new SshConnectionManager(CreateOptions(), NullLogger<SshConnectionManager>.Instance, adapter);
        manager.RetryDelay = TimeSpan.FromSeconds(60); // keep retry loop parked in delay
        await manager.ConnectAsync();
        Assert.True(manager.IsConnected);

        // Enqueue a failure so the retry loop triggered by SimulateError parks in the delay
        adapter.EnqueueConnectBehavior(new System.Net.Sockets.SocketException());

        bool? stateChangedArg = null;
        manager.ConnectionStateChanged += (_, connected) => stateChangedArg = connected;

        adapter.SimulateError(new Exception("network failure"));

        // Give the event handler time to process (IsConnected set false + ConnectionStateChanged fired)
        await Task.Delay(50);

        Assert.False(manager.IsConnected);
        Assert.False(stateChangedArg, "ConnectionStateChanged should fire with false on error");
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

    // -----------------------------------------------------------------------
    // BeginRetryLoopAsync tests
    // -----------------------------------------------------------------------

    [Fact]
    public async Task BeginRetryLoopAsync_RetriesOnTransientFailure_ThenSucceeds()
    {
        var adapter = new FakeSshClientAdapter();
        adapter.EnqueueConnectBehavior(new System.Net.Sockets.SocketException()); // first attempt fails
        adapter.EnqueueConnectBehavior(null);                                      // second attempt succeeds
        var manager = new SshConnectionManager(CreateOptions(), NullLogger<SshConnectionManager>.Instance, adapter);
        manager.RetryDelay = TimeSpan.FromMilliseconds(10);

        await manager.BeginRetryLoopAsync(CancellationToken.None);

        Assert.True(manager.IsConnected);
    }

    [Fact]
    public async Task BeginRetryLoopAsync_StopsOnAuthFailure_DoesNotRetry()
    {
        var adapter = new FakeSshClientAdapter();
        adapter.EnqueueConnectBehavior(new Renci.SshNet.Common.SshAuthenticationException("auth failed"));
        var manager = new SshConnectionManager(CreateOptions(), NullLogger<SshConnectionManager>.Instance, adapter);
        manager.RetryDelay = TimeSpan.FromMilliseconds(10);

        await manager.BeginRetryLoopAsync(CancellationToken.None);

        Assert.False(manager.IsConnected);
    }

    [Fact]
    public async Task BeginRetryLoopAsync_FiresConnectionStateChanged_True_OnReconnect()
    {
        var adapter = new FakeSshClientAdapter();
        adapter.EnqueueConnectBehavior(new System.Net.Sockets.SocketException()); // first fails
        adapter.EnqueueConnectBehavior(null);                                      // second succeeds
        var manager = new SshConnectionManager(CreateOptions(), NullLogger<SshConnectionManager>.Instance, adapter);
        manager.RetryDelay = TimeSpan.FromMilliseconds(10);

        bool? stateChangedArg = null;
        manager.ConnectionStateChanged += (_, connected) => stateChangedArg = connected;

        await manager.BeginRetryLoopAsync(CancellationToken.None);

        Assert.True(stateChangedArg, "ConnectionStateChanged should have fired with true on successful reconnect");
    }

    [Fact]
    public async Task BeginRetryLoopAsync_FiresConnectionStateChanged_False_OnAuthFailure()
    {
        var adapter = new FakeSshClientAdapter();
        adapter.EnqueueConnectBehavior(new Renci.SshNet.Common.SshAuthenticationException("auth failed"));
        var manager = new SshConnectionManager(CreateOptions(), NullLogger<SshConnectionManager>.Instance, adapter);
        manager.RetryDelay = TimeSpan.FromMilliseconds(10);

        bool? stateChangedArg = null;
        manager.ConnectionStateChanged += (_, connected) => stateChangedArg = connected;

        await manager.BeginRetryLoopAsync(CancellationToken.None);

        Assert.False(stateChangedArg, "ConnectionStateChanged should have fired with false on auth failure");
    }

    [Fact]
    public async Task BeginRetryLoopAsync_SecondConcurrentCall_IsNoOp()
    {
        var adapter = new FakeSshClientAdapter();
        // First loop: two failures then success
        adapter.EnqueueConnectBehavior(new System.Net.Sockets.SocketException());
        adapter.EnqueueConnectBehavior(new System.Net.Sockets.SocketException());
        adapter.EnqueueConnectBehavior(null);
        var manager = new SshConnectionManager(CreateOptions(), NullLogger<SshConnectionManager>.Instance, adapter);
        manager.RetryDelay = TimeSpan.FromMilliseconds(20);

        // Start both concurrently — second should be a no-op
        var loop1 = manager.BeginRetryLoopAsync(CancellationToken.None);
        var loop2 = manager.BeginRetryLoopAsync(CancellationToken.None);

        await Task.WhenAll(loop1, loop2);

        // Both tasks completed without error; manager is connected (first loop succeeded)
        Assert.True(manager.IsConnected);
    }

    [Fact]
    public async Task BeginRetryLoopAsync_CancellationToken_ExitsLoop()
    {
        var adapter = new FakeSshClientAdapter();
        // Enqueue many failures so the loop keeps retrying until the token is cancelled
        for (int i = 0; i < 20; i++)
            adapter.EnqueueConnectBehavior(new System.Net.Sockets.SocketException());
        var manager = new SshConnectionManager(CreateOptions(), NullLogger<SshConnectionManager>.Instance, adapter);
        manager.RetryDelay = TimeSpan.FromMilliseconds(10);

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(80));

        await manager.BeginRetryLoopAsync(cts.Token);

        Assert.False(manager.IsConnected);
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
    private readonly Dictionary<string, (int exitStatus, string result, string error)> _commandResults = new();

    public bool KeepAliveSetBeforeConnect => _keepAliveSetBeforeConnect;
    public bool IsConnected => _isConnected;

    public event EventHandler<Exception>? ErrorOccurred;

    public void SetKeepAliveInterval(TimeSpan interval)
    {
        if (!_isConnected)
            _keepAliveSetBeforeConnect = true;
    }

    private readonly Queue<Exception?> _connectBehaviors = new();

    /// <summary>
    /// Enqueues a connect behavior. null = succeed, Exception = throw that exception.
    /// Behaviors are consumed in FIFO order. When queue is empty, Connect() succeeds.
    /// </summary>
    public void EnqueueConnectBehavior(Exception? exceptionOrNull)
    {
        _connectBehaviors.Enqueue(exceptionOrNull);
    }

    public void Connect()
    {
        if (_connectBehaviors.TryDequeue(out var ex) && ex is not null)
            throw ex;
        _isConnected = true;
    }

    public void Disconnect()
    {
        _isConnected = false;
    }

    public (int exitStatus, string result, string error) RunCommand(string command)
    {
        if (_commandResults.TryGetValue(command, out var res))
            return res;
        return (0, "", "");
    }

    public void SetCommandResult(string command, int exitStatus, string result, string error = "")
    {
        _commandResults[command] = (exitStatus, result, error);
    }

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
