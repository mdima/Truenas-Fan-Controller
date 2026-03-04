using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using NasFanController.Data;
using NasFanController.Detection;
using NasFanController.Hardware;
using NasFanController.Services;

// --detect subcommand: run hardware detection and exit without starting the web host.
// This must be checked before WebApplication.CreateBuilder so that Kestrel, DI, and
// HardwareStartupValidator never run — detection works without any configuration set.
if (args.Contains("--detect"))
{
    HwmonDetector.RunDetect();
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

// Hardware I/O abstraction — registered as singleton since file I/O is stateless.
builder.Services.AddSingleton<ISysfsReader, SysfsReader>();

// Startup validator — probes all configured sysfs paths and stops the app if any required path
// is missing or unreadable. Must be registered after ISysfsReader and HardwareOptions.
builder.Services.AddHostedService<HardwareStartupValidator>();

// Phase 2 — Services and Data Layer
// Registration order matters: CircularBuffer first (MonitoringService depends on it),
// then IFanControlService, then lifecycle service, then the monitoring loop last.
builder.Services.AddSingleton<CircularBuffer<SystemReading>>(
    _ => new CircularBuffer<SystemReading>(capacity: 100));
builder.Services.AddSingleton<IFanControlService, FanControlService>();
builder.Services.AddHostedService<SafetyLifecycleService>();    // hooks ApplicationStarted/Stopping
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
