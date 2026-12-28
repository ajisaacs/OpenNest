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
        Assert.Equal(2, check.On(View(0, dimensions)).FullSizeFactor);
        Assert.Equal(0.5, check.On(View(1, dimensions)).FullSizeFactor);
        // Looking at one view leaves the sheet's own result as it was.
        Assert.Equal(2, check.Scales.Count);
    }

    // Only the detail is dimensioned, so nothing tells the part's scale.
    [Fact]
    public void APartWithoutDimensions_GivesNone()
    {
        var check = Check(Across(20, 22, 0.5));

        Assert.Equal(0.5, check.FullSizeFactor);
        Assert.Null(check.On(View(0, Across(20, 22))).FullSizeFactor);
    }

    [Fact]
    public void ADimensionFromOneViewToAnother_IsOnNeither()
    {
        var check = Check(Across(0, 10, 2), Across(10, 20, 4));

        Assert.Equal(2, check.On(View(0, Across(0, 10))).FullSizeFactor);
        Assert.Empty(check.On(View(1, Across(0, 10))).Findings);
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

        Assert.Single(Check(ordinate).On(View(0, Across(0, 10))).Findings);
        Assert.Empty(Check(ordinate).On(View(1, Across(0, 10))).Findings);
    }
}
