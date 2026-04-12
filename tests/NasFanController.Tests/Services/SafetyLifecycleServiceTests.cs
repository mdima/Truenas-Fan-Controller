using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NasFanController.Hardware;
using NasFanController.Services;

namespace NasFanController.Tests.Services;

public class SafetyLifecycleServiceTests
{
    private readonly ISysfsReader _sysfs;
    private readonly ILogger<SafetyLifecycleService> _logger;
    private const string PwmEnablePath = "/test/pwm1_enable";

    public SafetyLifecycleServiceTests()
    {
        _sysfs = Substitute.For<ISysfsReader>();
        _logger = Substitute.For<ILogger<SafetyLifecycleService>>();
    }

    private (SafetyLifecycleService service, IHostApplicationLifetime lifetime) CreateService(
        string? pwmEnablePath = PwmEnablePath)
    {
        var options = Options.Create(new HardwareOptions
        {
            TempInputPath = "/test/temp1_input",
            FanInputPath = "/test/fan1_input",
            PwmPath = "/test/pwm1",
            PwmEnablePath = pwmEnablePath
        });

        // Build a real IHostApplicationLifetime using CancellationTokenSources
        var lifetime = new TestHostApplicationLifetime();
        var service = new SafetyLifecycleService(_sysfs, options, _logger, lifetime);
        return (service, lifetime);
    }

    [Fact]
    public async Task StartAsync_WhenApplicationStarted_WritesManualModeToEnablePath()
    {
        var (sut, lifetime) = CreateService();

        await sut.StartAsync(CancellationToken.None);
        // Trigger the ApplicationStarted callback
        ((TestHostApplicationLifetime)lifetime).TriggerApplicationStarted();

        await _sysfs.Received(1).WriteAsync(PwmEnablePath, "1", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ApplicationStopping_WritesAutoModeToEnablePath()
    {
        var (sut, lifetime) = CreateService();

        await sut.StartAsync(CancellationToken.None);
        // Trigger the ApplicationStopping callback
        ((TestHostApplicationLifetime)lifetime).TriggerApplicationStopping();

        await _sysfs.Received(1).WriteAsync(PwmEnablePath, "2", Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task StartAsync_WhenPwmEnablePathIsNull_DoesNotCallWriteAsync()
    {
        var (sut, lifetime) = CreateService(pwmEnablePath: null);

        await sut.StartAsync(CancellationToken.None);
        ((TestHostApplicationLifetime)lifetime).TriggerApplicationStarted();

        await _sysfs.DidNotReceive().WriteAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task StartAsync_WhenPwmEnablePathIsNull_LogsWarning()
    {
        var (sut, lifetime) = CreateService(pwmEnablePath: null);

        await sut.StartAsync(CancellationToken.None);
        ((TestHostApplicationLifetime)lifetime).TriggerApplicationStarted();

        _logger.Received().Log(
            LogLevel.Warning,
            Arg.Any<EventId>(),
            Arg.Any<object>(),
            Arg.Any<Exception?>(),
            Arg.Any<Func<object, Exception?, string>>());
    }

    [Fact]
    public async Task ApplicationStopping_WhenPwmEnablePathIsNull_DoesNotCallWriteAsync()
    {
        var (sut, lifetime) = CreateService(pwmEnablePath: null);

        await sut.StartAsync(CancellationToken.None);
        ((TestHostApplicationLifetime)lifetime).TriggerApplicationStopping();

        await _sysfs.DidNotReceive().WriteAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ApplicationStopping_WhenWriteAsyncThrows_LogsErrorAndDoesNotPropagate()
    {
        var (sut, lifetime) = CreateService();
        _sysfs.WriteAsync(PwmEnablePath, "2", Arg.Any<CancellationToken>())
              .ThrowsAsync(new IOException("sysfs write failed"));

        await sut.StartAsync(CancellationToken.None);

        // Should not throw
        var ex = Record.Exception(() => ((TestHostApplicationLifetime)lifetime).TriggerApplicationStopping());
        Assert.Null(ex);

        _logger.Received().Log(
            LogLevel.Error,
            Arg.Any<EventId>(),
            Arg.Any<object>(),
            Arg.Any<Exception?>(),
            Arg.Any<Func<object, Exception?, string>>());
    }

    [Fact]
    public async Task StartAsync_LogsInformationOnManualModeSet()
    {
        var (sut, lifetime) = CreateService();

        await sut.StartAsync(CancellationToken.None);
        ((TestHostApplicationLifetime)lifetime).TriggerApplicationStarted();

        _logger.Received().Log(
            LogLevel.Information,
            Arg.Any<EventId>(),
            Arg.Is<object>(o => o.ToString()!.Contains("manual")),
            Arg.Any<Exception?>(),
            Arg.Any<Func<object, Exception?, string>>());
    }

    [Fact]
    public async Task ApplicationStopping_LogsInformationOnAutoModeRestored()
    {
        var (sut, lifetime) = CreateService();

        await sut.StartAsync(CancellationToken.None);
        ((TestHostApplicationLifetime)lifetime).TriggerApplicationStopping();

        _logger.Received().Log(
            LogLevel.Information,
            Arg.Any<EventId>(),
            Arg.Is<object>(o => o.ToString()!.Contains("automatic")),
            Arg.Any<Exception?>(),
            Arg.Any<Func<object, Exception?, string>>());
    }

    [Fact]
    public async Task StopAsync_ReturnsCompletedTask()
    {
        var (sut, _) = CreateService();
        var task = sut.StopAsync(CancellationToken.None);
        Assert.True(task.IsCompletedSuccessfully);
        await task; // should not throw
    }
}

/// <summary>
/// Test double for IHostApplicationLifetime that allows manually triggering lifecycle events.
/// </summary>
internal sealed class TestHostApplicationLifetime : IHostApplicationLifetime
{
    private readonly CancellationTokenSource _startedCts = new();
    private readonly CancellationTokenSource _stoppingCts = new();
    private readonly CancellationTokenSource _stoppedCts = new();

    public CancellationToken ApplicationStarted => _startedCts.Token;
    public CancellationToken ApplicationStopping => _stoppingCts.Token;
    public CancellationToken ApplicationStopped => _stoppedCts.Token;

    public void StopApplication() { }

    public void TriggerApplicationStarted() => _startedCts.Cancel();
    public void TriggerApplicationStopping() => _stoppingCts.Cancel();
    public void TriggerApplicationStopped() => _stoppedCts.Cancel();
}
