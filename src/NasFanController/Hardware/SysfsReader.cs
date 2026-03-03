namespace NasFanController.Hardware;

/// <summary>
/// Production implementation of <see cref="ISysfsReader"/> that delegates to
/// System.IO file operations for direct sysfs access.
/// </summary>
public class SysfsReader : ISysfsReader
{
    /// <inheritdoc />
    public Task<string> ReadAsync(string path, CancellationToken ct = default)
        => File.ReadAllTextAsync(path, ct);

    /// <inheritdoc />
    public Task WriteAsync(string path, string value, CancellationToken ct = default)
        => File.WriteAllTextAsync(path, value, ct);

    /// <inheritdoc />
    public bool Exists(string path)
        => File.Exists(path);
}
