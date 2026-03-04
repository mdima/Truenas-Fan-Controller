using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.Options;
using NasFanController.Data;
using NasFanController.Detection;
using NasFanController.Hardware;
using NasFanController.Infrastructure;
using NasFanController.Services;

// --detect subcommand: run hardware detection on the remote TrueNAS host via SSH and exit
// without starting the web host. This must be checked before WebApplication.CreateBuilder
// so that Kestrel, DI, and HardwareStartupValidator never run.
if (args.Contains("--detect"))
{
    // Read SSH connection vars from environment
    var sshHost     = Environment.GetEnvironmentVariable("SSH__Host");
    var sshPort     = Environment.GetEnvironmentVariable("SSH__Port");
    var sshUsername = Environment.GetEnvironmentVariable("SSH__Username");
    var sshKeyPath  = Environment.GetEnvironmentVariable("SSH__KeyPath");

    var missingVars = new List<string>();
    if (string.IsNullOrWhiteSpace(sshHost))     missingVars.Add("SSH__Host");
    if (string.IsNullOrWhiteSpace(sshUsername)) missingVars.Add("SSH__Username");
    if (string.IsNullOrWhiteSpace(sshKeyPath))  missingVars.Add("SSH__KeyPath");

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
        KeyPath  = sshKeyPath!,
    });

    using var loggerFactory = LoggerFactory.Create(b => b.AddConsole().SetMinimumLevel(LogLevel.Warning));
    var sshLogger = loggerFactory.CreateLogger<SshConnectionManager>();

    using var ssh = new SshConnectionManager(detectOptions, sshLogger);
    try
    {
        await ssh.ConnectAsync();
    }
    catch (FileNotFoundException)
    {
        Console.Error.WriteLine($"ERROR: SSH key file not found at '{sshKeyPath}'.");
        Console.Error.WriteLine("Generate a key: ssh-keygen -t ed25519 -f ~/.ssh/truenas_key");
        Console.Error.WriteLine("Copy to TrueNAS: ssh-copy-id -i ~/.ssh/truenas_key.pub user@host");
        Console.Error.WriteLine("Mount in Docker: - ~/.ssh/truenas_key:/app/ssh/key:ro");
        return;
    }
    catch (Renci.SshNet.Common.SshAuthenticationException)
    {
        Console.Error.WriteLine("ERROR: SSH authentication failed. Verify username and key are correct.");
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
    app.UseExceptionHandler("/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();

app.UseStaticFiles();

app.UseRouting();

app.MapBlazorHub();
app.MapFallbackToPage("/_Host");

app.Run();
