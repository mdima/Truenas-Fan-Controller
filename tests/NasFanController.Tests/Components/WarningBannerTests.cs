using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NasFanController.Data;
using NasFanController.Infrastructure;
using NasFanController.Services;
using Xunit;

namespace NasFanController.Tests.Components;

[Trait("Category", "Unit")]
public class WarningBannerTests : BunitContext
{
    private void RegisterServices(int pwmEnable = 1, int currentPwm = 35, bool isConnected = true)
    {
        var ssh = Substitute.For<ISshConnectionManager>();
        ssh.IsConnected.Returns(isConnected);
        Services.AddSingleton(ssh);

        var buffer = new CircularBuffer<SystemReading>(100);
        Services.AddSingleton(buffer);

        Services.AddSingleton<DashboardNotificationService>();

        var fanControl = Substitute.For<IFanControlService>();
        fanControl.GetPwmEnableAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(pwmEnable));
        fanControl.GetCurrentPwmAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(currentPwm));
        fanControl.SetPwmAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(currentPwm));
        Services.AddSingleton(fanControl);
        Services.AddSingleton(new StartupStatus());
    }

    [Fact]
    public async Task WarningBanner_IsRendered_WhenSliderValueBelow40()
    {
        RegisterServices(pwmEnable: 1, currentPwm: 35);

        var cut = Render<NasFanController.Pages.Index>();
        // Wait for async OnInitializedAsync to complete
        await cut.InvokeAsync(() => Task.CompletedTask);
        cut.WaitForState(() => cut.Markup.Contains("low-speed-warning") || cut.Markup.Contains("fan-slider"));

        Assert.Contains("low-speed-warning", cut.Markup);
    }

    [Fact]
    public async Task WarningBanner_IsNotRendered_WhenSliderValueAtOrAbove40()
    {
        RegisterServices(pwmEnable: 1, currentPwm: 128);

        var cut = Render<NasFanController.Pages.Index>();
        await cut.InvokeAsync(() => Task.CompletedTask);
        cut.WaitForState(() => cut.Markup.Contains("fan-slider") || cut.Markup.Contains("Restore Auto"));

        Assert.DoesNotContain("low-speed-warning", cut.Markup);
    }

    [Fact]
    public async Task WarningBanner_ContainsOverheatingRiskText_WhenSliderValueBelow40()
    {
        RegisterServices(pwmEnable: 1, currentPwm: 35);

        var cut = Render<NasFanController.Pages.Index>();
        await cut.InvokeAsync(() => Task.CompletedTask);
        cut.WaitForState(() => cut.Markup.Contains("low-speed-warning") || cut.Markup.Contains("fan-slider"));

        var warning = cut.Find(".low-speed-warning");
        Assert.Contains("overheating", warning.TextContent, StringComparison.OrdinalIgnoreCase);
    }
}
