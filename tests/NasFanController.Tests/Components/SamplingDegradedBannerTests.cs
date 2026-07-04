using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NasFanController.Data;
using NasFanController.Infrastructure;
using NasFanController.Services;
using Xunit;

namespace NasFanController.Tests.Components;

[Trait("Category", "Unit")]
public class SamplingDegradedBannerTests : BunitContext
{
    private DashboardNotificationService RegisterServices()
    {
        var ssh = Substitute.For<ISshConnectionManager>();
        ssh.IsConnected.Returns(true);
        Services.AddSingleton(ssh);

        Services.AddSingleton(new CircularBuffer<SystemReading>(100));

        var notifications = new DashboardNotificationService();
        Services.AddSingleton(notifications);

        var fanControl = Substitute.For<IFanControlService>();
        fanControl.GetPwmEnableAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(2));
        fanControl.GetCurrentPwmAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(128));
        Services.AddSingleton(fanControl);

        Services.AddSingleton(new StartupStatus());
        return notifications;
    }

    [Fact]
    public async Task NoBanner_WhenSamplingHealthy()
    {
        RegisterServices();
        var cut = Render<NasFanController.Pages.Index>();
        await cut.InvokeAsync(() => Task.CompletedTask);

        Assert.DoesNotContain("sampling-degraded-banner", cut.Markup);
    }

    [Fact]
    public async Task Banner_Appears_WhenSamplingDegraded()
    {
        var notifications = RegisterServices();
        var cut = Render<NasFanController.Pages.Index>();
        await cut.InvokeAsync(() => Task.CompletedTask);

        await cut.InvokeAsync(() => notifications.NotifySamplingHealth(true));

        cut.WaitForState(() => cut.Markup.Contains("sampling-degraded-banner"));
        Assert.Contains("failing repeatedly", cut.Find(".sampling-degraded-banner").TextContent);
    }

    [Fact]
    public async Task Banner_Disappears_WhenSamplingRecovers()
    {
        var notifications = RegisterServices();
        var cut = Render<NasFanController.Pages.Index>();
        await cut.InvokeAsync(() => Task.CompletedTask);

        await cut.InvokeAsync(() => notifications.NotifySamplingHealth(true));
        cut.WaitForState(() => cut.Markup.Contains("sampling-degraded-banner"));

        await cut.InvokeAsync(() => notifications.NotifySamplingHealth(false));
        cut.WaitForState(() => !cut.Markup.Contains("sampling-degraded-banner"));

        Assert.DoesNotContain("sampling-degraded-banner", cut.Markup);
    }
}
