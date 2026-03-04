using System.ComponentModel.DataAnnotations;

namespace NasFanController.Hardware;

/// <summary>
/// SSH connection configuration. Binds to the "SSH" configuration section
/// (e.g., SSH__Host, SSH__Port, SSH__Username, SSH__KeyPath environment variables).
/// </summary>
public class SshOptions
{
    public const string Section = "SSH";

    /// <summary>Hostname or IP address of the remote TrueNAS machine.</summary>
    [Required]
    public string Host { get; set; } = string.Empty;

    /// <summary>SSH port. Defaults to 22.</summary>
    public int Port { get; set; } = 22;

    /// <summary>SSH username. No default — TrueNAS may use root or a custom user.</summary>
    [Required]
    public string Username { get; set; } = string.Empty;

    /// <summary>Path to the private key file inside the container (e.g., /app/ssh/key).</summary>
    [Required]
    public string KeyPath { get; set; } = string.Empty;
}
