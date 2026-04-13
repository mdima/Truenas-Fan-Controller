using Bunit;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NasFanController.Data;
using NasFanController.Infrastructure;
using NasFanController.Services;
using Xunit;

namespace NasFanController.Tests.Components;

[Trait("Category", "Unit")]
public class FanModeTests : BunitContext
{
    private IFanControlService _fanControl = default!;

    private void RegisterServices(int pwmEnable = 1, int currentPwm = 128, bool isConnected = true)
    {
        var ssh = Substitute.For<ISshConnectionManager>();
        ssh.IsConnected.Returns(isConnected);
        Services.AddSingleton(ssh);

        var buffer = new CircularBuffer<SystemReading>(100);
        Services.AddSingleton(buffer);

        Services.AddSingleton<DashboardNotificationService>();

        _fanControl = Substitute.For<IFanControlService>();
        _fanControl.GetPwmEnableAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(pwmEnable));
        _fanControl.GetCurrentPwmAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(currentPwm));
        _fanControl.SetPwmAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(currentPwm));
        _fanControl.RestoreAutoAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        _fanControl.SetManualAsync(Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        Services.AddSingleton(_fanControl);
        Services.AddSingleton(new StartupStatus());
    }

    [Fact]
    public async Task AutoMode_ShowsSwitchToManualButton_AndNoSlider()
    {
        // pwm1_enable=2 means auto mode
        RegisterServices(pwmEnable: 2, currentPwm: 128);

        var cut = Render<NasFanController.Pages.Index>();
        await cut.InvokeAsync(() => Task.CompletedTask);
        cut.WaitForState(() => cut.Markup.Contains("Switch to Manual") || cut.Markup.Contains("fan-slider"));

        Assert.Contains("Switch to Manual", cut.Markup);
        Assert.DoesNotContain("fan-slider", cut.Markup);
    }

    [Fact]
    public async Task ManualMode_ShowsSliderAndRestoreAutoButton()
    {
        // pwm1_enable=1 means manual mode
        RegisterServices(pwmEnable: 1, currentPwm: 128);

        var cut = Render<NasFanController.Pages.Index>();
        await cut.InvokeAsync(() => Task.CompletedTask);
        cut.WaitForState(() => cut.Markup.Contains("fan-slider") || cut.Markup.Contains("Restore Auto"));

        Assert.Contains("fan-slider", cut.Markup);
        Assert.Contains("Restore Auto", cut.Markup);
    }

    [Fact]
    public async Task AllControls_AreDisabled_WhenDisconnected()
    {
        // Manual mode with disconnected SSH
        RegisterServices(pwmEnable: 1, currentPwm: 128, isConnected: false);

        var cut = Render<NasFanController.Pages.Index>();
        await cut.InvokeAsync(() => Task.CompletedTask);
        cut.WaitForState(() => cut.Markup.Contains("fan-slider") || cut.Markup.Contains("Restore Auto"));

        var slider = cut.Find(".fan-slider");
        Assert.True(slider.HasAttribute("disabled"), "Slider should have disabled attribute when disconnected");

        var restoreBtn = cut.Find(".fan-btn-auto");
        Assert.True(restoreBtn.HasAttribute("disabled"), "Restore Auto button should have disabled attribute when disconnected");
    }

    [Fact]
    public async Task ClickingRestoreAuto_CallsRestoreAutoAsync()
    {
        RegisterServices(pwmEnable: 1, currentPwm: 128, isConnected: true);

        var cut = Render<NasFanController.Pages.Index>();
        await cut.InvokeAsync(() => Task.CompletedTask);
        cut.WaitForState(() => cut.Markup.Contains("Restore Auto"));

        var restoreBtn = cut.Find(".fan-btn-auto");
        await cut.InvokeAsync(() => restoreBtn.ClickAsync(new Microsoft.AspNetCore.Components.Web.MouseEventArgs()));

        await _fanControl.Received(1).RestoreAutoAsync(Arg.Any<CancellationToken>());
    }
}
