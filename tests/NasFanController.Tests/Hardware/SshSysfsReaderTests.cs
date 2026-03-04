using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NasFanController.Hardware;
using NasFanController.Infrastructure;

namespace NasFanController.Tests.Hardware;

public class SshSysfsReaderTests
{
    private static ISshConnectionManager CreateConnected()
    {
        var mock = Substitute.For<ISshConnectionManager>();
        mock.IsConnected.Returns(true);
        return mock;
    }

    private static ISshConnectionManager CreateDisconnected()
    {
        var mock = Substitute.For<ISshConnectionManager>();
        mock.IsConnected.Returns(false);
        return mock;
    }

    // --- ReadAsync ---

    [Fact]
    public async Task ReadAsync_CallsCatCommand_WithPath()
    {
        var ssh = CreateConnected();
        ssh.RunCommandAsync("cat /sys/hwmon/pwm1", Arg.Any<CancellationToken>())
           .Returns("128");
        var reader = new SshSysfsReader(ssh);

        var result = await reader.ReadAsync("/sys/hwmon/pwm1");

        Assert.Equal("128", result);
    }

    [Fact]
    public async Task ReadAsync_ThrowsInvalidOperationException_WhenDisconnected()
    {
        var ssh = CreateDisconnected();
        var reader = new SshSysfsReader(ssh);

        await Assert.ThrowsAsync<InvalidOperationException>(() => reader.ReadAsync("/sys/hwmon/pwm1"));
    }

    [Fact]
    public async Task ReadAsync_ErrorMessage_MentionsSshDisconnected()
    {
        var ssh = CreateDisconnected();
        var reader = new SshSysfsReader(ssh);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => reader.ReadAsync("/path"));

        Assert.Contains("SSH disconnected", ex.Message);
    }

    // --- WriteAsync ---

    [Fact]
    public async Task WriteAsync_CallsPrintfCommand_WithTrimmedValue()
    {
        var ssh = CreateConnected();
        ssh.RunCommandAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns("");
        var reader = new SshSysfsReader(ssh);

        await reader.WriteAsync("/sys/hwmon/pwm1", "128");

        await ssh.Received(1).RunCommandAsync(
            Arg.Is<string>(cmd => cmd.Contains("printf") && cmd.Contains("128") && cmd.Contains("/sys/hwmon/pwm1")),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WriteAsync_TrimsValue_BeforeSendingCommand()
    {
        var ssh = CreateConnected();
        ssh.RunCommandAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns("");
        var reader = new SshSysfsReader(ssh);

        await reader.WriteAsync("/sys/hwmon/pwm1", "  128  ");

        await ssh.Received(1).RunCommandAsync(
            Arg.Is<string>(cmd => cmd.Contains("'128'")),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task WriteAsync_ThrowsInvalidOperationException_WhenDisconnected()
    {
        var ssh = CreateDisconnected();
        var reader = new SshSysfsReader(ssh);

        await Assert.ThrowsAsync<InvalidOperationException>(() => reader.WriteAsync("/sys/hwmon/pwm1", "128"));
    }

    [Fact]
    public async Task WriteAsync_ErrorMessage_MentionsFanControlRejected()
    {
        var ssh = CreateDisconnected();
        var reader = new SshSysfsReader(ssh);

        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => reader.WriteAsync("/path", "1"));

        Assert.Contains("fan control rejected", ex.Message);
    }

    // --- Exists ---

    [Fact]
    public void Exists_ReturnsTrue_WhenCommandReturns1()
    {
        var ssh = CreateConnected();
        ssh.RunCommandAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns("1");
        var reader = new SshSysfsReader(ssh);

        var result = reader.Exists("/sys/hwmon/pwm1");

        Assert.True(result);
    }

    [Fact]
    public void Exists_ReturnsFalse_WhenCommandReturns0()
    {
        var ssh = CreateConnected();
        ssh.RunCommandAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns("0");
        var reader = new SshSysfsReader(ssh);

        var result = reader.Exists("/sys/hwmon/pwm1");

        Assert.False(result);
    }

    [Fact]
    public void Exists_ReturnsFalse_WhenDisconnected()
    {
        var ssh = CreateDisconnected();
        var reader = new SshSysfsReader(ssh);

        var result = reader.Exists("/sys/hwmon/pwm1");

        Assert.False(result);
    }

    [Fact]
    public void Exists_ReturnsFalse_WhenRunCommandAsyncThrows()
    {
        var ssh = CreateConnected();
        ssh.RunCommandAsync(Arg.Any<string>(), Arg.Any<CancellationToken>())
           .Throws(new InvalidOperationException("network error"));
        var reader = new SshSysfsReader(ssh);

        var result = reader.Exists("/sys/hwmon/pwm1");

        Assert.False(result);
    }

    [Fact]
    public void Exists_CallsTestCommand_WithPath()
    {
        var ssh = CreateConnected();
        ssh.RunCommandAsync(Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns("1");
        var reader = new SshSysfsReader(ssh);

        reader.Exists("/sys/hwmon/pwm1");

        ssh.Received(1).RunCommandAsync(
            Arg.Is<string>(cmd => cmd.Contains("test -e") && cmd.Contains("/sys/hwmon/pwm1")),
            Arg.Any<CancellationToken>());
    }
}
