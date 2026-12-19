using CycloneNest2D.Core;
using CycloneNest2D.UI;
using Xunit;

namespace CycloneNest2D.UI.Tests;

[Trait("Domain", "Report")]
public sealed class ReportLabelLayoutTests
{
    private const string Name = "APF5.1 T47";

    private static ReportLabel? Place(double width, double height, string? name = Name, double angle = 0,
        Func<double, double, bool>? contains = null) =>
        ReportLabelLayout.FindInline(width, height, name, "63", false, angle,
            (text, size) => text.Length * size * .56, contains);

    [Fact]
    public void NameStaysHorizontalWhenItFitsAtASmallerSize()
    {
        var label = Assert.IsType<ReportLabel>(Place(40, 110, angle: -90));
        Assert.Equal(Name, label.Text);
        Assert.Equal(0, label.Angle);
        Assert.InRange(label.FontSize, 5, 7);
        Assert.InRange(label.Width, 1, 40);
    }

    [Theory]
    [InlineData(94.02, 790.01)]
    [InlineData(77.98, 302.98)]
    [InlineData(78.01, 203.01)]
    public void VerticalPunchedStripKeepsFullName(double width, double height)
    {
        const double scale = .25;
        double w = width * scale, h = height * scale;
        bool OnMaterial(double x, double y) =>
            Math.Pow(Math.IEEERemainder(x - w / 2, 5), 2) + Math.Pow(Math.IEEERemainder(y - h / 2, 5), 2) > .6;
        var label = Assert.IsType<ReportLabel>(Place(w, h, contains: OnMaterial));
        Assert.Equal(Name, label.Text);
        Assert.Equal(-90, label.Angle);
        Assert.InRange(label.Width, 1, h);
        Assert.InRange(label.Height, 1, w);
        Assert.Equal(w / 2, label.X, 6);
    }

    [Theory]
    [InlineData(33)]
    [InlineData(-27)]
    [InlineData(147)]
    public void DiagonalFollowsLongestEdgeAndRemainsUpright(double degrees)
    {
        double rad = degrees * Math.PI / 180, dx = Math.Cos(rad), dy = Math.Sin(rad);
        Seg[] edges = [new LineSeg(0, 0, 5, 0), new LineSeg(100 * dx, 100 * dy, 0, 0), new CircleSeg(1, 1, 1)];
        double angle = ReportLabelLayout.LongestEdgeAngle(edges);
        bool OnStrip(double x, double y) => Math.Abs((x - 50) * dy + (y - 50) * dx) <= 7;
        var label = Assert.IsType<ReportLabel>(Place(100, 100, angle: angle, contains: OnStrip));
        Assert.Equal(Name, label.Text);
        Assert.Equal(degrees > 90 ? 180 - degrees : -degrees, label.Angle, 5);
        Assert.Equal(50, label.X);
        Assert.Equal(50, label.Y);
    }

    [Fact]
    public void CompactIdComesBeforeAnyLeader()
    {
        Assert.Equal("63", Place(18, 12)?.Text);
        var narrow = Assert.IsType<ReportLabel>(Place(4, 35));
        Assert.Equal("63", narrow.Text);
        Assert.Equal(-90, narrow.Angle);
        Assert.Null(Place(3, 3));
    }

    [Fact]
    public void IdOnlyAndBlankNamesAlwaysUseId()
    {
        Assert.Equal("63", Place(160, 80, null)?.Text);
        Assert.Equal("63", Place(160, 80, " ")?.Text);
    }

    [Fact]
    public void LargeOpeningCannotBecomeALabelAnchor()
    {
        bool OnMaterial(double x, double y) => x < 17 || x > 83 || y < 17 || y > 83;
        var label = Assert.IsType<ReportLabel>(Place(100, 100, contains: OnMaterial));
        Assert.Equal(Name, label.Text);
        Assert.True(OnMaterial(label.X, label.Y));
    }
}
