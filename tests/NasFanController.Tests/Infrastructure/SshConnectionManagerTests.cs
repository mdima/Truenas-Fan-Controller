using System.Diagnostics;
using System.Net.Sockets;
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

    // -----------------------------------------------------------------------
    // v1.2 TEST-10/TEST-02/TEST-03/TEST-11 — retry loop behavior
    // (restores the retry-loop + idempotency tests lost in the v1.1 worktree
    //  divergence, and replaces the dead ComputeBackoffDelays test with a
    //  behavioral RetryDelay assertion)
    // -----------------------------------------------------------------------

    [Fact] // TEST-02
    public async Task BeginRetryLoop_RetriesOnTransientFailure_ThenReconnects()
    {
        var adapter = new FakeSshClientAdapter();
        adapter.EnqueueConnectBehavior(() => throw new SocketException()); // attempt 1 fails
        // attempt 2: no behavior queued -> succeeds
        var manager = new SshConnectionManager(CreateOptions(), NullLogger<SshConnectionManager>.Instance, adapter)
        {
            RetryDelay = TimeSpan.FromMilliseconds(1)
        };
        bool reconnected = false;
        manager.ConnectionStateChanged += (_, c) => { if (c) reconnected = true; };

        await manager.BeginRetryLoopAsync(CancellationToken.None);

        Assert.True(manager.IsConnected);
        Assert.True(reconnected);
    }

    [Fact] // TEST-02
    public async Task BeginRetryLoop_StopsImmediately_OnAuthFailure()
    {
        var adapter = new FakeSshClientAdapter();
        adapter.EnqueueConnectBehavior(() => throw new SshAuthenticationException("bad credentials"));
        var manager = new SshConnectionManager(CreateOptions(), NullLogger<SshConnectionManager>.Instance, adapter)
        {
            RetryDelay = TimeSpan.FromMilliseconds(1)
        };
        bool? lastState = null;
        manager.ConnectionStateChanged += (_, c) => lastState = c;

        await manager.BeginRetryLoopAsync(CancellationToken.None);

        Assert.True(manager.IsAuthFailed);
        Assert.False(manager.IsConnected);
        Assert.False(lastState);
    }

    [Fact] // TEST-02
    public async Task BeginRetryLoop_StopsOnCancellation()
    {
        var adapter = new FakeSshClientAdapter();
        adapter.EnqueueConnectBehavior(() => throw new SocketException()); // fails, forcing the retry delay
        var manager = new SshConnectionManager(CreateOptions(), NullLogger<SshConnectionManager>.Instance, adapter)
        {
            RetryDelay = TimeSpan.FromSeconds(30)
        };
        using var cts = new CancellationTokenSource();
        cts.CancelAfter(TimeSpan.FromMilliseconds(50));

        // Returns when the token cancels during the retry delay — must not hang.
        await manager.BeginRetryLoopAsync(cts.Token);

        Assert.False(manager.IsConnected);
    }

    [Fact] // TEST-11 — fixed RetryDelay between attempts (no exponential backoff)
    public async Task BeginRetryLoop_WaitsRetryDelay_BetweenAttempts()
    {
        var adapter = new FakeSshClientAdapter();
        adapter.EnqueueConnectBehavior(() => throw new SocketException()); // attempt 1 fails
        var manager = new SshConnectionManager(CreateOptions(), NullLogger<SshConnectionManager>.Instance, adapter)
        {
            RetryDelay = TimeSpan.FromMilliseconds(200)
        };
        var sw = Stopwatch.StartNew();

        await manager.BeginRetryLoopAsync(CancellationToken.None);
        sw.Stop();

        Assert.True(manager.IsConnected);
        Assert.True(sw.ElapsedMilliseconds >= 150,
            $"expected a ~200ms fixed wait before the retry, but reconnected in {sw.ElapsedMilliseconds}ms");
    }

    [Fact] // TEST-03 — Interlocked guard: concurrent calls don't spawn duplicate loops
    public async Task BeginRetryLoop_ConcurrentCalls_OnlyOneLoopRuns()
    {
        using var gate = new ManualResetEventSlim(false);
        int connectAttempts = 0;
        var adapter = new FakeSshClientAdapter();
        adapter.EnqueueConnectBehavior(() =>
        {
            Interlocked.Increment(ref connectAttempts);
            gate.Wait(); // hold the first loop in-progress so the guard is contended
        });
        var manager = new SshConnectionManager(CreateOptions(), NullLogger<SshConnectionManager>.Instance, adapter)
        {
            RetryDelay = TimeSpan.FromMilliseconds(1)
        };

        var loop1 = manager.BeginRetryLoopAsync(CancellationToken.None); // enters loop, holds guard, blocks in Connect
        var loop2 = manager.BeginRetryLoopAsync(CancellationToken.None); // guard held -> returns immediately
        await loop2;

        gate.Set();   // release the first loop's Connect -> it succeeds
        await loop1;

        Assert.Equal(1, connectAttempts); // the second call never started its own loop
        Assert.True(manager.IsConnected);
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
    private readonly Queue<Action> _connectBehaviors = new();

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
        // Consume the next queued behavior (if any): a throwing action simulates a failed
        // connect attempt; a no-op simulates a successful one. Drives the retry loop.
        if (_connectBehaviors.Count > 0)
            _connectBehaviors.Dequeue().Invoke();
        _isConnected = true;
    }

    /// <summary>
    /// Queues per-attempt Connect() behaviors so tests can drive BeginRetryLoopAsync
    /// through multiple failures and a final success. Closes v1.1 gap TEST-02/TEST-03.
    /// </summary>
    public void EnqueueConnectBehavior(Action behavior) => _connectBehaviors.Enqueue(behavior);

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
