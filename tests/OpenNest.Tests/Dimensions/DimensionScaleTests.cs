using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.Tests.Dimensions;

/// <summary>
/// Views drawn to a scale, on a 20 x 8 plate with a 3 diameter hole. <c>Span</c> dimensions a
/// length along the plate's bottom edge, so any drawn length up to 20 can be given any text.
/// </summary>
public class DimensionScaleTests
{
    private static readonly List<Entity> Plate =
    [
        new Line(0, 0, 20, 0),
        new Line(20, 0, 20, 8),
        new Line(20, 8, 0, 8),
        new Line(0, 8, 0, 0),
        new Circle(6, 4, 1.5),
    ];

    private static SourceDimension Span(double drawn, string text, double scale = 1) =>
        Linear(new Vector(0, 0), new Vector(drawn, 0), 0, text, scale);

    private static SourceDimension Width(string text, double scale = 1) => Span(20, text, scale);

    private static SourceDimension Height(string text, double scale = 1) =>
        Linear(new Vector(20, 0), new Vector(20, 8), System.Math.PI / 2, text, scale);

    private static SourceDimension Hole(string text, double scale = 1) => new()
    {
        Kind = SourceDimensionKind.Diameter,
        First = new Vector(6, 4),
        Second = new Vector(7.5, 4),
        Text = text,
        Scale = scale,
    };

    private static SourceDimension Linear(
        Vector first, Vector second, double direction, string text, double scale) => new()
        {
            Kind = SourceDimensionKind.Linear,
            First = first,
            Second = second,
            Direction = direction,
            Text = text,
            Scale = scale,
        };

    private static DimensionCheckResult Check(params SourceDimension[] dimensions) =>
        DimensionCheck.Run(dimensions, Plate);

    [Fact]
    public void ThreeTypedValuesOnOneRatio_AreOneScale_NotThreeDifferences()
    {
        var result = Check(Width("10.00"), Height("4.00"), Hole("%%c1.50"));

        Assert.Equal(0, result.Differing);
        var scale = Assert.Single(result.Scales);
        Assert.Equal(0.5, scale.Ratio, 12);
        Assert.Equal(3, scale.Count);
        Assert.Equal("2:1", scale.Label);
        Assert.Equal("2", scale.DrawnSize);
        Assert.Equal(1, result.Issues);
        Assert.All(result.Findings, f => Assert.Equal(DimensionStatus.Matches, f.Status));
        Assert.All(result.Findings, f => Assert.Equal(0.5, f.Scale!.Value, 12));
        Assert.Equal("10.000", result.Findings[0].MeasuredText);
    }

    [Fact]
    public void TwoTypedValuesOnOneRatio_StayTwoDifferences()
    {
        var result = Check(Width("10.00"), Height("4.00"));

        Assert.Empty(result.Scales);
        Assert.Equal(2, result.Differing);
        Assert.All(result.Findings, f => Assert.Null(f.Scale));
    }

    [Fact]
    public void ValueOffTheSharedRatio_StillDiffers()
    {
        var result = Check(Width("10.00"), Height("4.00"), Hole("%%c1.50"), Span(6, "3.25"));

        Assert.Equal(3, Assert.Single(result.Scales).Count);
        Assert.Equal(1, result.Differing);
        Assert.Equal(2, result.Issues);
        var odd = Assert.Single(result.Findings, f => f.IsDiscrepancy);
        Assert.Equal("3.25", odd.Says);
        Assert.Equal("6.000", odd.MeasuredText);
    }

    [Fact]
    public void RoundedValuesExactlyOnTheRatio_AllJoinTheScale()
    {
        // Each is a third of its length, rounded: none of their own ratios is exactly a third.
        var result = Check(
            Span(16, "5.33"), Span(20, "6.67"), Span(8, "2.67"), Span(4, "1.33"), Span(12, "4.00"));

        var scale = Assert.Single(result.Scales);
        Assert.Equal(5, scale.Count);
        Assert.Equal(1.0 / 3, scale.Ratio, 12);
        Assert.Equal("3:1", scale.Label);
        Assert.Equal(0, result.Differing);
    }

    [Fact]
    public void RoundedValuesWithoutAnExactOne_StillFindTheScale()
    {
        var result = Check(Span(16, "5.33"), Span(20, "6.67"), Span(8, "2.67"));

        Assert.Equal("3:1", Assert.Single(result.Scales).Label);
        Assert.Equal(0, result.Differing);
    }

    [Theory]
    [InlineData(3, "8.00", 6, "16.00", 1.5, "4.00", "1:2.667")]
    [InlineData(1, "25.4", 2, "50.8", 0.5, "12.7", "1:25.4")]
    [InlineData(8, "6.00", 12, "9.00", 16, "12.00", "1.333:1")]
    [InlineData(12, "1.00", 18, "1.50", 6, "0.50", "12:1")]
    public void ScaleIsASimpleFraction(
        double a, string saysA, double b, string saysB, double c, string saysC, string label)
    {
        var result = Check(Span(a, saysA), Span(b, saysB), Span(c, saysC));

        Assert.Equal(label, Assert.Single(result.Scales).Label);
    }

    [Fact]
    public void RatioThatIsNoSimpleFraction_IsThreeDifferences()
    {
        // All three are 0.55 times their length: 11 to 20 is no drawing scale.
        var result = Check(Span(20, "11.00"), Span(8, "4.40"), Span(6, "3.30"));

        Assert.Empty(result.Scales);
        Assert.Equal(3, result.Differing);
    }

    [Theory]
    [InlineData(1, "0.0127", 2, "0.0254", 3, "0.0381")]
    [InlineData(9.5, "5.2", 9.7, "5.3", 9.9, "5.4")]
    public void RatioWithOneSmallPartAndOneLarge_IsThreeDifferences(
        double a, string saysA, double b, string saysB, double c, string saysC)
    {
        // 3 to 236 and 6 to 11 have a part of 8 or less, but are no drawing scale.
        var result = Check(Span(a, saysA), Span(b, saysB), Span(c, saysC));

        Assert.Empty(result.Scales);
        Assert.Equal(3, result.Differing);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TwoScalesPinnedAlike_GiveTheSameScaleInEitherOrder(bool reversed)
    {
        // Three values pin 6:7 and three pin 7:8. The one nearer full size is taken first, and
        // with it the coarse "6" over 6.93 that fits either.
        SourceDimension[] dimensions =
        [
            Span(14, "12.00"), Span(7, "6.00"), Span(10.5, "9.00"),
            Span(12.8, "11.20"), Span(16, "14.00"), Span(8, "7.00"),
            Span(6.93, "6"),
        ];
        if (reversed)
            System.Array.Reverse(dimensions);

        var result = Check(dimensions);

        Assert.Equal("1.143:1", result.Scales[0].Label);
        Assert.Equal([4, 3], result.Scales.Select(s => s.Count));
    }

    [Theory]
    [InlineData(25400, "1:25400", "0.00003937")]
    [InlineData(0.00001, "100000:1", "100000")]
    public void VeryLargeScales_AreWrittenOutInFull(double factor, string label, string drawn)
    {
        var scale = Assert.Single(Check(Width(null, scale: factor)).Scales);

        Assert.Equal(label, scale.Label);
        Assert.Equal(drawn, scale.DrawnSize);
    }

    [Fact]
    public void WholeNumbersAlone_NeverPinAScale()
    {
        // Each is half its length, but "5" is also what 9 or 11 halves to: they prove nothing.
        var result = Check(Span(10, "5"), Span(8, "4"), Span(6, "3"));

        Assert.Empty(result.Scales);
        Assert.Equal(3, result.Differing);
    }

    [Fact]
    public void CoarseValue_JoinsAScaleFinerValuesPin()
    {
        var result = Check(Width("10.00"), Height("4.00"), Hole("%%c1.50"), Span(6, "3"));

        Assert.Equal(4, Assert.Single(result.Scales).Count);
        Assert.Equal(0, result.Differing);
    }

    [Theory]
    [InlineData("5.1", "5.2", "5.3", 10.2, 10.4, 10.6, 1)]
    [InlineData("4.9", "4.9", "4.8", 9.8, 9.8, 9.6, 0)]
    public void ValuePinsAScale_WhenItsLastPlaceIsWithinTwoPercentOfIt(
        string a, string b, string c, double drawnA, double drawnB, double drawnC, int scales)
    {
        // 0.1 is 1.96% of 5.1, 2.04% of 4.9 and 2.08% of 4.8; every value is half its length.
        var result = Check(Span(drawnA, a), Span(drawnB, b), Span(drawnC, c));

        Assert.Equal(scales, result.Scales.Count);
        Assert.Equal(scales == 0 ? 3 : 0, result.Differing);
    }

    [Fact]
    public void RoundedValuesNearTheGeometry_AreNeverAScale()
    {
        // Each differs by rounding, about half a percent: three small errors, not a scale.
        var result = Check(Width("20.1"), Height("8.04"), Span(6, "6.03"));

        Assert.Empty(result.Scales);
        Assert.Equal(3, result.Differing);
    }

    [Fact]
    public void TwoScales_TheOneMoreValuesPinTakesTheValueBothFit()
    {
        // Three values at 3:4, four at 4:5, and a coarse "8" over 10.3 that fits either.
        var result = Check(
            Span(8, "6.00"), Span(12, "9.00"), Span(16, "12.00"),
            Span(5, "4.00"), Span(10, "8.00"), Span(15, "12.00"), Span(20, "16.00"),
            Span(10.3, "8"));

        Assert.Equal(["1.25:1", "1.333:1"], result.Scales.Select(s => s.Label));
        Assert.Equal([5, 3], result.Scales.Select(s => s.Count));
        Assert.Equal(0, result.Differing);
        Assert.Equal(2, result.Issues);
    }

    [Fact]
    public void NotToScaleValues_NeverMakeAScale()
    {
        var result = Check(Width("10.00 NTS"), Height("4.00 NTS"), Hole("%%c1.50 NTS"));

        Assert.Empty(result.Scales);
        Assert.Equal(3, result.Differing);
        Assert.All(result.Findings, f => Assert.Equal(DimensionStatus.NotToScale, f.Status));
    }

    [Fact]
    public void StyleScale_FlagsTheDrawingEvenForOneDimension()
    {
        var result = Check(Width("40.00", scale: 2));

        Assert.Equal(DimensionStatus.Matches, Assert.Single(result.Findings).Status);
        var scale = Assert.Single(result.Scales);
        Assert.Equal(2, scale.Ratio, 12);
        Assert.Equal("1:2", scale.Label);
        Assert.Equal("0.5", scale.DrawnSize);
        Assert.Equal(1, result.Issues);
    }

    [Fact]
    public void ValueMarkedNotToScaleThatMatchesAtItsStyleScale_IsDrawnToThatScale()
    {
        var result = Check(Width("40.00 NTS", scale: 2));

        Assert.Equal(DimensionStatus.Matches, Assert.Single(result.Findings).Status);
        Assert.Equal("1:2", Assert.Single(result.Scales).Label);
    }

    [Fact]
    public void UntypedDimensionsUnderAStyleScale_AreDrawnToScaleToo()
    {
        var result = Check(Width(null, scale: 2), Height(null, scale: 2));

        Assert.Equal(2, Assert.Single(result.Scales).Count);
        Assert.Equal("40.000", result.Findings[0].Says);
    }

    [Fact]
    public void ValueDifferingUnderAStyleScale_IsADifference_NotPartOfTheScale()
    {
        var result = Check(Width("40.00", scale: 2), Height("17.00", scale: 2));

        Assert.Equal(1, Assert.Single(result.Scales).Count);
        Assert.Equal(1, result.Differing);
        Assert.Null(result.Findings[1].Scale);
    }

    [Theory]
    [InlineData(2)]
    [InlineData(3)]
    public void CoarseValuesDifferingUnderAStyleScale_StayDifferences(int count)
    {
        // "5" over about 4.7 at a style scale of 2: a third such value must not clear the file.
        var drawn = new[] { 4.6, 4.7, 4.8 };
        var result = Check(drawn.Take(count).Select(d => Span(d, "5", scale: 2)).ToArray());

        Assert.Empty(result.Scales);
        Assert.Equal(count, result.Differing);
        Assert.Equal(count, result.Issues);
    }

    [Fact]
    public void ValuesTypedFullSizeUnderAStyleScale_AreDifferences_NotAScaleOfOne()
    {
        // The style says 1:2 but the values are the drawn lengths: wrong, and never "clear".
        var result = Check(
            Span(5, "5.00", scale: 2), Span(8, "8.00", scale: 2), Span(12, "12.00", scale: 2));

        Assert.Empty(result.Scales);
        Assert.Equal(3, result.Differing);
    }

    [Fact]
    public void StatedAndImpliedScaleOfOneSize_AreOneScale()
    {
        var result = Check(
            Width("40.00", scale: 2), Span(8, "16.00"), Span(6, "12.00"), Span(5, "10.00"));

        var scale = Assert.Single(result.Scales);
        Assert.Equal(4, scale.Count);
        Assert.Equal("1:2", scale.Label);
    }

    [Fact]
    public void StyleScalesThatPrintAlike_AreOneScale()
    {
        var result = Check(Width(null, scale: 2), Height(null, scale: 2.0004));

        Assert.Equal(2, Assert.Single(result.Scales).Count);
        Assert.Equal(1, result.Issues);
    }

    [Theory]
    [InlineData(1.0002, null)]
    [InlineData(1.01, "1:1.01")]
    [InlineData(5000, "1:5000")]
    public void StyleScale_IsAScaleOnceItPrintsAsOne(double factor, string label)
    {
        var result = Check(Width(null, scale: factor));

        Assert.Equal(label, result.Scales.SingleOrDefault()?.Label);
        Assert.Equal(label == null ? 0 : 1, result.Issues);
    }

    [Fact]
    public void DrawnSize_IsNeverZeroForATinyScale()
    {
        var result = Check(Width(null, scale: 5000));

        Assert.Equal("0.0002", Assert.Single(result.Scales).DrawnSize);
    }

    [Fact]
    public void Scales_AreListedLargestGroupFirst_NotByRatio()
    {
        var result = Check(
            Width(null, scale: 4), Height(null, scale: 4), Hole(null, scale: 4),
            Span(10, null, scale: 2));

        Assert.Equal(["1:4", "1:2"], result.Scales.Select(s => s.Label));
        Assert.Equal([3, 1], result.Scales.Select(s => s.Count));
    }

    [Fact]
    public void FullSizeDrawing_HasNoScale()
    {
        var result = Check(Width("20.00"), Height(null), Hole("%%c3.00"));

        Assert.Empty(result.Scales);
        Assert.Equal(0, result.Issues);
        Assert.Equal(3, result.Verified);
    }

    [Fact]
    public void Text_SaysWhatTheScaleMeansForThePart()
    {
        var result = Check(Width("10.00"), Height("4.00"), Hole("%%c1.50"), Span(6, "3.25"));
        var scale = Assert.Single(result.Scales);

        Assert.Equal(
            "Drawn at 2:1, so it would be cut at double size. Use Tools > Scale... to make it full size",
            DimensionCheckText.Status(scale));
        Assert.Equal("3 dimensions", DimensionCheckText.Counted(scale));
        Assert.Equal("1 dimension differs, drawn at 2:1", DimensionCheckText.Flagged(result));
        Assert.StartsWith(
            "4 dimensions: 0 match, 3 not full size, 1 differs.",
            DimensionCheckText.Summary(result));
        Assert.Contains(
            "PLATE-A: 1 dimension differs, drawn at 2:1",
            DimensionCheckText.AcceptQuestion([("PLATE-A", result)]));
    }

    [Fact]
    public void Text_ListsSeveralScalesAsASentenceDoes()
    {
        var two = Check(Width(null, scale: 2), Height(null, scale: 4));
        var three = Check(Width(null, scale: 2), Height(null, scale: 4), Hole(null, scale: 8));

        Assert.Equal("drawn at 1:2 and 1:4", DimensionCheckText.Flagged(two));
        Assert.Equal("drawn at 1:2, 1:4 and 1:8", DimensionCheckText.Flagged(three));
        Assert.Equal("1 dimension", DimensionCheckText.Counted(three.Scales[0]));
    }

    [Fact]
    public void Text_FlagsADrawingThatIsOnlyDrawnToScale()
    {
        var result = Check(Width("40.00", scale: 2));

        Assert.Equal("drawn at 1:2", DimensionCheckText.Flagged(result));
        Assert.NotNull(DimensionCheckText.AcceptQuestion([("PLATE-A", result)]));
        Assert.Null(DimensionCheckText.Flagged(Check(Width("20.00"))));
    }
}
