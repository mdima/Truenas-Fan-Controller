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
    // ProbeReadablePath exception paths — UnauthorizedAccessException & IOException
    // -----------------------------------------------------------------------

    [Fact]
    public async Task StartAsync_WhenTempReadThrowsUnauthorizedAccess_SetsStartupError()
    {
        _sysfs.ReadAsync(TempPath, Arg.Any<CancellationToken>())
              .ThrowsAsync(new UnauthorizedAccessException("permission denied"));
        var sut = CreateValidator();

        await sut.StartAsync(CancellationToken.None);

        Assert.True(_startupStatus.HasError);
        Assert.Contains("Read access denied", _startupStatus.ErrorDetail);
    }

    [Fact]
    public async Task StartAsync_WhenTempReadThrowsIOException_SetsStartupError()
    {
        _sysfs.ReadAsync(TempPath, Arg.Any<CancellationToken>())
              .ThrowsAsync(new IOException("device not responding"));
        var sut = CreateValidator();

        await sut.StartAsync(CancellationToken.None);

        Assert.True(_startupStatus.HasError);
        Assert.Contains("IO error reading", _startupStatus.ErrorDetail);
    }

    [Fact]
    public async Task StartAsync_WhenFanReadThrowsIOException_SetsStartupError()
    {
        _sysfs.ReadAsync(FanPath, Arg.Any<CancellationToken>())
              .ThrowsAsync(new IOException("device error"));
        var sut = CreateValidator();

        await sut.StartAsync(CancellationToken.None);

        Assert.True(_startupStatus.HasError);
        Assert.Contains("IO error reading", _startupStatus.ErrorDetail);
    }

    // -----------------------------------------------------------------------
    // ProbePwmPath exception paths
    // -----------------------------------------------------------------------

    [Fact]
    public async Task StartAsync_WhenPwmPathDoesNotExist_SetsStartupError()
    {
        _sysfs.Exists(PwmPath).Returns(false);
        var sut = CreateValidator();

        await sut.StartAsync(CancellationToken.None);

        Assert.True(_startupStatus.HasError);
        Assert.Contains("does not exist", _startupStatus.ErrorDetail);
    }

    [Fact]
    public async Task StartAsync_WhenPwmReadThrowsUnauthorizedAccess_SetsStartupError()
    {
        _sysfs.ReadAsync(PwmPath, Arg.Any<CancellationToken>())
              .ThrowsAsync(new UnauthorizedAccessException("no read perm"));
        var sut = CreateValidator();

        await sut.StartAsync(CancellationToken.None);

        Assert.True(_startupStatus.HasError);
        Assert.Contains("PWM read failed", _startupStatus.ErrorDetail);
    }

    [Fact]
    public async Task StartAsync_WhenPwmReadThrowsIOException_SetsStartupError()
    {
        _sysfs.ReadAsync(PwmPath, Arg.Any<CancellationToken>())
              .ThrowsAsync(new IOException("IO error"));
        var sut = CreateValidator();

        await sut.StartAsync(CancellationToken.None);

        Assert.True(_startupStatus.HasError);
        Assert.Contains("IO error reading PWM path", _startupStatus.ErrorDetail);
    }

    [Fact]
    public async Task StartAsync_WhenPwmWriteThrowsUnauthorizedAccess_SetsStartupError()
    {
        _sysfs.WriteAsync(PwmPath, Arg.Any<string>(), Arg.Any<CancellationToken>())
              .ThrowsAsync(new UnauthorizedAccessException("read-only"));
        var sut = CreateValidator();

        await sut.StartAsync(CancellationToken.None);

        Assert.True(_startupStatus.HasError);
        Assert.Contains("PWM write failed", _startupStatus.ErrorDetail);
    }

    [Fact]
    public async Task StartAsync_WhenPwmWriteThrowsIOException_SetsStartupError()
    {
        _sysfs.WriteAsync(PwmPath, Arg.Any<string>(), Arg.Any<CancellationToken>())
              .ThrowsAsync(new IOException("write failed"));
        var sut = CreateValidator();

        await sut.StartAsync(CancellationToken.None);

        Assert.True(_startupStatus.HasError);
        Assert.Contains("IO error writing PWM path", _startupStatus.ErrorDetail);
    }

    // -----------------------------------------------------------------------
    // PwmEnablePath optional warning (configured but missing)
    // -----------------------------------------------------------------------

    [Fact]
    public async Task StartAsync_WhenPwmEnablePathConfiguredButMissing_LogsWarning_NoError()
    {
        const string PwmEnablePath = "/sys/class/hwmon/hwmon0/pwm1_enable";
        var hardwareOptionsWithEnable = Options.Create(new HardwareOptions
        {
            TempInputPath  = TempPath,
            FanInputPath   = FanPath,
            PwmPath        = PwmPath,
            PwmEnablePath  = PwmEnablePath,
        });

        // All mandatory paths exist and are readable/writable; PwmEnablePath is missing
        _sysfs.Exists(PwmEnablePath).Returns(false);

        var sut = new HardwareStartupValidator(
            hardwareOptionsWithEnable, _lifetime, _logger, _sysfs, _ssh, _sshOptions, _startupStatus);

        await sut.StartAsync(CancellationToken.None);

        Assert.False(_startupStatus.HasError);
        _logger.Received().Log(
            LogLevel.Warning,
            Arg.Any<EventId>(),
            Arg.Any<object>(),
            Arg.Any<Exception?>(),
            Arg.Any<Func<object, Exception?, string>>());
    }

    // -----------------------------------------------------------------------
    // Generic SSH exception catch (catch (Exception ex) branch)
    // -----------------------------------------------------------------------

    [Fact]
    public async Task StartAsync_WhenGenericSshException_SetsConnectionError()
    {
        _ssh.ConnectAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new TimeoutException("SSH connection timed out"));
        var sut = CreateValidator();

        await sut.StartAsync(CancellationToken.None);

        Assert.True(_startupStatus.HasError);
        Assert.Contains("SSH Connection Error", _startupStatus.ErrorTitle);
    }

    [Fact]
    public async Task StartAsync_WhenGenericExceptionWithInnerException_IncludesInnerInMessage()
    {
        var inner = new IOException("network unreachable");
        var outer = new Exception("connection failed", inner);
        _ssh.ConnectAsync(Arg.Any<CancellationToken>()).ThrowsAsync(outer);
        var sut = CreateValidator();

        await sut.StartAsync(CancellationToken.None);

        Assert.True(_startupStatus.HasError);
        Assert.Contains("IOException", _startupStatus.ErrorDetail);
        Assert.Contains("network unreachable", _startupStatus.ErrorDetail);
    }

    [Fact]
    public async Task StartAsync_MultipleProbeFailures_AllErrorsCollected()
    {
        // Configure multiple probe failures
        _sysfs.ReadAsync(TempPath, Arg.Any<CancellationToken>())
              .ThrowsAsync(new UnauthorizedAccessException("permission denied"));
        _sysfs.ReadAsync(FanPath, Arg.Any<CancellationToken>())
              .ThrowsAsync(new IOException("device error"));
        _sysfs.Exists(PwmPath).Returns(false);
        var sut = CreateValidator();

        await sut.StartAsync(CancellationToken.None);

        Assert.True(_startupStatus.HasError);
        Assert.Contains("Read access denied", _startupStatus.ErrorDetail);
        Assert.Contains("IO error", _startupStatus.ErrorDetail);
        Assert.Contains("does not exist", _startupStatus.ErrorDetail);
    }
}
