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
public class DashboardLayoutTests : TestContext
{
    private ISshConnectionManager CreateSshManager(bool isConnected)
    {
        var ssh = Substitute.For<ISshConnectionManager>();
        ssh.IsConnected.Returns(isConnected);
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
    public void MainLayout_RendersHeaderWithAppTitle()
    {
        var cut = RenderLayout();

        cut.Find(".app-title").MarkupMatches("<span class=\"app-title\">NAS Fan Controller</span>");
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
}
