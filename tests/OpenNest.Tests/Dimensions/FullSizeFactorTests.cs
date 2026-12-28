using OpenNest.Converters;
using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.Tests.Dimensions;

/// <summary>
/// The scale a part is brought to full size by without asking: a 10 x 4 plate, with a 2 x 2
/// detail drawn beside it at X = 20.
/// </summary>
public class FullSizeFactorTests
{
    private static readonly List<Entity> Sheet =
    [
        .. Rectangle(0, 0, 10, 4), new Circle(3, 2, 0.75),
        .. Rectangle(20, 0, 2, 2),
    ];

    private static List<Entity> Rectangle(double x, double y, double length, double width) =>
    [
        new Line(x, y, x + length, y), new Line(x + length, y, x + length, y + width),
        new Line(x + length, y + width, x, y + width), new Line(x, y + width, x, y),
    ];

    private static SourceDimension Across(
        double from, double to, double scale = 1, string text = null, double y = 0) => new()
        {
            Kind = SourceDimensionKind.Linear,
            First = new Vector(from, y),
            Second = new Vector(to, y),
            Text = text,
            Scale = scale,
        };

    private static SourceDimension Hole(double scale) => new()
    {
        Kind = SourceDimensionKind.Diameter,
        First = new Vector(3, 2),
        Second = new Vector(3.75, 2),
        Scale = scale,
    };

    private static DimensionCheckResult Check(params SourceDimension[] dimensions) =>
        DimensionCheck.Run(dimensions, Sheet);

    private static DimensionCheckResult On(
        DimensionCheckResult check, DrawingView view, List<Entity> sheet = null) =>
        check.On(
            view,
            (sheet ?? Sheet).Where(e => DrawingViews.Holds(view, e)).ToList(),
            (sheet ?? Sheet).Where(e => !DrawingViews.Holds(view, e)).ToList());

    private static DrawingView View(int index, params SourceDimension[] dimensions) =>
        DrawingViews.Find(Sheet, dimensions.SelectMany(d => d.ModelPoints).ToList()).Views[index];

    [Fact]
    public void AgreeingDimensions_GiveTheFactor_ThatClearsTheCheck()
    {
        var check = Check(Across(0, 10, 2), Hole(2));

        Assert.Equal(2, check.FullSizeFactor);
        var scaled = check.Moved(DrawingTransform.Scale(2, new Vector(0, 0)));
        Assert.Equal(0, scaled.Issues);
        Assert.Null(scaled.FullSizeFactor);
    }

    [Fact]
    public void TypedValues_GiveTheFactor_OnceEnoughAgree() =>
        Assert.Equal(
            4,
            Check(
                Across(0, 10, text: "40.00"),
                Across(3, 10, text: "28.00", y: 2),
                Across(0, 3, text: "12.00", y: 2)).FullSizeFactor);

    public static TheoryData<string, SourceDimension> Doubtful => new()
    {
        { "full size", Across(0, 10) },
        { "another scale", Across(20, 22, 4) },
        { "a wrong value", Across(0, 10, text: "19.00") },
        { "not measured, and drawn at another scale", Across(0, 7.7, 4) },
        { "not measured, and drawn full size", Across(0, 7.7) },
    };

    [Theory]
    [MemberData(nameof(Doubtful))]
    public void AnythingThatDisagrees_GivesNone(string why, SourceDimension other) =>
        Assert.True(Check(Across(0, 10, 2), Hole(2), other).FullSizeFactor == null, why);

    // Its points are on nothing, but it is drawn at the same scale as the rest.
    [Fact]
    public void ADimensionNotMeasured_ThatStatesTheSameScale_DoesNotCount() =>
        Assert.Equal(2, Check(Across(0, 10, 2), Across(0, 7.7, 2)).FullSizeFactor);

    [Theory]
    [InlineData(25.4)]
    [InlineData(1 / 25.4)]
    public void AChangeOfUnits_IsNeverGiven(double factor) =>
        Assert.Null(Check(Across(0, 10, factor), Hole(factor)).FullSizeFactor);

    [Fact]
    public void FullSizeOrUndimensioned_GivesNone()
    {
        Assert.Null(Check(Across(0, 10), Hole(1)).FullSizeFactor);
        Assert.Null(DimensionCheckResult.None.FullSizeFactor);
    }

    [Fact]
    public void ADetailAtAnotherScale_DoesNotSpeakForThePart()
    {
        SourceDimension[] dimensions = [Across(0, 10, 2), Hole(2), Across(20, 22, 0.5)];
        var check = Check(dimensions);

        Assert.Null(check.FullSizeFactor);
        Assert.Equal(2, On(check, View(0, dimensions)).FullSizeFactor);
        Assert.Equal(0.5, On(check, View(1, dimensions)).FullSizeFactor);
        // Looking at one view leaves the sheet's own result as it was.
        Assert.Equal(2, check.Scales.Count);
    }

    // Only the detail is dimensioned, so nothing tells the part's scale.
    [Fact]
    public void APartWithoutDimensions_GivesNone()
    {
        var check = Check(Across(20, 22, 0.5));

        Assert.Equal(0.5, check.FullSizeFactor);
        Assert.Null(On(check, View(0, Across(20, 22))).FullSizeFactor);
    }

    [Fact]
    public void ADimensionFromOneViewToAnother_IsOnNeither()
    {
        var check = Check(Across(0, 10, 2), Across(10, 20, 4));

        Assert.Equal(2, On(check, View(0, Across(0, 10))).FullSizeFactor);
        Assert.Empty(On(check, View(1, Across(0, 10))).Findings);
    }

    // An ordinate's datum can lie far from the view it measures.
    [Fact]
    public void AnOrdinate_IsOnTheViewItsFeatureIsOn()
    {
        var ordinate = new SourceDimension
        {
            Kind = SourceDimensionKind.Ordinate,
            First = new Vector(-50, 0),
            Second = new Vector(10, 0),
        };

        Assert.Single(On(Check(ordinate), View(0, Across(0, 10))).Findings);
        Assert.Empty(On(Check(ordinate), View(1, Across(0, 10))).Findings);
    }

    private static readonly List<Entity> Notched =
    [
        new Line(0, 0, 20, 0), new Line(20, 0, 20, 5), new Line(20, 5, 5, 5),
        new Line(5, 5, 5, 20), new Line(5, 20, 0, 20), new Line(0, 20, 0, 0),
    ];

    // The detail lies within the part's bounds, and off the part.
    [Fact]
    public void ADetailInAPartsNotch_DoesNotSpeakForThePart()
    {
        List<Entity> sheet = [.. Notched, .. Rectangle(10, 10, 4, 4)];
        var detail = Across(10, 14, 0.5, y: 10);
        var part = DrawingViews.Find(sheet, detail.ModelPoints.ToList()).Views[0];

        var check = On(DimensionCheck.Run([detail], sheet), part, sheet);

        Assert.Empty(check.Findings);
        Assert.Null(check.FullSizeFactor);
    }

    // Drawn standing on the notch's edge, so its dimension measures the part's edge too.
    [Fact]
    public void ADetailTouchingThePart_DoesNotSpeakForThePart_AndStaysFlagged()
    {
        List<Entity> sheet = [.. Notched, .. Rectangle(10, 5, 4, 4)];
        var detail = Across(10, 14, 0.5, y: 5);
        var part = DrawingViews.Find(sheet, []).Views[0];

        var check = On(DimensionCheck.Run([detail], sheet), part, sheet);

        Assert.Null(check.FullSizeFactor);
        Assert.Equal(1, check.Issues);

        // The part's own dimension settles it.
        SourceDimension[] both = [Across(0, 20, 2), Across(10, 14, 2, y: 5)];
        Assert.Equal(2, On(DimensionCheck.Run(both, sheet), part, sheet).FullSizeFactor);
    }

    // The overall length, to the sharp corner drawn outside the fillet.
    [Fact]
    public void AWrongLengthToAPointJustOffThePart_StaysFlagged()
    {
        List<Entity> sheet =
        [
            new Line(0, 0, 9, 0), new Arc(new Vector(9, 1), 1, -System.Math.PI / 2, 0, false),
            new Line(10, 1, 10, 4), new Line(10, 4, 0, 4), new Line(0, 4, 0, 0),
            new Line(9.3, 0, 10, 0), new Line(10, 0, 10, 0.7),
        ];
        var part = DrawingViews.Find(sheet, []).Views[0];

        var check = DimensionCheck.Run([Across(0, 10, text: "10.50")], sheet);

        Assert.Equal(1, On(check, part, sheet).Differing);
    }

    // Between two sharp corners, neither of them on the part. Dropped, a half-size part would be
    // cut at half size with nothing flagged.
    [Fact]
    public void ALengthWithBothEndsOffThePart_StaysFlagged_ButDoesNotScaleIt()
    {
        List<Entity> sheet =
        [
            new Line(1, 0, 9, 0), new Arc(new Vector(9, 1), 1, -System.Math.PI / 2, 0, false),
            new Line(10, 1, 10, 4), new Line(10, 4, 0, 4), new Line(0, 4, 0, 1),
            new Arc(new Vector(1, 1), 1, System.Math.PI, 1.5 * System.Math.PI, false),
            new Line(9.3, 0, 10, 0), new Line(10, 0, 10, 0.7),
            new Line(0, 0, 0.7, 0), new Line(0, 0, 0, 0.7),
        ];
        var part = DrawingViews.Find(sheet, []).Views[0];

        var half = On(DimensionCheck.Run([Across(0, 10, 2)], sheet), part, sheet);
        Assert.Equal(1, half.Issues);
        Assert.Null(half.FullSizeFactor);

        var wrong = On(DimensionCheck.Run([Across(0, 10, text: "10.50")], sheet), part, sheet);
        Assert.Equal(1, wrong.Differing);
    }

    // Both are measured on the part from a point that is off it.
    [Fact]
    public void WrongValuesMeasuredFromOffThePart_StayFlagged()
    {
        var center = new Vector(5, -20);
        var radius = center.DistanceTo(new Vector(10, 4));
        List<Entity> sheet =
        [
            new Line(0, 4, 0, 0), new Line(0, 0, 10, 0), new Line(10, 0, 10, 4),
            new Arc(center, radius, System.Math.Atan2(24, 5), System.Math.Atan2(24, -5), false),
            new Circle(3, 0.5, 0.25),
        ];
        SourceDimension[] wrong =
        [
            new()
            {
                Kind = SourceDimensionKind.Radius,
                First = center,
                Second = new Vector(5, -20 + radius),
                Text = "R30.0",
            },
            new() { First = new Vector(0, 0), Second = new Vector(3, -0.1), Text = "3.50" },
        ];
        var part = DrawingViews.Find(sheet, []).Views[0];

        Assert.Equal(2, On(DimensionCheck.Run(wrong, sheet), part, sheet).Differing);
    }

    // Millimeters on an inch drawing at half or double size.
    [Theory]
    [InlineData(2 * 25.4)]
    [InlineData(25.4 / 2)]
    [InlineData(1 / 50.8)]
    [InlineData(254)]
    [InlineData(48 * 25.4)]
    [InlineData(100 * 25.4)]
    public void AScaleMixedWithAChangeOfUnits_GivesNone(double factor) =>
        Assert.Null(Check(Across(0, 10, factor), Hole(factor)).FullSizeFactor);

    [Fact]
    public void NoDrawingScale_LooksLikeAChangeOfUnits()
    {
        var scales = Enumerable.Range(2, 23).Select(n => (double)n)
            .Concat([1.25, 1.5, 1.6, 1.75, 2.5, 8 / 3.0, 3.5, 4 / 3.0])
            .Concat([25, 30, 32, 36, 40, 48, 50, 60, 64, 72, 80, 96, 100, 120, 128, 192, 200])
            .SelectMany(scale => new[] { scale, 1 / scale });

        Assert.All(
            scales, scale => Assert.NotNull(Check(Across(0, 10, scale)).FullSizeFactor));
    }

    // Its style says half size, and the number CAD drew is the size of the line itself.
    [Fact]
    public void ANumberDrawnAtFullSize_GivesNone()
    {
        var drawn = new SourceDimension
        {
            First = new Vector(0, 4),
            Second = new Vector(10, 4),
            Scale = 2,
            DrawnText = "10.00",
        };

        Assert.Null(Check(Across(0, 10, 2), Hole(2), drawn).FullSizeFactor);
    }
}
