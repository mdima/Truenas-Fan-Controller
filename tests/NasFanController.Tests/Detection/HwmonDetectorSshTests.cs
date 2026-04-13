using NSubstitute;
using NSubstitute.ExceptionExtensions;
using NasFanController.Detection;
using NasFanController.Infrastructure;

namespace NasFanController.Tests.Detection;

/// <summary>
/// Verifies that HwmonDetector.RunDetect uses SSH commands for remote file/directory
/// operations rather than local File/Directory APIs.
/// </summary>
public class HwmonDetectorSshTests
{
    private readonly ISshConnectionManager _ssh;

    public HwmonDetectorSshTests()
    {
        _ssh = Substitute.For<ISshConnectionManager>();
        _ssh.IsConnected.Returns(true);
    }

    [Fact]
    public void RunDetect_CallsRunCommandAsync_ToCheckHwmonBasePath()
    {
        // Arrange — hwmon base path does not exist (test -d returns 0)
        _ssh.RunCommandAsync("test -d /sys/class/hwmon && echo 1 || echo 0", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult("0"));

        // Act
        HwmonDetector.RunDetect(_ssh);

        // Assert — SSH command was issued to check directory existence
        _ssh.Received().RunCommandAsync(
            "test -d /sys/class/hwmon && echo 1 || echo 0",
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public void RunDetect_WhenHwmonDirMissing_ReturnsEarly_WithoutEnumeratingDirs()
    {
        // Arrange — base path missing
        _ssh.RunCommandAsync("test -d /sys/class/hwmon && echo 1 || echo 0", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult("0"));

        // Act
        HwmonDetector.RunDetect(_ssh);

        // Assert — ls command for hwmon* enumeration was NOT called
        _ssh.DidNotReceive().RunCommandAsync(
            Arg.Is<string>(s => s.StartsWith("ls -d /sys/class/hwmon/hwmon*")),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public void RunDetect_EnumeratesChipsViaSsh_WhenHwmonDirExists()
    {
        // Arrange — base path exists, no chips
        _ssh.RunCommandAsync("test -d /sys/class/hwmon && echo 1 || echo 0", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult("1"));
        _ssh.RunCommandAsync("ls -d /sys/class/hwmon/hwmon* 2>/dev/null", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(""));

        // Act
        HwmonDetector.RunDetect(_ssh);

        // Assert — chip enumeration was attempted via SSH
        _ssh.Received().RunCommandAsync(
            "ls -d /sys/class/hwmon/hwmon* 2>/dev/null",
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public void RunDetect_OutputIncludesSshVars_InEnvBlock()
    {
        // Arrange — full detection with one chip
        SetupSingleChipScenario();

        var output = new System.Text.StringBuilder();
        var writer = new System.IO.StringWriter(output);
        Console.SetOut(writer);

        try
        {
            // Act
            HwmonDetector.RunDetect(_ssh);
            writer.Flush();
        }
        finally
        {
            Console.SetOut(new System.IO.StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true });
        }

        // Assert — SSH vars appear in output
        var text = output.ToString();
        Assert.Contains("SSH__Host=", text);
        Assert.Contains("SSH__Port=", text);
        Assert.Contains("SSH__Username=", text);
        Assert.Contains("SSH__Password=", text);
    }

    // -----------------------------------------------------------------------
    // TestWriteAccess error paths
    // -----------------------------------------------------------------------

    [Fact]
    public void RunDetect_WriteTestPermissionDenied_PrintsFailed()
    {
        // Arrange — full chip scenario, but printf (write test) throws with "Permission denied"
        SetupSingleChipScenario();
        _ssh.RunCommandAsync(Arg.Is<string>(s => s.StartsWith("printf")), Arg.Any<CancellationToken>())
            .ThrowsAsync(new InvalidOperationException("SSH command failed (exit 1): ...\nPermission denied"));

        var output = new System.Text.StringBuilder();
        var writer = new System.IO.StringWriter(output);
        Console.SetOut(writer);

        try
        {
            HwmonDetector.RunDetect(_ssh);
            writer.Flush();
        }
        finally
        {
            Console.SetOut(new System.IO.StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true });
        }

        Assert.Contains("FAILED", output.ToString());
    }

    [Fact]
    public void RunDetect_WriteTestGenericError_PrintsFailed()
    {
        // Arrange — full chip scenario, but printf throws a generic exception
        SetupSingleChipScenario();
        _ssh.RunCommandAsync(Arg.Is<string>(s => s.StartsWith("printf")), Arg.Any<CancellationToken>())
            .ThrowsAsync(new Exception("unexpected error"));

        var output = new System.Text.StringBuilder();
        var writer = new System.IO.StringWriter(output);
        Console.SetOut(writer);

        try
        {
            HwmonDetector.RunDetect(_ssh);
            writer.Flush();
        }
        finally
        {
            Console.SetOut(new System.IO.StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true });
        }

        Assert.Contains("FAILED", output.ToString());
    }

    [Fact]
    public void RunDetect_NoChipsWithPwmAndFan_PrintsWarning()
    {
        // Arrange — chip exists but has only temperature sensors (no PWM, no fan)
        var hwmonDir = "/sys/class/hwmon/hwmon0";

        _ssh.RunCommandAsync("test -d /sys/class/hwmon && echo 1 || echo 0", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult("1"));
        _ssh.RunCommandAsync("ls -d /sys/class/hwmon/hwmon* 2>/dev/null", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(hwmonDir));
        _ssh.RunCommandAsync($"test -f {hwmonDir}/name && echo 1 || echo 0", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult("1"));
        _ssh.RunCommandAsync($"cat {hwmonDir}/name", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult("coretemp"));
        // Only temperature — no fan, no PWM
        _ssh.RunCommandAsync($"ls {hwmonDir}/temp*_input 2>/dev/null", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult($"{hwmonDir}/temp1_input"));
        _ssh.RunCommandAsync($"ls {hwmonDir}/fan*_input 2>/dev/null", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(""));
        _ssh.RunCommandAsync($"ls {hwmonDir}/pwm? 2>/dev/null", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(""));
        _ssh.RunCommandAsync($"ls {hwmonDir}/pwm*_enable 2>/dev/null", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(""));

        var output = new System.Text.StringBuilder();
        var writer = new System.IO.StringWriter(output);
        Console.SetOut(writer);

        try
        {
            HwmonDetector.RunDetect(_ssh);
            writer.Flush();
        }
        finally
        {
            Console.SetOut(new System.IO.StreamWriter(Console.OpenStandardOutput()) { AutoFlush = true });
        }

        var text = output.ToString();
        Assert.Contains("WARNING", text);
        Assert.Contains("Manual configuration required", text);
    }

    // Helper to set up a realistic scenario with one chip containing all capabilities
    private void SetupSingleChipScenario()
    {
        var hwmonDir = "/sys/class/hwmon/hwmon0";

        // Base dir exists
        _ssh.RunCommandAsync("test -d /sys/class/hwmon && echo 1 || echo 0", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult("1"));

        // Chip enumeration
        _ssh.RunCommandAsync("ls -d /sys/class/hwmon/hwmon* 2>/dev/null", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(hwmonDir));

        // Chip name
        _ssh.RunCommandAsync($"test -f {hwmonDir}/name && echo 1 || echo 0", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult("1"));
        _ssh.RunCommandAsync($"cat {hwmonDir}/name", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult("it87"));

        // temp*_input enumeration
        _ssh.RunCommandAsync($"ls {hwmonDir}/temp*_input 2>/dev/null", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult($"{hwmonDir}/temp1_input"));

        // fan*_input enumeration
        _ssh.RunCommandAsync($"ls {hwmonDir}/fan*_input 2>/dev/null", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult($"{hwmonDir}/fan1_input"));

        // pwm? enumeration (for pwmPaths, using ls with glob)
        _ssh.RunCommandAsync($"ls {hwmonDir}/pwm? 2>/dev/null", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult($"{hwmonDir}/pwm1"));

        // pwm*_enable enumeration
        _ssh.RunCommandAsync($"ls {hwmonDir}/pwm*_enable 2>/dev/null", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult($"{hwmonDir}/pwm1_enable"));

        // Write test (read current pwm value)
        _ssh.RunCommandAsync($"cat {hwmonDir}/pwm1", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult("128"));
        _ssh.RunCommandAsync(Arg.Is<string>(s => s.StartsWith("printf")), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(""));

        // Fallback thermal check
        _ssh.RunCommandAsync($"test -f /sys/class/thermal/thermal_zone0/temp && echo 1 || echo 0", Arg.Any<CancellationToken>())
            .Returns(Task.FromResult("1"));
    }
}
