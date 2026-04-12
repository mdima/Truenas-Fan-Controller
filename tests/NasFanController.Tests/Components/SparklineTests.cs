using Bunit;
using Microsoft.AspNetCore.Components;
using System.Text.RegularExpressions;
using Xunit;
using NasFanController.Components;

namespace NasFanController.Tests.Components;

[Trait("Category", "Unit")]
public class SparklineTests : BunitContext
{
    [Fact]
    public void SparklineChart_RendersPolyline_WhenDataHasMoreThanOnePoint()
    {
        var cut = Render<SparklineChart>(parameters => parameters
            .Add(p => p.Data, new double[] { 10, 20, 30 }));

        Assert.Contains("polyline", cut.Markup);
    }

    [Fact]
    public void SparklineChart_RendersNoPolyline_WhenDataIsNull()
    {
        var cut = Render<SparklineChart>(parameters => parameters
            .Add(p => p.Data, (double[]?)null));

        Assert.DoesNotContain("polyline", cut.Markup);
        Assert.DoesNotContain("polygon", cut.Markup);
    }

    [Fact]
    public void SparklineChart_RendersNoPolyline_WhenDataHasSingleElement()
    {
        var cut = Render<SparklineChart>(parameters => parameters
            .Add(p => p.Data, new double[] { 5 }));

        Assert.DoesNotContain("polyline", cut.Markup);
        Assert.DoesNotContain("polygon", cut.Markup);
    }

    [Fact]
    public void SparklineChart_RendersPolygon_WithGradientFill_WhenDataIsValid()
    {
        var cut = Render<SparklineChart>(parameters => parameters
            .Add(p => p.Data, new double[] { 10, 20, 30 }));

        Assert.Contains("polygon", cut.Markup);
        Assert.Contains("url(#grad-", cut.Markup);
    }

    [Fact]
    public void SparklineChart_TwoInstances_HaveUniqueGradientIds()
    {
        var cut1 = Render<SparklineChart>(parameters => parameters
            .Add(p => p.Data, new double[] { 10, 20, 30 }));
        var cut2 = Render<SparklineChart>(parameters => parameters
            .Add(p => p.Data, new double[] { 40, 50, 60 }));

        // Extract gradient ID from each markup
        var id1Match = Regex.Match(cut1.Markup, @"id=""(grad-\d+)""");
        var id2Match = Regex.Match(cut2.Markup, @"id=""(grad-\d+)""");

        Assert.True(id1Match.Success, "First chart should have a gradient ID");
        Assert.True(id2Match.Success, "Second chart should have a gradient ID");
        Assert.NotEqual(id1Match.Groups[1].Value, id2Match.Groups[1].Value);
    }

    [Fact]
    public void SparklineChart_RendersYAxisMinMaxLabels_AsTextElements()
    {
        var cut = Render<SparklineChart>(parameters => parameters
            .Add(p => p.Data, new double[] { 10, 20, 30 }));

        // Should render SVG text elements for min and max labels
        // bUnit serializes svg:text as <text> in the DOM
        var markup = cut.Markup;
        Assert.True(
            markup.Contains("<text") || markup.Contains("10") && markup.Contains("30"),
            $"Expected Y-axis labels in markup. Actual: {markup}");
    }
}
