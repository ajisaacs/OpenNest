using OpenNest.Converters;
using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.Tests.Dimensions;

/// <summary>
/// A long part is drawn short with break lines and dimensioned at its true size. Here a strip
/// 4 high is drawn 12 long, broken between 6 and 6.5.
/// </summary>
public class ShortenedViewTests
{
    // Straight up from the lower edge, a kink out and back at mid-height, and on to the upper.
    private static readonly Vector[] BreakLine =
        [new(6, 0), new(6, 1.7), new(6.3, 1.9), new(5.7, 2.1), new(6, 2.3), new(6, 4)];

    private static readonly Vector LowerLeft = new(0, 0);
    private static readonly Vector LowerRight = new(12, 0);

    private static IEnumerable<Entity> Path(IEnumerable<Vector> points, double dx = 0)
    {
        var moved = points.Select(point => new Vector(point.X + dx, point.Y)).ToList();
        return moved.Zip(moved.Skip(1), (from, to) => new Line(from, to));
    }

    private static List<Entity> Strip(double gap = 0.5) =>
    [
        new Line(0, 0, 0, 4),
        new Line(0, 0, 6, 0),
        new Line(0, 4, 6, 4),
        .. Path(BreakLine),
        .. Path(BreakLine, gap),
        new Line(6 + gap, 0, 11.5 + gap, 0),
        new Line(6 + gap, 4, 11.5 + gap, 4),
        new Line(11.5 + gap, 0, 11.5 + gap, 4),
    ];

    private static SourceDimension Length(string text, Vector? from = null, Vector? to = null) =>
        new()
        {
            Kind = SourceDimensionKind.Linear,
            First = from ?? LowerLeft,
            Second = to ?? LowerRight,
            Text = text,
        };

    private static DimensionStatus Check(List<Entity> geometry, SourceDimension dimension) =>
        Assert.Single(DimensionCheck.Run([dimension], geometry).Findings).Status;

    [Theory]
    [InlineData("70.25", DimensionStatus.Shortened)]
    [InlineData("12.00", DimensionStatus.Matches)]
    [InlineData("11.00", DimensionStatus.Differs)]
    [InlineData("70.25 NTS", DimensionStatus.NotToScale)]
    public void OnlyAValueLongerThanTheView_IsShortened(string text, DimensionStatus expected) =>
        Assert.Equal(expected, Check(Strip(), Length(text)));

    [Theory]
    [InlineData(2, DimensionStatus.Shortened)]
    // The size agrees now, and the break lines are still in the part.
    [InlineData(70.25 / 12, DimensionStatus.Shortened)]
    [InlineData(10, DimensionStatus.Differs)]
    public void ScalingTheDrawing_KeepsAViewShortened_WhileItsValueIsLonger(
        double factor, DimensionStatus expected)
    {
        var scaled = DimensionCheck.Run([Length("70.25")], Strip())
            .Moved(DrawingTransform.Scale(factor, LowerLeft));

        Assert.Equal(expected, Assert.Single(scaled.Findings).Status);
        Assert.Equal(1, scaled.Issues);
    }

    [Fact]
    public void DimensionThatStopsShortOfTheBreak_Differs()
    {
        List<Entity> strip = [.. Strip(), new Circle(3, 2, 0.5)];

        Assert.Equal(DimensionStatus.Differs, Check(strip, Length("4.00", to: new Vector(3, 2))));
    }

    [Fact]
    public void AlignedAndOrdinateDimensions_AreShortenedToo()
    {
        var aligned = new SourceDimension
        {
            Kind = SourceDimensionKind.Aligned,
            First = LowerLeft,
            Second = LowerRight,
            Text = "70.25",
        };
        var zero = Ordinate(LowerLeft, "0");

        Assert.Equal(DimensionStatus.Shortened, Check(Strip(), aligned));
        Assert.Equal(
            DimensionStatus.Shortened,
            DimensionCheck.Run([Ordinate(LowerRight, "70.25"), zero], Strip()).Findings[0].Status);
    }

    // The set's own 0 is right of the break; the origin the file stores is not.
    [Fact]
    public void Ordinate_IsMeasuredFromWhereItsSetStarts()
    {
        var edge = new Vector(6.5, 0);
        List<Entity> strip = Strip();

        var finding = DimensionCheck
            .Run([Ordinate(LowerRight, "70.25"), Ordinate(edge, "0")], strip)
            .Findings[0];

        Assert.Equal(DimensionStatus.Differs, finding.Status);
    }

    private static SourceDimension Ordinate(Vector feature, string text) => new()
    {
        Kind = SourceDimensionKind.Ordinate,
        First = LowerLeft,
        Second = feature,
        Text = text,
    };

    [Theory]
    [InlineData(0.5)]
    [InlineData(2.1)]
    public void ViewBrokenInAnyDirection_IsShortened(double angle)
    {
        var strip = Strip();
        strip.ForEach(entity => entity.Rotate(angle));
        var height = new SourceDimension
        {
            Kind = SourceDimensionKind.Linear,
            First = LowerLeft.Rotate(angle),
            Second = LowerRight.Rotate(angle),
            Direction = angle,
            Text = "70.25",
        };

        Assert.Equal(DimensionStatus.Shortened, Check(strip, height));
    }

    [Fact]
    public void BreakLinesPastTheEdges_StillBreakTheView()
    {
        List<Vector> longer = [new(6, -0.4), .. BreakLine[1..^1], new(6, 4.4)];
        List<Entity> strip =
        [
            .. Strip().Where(line => line.BoundingBox.Left is not (>= 5.6 and < 6.9)
                || line.BoundingBox.Length > 1),
            .. Path(longer),
            .. Path(longer, 0.5),
        ];

        Assert.Equal(DimensionStatus.Shortened, Check(strip, Length("70.25")));
    }

    // None of these shortens the view, so a wrong value must stay red.
    [Theory]
    [InlineData("edge runs on")]
    [InlineData("straight lines")]
    [InlineData("leaning lines")]
    [InlineData("unlike lines")]
    [InlineData("far apart")]
    [InlineData("one edge")]
    [InlineData("tabs")]
    [InlineData("above")]
    public void WhatOnlyLooksLikeABreak_LeavesTheDimensionDiffering(string look)
    {
        Vector[] straight = [new(6, 0), new(6, 1.7), new(6, 2.3), new(6, 4)];
        Vector[] leaning = [new(5.95, 0), new(6.01, 1), new(6.03, 2), new(6.04, 3), new(6.05, 4)];
        Vector[] other = [.. BreakLine[..^1], new(6.3, 4)];
        List<Entity> outline =
        [
            new Line(0, 0, 0, 4), new Line(0, 0, 6, 0), new Line(0, 4, 6, 4),
            new Line(6.5, 0, 12, 0), new Line(6.5, 4, 12, 4), new Line(12, 0, 12, 4),
        ];
        List<Entity> drawn = look switch
        {
            "edge runs on" => [.. Strip(), new Line(0, 1, 12, 1)],
            "straight lines" => [.. outline, .. Path(straight), .. Path(straight, 0.5)],
            "leaning lines" => [.. outline, .. Path(leaning), .. Path(leaning, 0.5)],
            "unlike lines" => [.. outline, .. Path(BreakLine), .. Path(other, 0.5)],
            "far apart" => Strip(gap: 8.5),
            "one edge" => [.. Strip().Where(line => !IsUpperEdge(line)), new Line(0, 4, 5, 4)],
            "tabs" => Tabs(),
            _ => [new Line(0, 0, 12, 0), new Line(0, 0, 0, 1), .. Strip().Select(Raised)],
        };
        var to = look == "far apart" ? new Vector(20, 0) : LowerRight;

        Assert.Equal(DimensionStatus.Differs, Check(drawn, Length("70.25", to: to)));
    }

    private static bool IsUpperEdge(Entity line) =>
        line.BoundingBox.Bottom == 4 && line.BoundingBox.Top == 4;

    private static Entity Raised(Entity entity)
    {
        entity.Offset(0, 20);
        return entity;
    }

    // Two pointed tabs alike on a plate's edge, each with a bend line across it.
    private static List<Entity> Tabs()
    {
        Vector[] tab = [new(3, 0), new(3, -1.5), new(4, -2), new(5, -1.5), new(5, 0)];
        Entity[] bends = [new Line(3, -0.5, 5, -0.5), new Line(7, -0.5, 9, -0.5)];
        return
        [
            new Line(0, 0, 3, 0), .. Path(tab), new Line(5, 0, 7, 0), .. Path(tab, 4),
            new Line(9, 0, 12, 0), .. bends, new Line(0, 0, 0, 4), new Line(12, 0, 12, 4),
        ];
    }

    [Fact]
    public void ShortenedView_FlagsTheDrawingOnce_AndIsNotCountedAsVerified()
    {
        var result = DimensionCheck.Run([Length("70.25"), Length("(70.25)")], Strip());

        Assert.Equal(2, result.Shortened);
        Assert.Equal(1, result.Issues);
        Assert.Equal(0, result.Differing);
        Assert.Equal(0, result.Verified);
        Assert.Equal("view shortened", DimensionCheckText.Flagged(result));
        Assert.StartsWith(
            "2 dimensions: 0 match, 2 across a shortened view.",
            DimensionCheckText.Summary(result));
        Assert.Equal(
            "View is shortened with break lines (reference)",
            DimensionCheckText.Status(result.Findings[1]));
    }

    // Three values off by one simple ratio would otherwise read as a scale.
    [Fact]
    public void ValuesAcrossABreak_AreNoScale()
    {
        var result = DimensionCheck.Run(
            [Length("24.00"), Length("24.000"), Length("24.0")], Strip());

        Assert.Empty(result.Scales);
        Assert.Equal(3, result.Shortened);
    }
}
