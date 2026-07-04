using Bunit;
using Microsoft.AspNetCore.Components;
using Microsoft.Extensions.DependencyInjection;
using NSubstitute;
using NasFanController.Data;
using NasFanController.Infrastructure;
using NasFanController.Services;
using Xunit;

namespace NasFanController.Tests.Components;

/// <summary>
/// bUnit interaction tests for the dashboard fan-control handlers
/// (switch-to-manual, restore-auto, debounced slider apply).
/// </summary>
[Trait("Category", "Unit")]
public class FanControlInteractionTests : BunitContext
{
    private IFanControlService RegisterServices(int pwmEnable)
    {
        var ssh = Substitute.For<ISshConnectionManager>();
        ssh.IsConnected.Returns(true);
        Services.AddSingleton(ssh);

        Services.AddSingleton(new CircularBuffer<SystemReading>(100));
        Services.AddSingleton(new DashboardNotificationService());

        var fan = Substitute.For<IFanControlService>();
        fan.GetPwmEnableAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(pwmEnable));
        fan.GetCurrentPwmAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(128));
        Services.AddSingleton(fan);

        Services.AddSingleton(new StartupStatus());
        return fan;
    }

    [Fact]
    public async Task SwitchToManual_Button_CallsSetManual()
    {
        var fan = RegisterServices(pwmEnable: 2); // AUTO mode → "Switch to Manual" shown
        var cut = Render<NasFanController.Pages.Index>();
        await cut.InvokeAsync(() => Task.CompletedTask);

        cut.Find(".fan-btn-manual").Click();

        await fan.Received().SetManualAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RestoreAuto_Button_CallsRestoreAuto()
    {
        var fan = RegisterServices(pwmEnable: 1); // manual mode → slider + "Restore Auto" shown
        var cut = Render<NasFanController.Pages.Index>();
        await cut.InvokeAsync(() => Task.CompletedTask);

        cut.Find(".fan-btn-auto").Click();

        await fan.Received().RestoreAutoAsync(Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task SliderInput_AfterDebounce_CallsSetPwmWithClampedValue()
    {
        var fan = RegisterServices(pwmEnable: 1); // manual mode → slider visible
        fan.SetPwmAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
           .Returns(ci => Task.FromResult(Math.Clamp(ci.ArgAt<int>(0), 30, 255)));
        var cut = Render<NasFanController.Pages.Index>();
        await cut.InvokeAsync(() => Task.CompletedTask);

        cut.Find("input.fan-slider").Input(new ChangeEventArgs { Value = "200" });

        // OnSliderInput debounces 500ms before applying — wait for the call.
        cut.WaitForAssertion(
            () => fan.Received().SetPwmAsync(200, Arg.Any<CancellationToken>()),
            TimeSpan.FromSeconds(2));
    }
}
