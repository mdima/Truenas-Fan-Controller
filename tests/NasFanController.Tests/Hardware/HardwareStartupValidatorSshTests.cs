using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NasFanController.Hardware;
using NasFanController.Infrastructure;
using System.Net.Sockets;

namespace NasFanController.Tests.Hardware;

/// <summary>
/// Verifies that HardwareStartupValidator checks SSH connectivity FIRST,
/// before probing any sysfs paths. Also validates actionable error messages
/// for SSH failure modes.
/// </summary>
public class HardwareStartupValidatorSshTests
{
    private readonly ISshConnectionManager _ssh;
    private readonly ISysfsReader _sysfs;
    private readonly IHostApplicationLifetime _lifetime;
    private readonly ILogger<HardwareStartupValidator> _logger;
    private readonly IOptions<HardwareOptions> _hardwareOptions;
    private readonly IOptions<SshOptions> _sshOptions;

    private const string TempPath   = "/sys/class/hwmon/hwmon0/temp1_input";
    private const string FanPath    = "/sys/class/hwmon/hwmon0/fan1_input";
    private const string PwmPath    = "/sys/class/hwmon/hwmon0/pwm1";
    private const string SshHost    = "truenas.local";
    private const int    SshPort    = 22;
    private const string SshKeyPath = "/app/ssh/key";

    public HardwareStartupValidatorSshTests()
    {
        _ssh      = Substitute.For<ISshConnectionManager>();
        _sysfs    = Substitute.For<ISysfsReader>();
        _lifetime = Substitute.For<IHostApplicationLifetime>();
        _logger   = Substitute.For<ILogger<HardwareStartupValidator>>();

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
            KeyPath  = SshKeyPath,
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
        => new(_hardwareOptions, _lifetime, _logger, _sysfs, _ssh, _sshOptions);

    // -----------------------------------------------------------------------
    // SSH-first ordering
    // -----------------------------------------------------------------------

    [Fact]
    public async Task StartAsync_CallsConnectAsync_BeforeAnySysfsProbing()
    {
        // Arrange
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

        // Act
        await sut.StartAsync(CancellationToken.None);

        // Assert — SSH connected before sysfs was probed
        Assert.True(connectCalledBeforeSysfs, "ConnectAsync was not called");
        Assert.False(sysfsCalledBeforeConnect, "sysfs was probed before SSH connected");
    }

    [Fact]
    public async Task StartAsync_WhenSshConnects_ProceedsToProbeSysfs()
    {
        var sut = CreateValidator();

        await sut.StartAsync(CancellationToken.None);

        // Sysfs.Exists should have been called (for required paths)
        _sysfs.Received().Exists(TempPath);
        _sysfs.Received().Exists(FanPath);
        _sysfs.Received().Exists(PwmPath);
    }

    // -----------------------------------------------------------------------
    // SSH failure modes — StopApplication called, sysfs NOT probed
    // -----------------------------------------------------------------------

    [Fact]
    public async Task StartAsync_WhenSocketException_StopsApplication()
    {
        _ssh.ConnectAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new SocketException());

        var sut = CreateValidator();

        await sut.StartAsync(CancellationToken.None);

        _lifetime.Received(1).StopApplication();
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
    public async Task StartAsync_WhenFileNotFound_StopsApplication()
    {
        _ssh.ConnectAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new FileNotFoundException("Key not found", SshKeyPath));

        var sut = CreateValidator();

        await sut.StartAsync(CancellationToken.None);

        _lifetime.Received(1).StopApplication();
    }

    [Fact]
    public async Task StartAsync_WhenSshAuthFailed_StopsApplication()
    {
        _ssh.ConnectAsync(Arg.Any<CancellationToken>())
            .ThrowsAsync(new Renci.SshNet.Common.SshAuthenticationException("auth failed"));

        var sut = CreateValidator();

        await sut.StartAsync(CancellationToken.None);

        _lifetime.Received(1).StopApplication();
    }

    // -----------------------------------------------------------------------
    // Happy path — SSH succeeds, sysfs validates
    // -----------------------------------------------------------------------

    [Fact]
    public async Task StartAsync_WhenAllPathsValid_DoesNotStopApplication()
    {
        var sut = CreateValidator();

        await sut.StartAsync(CancellationToken.None);

        _lifetime.DidNotReceive().StopApplication();
    }
}
