using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NasFanController.Hardware;
using NasFanController.Services;

namespace NasFanController.Tests.Services;

public class FanControlServiceTests
{
    private readonly ISysfsReader _sysfs;
    private readonly ILogger<FanControlService> _logger;
    private readonly IOptions<HardwareOptions> _options;
    private const string PwmPath = "/test/pwm1";

    public FanControlServiceTests()
    {
        _sysfs = Substitute.For<ISysfsReader>();
        _logger = Substitute.For<ILogger<FanControlService>>();
        _options = Options.Create(new HardwareOptions
        {
            TempInputPath = "/test/temp1_input",
            FanInputPath = "/test/fan1_input",
            PwmPath = PwmPath
        });

        // Default: current PWM reads as 128
        _sysfs.ReadAsync(PwmPath, Arg.Any<CancellationToken>()).Returns("128\n");
    }

    private FanControlService CreateService() => new(_sysfs, _options, _logger);

    [Fact]
    public async Task SetPwmAsync_NormalValue_WritesCorrectValueAndReturnsIt()
    {
        var sut = CreateService();

        var result = await sut.SetPwmAsync(200);

        await _sysfs.Received(1).WriteAsync(PwmPath, "200", Arg.Any<CancellationToken>());
        Assert.Equal(200, result);
    }

    [Fact]
    public async Task SetPwmAsync_BelowFloor_ClampsTo30()
    {
        var sut = CreateService();

        var result = await sut.SetPwmAsync(10);

        await _sysfs.Received(1).WriteAsync(PwmPath, "30", Arg.Any<CancellationToken>());
        Assert.Equal(30, result);
    }

    [Fact]
    public async Task SetPwmAsync_Zero_ClampsTo30()
    {
        var sut = CreateService();

        var result = await sut.SetPwmAsync(0);

        await _sysfs.Received(1).WriteAsync(PwmPath, "30", Arg.Any<CancellationToken>());
        Assert.Equal(30, result);
    }

    [Fact]
    public async Task SetPwmAsync_AboveCeiling_ClampsTo255()
    {
        var sut = CreateService();

        var result = await sut.SetPwmAsync(300);

        await _sysfs.Received(1).WriteAsync(PwmPath, "255", Arg.Any<CancellationToken>());
        Assert.Equal(255, result);
    }

    [Fact]
    public async Task SetPwmAsync_ExactlyAtCeiling_Writes255()
    {
        var sut = CreateService();

        var result = await sut.SetPwmAsync(255);

        await _sysfs.Received(1).WriteAsync(PwmPath, "255", Arg.Any<CancellationToken>());
        Assert.Equal(255, result);
    }

    [Fact]
    public async Task SetPwmAsync_ExactlyAtFloor_Writes30()
    {
        var sut = CreateService();

        var result = await sut.SetPwmAsync(30);

        await _sysfs.Received(1).WriteAsync(PwmPath, "30", Arg.Any<CancellationToken>());
        Assert.Equal(30, result);
    }

    [Fact]
    public async Task SetPwmAsync_Always_LogsInformationWithOldAndNewValues()
    {
        var sut = CreateService();

        await sut.SetPwmAsync(200);

        _logger.Received(1).Log(
            LogLevel.Information,
            Arg.Any<EventId>(),
            Arg.Is<object>(o => o.ToString()!.Contains("128") && o.ToString()!.Contains("200")),
            Arg.Any<Exception?>(),
            Arg.Any<Func<object, Exception?, string>>());
    }

    [Fact]
    public async Task SetPwmAsync_ClampedValue_LogsDebugWithRequestedAndClamped()
    {
        var sut = CreateService();

        await sut.SetPwmAsync(10);

        _logger.Received().Log(
            LogLevel.Debug,
            Arg.Any<EventId>(),
            Arg.Is<object>(o => o.ToString()!.Contains("10") && o.ToString()!.Contains("30")),
            Arg.Any<Exception?>(),
            Arg.Any<Func<object, Exception?, string>>());
    }

    [Fact]
    public async Task GetCurrentPwmAsync_ReadsFromSysfsAndReturnsParsedInt()
    {
        _sysfs.ReadAsync(PwmPath, Arg.Any<CancellationToken>()).Returns("128\n");
        var sut = CreateService();

        var result = await sut.GetCurrentPwmAsync();

        Assert.Equal(128, result);
    }

    // --- PwmEnable mode control tests ---

    private const string PwmEnablePath = "/test/pwm1_enable";

    private FanControlService CreateServiceWithEnablePath() => new(
        _sysfs,
        Options.Create(new HardwareOptions
        {
            TempInputPath = "/test/temp1_input",
            FanInputPath = "/test/fan1_input",
            PwmPath = PwmPath,
            PwmEnablePath = PwmEnablePath
        }),
        _logger);

    [Fact]
    public async Task RestoreAutoAsync_WritesTwoToPwmEnablePath()
    {
        var sut = CreateServiceWithEnablePath();

        await sut.RestoreAutoAsync();

        await _sysfs.Received(1).WriteAsync(PwmEnablePath, "2", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SetManualAsync_WritesOneToPwmEnablePath()
    {
        var sut = CreateServiceWithEnablePath();

        await sut.SetManualAsync();

        await _sysfs.Received(1).WriteAsync(PwmEnablePath, "1", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task GetPwmEnableAsync_ReadsAndReturnsParsedInt()
    {
        _sysfs.ReadAsync(PwmEnablePath, Arg.Any<CancellationToken>()).Returns("2\n");
        var sut = CreateServiceWithEnablePath();

        var result = await sut.GetPwmEnableAsync();

        Assert.Equal(2, result);
    }

    [Fact]
    public async Task RestoreAutoAsync_WhenPwmEnablePathIsNull_ThrowsInvalidOperationException()
    {
        var sut = CreateService(); // PwmEnablePath is null in default options

        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.RestoreAutoAsync());
    }

    [Fact]
    public async Task SetManualAsync_WhenPwmEnablePathIsNull_ThrowsInvalidOperationException()
    {
        var sut = CreateService(); // PwmEnablePath is null in default options

        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.SetManualAsync());
    }

    [Fact]
    public async Task GetPwmEnableAsync_WhenPwmEnablePathIsNull_ThrowsInvalidOperationException()
    {
        var sut = CreateService(); // PwmEnablePath is null in default options

        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.GetPwmEnableAsync());
    }

    // --- Disconnect rejection and reconnect tests (TEST-05) ---

    [Fact]
    public async Task SetPwmAsync_WhenSysfsWriteThrowsInvalidOperation_Propagates()
    {
        // Arrange — WriteAsync throws InvalidOperationException (SSH disconnected)
        _sysfs.WriteAsync(PwmPath, Arg.Any<string>(), Arg.Any<CancellationToken>())
              .ThrowsAsync(new InvalidOperationException("SSH disconnected -- fan control rejected"));
        var sut = CreateService();

        // Act & Assert — exception propagates out of SetPwmAsync
        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.SetPwmAsync(200));
    }

    [Fact]
    public async Task SetPwmAsync_AfterReconnect_Succeeds()
    {
        // Arrange — first call fails, second succeeds (simulates reconnect)
        _sysfs.WriteAsync(PwmPath, Arg.Any<string>(), Arg.Any<CancellationToken>())
              .ThrowsAsync(new InvalidOperationException("SSH disconnected"));
        var sut = CreateService();

        // First call: exception expected
        await Assert.ThrowsAsync<InvalidOperationException>(() => sut.SetPwmAsync(200));

        // Reconfigure: WriteAsync succeeds now
        _sysfs.WriteAsync(PwmPath, Arg.Any<string>(), Arg.Any<CancellationToken>())
              .Returns(Task.CompletedTask);

        // Second call: should succeed and return clamped value
        var result = await sut.SetPwmAsync(200);
        Assert.Equal(200, result);
    }

    [Fact]
    public async Task SetPwmAsync_WhenReadAsyncThrowsIOException_StillWritesAndReturns()
    {
        // Arrange — ReadAsync (for current PWM logging) throws IOException but WriteAsync succeeds
        _sysfs.ReadAsync(PwmPath, Arg.Any<CancellationToken>())
              .ThrowsAsync(new IOException("read failed"));
        // WriteAsync remains at default (returns Task.CompletedTask)
        _sysfs.WriteAsync(PwmPath, Arg.Any<string>(), Arg.Any<CancellationToken>())
              .Returns(Task.CompletedTask);
        var sut = CreateService();

        // Act — SetPwmAsync should complete successfully even though ReadAsync failed
        var result = await sut.SetPwmAsync(200);

        // Assert — returns clamped value and write was called
        Assert.Equal(200, result);
        await _sysfs.Received(1).WriteAsync(PwmPath, "200", Arg.Any<CancellationToken>());
    }
}
