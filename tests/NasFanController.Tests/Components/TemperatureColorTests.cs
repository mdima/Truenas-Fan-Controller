using NasFanController.Helpers;
using Xunit;

namespace NasFanController.Tests.Components;

[Trait("Category", "Unit")]
public class TemperatureColorTests
{
    [Theory]
    [InlineData(0.0)]
    [InlineData(25.0)]
    [InlineData(49.9)]
    public void GetColorClass_Below50_ReturnsGreen(double temp)
    {
        Assert.Equal("temp-green", TemperatureHelper.GetColorClass(temp));
    }

    [Theory]
    [InlineData(50.0)]
    [InlineData(60.0)]
    [InlineData(69.9)]
    public void GetColorClass_Between50And70_ReturnsOrange(double temp)
    {
        Assert.Equal("temp-orange", TemperatureHelper.GetColorClass(temp));
    }

    [Theory]
    [InlineData(70.0)]
    [InlineData(85.0)]
    [InlineData(100.0)]
    public void GetColorClass_At70OrAbove_ReturnsRed(double temp)
    {
        Assert.Equal("temp-red", TemperatureHelper.GetColorClass(temp));
    }

    [Fact]
    public void GetColorClass_Null_ReturnsRed()
    {
        Assert.Equal("temp-red", TemperatureHelper.GetColorClass(null));
    }

    [Fact]
    public void GetSparklineColor_MatchesThresholds()
    {
        Assert.Equal("#51cf66", TemperatureHelper.GetSparklineColor(40.0));
        Assert.Equal("#ff922b", TemperatureHelper.GetSparklineColor(60.0));
        Assert.Equal("#ff6b6b", TemperatureHelper.GetSparklineColor(80.0));
    }
}
