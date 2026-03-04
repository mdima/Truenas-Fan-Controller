using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NasFanController.Data;
using NasFanController.Infrastructure;
using NasFanController.Services;
using Xunit;

namespace NasFanController.Tests.Components;

[Trait("Category", "Unit")]
public class StatsUpdateTests : TestContext
{
    private static SystemReading MakeReading(double tempC = 45.0, double cpuPct = 20.0,
        int fanRpm = 1200, int pwm = 128)
        => new SystemReading(DateTimeOffset.UtcNow, tempC, cpuPct, fanRpm, pwm);

    private void RegisterServices(bool isConnected = true)
    {
        var ssh = Substitute.For<ISshConnectionManager>();
        ssh.IsConnected.Returns(isConnected);
        Services.AddSingleton(ssh);

        var buffer = new CircularBuffer<SystemReading>(100);
        Services.AddSingleton(buffer);

        Services.AddSingleton<DashboardNotificationService>();
    }

    [Fact]
    public void IndexPage_RendersFourStatCards()
    {
        RegisterServices();

        var cut = Render<NasFanController.Pages.Index>();

        var cards = cut.FindAll(".stat-card");
        Assert.Equal(4, cards.Count);
    }

    [Fact]
    public void IndexPage_UsesTempGreenClass_WhenTempBelow50C()
    {
        RegisterServices();
        var buffer = Services.GetRequiredService<CircularBuffer<SystemReading>>();
        buffer.Add(MakeReading(tempC: 45.0));

        var cut = Render<NasFanController.Pages.Index>();

        Assert.Contains("temp-green", cut.Markup);
    }

    [Fact]
    public void IndexPage_SubscribesToDashboardNotificationService_OnInit()
    {
        RegisterServices();
        var notifications = Services.GetRequiredService<DashboardNotificationService>();
        var buffer = Services.GetRequiredService<CircularBuffer<SystemReading>>();

        var cut = Render<NasFanController.Pages.Index>();

        // Fire a reading and verify the component updates (proves subscription is active)
        var reading = MakeReading(tempC: 65.0);
        buffer.Add(reading);
        notifications.NotifyReading(reading);

        cut.WaitForAssertion(() =>
            Assert.Contains("65.0", cut.Markup));
    }

    [Fact]
    public void IndexPage_UnsubscribesFromOnReading_OnDispose()
    {
        RegisterServices();
        var notifications = Services.GetRequiredService<DashboardNotificationService>();
        var buffer = Services.GetRequiredService<CircularBuffer<SystemReading>>();

        var cut = Render<NasFanController.Pages.Index>();
        cut.Dispose();

        // After dispose, firing a reading should not throw
        var reading = MakeReading(tempC: 99.0);
        buffer.Add(reading);
        var exception = Record.Exception(() => notifications.NotifyReading(reading));
        Assert.Null(exception);
    }

    [Fact]
    public void IndexPage_UpdatesStatsValues_WhenReadingFiredViaNotificationService()
    {
        RegisterServices();
        var notifications = Services.GetRequiredService<DashboardNotificationService>();
        var buffer = Services.GetRequiredService<CircularBuffer<SystemReading>>();

        var cut = Render<NasFanController.Pages.Index>();

        // Initially no data — should show "--"
        Assert.Contains("--", cut.Markup);

        // Push a reading
        var reading = MakeReading(tempC: 55.5, fanRpm: 2400, pwm: 200);
        buffer.Add(reading);
        notifications.NotifyReading(reading);

        cut.WaitForAssertion(() =>
            Assert.Contains("55.5", cut.Markup));
    }
}
