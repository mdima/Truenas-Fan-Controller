namespace NasFanController.Hardware;

/// <summary>
/// Abstraction for sysfs file I/O. Enables testable hardware reads and writes
/// by isolating the file system access behind an interface.
/// </summary>
public interface ISysfsReader
{
    /// <summary>
    /// Reads the content of a sysfs file at the given path.
    /// </summary>
    /// <param name="path">Absolute sysfs file path.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>Raw file content as a string (typically a number with a newline).</returns>
    Task<string> ReadAsync(string path, CancellationToken ct = default);

    /// <summary>
    /// Writes a value to a sysfs file at the given path.
    /// </summary>
    /// <param name="path">Absolute sysfs file path.</param>
    /// <param name="value">Value to write (e.g. "128" for PWM, "1" for enable).</param>
    /// <param name="ct">Cancellation token.</param>
    Task WriteAsync(string path, string value, CancellationToken ct = default);

    /// <summary>
    /// Checks whether a sysfs file exists at the given path.
    /// </summary>
    /// <param name="path">Absolute sysfs file path.</param>
    /// <returns>True if the file exists; false otherwise.</returns>
    bool Exists(string path);
}
