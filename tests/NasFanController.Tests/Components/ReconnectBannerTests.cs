using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NasFanController.Data;
using NasFanController.Infrastructure;
using NasFanController.Services;
using Xunit;

namespace NasFanController.Tests.Components;

[Trait("Category", "Unit")]
public class ReconnectBannerTests : BunitContext
{
    private void RegisterServices(bool isConnected = true, bool isAuthFailed = false)
    {
        var ssh = Substitute.For<ISshConnectionManager>();
        ssh.IsConnected.Returns(isConnected);
        ssh.IsAuthFailed.Returns(isAuthFailed);
        Services.AddSingleton(ssh);

        var buffer = new CircularBuffer<SystemReading>(100);
        Services.AddSingleton(buffer);
        Services.AddSingleton<DashboardNotificationService>();

        var fanControl = Substitute.For<IFanControlService>();
        fanControl.GetPwmEnableAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(2));
        fanControl.GetCurrentPwmAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(128));
        Services.AddSingleton(fanControl);
        Services.AddSingleton(new StartupStatus());
    }

    [Fact]
    public async Task NoReconnectBanner_WhenInitiallyConnected()
    {
        RegisterServices(isConnected: true);
        var cut = Render<NasFanController.Pages.Index>();
        await cut.InvokeAsync(() => Task.CompletedTask);

        Assert.DoesNotContain("reconnect-banner", cut.Markup);
    }

    [Fact]
    public async Task ReconnectBanner_Retrying_WhenDisconnectedTransient()
    {
        RegisterServices(isConnected: true);
        var ssh = Services.GetRequiredService<ISshConnectionManager>();
        var cut = Render<NasFanController.Pages.Index>();
        await cut.InvokeAsync(() => Task.CompletedTask);

        // Simulate transient disconnect
        ssh.IsConnected.Returns(false);
        ssh.IsAuthFailed.Returns(false);
        ssh.ConnectionStateChanged += Raise.Event<EventHandler<bool>>(ssh, false);

        cut.WaitForState(() => cut.Markup.Contains("reconnect-banner--retrying"));

        var banner = cut.Find(".reconnect-banner--retrying");
        Assert.Contains("Connection lost", banner.TextContent);
    }

    [Fact]
    public async Task ReconnectBanner_Connected_WhenReconnectedAfterDisconnect()
    {
        RegisterServices(isConnected: true);
        var ssh = Services.GetRequiredService<ISshConnectionManager>();
        var cut = Render<NasFanController.Pages.Index>();
        await cut.InvokeAsync(() => Task.CompletedTask);

        // Disconnect first
        ssh.IsConnected.Returns(false);
        ssh.IsAuthFailed.Returns(false);
        ssh.ConnectionStateChanged += Raise.Event<EventHandler<bool>>(ssh, false);
        cut.WaitForState(() => cut.Markup.Contains("reconnect-banner--retrying"));

        // Reconnect
        ssh.IsConnected.Returns(true);
        ssh.ConnectionStateChanged += Raise.Event<EventHandler<bool>>(ssh, true);
        cut.WaitForState(() => cut.Markup.Contains("reconnect-banner--connected"));

        var banner = cut.Find(".reconnect-banner--connected");
        Assert.Contains("Connected", banner.TextContent);
    }

    [Fact]
    public async Task ReconnectBanner_AuthFailed_WhenAuthError()
    {
        RegisterServices(isConnected: true);
        var ssh = Services.GetRequiredService<ISshConnectionManager>();
        var cut = Render<NasFanController.Pages.Index>();
        await cut.InvokeAsync(() => Task.CompletedTask);

        // Simulate auth failure
        ssh.IsConnected.Returns(false);
        ssh.IsAuthFailed.Returns(true);
        ssh.ConnectionStateChanged += Raise.Event<EventHandler<bool>>(ssh, false);

        cut.WaitForState(() => cut.Markup.Contains("reconnect-banner--auth-failed"));

        var banner = cut.Find(".reconnect-banner--auth-failed");
        Assert.Contains("Authentication failed", banner.TextContent);
    }

    [Fact]
    public async Task Cards_DimmedDuringReconnect()
    {
        RegisterServices(isConnected: true);
        var ssh = Services.GetRequiredService<ISshConnectionManager>();
        var cut = Render<NasFanController.Pages.Index>();
        await cut.InvokeAsync(() => Task.CompletedTask);

        // Simulate transient disconnect
        ssh.IsConnected.Returns(false);
        ssh.IsAuthFailed.Returns(false);
        ssh.ConnectionStateChanged += Raise.Event<EventHandler<bool>>(ssh, false);
        cut.WaitForState(() => cut.Markup.Contains("reconnect-banner--retrying"));

        var cards = cut.FindAll(".stat-card");
        Assert.All(cards, card => Assert.Contains("disconnected-dimmed", card.ClassName));
    }

    [Fact]
    public async Task StartupErrorBanner_CoexistsWithReconnectBanner()
    {
        RegisterServices(isConnected: true);
        var startup = Services.GetRequiredService<StartupStatus>();
        startup.SetError("Test Error", "Test Detail");

        var ssh = Services.GetRequiredService<ISshConnectionManager>();
        var cut = Render<NasFanController.Pages.Index>();
        await cut.InvokeAsync(() => Task.CompletedTask);

        // Verify startup error banner present
        Assert.Contains("error-banner", cut.Markup);

        // Simulate transient disconnect
        ssh.IsConnected.Returns(false);
        ssh.IsAuthFailed.Returns(false);
        ssh.ConnectionStateChanged += Raise.Event<EventHandler<bool>>(ssh, false);
        cut.WaitForState(() => cut.Markup.Contains("reconnect-banner--retrying"));

        // Both banners coexist
        Assert.Contains("error-banner", cut.Markup);
        Assert.Contains("reconnect-banner--retrying", cut.Markup);
    }
}
