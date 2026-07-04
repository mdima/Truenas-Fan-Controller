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

    // -----------------------------------------------------------------------
    // v1.2 STARTUP-01/02/03 — manual mode before probe, non-fatal command
    // failures, actionable EBUSY message
    // -----------------------------------------------------------------------

    private const string PwmEnablePath = "/sys/class/hwmon/hwmon0/pwm1_enable";

    private HardwareStartupValidator CreateValidatorWithEnablePath()
    {
        var options = Options.Create(new HardwareOptions
        {
            TempInputPath = TempPath,
            FanInputPath  = FanPath,
            PwmPath       = PwmPath,
            PwmEnablePath = PwmEnablePath,
        });
        return new HardwareStartupValidator(
            options, _lifetime, _logger, _sysfs, _ssh, _sshOptions, _startupStatus);
    }

    [Fact] // STARTUP-01 / D2 — the headline ordering fix
    public async Task StartAsync_SetsManualMode_BeforePwmProbeWrite()
    {
        var writeOrder = new List<string>();
        _sysfs.WriteAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
              .Returns(ci => { writeOrder.Add(ci.ArgAt<string>(0)); return Task.CompletedTask; });

        var sut = CreateValidatorWithEnablePath();
        await sut.StartAsync(CancellationToken.None);

        Assert.False(_startupStatus.HasError);
        int enableIdx = writeOrder.IndexOf(PwmEnablePath);
        int pwmIdx    = writeOrder.IndexOf(PwmPath);
        Assert.True(enableIdx >= 0, "pwm_enable was never written to enable manual mode");
        Assert.True(pwmIdx >= 0, "PWM probe write never happened");
        Assert.True(enableIdx < pwmIdx,
            $"manual-mode write (index {enableIdx}) must precede the PWM probe write (index {pwmIdx})");
    }

    [Fact] // STARTUP-01
    public async Task StartAsync_WhenPwmEnableConfiguredAndExists_WritesManualMode()
    {
        var sut = CreateValidatorWithEnablePath();

        await sut.StartAsync(CancellationToken.None);

        await _sysfs.Received(1).WriteAsync(PwmEnablePath, "1", Arg.Any<CancellationToken>());
        Assert.False(_startupStatus.HasError);
    }

    [Fact] // STARTUP-02 / STARTUP-03 / D1 — EBUSY is non-fatal and actionable
    public async Task StartAsync_WhenPwmWriteRejectedAsBusy_ReportsActionableError_AndDoesNotThrow()
    {
        _sysfs.WriteAsync(PwmPath, Arg.Any<string>(), Arg.Any<CancellationToken>())
              .ThrowsAsync(new InvalidOperationException(
                  "SSH command failed (exit 1): printf '%s' '220' > /sys/class/hwmon/hwmon7/pwm1\n"
                  + "zsh:printf:1: write error: device or resource busy"));
        var sut = CreateValidator();

        // Awaiting to normal completion (no throw) proves the failure is non-fatal —
        // the .NET host is not crashed and Docker will not restart-loop the container.
        await sut.StartAsync(CancellationToken.None);

        Assert.True(_startupStatus.HasError);
        Assert.Contains("automatic mode", _startupStatus.ErrorDetail);
        Assert.Contains("Hardware__PwmEnablePath", _startupStatus.ErrorDetail);
    }

    [Fact] // STARTUP-02 — non-busy command failure on PWM write is still non-fatal, generic message
    public async Task StartAsync_WhenPwmWriteThrowsNonBusyInvalidOperation_ReportsGenericError()
    {
        _sysfs.WriteAsync(PwmPath, Arg.Any<string>(), Arg.Any<CancellationToken>())
              .ThrowsAsync(new InvalidOperationException("SSH command failed (exit 1): some other write error"));
        var sut = CreateValidator();

        await sut.StartAsync(CancellationToken.None);

        Assert.True(_startupStatus.HasError);
        Assert.Contains("PWM write failed for", _startupStatus.ErrorDetail);
        Assert.DoesNotContain("automatic mode", _startupStatus.ErrorDetail);
    }

    [Fact] // STARTUP-02 — SSH command failure on a read path is non-fatal
    public async Task StartAsync_WhenTempReadThrowsInvalidOperation_ReportsError_NonFatal()
    {
        _sysfs.ReadAsync(TempPath, Arg.Any<CancellationToken>())
              .ThrowsAsync(new InvalidOperationException("SSH command failed (exit 1): cat /sys/.../temp1_input"));
        var sut = CreateValidator();

        await sut.StartAsync(CancellationToken.None);

        Assert.True(_startupStatus.HasError);
        Assert.Contains("Command failed reading", _startupStatus.ErrorDetail);
    }

    [Fact] // STARTUP-02 — PWM read command failure is non-fatal
    public async Task StartAsync_WhenPwmReadThrowsInvalidOperation_ReportsError_NonFatal()
    {
        _sysfs.ReadAsync(PwmPath, Arg.Any<CancellationToken>())
              .ThrowsAsync(new InvalidOperationException("SSH command failed (exit 1): cat /sys/.../pwm1"));
        var sut = CreateValidator();

        await sut.StartAsync(CancellationToken.None);

        Assert.True(_startupStatus.HasError);
        Assert.Contains("PWM read failed for", _startupStatus.ErrorDetail);
    }

    [Fact] // STARTUP-01 — a failed manual-mode write is reported, not thrown
    public async Task StartAsync_WhenManualModeWriteFails_ReportsError_NonFatal()
    {
        _sysfs.WriteAsync(PwmEnablePath, "1", Arg.Any<CancellationToken>())
              .ThrowsAsync(new InvalidOperationException("SSH command failed (exit 1): permission denied"));
        var sut = CreateValidatorWithEnablePath();

        await sut.StartAsync(CancellationToken.None);

        Assert.True(_startupStatus.HasError);
        Assert.Contains("Could not switch fan to manual mode", _startupStatus.ErrorDetail);
    }

    // -----------------------------------------------------------------------
    // v1.2 RES-07 — reconnect re-asserts manual mode and re-validates hardware
    // -----------------------------------------------------------------------

    [Fact]
    public async Task OnReconnect_ReAssertsManualMode_AndClearsError()
    {
        var sut = CreateValidatorWithEnablePath();
        await sut.StartAsync(CancellationToken.None);
        await _sysfs.Received(1).WriteAsync(PwmEnablePath, "1", Arg.Any<CancellationToken>());

        // Simulate an SSH reconnect after a QNAP power cycle
        _ssh.ConnectionStateChanged += Raise.Event<EventHandler<bool>>(_ssh, true);

        // Manual mode is re-asserted (now twice) and hardware re-validated cleanly
        await _sysfs.Received(2).WriteAsync(PwmEnablePath, "1", Arg.Any<CancellationToken>());
        Assert.False(_startupStatus.HasError);
    }

    [Fact]
    public async Task OnReconnect_WhenHwmonPathNowMissing_ReportsError_NonFatal()
    {
        var sut = CreateValidator();
        await sut.StartAsync(CancellationToken.None);
        Assert.False(_startupStatus.HasError);

        // After the power cycle the PWM path no longer exists (hwmon renumbered)
        _sysfs.Exists(PwmPath).Returns(false);
        _ssh.ConnectionStateChanged += Raise.Event<EventHandler<bool>>(_ssh, true);

        Assert.True(_startupStatus.HasError);
        Assert.Contains("does not exist", _startupStatus.ErrorDetail);
    }

    [Fact]
    public async Task OnReconnect_DisconnectEvent_DoesNotReprobe()
    {
        var sut = CreateValidator();
        await sut.StartAsync(CancellationToken.None);
        _sysfs.ClearReceivedCalls();

        // A disconnect (false) is handled by the retry loop/banner — the validator must
        // not re-probe on it.
        _ssh.ConnectionStateChanged += Raise.Event<EventHandler<bool>>(_ssh, false);

        _sysfs.DidNotReceive().Exists(Arg.Any<string>());
    }
}
