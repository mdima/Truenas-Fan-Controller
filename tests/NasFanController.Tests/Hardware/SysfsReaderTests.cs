using NasFanController.Hardware;
using Xunit;

namespace NasFanController.Tests.Hardware;

/// <summary>
/// Tests for the local-filesystem <see cref="SysfsReader"/> using a temp directory.
/// </summary>
public class SysfsReaderTests : IDisposable
{
    private readonly string _dir;

    public SysfsReaderTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "nasfan-sysfs-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { /* best-effort cleanup */ }
    }

    [Fact]
    public async Task ReadAsync_ReturnsFileContents()
    {
        var path = Path.Combine(_dir, "temp1_input");
        await File.WriteAllTextAsync(path, "45000");
        var sut = new SysfsReader();

        var result = await sut.ReadAsync(path);

        Assert.Equal("45000", result);
    }

    [Fact]
    public async Task WriteAsync_WritesValueToFile()
    {
        var path = Path.Combine(_dir, "pwm1");
        var sut = new SysfsReader();

        await sut.WriteAsync(path, "200");

        Assert.Equal("200", await File.ReadAllTextAsync(path));
    }

    [Fact]
    public void Exists_ReturnsTrue_WhenFilePresent()
    {
        var path = Path.Combine(_dir, "present");
        File.WriteAllText(path, "x");
        var sut = new SysfsReader();

        Assert.True(sut.Exists(path));
    }

    [Fact]
    public void Exists_ReturnsFalse_WhenFileMissing()
    {
        var sut = new SysfsReader();

        Assert.False(sut.Exists(Path.Combine(_dir, "missing")));
    }

    [Fact]
    public async Task ReadAsync_Throws_WhenFileMissing()
    {
        var sut = new SysfsReader();

        await Assert.ThrowsAnyAsync<IOException>(() => sut.ReadAsync(Path.Combine(_dir, "nope")));
    }
}
