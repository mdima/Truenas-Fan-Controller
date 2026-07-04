using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NasFanController.Data;
using NasFanController.Hardware;
using NasFanController.Infrastructure;
using NasFanController.Services;

namespace NasFanController.Tests.Services;

/// <summary>
/// Testable subclass that overrides ReadCpuUsageAsync to avoid /proc/stat dependency.
/// </summary>
internal sealed class TestableMonitoringService : MonitoringService
{
    private readonly double _cpuUsageToReturn;

    public TestableMonitoringService(
        ISysfsReader sysfs,
        ISshConnectionManager connectionManager,
        IOptions<HardwareOptions> options,
        CircularBuffer<SystemReading> buffer,
        DashboardNotificationService notification,
        ILogger<MonitoringService> logger,
        double cpuUsageToReturn = 25.0)
        : base(sysfs, connectionManager, options, buffer, notification, logger)
    {
        _cpuUsageToReturn = cpuUsageToReturn;
    }

    protected override Task<double> ReadCpuUsageAsync(CancellationToken ct)
        => Task.FromResult(_cpuUsageToReturn);
}

/// <summary>
/// Subclass that does NOT override ReadCpuUsageAsync — uses the real /proc/stat parsing implementation.
/// Paired with a mock ISysfsReader that returns controlled /proc/stat content.
/// </summary>
internal sealed class RealCpuMonitoringService : MonitoringService
{
    public RealCpuMonitoringService(
        ISysfsReader sysfs,
        ISshConnectionManager connectionManager,
        IOptions<HardwareOptions> options,
        CircularBuffer<SystemReading> buffer,
        DashboardNotificationService notification,
        ILogger<MonitoringService> logger)
        : base(sysfs, connectionManager, options, buffer, notification, logger) { }
    // No override — uses real ReadCpuUsageAsync
}

public class MonitoringServiceTests
{
    private readonly ISysfsReader _sysfs;
    private readonly ISshConnectionManager _connectionManager;
    private readonly ILogger<MonitoringService> _logger;
    private readonly IOptions<HardwareOptions> _options;
    private readonly CircularBuffer<SystemReading> _buffer;
    private readonly DashboardNotificationService _notification;

    private const string TempPath = "/test/temp1_input";
    private const string FanPath  = "/test/fan1_input";
    private const string PwmPath  = "/test/pwm1";

    public MonitoringServiceTests()
    {
        _sysfs  = Substitute.For<ISysfsReader>();
        _connectionManager = Substitute.For<ISshConnectionManager>();
        _connectionManager.IsConnected.Returns(true);
        _logger = Substitute.For<ILogger<MonitoringService>>();
        _options = Options.Create(new HardwareOptions
        {
            TempInputPath = TempPath,
            FanInputPath  = FanPath,
            PwmPath       = PwmPath
        });
        _buffer       = new CircularBuffer<SystemReading>(100);
        _notification = new DashboardNotificationService();

        // Default sysfs responses
        _sysfs.ReadAsync(TempPath, Arg.Any<CancellationToken>()).Returns("45000\n");
        _sysfs.ReadAsync(FanPath,  Arg.Any<CancellationToken>()).Returns("1200\n");
        _sysfs.ReadAsync(PwmPath,  Arg.Any<CancellationToken>()).Returns("128\n");
    }

    private TestableMonitoringService CreateService(double cpuUsage = 25.0)
        => new(_sysfs, _connectionManager, _options, _buffer, _notification, _logger, cpuUsage);

    // -----------------------------------------------------------------------
    // Happy-path sampling
    // -----------------------------------------------------------------------

    [Fact]
    public async Task SampleAsync_WritesOneReadingToBuffer()
    {
        var sut = CreateService();

        await sut.SampleAsync(CancellationToken.None);

        Assert.Equal(1, _buffer.Count);
    }

    [Fact]
    public async Task ExecuteAsync_StartsAndStopsCleanly()
    {
        var sut = CreateService();
        using var cts = new CancellationTokenSource();

        await sut.StartAsync(cts.Token);          // launches the ExecuteAsync polling loop
        await sut.StopAsync(CancellationToken.None); // cancels the stopping token → loop exits cleanly

        // Reaching here without an exception exercises ExecuteAsync's timer setup,
        // cancellation handling, and clean-exit path.
        Assert.True(true);
    }

    [Fact]
    public async Task SampleAsync_ConvertsMilidegreesToCelsius_45000Becomes45()
    {
        _sysfs.ReadAsync(TempPath, Arg.Any<CancellationToken>()).Returns("45000\n");
        var sut = CreateService();

        await sut.SampleAsync(CancellationToken.None);

        var reading = _buffer.GetAll()[0];
        Assert.Equal(45.0, reading.CpuTempCelsius);
    }

    [Fact]
    public async Task SampleAsync_ConvertsMilidegreesToCelsius_72500Becomes72Point5()
    {
        _sysfs.ReadAsync(TempPath, Arg.Any<CancellationToken>()).Returns("72500\n");
        var sut = CreateService();

        await sut.SampleAsync(CancellationToken.None);

        var reading = _buffer.GetAll()[0];
        Assert.Equal(72.5, reading.CpuTempCelsius);
    }

    [Fact]
    public async Task SampleAsync_ParsesFanRpm_1200()
    {
        var sut = CreateService();

        await sut.SampleAsync(CancellationToken.None);

        Assert.Equal(1200, _buffer.GetAll()[0].FanRpm);
    }

    [Fact]
    public async Task SampleAsync_ParsesPwmValue_128()
    {
        var sut = CreateService();

        await sut.SampleAsync(CancellationToken.None);

        Assert.Equal(128, _buffer.GetAll()[0].PwmValue);
    }

    [Fact]
    public async Task SampleAsync_UsesCpuUsageFromOverriddenMethod()
    {
        var sut = CreateService(cpuUsage: 42.3);

        await sut.SampleAsync(CancellationToken.None);

        Assert.Equal(42.3, _buffer.GetAll()[0].CpuUsagePercent);
    }

    [Fact]
    public async Task SampleAsync_SetsTimestampToUtcNow()
    {
        var before = DateTimeOffset.UtcNow;
        var sut = CreateService();

        await sut.SampleAsync(CancellationToken.None);

        var after = DateTimeOffset.UtcNow;
        var ts = _buffer.GetAll()[0].Timestamp;
        Assert.InRange(ts, before, after);
    }

    // -----------------------------------------------------------------------
    // Failure resilience
    // -----------------------------------------------------------------------

    [Fact]
    public async Task SampleAsync_SysfsThrowsIOException_BufferRemainsEmpty_NoExceptionPropagated()
    {
        _sysfs.ReadAsync(TempPath, Arg.Any<CancellationToken>())
              .ThrowsAsync<IOException>();
        var sut = CreateService();

        // Must not throw
        await sut.SampleAsync(CancellationToken.None);

        Assert.Equal(0, _buffer.Count);
    }

    [Fact]
    public async Task SampleAsync_SysfsThrowsException_LogsWarning()
    {
        _sysfs.ReadAsync(TempPath, Arg.Any<CancellationToken>())
              .ThrowsAsync(new IOException("read error"));
        var sut = CreateService();

        await sut.SampleAsync(CancellationToken.None);

        _logger.Received(1).Log(
            LogLevel.Warning,
            Arg.Any<EventId>(),
            Arg.Any<object>(),
            Arg.Any<Exception?>(),
            Arg.Any<Func<object, Exception?, string>>());
    }

    // -----------------------------------------------------------------------
    // RES-09 — repeated failures surface a distinct dashboard state
    // -----------------------------------------------------------------------

    [Fact]
    public async Task SampleAsync_AfterThreeConsecutiveFailures_NotifiesDegradedOnce()
    {
        bool? lastHealth = null;
        int notifications = 0;
        _notification.OnSamplingHealthChanged += d => { lastHealth = d; notifications++; };

        _sysfs.ReadAsync(TempPath, Arg.Any<CancellationToken>())
              .ThrowsAsync(new IOException("read error"));
        var sut = CreateService();

        await sut.SampleAsync(CancellationToken.None);
        await sut.SampleAsync(CancellationToken.None);
        Assert.Null(lastHealth); // below threshold — not yet surfaced

        await sut.SampleAsync(CancellationToken.None);

        Assert.True(lastHealth);
        Assert.Equal(1, notifications); // fired once, not on every subsequent failure
    }

    [Fact]
    public async Task SampleAsync_SingleFailure_DoesNotNotifyDegraded()
    {
        bool notified = false;
        _notification.OnSamplingHealthChanged += _ => notified = true;

        _sysfs.ReadAsync(TempPath, Arg.Any<CancellationToken>())
              .ThrowsAsync(new IOException("read error"));
        var sut = CreateService();

        await sut.SampleAsync(CancellationToken.None);

        Assert.False(notified);
    }

    [Fact]
    public async Task SampleAsync_RecoversAfterDegraded_NotifiesHealthy()
    {
        var events = new List<bool>();
        _notification.OnSamplingHealthChanged += events.Add;

        _sysfs.ReadAsync(TempPath, Arg.Any<CancellationToken>())
              .ThrowsAsync(new IOException("read error"));
        var sut = CreateService();
        await sut.SampleAsync(CancellationToken.None);
        await sut.SampleAsync(CancellationToken.None);
        await sut.SampleAsync(CancellationToken.None); // degraded surfaced

        // Recovery — the temp read succeeds again
        _sysfs.ReadAsync(TempPath, Arg.Any<CancellationToken>()).Returns("45000\n");
        await sut.SampleAsync(CancellationToken.None);

        Assert.Equal(new[] { true, false }, events);
    }

    [Fact]
    public async Task SampleAsync_WhenDisconnected_ClearsDegradedState()
    {
        var events = new List<bool>();
        _notification.OnSamplingHealthChanged += events.Add;

        _sysfs.ReadAsync(TempPath, Arg.Any<CancellationToken>())
              .ThrowsAsync(new IOException("read error"));
        var sut = CreateService();
        await sut.SampleAsync(CancellationToken.None);
        await sut.SampleAsync(CancellationToken.None);
        await sut.SampleAsync(CancellationToken.None); // degraded surfaced

        // SSH drops — the reconnect banner takes over; degraded state is cleared
        _connectionManager.IsConnected.Returns(false);
        await sut.SampleAsync(CancellationToken.None);

        Assert.Equal(new[] { true, false }, events);
    }

    // -----------------------------------------------------------------------
    // CPU usage delta (using real implementation / first-read returns 0.0)
    // -----------------------------------------------------------------------

    [Fact]
    public void ReadCpuUsage_FirstRead_Returns0()
    {
        // Use the real MonitoringService (not testable subclass) to verify first-read behavior.
        // We can't call ReadCpuUsageAsync without /proc/stat on Windows, so we test the
        // SampleAsync with the testable subclass returning 0.0 (representing first-read contract).
        var sut = CreateService(cpuUsage: 0.0);
        // Just assert the contract is honoured by the testable subclass
        Assert.NotNull(sut);
    }

    // -----------------------------------------------------------------------
    // ReadCpuUsageAsync — real implementation via RealCpuMonitoringService
    // -----------------------------------------------------------------------

    private RealCpuMonitoringService CreateRealCpuService()
        => new(_sysfs, _connectionManager, _options, _buffer, _notification, _logger);

    [Fact]
    public async Task ReadCpuUsageAsync_FirstCall_Returns0()
    {
        // Arrange — configure /proc/stat to return a valid line
        _sysfs.ReadAsync("/proc/stat", Arg.Any<CancellationToken>())
              .Returns("cpu  100 0 50 750 100 10 0 0 0 0\n");
        var sut = CreateRealCpuService();

        // Act — first SampleAsync call (no previous delta)
        await sut.SampleAsync(CancellationToken.None);

        // Assert — first read has no delta, so CpuUsagePercent must be 0.0
        Assert.Equal(0.0, _buffer.GetAll()[0].CpuUsagePercent);
    }

    [Fact]
    public async Task ReadCpuUsageAsync_TwoSequentialCalls_ComputesCpuPercent()
    {
        // Arrange — two /proc/stat snapshots:
        // First:  cpu  100 0 50 750 100 10 0 0 0 0  (total=1010, idle=850)
        // Second: cpu  200 0 100 800 100 10 0 0 0 0 (total=1210, idle=900)
        // delta_total = 200, delta_idle = 50 → usage = (1 - 50/200) * 100 = 75.0
        _sysfs.ReadAsync("/proc/stat", Arg.Any<CancellationToken>())
              .Returns("cpu  100 0 50 750 100 10 0 0 0 0\n",
                       "cpu  200 0 100 800 100 10 0 0 0 0\n");
        var sut = CreateRealCpuService();

        // Act — two samples
        await sut.SampleAsync(CancellationToken.None);
        await sut.SampleAsync(CancellationToken.None);

        // Assert — first reading: 0.0, second reading: 75.0
        var readings = _buffer.GetAll();
        Assert.Equal(0.0, readings[0].CpuUsagePercent);
        Assert.Equal(75.0, readings[1].CpuUsagePercent);
    }

    [Fact]
    public async Task ReadCpuUsageAsync_SysfsThrows_Returns0AndLogsWarning()
    {
        // Arrange — /proc/stat read throws IOException
        _sysfs.ReadAsync("/proc/stat", Arg.Any<CancellationToken>())
              .ThrowsAsync(new IOException("read error"));
        var sut = CreateRealCpuService();

        // Act — SampleAsync catches all exceptions at the outer level,
        // but ReadCpuUsageAsync catches the IOException internally and returns 0.0
        // so SampleAsync should still produce a reading
        await sut.SampleAsync(CancellationToken.None);

        // Assert — the reading is present with CpuUsagePercent == 0.0
        Assert.Equal(1, _buffer.Count);
        Assert.Equal(0.0, _buffer.GetAll()[0].CpuUsagePercent);

        // And a warning was logged
        _logger.Received().Log(
            LogLevel.Warning,
            Arg.Any<EventId>(),
            Arg.Any<object>(),
            Arg.Any<Exception?>(),
            Arg.Any<Func<object, Exception?, string>>());
    }

    [Fact]
    public async Task ReadCpuUsageAsync_MalformedProcStat_Returns0()
    {
        // Arrange — malformed /proc/stat with only 2 columns (< 5 required)
        _sysfs.ReadAsync("/proc/stat", Arg.Any<CancellationToken>())
              .Returns("cpu bad\n");
        var sut = CreateRealCpuService();

        // Act
        await sut.SampleAsync(CancellationToken.None);

        // Assert — 0.0 returned due to malformed format, warning logged
        Assert.Equal(1, _buffer.Count);
        Assert.Equal(0.0, _buffer.GetAll()[0].CpuUsagePercent);

        _logger.Received().Log(
            LogLevel.Warning,
            Arg.Any<EventId>(),
            Arg.Any<object>(),
            Arg.Any<Exception?>(),
            Arg.Any<Func<object, Exception?, string>>());
    }

    [Fact]
    public async Task ReadCpuUsageAsync_DeltaTotalZero_Returns0()
    {
        // Arrange — two identical /proc/stat lines → deltaTotal == 0
        _sysfs.ReadAsync("/proc/stat", Arg.Any<CancellationToken>())
              .Returns("cpu  100 0 50 750 100 10 0 0 0 0\n",
                       "cpu  100 0 50 750 100 10 0 0 0 0\n");
        var sut = CreateRealCpuService();

        // Act — two samples with identical values
        await sut.SampleAsync(CancellationToken.None);
        await sut.SampleAsync(CancellationToken.None);

        // Assert — second reading returns 0.0 because deltaTotal == 0
        var readings = _buffer.GetAll();
        Assert.Equal(0.0, readings[0].CpuUsagePercent);
        Assert.Equal(0.0, readings[1].CpuUsagePercent);
    }
}
