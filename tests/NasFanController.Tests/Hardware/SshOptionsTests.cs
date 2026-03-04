using System.ComponentModel.DataAnnotations;
using NasFanController.Hardware;

namespace NasFanController.Tests.Hardware;

public class SshOptionsTests
{
    private static IList<ValidationResult> Validate(SshOptions options)
    {
        var context = new ValidationContext(options);
        var results = new List<ValidationResult>();
        Validator.TryValidateObject(options, context, results, validateAllProperties: true);
        return results;
    }

    [Fact]
    public void Host_IsRequired_EmptyStringFailsValidation()
    {
        var options = new SshOptions { Host = "", Username = "admin", KeyPath = "/app/ssh/key" };

        var results = Validate(options);

        Assert.Contains(results, r => r.MemberNames.Contains(nameof(SshOptions.Host)));
    }

    [Fact]
    public void Username_IsRequired_EmptyStringFailsValidation()
    {
        var options = new SshOptions { Host = "192.168.1.1", Username = "", KeyPath = "/app/ssh/key" };

        var results = Validate(options);

        Assert.Contains(results, r => r.MemberNames.Contains(nameof(SshOptions.Username)));
    }

    [Fact]
    public void KeyPath_IsRequired_EmptyStringFailsValidation()
    {
        var options = new SshOptions { Host = "192.168.1.1", Username = "admin", KeyPath = "" };

        var results = Validate(options);

        Assert.Contains(results, r => r.MemberNames.Contains(nameof(SshOptions.KeyPath)));
    }

    [Fact]
    public void Port_DefaultsTo22_WhenNotSet()
    {
        var options = new SshOptions { Host = "192.168.1.1", Username = "admin", KeyPath = "/app/ssh/key" };

        Assert.Equal(22, options.Port);
    }

    [Fact]
    public void ValidOptions_PassValidation()
    {
        var options = new SshOptions { Host = "192.168.1.1", Username = "admin", KeyPath = "/app/ssh/key" };

        var results = Validate(options);

        Assert.Empty(results);
    }

    [Fact]
    public void Section_IsSSH()
    {
        Assert.Equal("SSH", SshOptions.Section);
    }
}
