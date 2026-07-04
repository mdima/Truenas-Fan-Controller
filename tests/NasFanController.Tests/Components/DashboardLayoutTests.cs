using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using NasFanController.Hardware;
using NasFanController.Infrastructure;
using NasFanController.Shared;
using Xunit;

namespace NasFanController.Tests.Components;

[Trait("Category", "Unit")]
public class DashboardLayoutTests : BunitContext
{
    private ISshConnectionManager CreateSshManager(bool isConnected)
    {
        var ssh = Substitute.For<ISshConnectionManager>();
        ssh.IsConnected.Returns(isConnected);
        ssh.IsAuthFailed.Returns(false);
        return ssh;
    }

    private void RegisterServices(bool isConnected = true, string host = "truenas.local")
    {
        Services.AddSingleton(CreateSshManager(isConnected));
        Services.AddSingleton<IOptions<SshOptions>>(Options.Create(new SshOptions { Host = host }));
    }

    private IRenderedComponent<MainLayout> RenderLayout(bool isConnected = true, string host = "truenas.local")
    {
        RegisterServices(isConnected, host);
        return Render<MainLayout>(parameters => parameters
            .Add(p => p.Body, (RenderFragment)(builder =>
            {
                builder.AddMarkupContent(0, "<p>test body</p>");
            })));
    }

    [Fact]
    public void MainLayout_RendersHeaderWithAppTitleAndVersion()
    {
        var cut = RenderLayout();

        var title = cut.Find(".app-title");
        Assert.Contains("NAS Fan Controller", title.TextContent);

        // Version renders as smaller secondary text in brackets, e.g. "(v1.2)".
        var version = cut.Find(".app-version");
        Assert.Matches(@"^\(v\d+\.\d+\)$", version.TextContent.Trim());
    }

    [Fact]
    public void MainLayout_RendersConnectionDotWithConnectedClass_WhenIsConnectedTrue()
    {
        var cut = RenderLayout(isConnected: true);

        Assert.Contains("dot-connected", cut.Find(".connection-dot").ClassName);
    }

    [Fact]
    public void MainLayout_RendersConnectionDotWithDisconnectedClass_WhenIsConnectedFalse()
    {
        var cut = RenderLayout(isConnected: false);

        Assert.Contains("dot-disconnected", cut.Find(".connection-dot").ClassName);
    }

    [Fact]
    public void MainLayout_RendersHostnameFromSshOptions()
    {
        var cut = RenderLayout(host: "truenas.local");

        Assert.Contains("truenas.local", cut.Find(".host-info").TextContent);
    }

    [Fact]
    public void MainLayout_RendersConnectionDotWithReconnectingClass_WhenTransientDisconnect()
    {
        RegisterServices(isConnected: true);
        var ssh = Services.GetRequiredService<ISshConnectionManager>();
        var cut = Render<MainLayout>(parameters => parameters
            .Add(p => p.Body, (RenderFragment)(builder =>
            {
                builder.AddMarkupContent(0, "<p>test body</p>");
            })));

        // Simulate transient disconnect
        ssh.IsConnected.Returns(false);
        ssh.IsAuthFailed.Returns(false);
        ssh.ConnectionStateChanged += Raise.Event<EventHandler<bool>>(ssh, false);

        cut.WaitForState(() => cut.Find(".connection-dot").ClassName?.Contains("dot-reconnecting") == true);
        Assert.Contains("dot-reconnecting", cut.Find(".connection-dot").ClassName);
    }

    [Fact]
    public void MainLayout_RevertsToConnectedDot_WhenReconnected()
    {
        RegisterServices(isConnected: true);
        var ssh = Services.GetRequiredService<ISshConnectionManager>();
        var cut = Render<MainLayout>(parameters => parameters
            .Add(p => p.Body, (RenderFragment)(builder =>
            {
                builder.AddMarkupContent(0, "<p>test body</p>");
            })));

        // Disconnect then reconnect
        ssh.IsConnected.Returns(false);
        ssh.IsAuthFailed.Returns(false);
        ssh.ConnectionStateChanged += Raise.Event<EventHandler<bool>>(ssh, false);
        cut.WaitForState(() => cut.Find(".connection-dot").ClassName?.Contains("dot-reconnecting") == true);

        ssh.IsConnected.Returns(true);
        ssh.ConnectionStateChanged += Raise.Event<EventHandler<bool>>(ssh, true);
        cut.WaitForState(() => cut.Find(".connection-dot").ClassName?.Contains("dot-connected") == true);

        Assert.Contains("dot-connected", cut.Find(".connection-dot").ClassName);
        Assert.DoesNotContain("dot-reconnecting", cut.Find(".connection-dot").ClassName);
    }
}
