using OpenNest.Desktop.Rendering;
using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.Desktop.Tests.Rendering;

/// <summary>
/// The dimension rules both desktops draw by: values never read upside down, vertical values
/// read bottom to top, and extension lines leave a gap short of the measured point.
/// </summary>
public class DimensionGeometryTests
{
    private static ScreenPoint P(double x, double y) => new(x, y);

    [Theory]
    [InlineData(0, 0)]
    [InlineData(30, 30)]
    [InlineData(-45, -45)]
    [InlineData(-90, -90)]
    [InlineData(90, -90)]
    [InlineData(89.9999, -90.0001)]
    [InlineData(135, -45)]
    [InlineData(180, 0)]
    [InlineData(-135, 45)]
    [InlineData(-180, 0)]
    public void UprightDegrees_NeverTurnsTextUpsideDown(double degrees, double expected) =>
        Assert.Equal(expected, DimensionGeometry.UprightDegrees(degrees), 9);

    // Screen Y runs down: (0, 0) -> (0, 100) runs down the screen.
    [Theory]
    [InlineData(0, 0, 100, 0, 0)]
    [InlineData(100, 0, 0, 0, 0)]
    [InlineData(0, 0, 0, 100, -90)]
    [InlineData(0, 100, 0, 0, -90)]
    [InlineData(0, 0, 100, 100, 45)]
    [InlineData(100, 100, 0, 0, 45)]
    [InlineData(0, 100, 100, 0, -45)]
    public void AlignedValue_FollowsTheLine_AndAVerticalOneReadsBottomToTop(
        double x1, double y1, double x2, double y2, double expected) =>
        Assert.Equal(expected,
            DimensionGeometry.LabelDegrees(DimensionKind.Aligned, P(x1, y1), P(x2, y2)), 9);

    [Fact]
    public void OverallValues_AreFlat_OrAQuarterBackWhenVertical()
    {
        Assert.Equal(-90, DimensionGeometry.LabelDegrees(
            DimensionKind.OverallVertical, P(0, 0), P(0, 100)));
        Assert.Equal(0, DimensionGeometry.LabelDegrees(
            DimensionKind.OverallHorizontal, P(0, 0), P(0, 100)));
    }

    [Fact]
    public void AlignedExtensionLine_StartsTheGapShort_AndOvershootsTheFoot()
    {
        var line = DimensionGeometry.AlignedExtensionLine(P(0, 0), P(0, 20));

        Assert.NotNull(line);
        Assert.Equal(P(0, DimensionGeometry.GapPixels), line.Value.From);
        Assert.Equal(P(0, 20 + DimensionGeometry.OvershootPixels), line.Value.To);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    [InlineData(6)]
    public void AlignedExtensionLine_IsNotDrawn_WhenTheFootIsWithinTheGap(double distance) =>
        Assert.Null(DimensionGeometry.AlignedExtensionLine(P(10, 10), P(10 + distance, 10)));

    [Fact]
    public void ExtensionLine_UnderAPixel_IsNotDrawn()
    {
        Assert.Null(DimensionGeometry.ExtensionLine(P(0, 0), P(0.5, 0)));
        Assert.Equal(P(15, 0), DimensionGeometry.ExtensionLine(P(0, 0), P(10, 0))!.Value.To);
    }

    // A 2-wide gap from x = 0 to 2 at 10 pixels per unit, its value placed at x.
    private static LinearDimensionDrawing GapDrawing(double x) => DimensionGeometry.Linear(
        DimensionBuilder.Aligned(LinearMeasure.Length(new Line(0, 0, 2, 0)), new Vector(x, 0)),
        v => P(v.X * 10, -v.Y * 10), 40);

    private static void AssertPoint(double x, double y, ScreenPoint actual)
    {
        Assert.Equal(x, actual.X, 9);
        Assert.Equal(y, actual.Y, 9);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1.8)]
    [InlineData(2)]
    public void AValueBetweenTheEnds_IsCentered_WithTheArrowsInside(double x)
    {
        var drawing = GapDrawing(x);

        AssertPoint(10, 0, drawing.LabelCenter);
        AssertPoint(0, 0, drawing.LineFrom);
        AssertPoint(20, 0, drawing.LineTo);
        AssertPoint(1, 0, drawing.StartArrowTail);
        AssertPoint(-1, 0, drawing.EndArrowTail);
    }

    // 2.1 and -0.1 are too near the arrow: the value is held 18 + 40 / 2 pixels off the end.
    [Theory]
    [InlineData(10, 100, -18, 100)]
    [InlineData(2.1, 58, -18, 58)]
    [InlineData(-10, -100, -100, 38)]
    [InlineData(-0.1, -38, -38, 38)]
    public void AValueOutside_HasTheArrowsOutside_AndTheLineRunOutToIt(
        double x, double label, double from, double to)
    {
        var drawing = GapDrawing(x);

        AssertPoint(label, 0, drawing.LabelCenter);
        AssertPoint(from, 0, drawing.LineFrom);
        AssertPoint(to, 0, drawing.LineTo);
        AssertPoint(-1, 0, drawing.StartArrowTail);
        AssertPoint(1, 0, drawing.EndArrowTail);
    }

    [Fact]
    public void RadialLabelReach_ClearsTheBoxAlongTheLeader()
    {
        Assert.Equal(20 + 2, DimensionGeometry.RadialLabelReach(40, 10, 0), 9);
        Assert.Equal(5 + 2, DimensionGeometry.RadialLabelReach(40, 10, System.Math.PI / 2), 9);
        Assert.Equal(20 + 2, DimensionGeometry.RadialLabelReach(40, 10, System.Math.PI), 9);
    }
}
