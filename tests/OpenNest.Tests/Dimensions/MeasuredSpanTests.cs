using OpenNest.Converters;
using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.Tests.Dimensions;

/// <summary>
/// The line shown for a checked dimension runs the way it measures and is as long as the size
/// measured: a 10 x 4 plate with a 1.5 diameter hole at (3, 2).
/// </summary>
public class MeasuredSpanTests
{
    private const double AlongX = 0;
    private const double AlongY = System.Math.PI / 2;

    private static readonly List<Entity> Plate =
    [
        new Line(0, 0, 10, 0),
        new Line(10, 0, 10, 4),
        new Line(10, 4, 0, 4),
        new Line(0, 4, 0, 0),
        new Circle(3, 2, 0.75),
    ];

    private static readonly Vector HoleCenter = new(3, 2);
    private static readonly Vector HoleEdge = new(3.75, 2);
    private static readonly Vector Corner = new(10, 0);

    private static SourceDimension Dimension(
        SourceDimensionKind kind,
        Vector first,
        Vector second,
        double direction = 0,
        string text = null) => new()
        {
            Kind = kind,
            First = first,
            Second = second,
            Direction = direction,
            Text = text,
        };

    private static DimensionFinding CheckFirst(params SourceDimension[] dimensions) =>
        DimensionCheck.Run(dimensions, Plate).Findings[0];

    private static void AssertSpan(
        DimensionFinding finding, Vector from, Vector to, Vector feature)
    {
        var span = Assert.NotNull(finding.Span);
        Assert.Equal(from, span.From);
        Assert.Equal(to, span.To);
        Assert.Equal(feature, span.Feature);
        Assert.Equal(finding.Drawn.Value, span.From.DistanceTo(span.To), 9);
    }

    [Theory]
    [InlineData(AlongX, 10, 2)]
    [InlineData(AlongY, 3, 0)]
    [InlineData(-AlongY, 3, 0)]
    public void Linear_RunsAlongItsDirection_NotStraightToThePoint(
        double direction, double x, double y)
    {
        var finding = CheckFirst(
            Dimension(SourceDimensionKind.Linear, HoleCenter, Corner, direction));

        AssertSpan(finding, HoleCenter, new Vector(x, y), Corner);
    }

    [Fact]
    public void Aligned_RunsStraightBetweenItsPoints() =>
        AssertSpan(
            CheckFirst(Dimension(SourceDimensionKind.Aligned, HoleCenter, Corner)),
            HoleCenter, Corner, Corner);

    [Fact]
    public void Diameter_CrossesTheWholeCircle() =>
        AssertSpan(
            CheckFirst(Dimension(SourceDimensionKind.Diameter, HoleCenter, HoleEdge)),
            new Vector(2.25, 2), HoleEdge, HoleEdge);

    [Fact]
    public void Radius_RunsFromTheCenter() =>
        AssertSpan(
            CheckFirst(Dimension(SourceDimensionKind.Radius, HoleCenter, HoleEdge)),
            HoleCenter, HoleEdge, HoleEdge);

    [Theory]
    [InlineData(AlongX, 0, 2)]
    [InlineData(AlongY, 3, 0)]
    public void Ordinate_RunsAlongItsAxisFromTheDatum(double direction, double x, double y) =>
        AssertSpan(
            CheckFirst(Dimension(
                SourceDimensionKind.Ordinate, new Vector(0, 0), HoleCenter, direction)),
            new Vector(x, y), HoleCenter, HoleCenter);

    [Fact]
    public void Ordinate_StartsWhereItsZeroPoints_NotAtAStaleOrigin()
    {
        var stale = new Vector(-5, -7);
        var finding = CheckFirst(
            Dimension(SourceDimensionKind.Ordinate, stale, HoleCenter, AlongX, "7.00"),
            Dimension(SourceDimensionKind.Ordinate, stale, Corner, AlongX, "0"));

        AssertSpan(finding, new Vector(10, 2), HoleCenter, HoleCenter);
    }

    [Fact]
    public void OffTheGeometry_HasNoSpan() =>
        Assert.Null(CheckFirst(
            Dimension(SourceDimensionKind.Linear, new Vector(20, 20), Corner)).Span);

    [Fact]
    public void ScaledAndFlippedDrawing_MovesTheSpanWithIt()
    {
        var result = DimensionCheck.Run(
            [Dimension(SourceDimensionKind.Linear, HoleCenter, Corner, AlongY)], Plate);

        var scaled = result.Moved(DrawingTransform.Scale(2, new Vector(0, 0)));

        var flipped = result.Moved(DrawingTransform.Flip(new Vector(5, 0)));

        AssertSpan(scaled.Findings[0], new Vector(6, 4), new Vector(6, 0), new Vector(20, 0));
        AssertSpan(flipped.Findings[0], new Vector(7, 2), new Vector(7, 0), new Vector(0, 0));
    }
}
