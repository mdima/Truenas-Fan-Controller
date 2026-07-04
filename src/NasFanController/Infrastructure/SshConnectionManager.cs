using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NasFanController.Hardware;
using Renci.SshNet;
using Renci.SshNet.Common;

namespace NasFanController.Infrastructure;

/// <summary>
/// Persistent SSH connection with guarded retry loop reconnection.
/// Thread-safe command execution via SemaphoreSlim.
/// </summary>
public sealed class SshConnectionManager : ISshConnectionManager
{
    private readonly SshOptions _options;
    private readonly ILogger<SshConnectionManager> _logger;
    private readonly ISshClientAdapter? _injectedAdapter; // for testing

    private ISshClientAdapter? _client;
    private readonly SemaphoreSlim _semaphore = new(1, 1);
    private volatile bool _isConnected;
    private volatile bool _isAuthFailed;
    private int _isReconnecting = 0; // 0=idle, 1=running — Interlocked guard

    /// <summary>
    /// Production constructor — creates its own SshClient on ConnectAsync.
    /// </summary>
    public SshConnectionManager(IOptions<SshOptions> options, ILogger<SshConnectionManager> logger)
        : this(options, logger, null)
    {
    }

    /// <summary>
    /// Testable constructor — accepts an injected adapter.
    /// </summary>
    internal SshConnectionManager(IOptions<SshOptions> options, ILogger<SshConnectionManager> logger, ISshClientAdapter? adapter)
    {
        _options = options.Value;
        _logger = logger;
        _injectedAdapter = adapter;
    }

    /// <inheritdoc/>
    public bool IsConnected => _isConnected;

    /// <inheritdoc/>
    public bool IsAuthFailed => _isAuthFailed;

    /// <summary>Retry delay between reconnect attempts. Production default: 60 seconds. Override in tests for fast iteration.</summary>
    internal TimeSpan RetryDelay { get; set; } = TimeSpan.FromSeconds(60);

    /// <summary>
    /// Per-command timeout. A command that exceeds it is treated as a lost (half-open)
    /// connection so callers don't block the shared command lock indefinitely.
    /// </summary>
    internal TimeSpan CommandTimeout { get; set; } = TimeSpan.FromSeconds(15);

    /// <inheritdoc/>
    public event EventHandler<bool>? ConnectionStateChanged;

    /// <inheritdoc/>
    public async Task ConnectAsync(CancellationToken ct = default)
    {
        // Dispose any previous client
        _client?.Dispose();

        ISshClientAdapter adapter;
        if (_injectedAdapter is not null)
        {
            adapter = _injectedAdapter;
        }
        else
        {
            // Production: build SSH.NET client with password auth
            var authMethod = new PasswordAuthenticationMethod(_options.Username, _options.Password);
            var connInfo = new Renci.SshNet.ConnectionInfo(_options.Host, _options.Port, _options.Username, authMethod);
            var client = new SshClient(connInfo);
            client.HostKeyReceived += (_, e) => e.CanTrust = true;
            adapter = new RenciSshClientAdapter(client);
        }

        _client = adapter;

        // IMPORTANT: set keep-alive BEFORE calling Connect()
        _client.SetKeepAliveInterval(TimeSpan.FromSeconds(30));
        _client.SetCommandTimeout(CommandTimeout);
        _client.ErrorOccurred += OnErrorOccurred;

        await Task.Run(() => _client.Connect(), ct);
        _isConnected = true;

        _logger.LogInformation("SSH connected to {Host}:{Port} as {Username}", _options.Host, _options.Port, _options.Username);
    }

    /// <inheritdoc/>
    public async Task<string> RunCommandAsync(string command, CancellationToken ct = default)
    {
        if (!_isConnected)
            throw new InvalidOperationException("SSH disconnected — command rejected.");

        await _semaphore.WaitAsync(ct);
        try
        {
            var (exitStatus, result, error) = await Task.Run(() => _client!.RunCommand(command), ct);

            if (exitStatus != 0)
                throw new InvalidOperationException(
                    $"SSH command failed (exit {exitStatus}): {command}\n{error}");

            return result.Trim();
        }
        catch (SshOperationTimeoutException ex)
        {
            // Half-open connection: the command timed out. Mark the connection lost and
            // kick off reconnect so we don't block every subsequent command on a dead
            // socket. Surface as InvalidOperationException for uniform caller handling.
            _logger.LogWarning(ex, "SSH command timed out after {Timeout:g} — treating connection as lost", CommandTimeout);
            HandleConnectionLost();
            throw new InvalidOperationException($"SSH command timed out after {CommandTimeout:g}: {command}", ex);
        }
        finally
        {
            _semaphore.Release();
        }
    }

    /// <inheritdoc/>
    public async Task BeginRetryLoopAsync(CancellationToken ct)
    {
        // Only the first caller enters; subsequent callers return immediately
        if (Interlocked.CompareExchange(ref _isReconnecting, 1, 0) != 0)
            return;

        try
        {
            while (!ct.IsCancellationRequested)
            {
                try
                {
                    await ConnectAsync(ct);
                    _logger.LogInformation("SSH reconnected successfully");
                    ConnectionStateChanged?.Invoke(this, true);
                    return;
                }
                catch (SshAuthenticationException ex)
                {
                    _logger.LogError(ex, "SSH authentication failed — retry loop stopped (permanent error)");
                    _isAuthFailed = true;
                    ConnectionStateChanged?.Invoke(this, false);
                    return;
                }
                catch (OperationCanceledException)
                {
                    return;
                }
                catch (Exception ex)
                {
                    _logger.LogWarning(ex, "SSH transient failure — retrying in {Delay}", RetryDelay);
                    try
                    {
                        await Task.Delay(RetryDelay, ct);
                    }
                    catch (OperationCanceledException)
                    {
                        return;
                    }
                }
            }
        }
        finally
        {
            Interlocked.Exchange(ref _isReconnecting, 0);
        }
    }

    /// <summary>
    /// Computes exponential backoff delay sequence for testing and internal use.
    /// Starts at 2s, doubles each attempt, capped at 30s.
    /// </summary>
    public static IEnumerable<TimeSpan> ComputeBackoffDelays(int count)
    {
        var delay = 2;
        for (int i = 0; i < count; i++)
        {
            yield return TimeSpan.FromSeconds(Math.Min(delay, 30));
            delay *= 2;
        }
    }

    private void OnErrorOccurred(object? sender, Exception ex)
    {
        _logger.LogWarning(ex, "SSH connection error — scheduling reconnect");
        HandleConnectionLost();
    }

    /// <summary>
    /// Marks the connection lost, notifies listeners, and starts the reconnect loop.
    /// Shared by the transport error handler and the command-timeout path so both
    /// half-open detection routes recover identically.
    /// </summary>
    private void HandleConnectionLost()
    {
        _isConnected = false;
        ConnectionStateChanged?.Invoke(this, false);
        _ = BeginRetryLoopAsync(CancellationToken.None);
    }

    /// <inheritdoc/>
    public void Dispose()
    {
        _client?.Dispose();
        _semaphore.Dispose();
    }
}
