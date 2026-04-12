using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NasFanController.Hardware;
using NasFanController.Infrastructure;
using NasFanController.Services;
using System.Net.Sockets;

namespace NasFanController.Tests.Hardware;

public class HardwareStartupValidatorSshTests
{
    private readonly ISshConnectionManager _ssh;
    private readonly ISysfsReader _sysfs;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly ILogger<HardwareStartupValidator> _logger;
    private readonly IOptions<HardwareOptions> _hardwareOptions;
    private readonly IOptions<SshOptions> _sshOptions;
    private readonly StartupStatus _startupStatus;

    private const string TempPath   = "/sys/class/hwmon/hwmon0/temp1_input";
    private const string FanPath    = "/sys/class/hwmon/hwmon0/fan1_input";
    private const string PwmPath    = "/sys/class/hwmon/hwmon0/pwm1";
    private const string SshHost    = "truenas.local";
    private const int    SshPort    = 22;
    private const string SshPassword = "secret";

    public HardwareStartupValidatorSshTests()
    {
        _ssh      = Substitute.For<ISshConnectionManager>();
        _sysfs    = Substitute.For<ISysfsReader>();
        _lifetime = Substitute.For<IHostApplicationLifetime>();
        _logger   = Substitute.For<ILogger<HardwareStartupValidator>>();
        _startupStatus = new StartupStatus();

        _hardwareOptions = Options.Create(new HardwareOptions
        {
            TempInputPath = TempPath,
            FanInputPath  = FanPath,
            PwmPath       = PwmPath,
        });

        _sshOptions = Options.Create(new SshOptions
        {
            Host     = SshHost,
            Port     = SshPort,
            Username = "root",
            Password = SshPassword,
        });

        // Default: SSH connects successfully
        _ssh.ConnectAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        // Default: sysfs paths exist and are readable/writable
        _sysfs.Exists(Arg.Any<string>()).Returns(true);
        _sysfs.ReadAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns("128");
        _sysfs.WriteAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
              .Returns(Task.CompletedTask);
    }

    private HardwareStartupValidator CreateValidator()
        => new(_hardwareOptions, _lifetime, _logger, _sysfs, _ssh, _sshOptions, _startupStatus);

    // -----------------------------------------------------------------------
    // SSH-first ordering
    // -----------------------------------------------------------------------

    [Fact]
    public async Task StartAsync_CallsConnectAsync_BeforeAnySysfsProbing()
    {
        bool connectCalledBeforeSysfs = false;
        bool sysfsCalledBeforeConnect = false;

        _ssh.ConnectAsync(Arg.Any<CancellationToken>())
            .Returns(ci =>
            {
                connectCalledBeforeSysfs = true;
                return Task.CompletedTask;
            });

        _sysfs.Exists(Arg.Any<string>())
              .Returns(ci =>
              {
                  if (!connectCalledBeforeSysfs)
                      sysfsCalledBeforeConnect = true;
                  return true;
              });

        var sut = CreateValidator();
        await sut.StartAsync(CancellationToken.None);

        Assert.True(connectCalledBeforeSysfs, "ConnectAsync was not called");
        Assert.False(sysfsCalledBeforeConnect, "sysfs was probed before SSH connected");
    }

    [Fact]
    public async Task StartAsync_WhenSshConnects_ProceedsToProbeSysfs()
    {
        var sut = CreateValidator();
        await sut.StartAsync(CancellationToken.None);

        _sysfs.Received().Exists(TempPath);
        _sysfs.Received().Exists(FanPath);
        _sysfs.Received().Exists(PwmPath);
    }

    // -----------------------------------------------------------------------
    // SSH failure modes — error reported, sysfs NOT probed
    // -----------------------------------------------------------------------

    [Fact]
    public async Task StartAsync_WhenSocketException_SetsStartupError()
    {
        _ssh.ConnectAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new SocketException());

        var sut = CreateValidator();
        await sut.StartAsync(CancellationToken.None);

        Assert.True(_startupStatus.HasError);
        Assert.Contains("SSH Connection Failed", _startupStatus.ErrorTitle);
    }

    [Fact]
    public async Task StartAsync_WhenSocketException_DoesNotProbeSysfs()
    {
        _ssh.ConnectAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new SocketException());

        var sut = CreateValidator();
        await sut.StartAsync(CancellationToken.None);

        _sysfs.DidNotReceive().Exists(Arg.Any<string>());
    }

    [Fact]
    public async Task StartAsync_WhenSshAuthFailed_SetsStartupError()
    {
        _ssh.ConnectAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new Renci.SshNet.Common.SshAuthenticationException("auth failed"));

        var sut = CreateValidator();
        await sut.StartAsync(CancellationToken.None);

        Assert.True(_startupStatus.HasError);
        Assert.Contains("SSH Authentication Failed", _startupStatus.ErrorTitle);
    }

    // -----------------------------------------------------------------------
    // Happy path — SSH succeeds, sysfs validates
    // -----------------------------------------------------------------------

    [Fact]
    public async Task StartAsync_WhenAllPathsValid_NoStartupError()
    {
        var sut = CreateValidator();
        await sut.StartAsync(CancellationToken.None);

        Assert.False(_startupStatus.HasError);
    }

    // -----------------------------------------------------------------------
    // Retry loop integration — transient failure fires BeginRetryLoopAsync
    // -----------------------------------------------------------------------

    [Fact]
    public async Task StartAsync_WhenSocketException_CallsBeginRetryLoopAsync()
    {
        _ssh.ConnectAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new SocketException());

        var stoppingCts = new CancellationTokenSource();
        _lifetime.ApplicationStopping.Returns(stoppingCts.Token);

        _ssh.BeginRetryLoopAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        var sut = CreateValidator();
        await sut.StartAsync(CancellationToken.None);

        await _ssh.Received(1).BeginRetryLoopAsync(stoppingCts.Token);
    }

    [Fact]
    public async Task StartAsync_WhenSocketException_SubscribesToConnectionStateChanged_AndClearsErrorOnReconnect()
    {
        _ssh.ConnectAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new SocketException());
        _lifetime.ApplicationStopping.Returns(new CancellationTokenSource().Token);
        _ssh.BeginRetryLoopAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);

        var sut = CreateValidator();
        await sut.StartAsync(CancellationToken.None);

        // Status is in error state after startup failure
        Assert.True(_startupStatus.HasError);

        // Simulate reconnect event — the handler should call ClearError
        _ssh.ConnectionStateChanged += Raise.Event<EventHandler<bool>>(this, true);

        Assert.False(_startupStatus.HasError);
    }

    [Fact]
    public async Task StartAsync_WhenSshAuthFailed_DoesNotCallBeginRetryLoopAsync()
    {
        _ssh.ConnectAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new Renci.SshNet.Common.SshAuthenticationException("auth failed"));

        var sut = CreateValidator();
        await sut.StartAsync(CancellationToken.None);

        await _ssh.DidNotReceive().BeginRetryLoopAsync(Arg.Any<CancellationToken>());
    }
}
