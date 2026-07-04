using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Options;
using NasFanController.Data;
using NasFanController.Detection;
using NasFanController.Hardware;
using NasFanController.Infrastructure;
using NasFanController.Services;

// Load .env file if present (development and VS Docker debug).
// In production Docker, the file won't exist — env vars come from the container runtime.
// Search multiple candidate paths: AppContext.BaseDirectory, working directory, /app.
foreach (var candidate in new[]
{
    Path.Combine(AppContext.BaseDirectory, ".env"),
    Path.Combine(Directory.GetCurrentDirectory(), ".env"),
    "/app/.env",
})
{
    if (!File.Exists(candidate)) continue;
    foreach (var line in File.ReadAllLines(candidate))
    {
        var trimmed = line.Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.StartsWith('#'))
            continue;
        var idx = trimmed.IndexOf('=');
        if (idx <= 0)
            continue;
        var key = trimmed[..idx].Trim();
        var value = trimmed[(idx + 1)..].Trim();
        Environment.SetEnvironmentVariable(key, value);
    }
    break; // use the first .env file found
}

// --detect subcommand: run hardware detection on the remote TrueNAS host via SSH and exit
// without starting the web host. This must be checked before WebApplication.CreateBuilder
// so that Kestrel, DI, and HardwareStartupValidator never run.
if (args.Contains("--detect"))
{
    // Read SSH connection vars from environment
    var sshHost     = Environment.GetEnvironmentVariable("SSH__Host");
    var sshPort     = Environment.GetEnvironmentVariable("SSH__Port");
    var sshUsername = Environment.GetEnvironmentVariable("SSH__Username");
    var sshPassword = Environment.GetEnvironmentVariable("SSH__Password");

    var missingVars = new List<string>();
    if (string.IsNullOrWhiteSpace(sshHost))     missingVars.Add("SSH__Host");
    if (string.IsNullOrWhiteSpace(sshUsername)) missingVars.Add("SSH__Username");
    if (string.IsNullOrWhiteSpace(sshPassword)) missingVars.Add("SSH__Password");

    if (missingVars.Count > 0)
    {
        Console.Error.WriteLine($"ERROR: Missing required SSH environment variables: {string.Join(", ", missingVars)}");
        Console.Error.WriteLine("Set these in your .env file or shell environment before running --detect.");
        return;
    }

    var detectOptions = Options.Create(new SshOptions
    {
        Host     = sshHost!,
        Port     = int.TryParse(sshPort, out var p) ? p : 22,
        Username = sshUsername!,
        Password = sshPassword!,
    });

    using var loggerFactory = LoggerFactory.Create(b => b.AddConsole().SetMinimumLevel(LogLevel.Warning));
    var sshLogger = loggerFactory.CreateLogger<SshConnectionManager>();

    using var ssh = new SshConnectionManager(detectOptions, sshLogger);
    try
    {
        await ssh.ConnectAsync();
    }
    catch (Renci.SshNet.Common.SshAuthenticationException)
    {
        Console.Error.WriteLine("ERROR: SSH authentication failed. Verify username and password are correct.");
        return;
    }
    catch (System.Net.Sockets.SocketException)
    {
        Console.Error.WriteLine($"ERROR: SSH connection refused to {sshHost}:{(int.TryParse(sshPort, out var sp) ? sp : 22)}.");
        Console.Error.WriteLine("Verify TrueNAS is reachable and SSH service is enabled.");
        return;
    }

    HwmonDetector.RunDetect(ssh);
    return;
}

var builder = WebApplication.CreateBuilder(args);

// Add services to the container.
builder.Services.AddRazorPages();
builder.Services.AddServerSideBlazor();

// Hardware configuration — binds Hardware__* environment variables via IOptions<HardwareOptions>.
// ValidateDataAnnotations enforces [Required] attributes.
// ValidateOnStart ensures missing required paths cause startup failure before Kestrel accepts requests.
builder.Services.AddOptions<HardwareOptions>()
    .Bind(builder.Configuration.GetSection(HardwareOptions.Section))
    .ValidateDataAnnotations()
    .ValidateOnStart();

// SSH configuration — binds SSH__* environment variables via IOptions<SshOptions>.
builder.Services.AddOptions<SshOptions>()
    .Bind(builder.Configuration.GetSection(SshOptions.Section))
    .ValidateDataAnnotations()
    .ValidateOnStart();

// Startup status — shared state for displaying errors in the UI.
builder.Services.AddSingleton<StartupStatus>();

// SSH connection manager — persistent connection to remote TrueNAS host.
builder.Services.AddSingleton<ISshConnectionManager, SshConnectionManager>();

// Hardware I/O abstraction via SSH — replaces local SysfsReader.
// All sysfs reads/writes go through the SSH connection to the remote host.
builder.Services.AddSingleton<ISysfsReader, SshSysfsReader>();

// Startup validator — checks SSH connectivity first, then probes remote sysfs paths.
// Must be registered after ISysfsReader, ISshConnectionManager, and options.
builder.Services.AddHostedService<HardwareStartupValidator>();

// Phase 2 — Services and Data Layer
// Registration order matters: CircularBuffer first (MonitoringService depends on it),
// then IFanControlService, then lifecycle service, then the monitoring loop last.
builder.Services.AddSingleton<CircularBuffer<SystemReading>>(
    _ => new CircularBuffer<SystemReading>(capacity: 100));
builder.Services.AddSingleton<IFanControlService, FanControlService>();
builder.Services.AddHostedService<SafetyLifecycleService>();    // hooks ApplicationStarted/Stopping

// Phase 3 — Blazor Dashboard
// DashboardNotificationService must be registered before MonitoringService (which depends on it).
builder.Services.AddSingleton<DashboardNotificationService>();

builder.Services.AddHostedService<MonitoringService>();          // polling loop — starts after all IHostedService.StartAsync complete

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseStaticFiles();

app.UseRouting();

app.MapBlazorHub();
app.MapFallbackToPage("/_Host");

app.Run();

// The top-level-statements entry point (composition root / DI wiring + the --detect CLI
// glue) is not unit-testable. Marking the generated Program class ExcludeFromCodeCoverage
// keeps it out of coverage reports for every tool (Visual Studio included), not just the
// coverlet.runsettings filter.
[System.Diagnostics.CodeAnalysis.ExcludeFromCodeCoverage]
public partial class Program { }
