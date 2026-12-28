using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.Tests.Dimensions;

/// <summary>
/// An ordinate dimension states how far a feature is from a datum along X or Y. It is compared
/// like a linear one once its feature is on the geometry and its datum is a place of the
/// geometry too.
/// </summary>
public class OrdinateDimensionTests
{
    private const double AlongX = 0;
    private const double AlongY = System.Math.PI / 2;

    // A 10 x 4 plate with a 1.5 diameter hole at (3, 2).
    private static readonly List<Entity> Plate =
    [
        new Line(0, 0, 10, 0),
        new Line(10, 0, 10, 4),
        new Line(10, 4, 0, 4),
        new Line(0, 4, 0, 0),
        new Circle(3, 2, 0.75),
    ];

    private static readonly Vector Corner = new(0, 0);
    private static readonly Vector HoleCenter = new(3, 2);

    private static SourceDimension Ordinate(
        Vector datum, Vector feature, double direction, string text = null) => new()
        {
            Kind = SourceDimensionKind.Ordinate,
            First = datum,
            Second = feature,
            Direction = direction,
            Text = text,
        };

    private static DimensionFinding Check(SourceDimension dimension) =>
        Assert.Single(DimensionCheck.Run([dimension], Plate).Findings);

    // The finding for the first dimension, checked as one of a set.
    private static DimensionFinding CheckFirst(params SourceDimension[] set) =>
        DimensionCheck.Run(set, Plate).Findings[0];

    private static readonly Vector TopLeft = new(0, 4);
    private static readonly Vector TopRight = new(10, 4);

    [Theory]
    [InlineData(AlongX, "3.00", 3)]
    [InlineData(AlongY, "2.00", 2)]
    [InlineData(AlongX, null, 3)]
    public void ValueTheFeatureIsFromTheDatum_Matches(double direction, string text, double size)
    {
        var finding = Check(Ordinate(Corner, HoleCenter, direction, text));

        Assert.Equal(DimensionStatus.Matches, finding.Status);
        Assert.Equal(size, finding.Measured.Value, 9);
    }

    [Fact]
    public void ValueTheFeatureIsNotFromTheDatum_Differs()
    {
        var zero = Ordinate(Corner, Corner, AlongY, "0");

        var finding = CheckFirst(Ordinate(Corner, HoleCenter, AlongY, "2.25"), zero);

        Assert.Equal(DimensionStatus.Differs, finding.Status);
        Assert.Equal("2.25", finding.Says);
        Assert.Equal("2.000", finding.MeasuredText);
    }

    [Fact]
    public void FeatureOnTheFarSideOfTheDatum_MeasuresTheDistance()
    {
        var finding = Check(Ordinate(new Vector(10, 4), HoleCenter, AlongX, "7.00"));

        Assert.Equal(DimensionStatus.Matches, finding.Status);
    }

    [Theory]
    [InlineData("0")]
    [InlineData(".00")]
    public void ZeroAtTheDatumItself_Matches(string text)
    {
        var finding = Check(Ordinate(Corner, new Vector(0, 4), AlongX, text));

        Assert.Equal(DimensionStatus.Matches, finding.Status);
        Assert.Equal(0, finding.Measured.Value, 9);
    }

    // CAD starts the leader past the hole's edge, in line with its center.
    [Fact]
    public void HoleLocatedFromAPointInLineWithItsCenter_IsCompared()
    {
        var above = new Vector(3, 2.9);

        Assert.Equal(
            DimensionStatus.Matches, Check(Ordinate(Corner, above, AlongX, "3.00")).Status);
        Assert.Equal(
            DimensionCheck.OffGeometry, Check(Ordinate(Corner, above, AlongY, "2.00")).Reason);
    }

    [Fact]
    public void FeatureOffTheGeometry_IsNotVerifiedAndNeverDiffers()
    {
        var finding = Check(Ordinate(Corner, new Vector(5, 2.3), AlongX, "9.99"));

        Assert.Equal(DimensionStatus.NotVerified, finding.Status);
        Assert.Equal(DimensionCheck.OffGeometry, finding.Reason);
    }

    // The file's origin was left at a border corner, 5 left of and 3 below the plate, and the
    // values were typed from the plate's corner. Nothing in the set shows where that is.
    private static readonly Vector Stale = new(-5, -3);

    [Fact]
    public void TypedValueOffAStoredOriginNothingShows_IsNotVerifiedAndNeverDiffers()
    {
        var finding = CheckFirst(
            Ordinate(Stale, HoleCenter, AlongX, "3.00"),
            Ordinate(Stale, TopRight, AlongX, "10.00"));

        Assert.Equal(DimensionStatus.NotVerified, finding.Status);
        Assert.Equal(DimensionCheck.NoDatum, finding.Reason);
    }

    [Fact]
    public void TypedValueThatAgreesWithTheStoredOrigin_MatchesWithoutAZero()
    {
        var finding = Check(Ordinate(Corner, HoleCenter, AlongX, "3.00"));

        Assert.Equal(DimensionStatus.Matches, finding.Status);
    }

    [Fact]
    public void ZeroDimension_ShowsWhereItsSetMeasuresFrom()
    {
        var zero = Ordinate(Stale, TopLeft, AlongX, "0");

        var right = CheckFirst(Ordinate(Stale, HoleCenter, AlongX, "3.00"), zero);
        var wrong = CheckFirst(Ordinate(Stale, HoleCenter, AlongX, "3.50"), zero);

        Assert.Equal(DimensionStatus.Matches, right.Status);
        Assert.Equal(3, right.Measured.Value, 9);
        Assert.Equal(DimensionStatus.Differs, wrong.Status);
    }

    [Fact]
    public void ZeroDimension_AnchorsItsOwnAxisAndOriginOnly()
    {
        // An origin as far left as it is down, so only the axis tells the two sets apart.
        var origin = new Vector(-5, -5);
        var zeroAlongY = Ordinate(origin, Corner, AlongY, "0");
        var zeroOfAnotherSet = Ordinate(new Vector(40, 40), TopLeft, AlongX, "0");

        var finding = CheckFirst(
            Ordinate(origin, HoleCenter, AlongX, "3.00"), zeroAlongY, zeroOfAnotherSet);

        Assert.Equal(DimensionCheck.NoDatum, finding.Reason);
    }

    [Fact]
    public void TwoZerosAtDifferentPlaces_ShowNothing()
    {
        var finding = CheckFirst(
            Ordinate(Stale, HoleCenter, AlongX, "3.00"),
            Ordinate(Stale, TopLeft, AlongX, "0"),
            Ordinate(Stale, TopRight, AlongX, "0"));

        Assert.Equal(DimensionCheck.NoDatum, finding.Reason);
    }

    [Fact]
    public void UntypedValueInTheSet_ShowsTheStoredOriginIsLive()
    {
        var untyped = Ordinate(Corner, TopRight, AlongX);

        var finding = CheckFirst(Ordinate(Corner, HoleCenter, AlongX, "3.50"), untyped);

        Assert.Equal(DimensionStatus.Differs, finding.Status);
    }

    [Fact]
    public void UntypedValueAndAZeroElsewhere_ShowNothing()
    {
        var finding = CheckFirst(
            Ordinate(Stale, HoleCenter, AlongX, "3.00"),
            Ordinate(Stale, TopRight, AlongX),
            Ordinate(Stale, TopLeft, AlongX, "0"));

        Assert.Equal(DimensionCheck.NoDatum, finding.Reason);
    }

    [Fact]
    public void ThreeTypedValuesOffAStaleOrigin_AreNotAViewDrawnToAScale()
    {
        // Typed 1, 1.5 and 5 from the plate's corner; from the stale origin they measure 6,
        // 8 and 15.
        var result = DimensionCheck.Run(
            [
                Ordinate(Stale, new Vector(1, 0), AlongX, "1.000"),
                Ordinate(Stale, HoleCenter, AlongX, "3.000"),
                Ordinate(Stale, TopRight, AlongX, "10.000"),
            ],
            Plate.Append(new Line(1, 0, 1, 4)).ToList());

        Assert.Empty(result.Scales);
        Assert.All(result.Findings, f => Assert.Equal(DimensionStatus.NotVerified, f.Status));
    }

    [Fact]
    public void AxesTurnedFromXAndY_AreNotVerifiedAndNeverDiffer()
    {
        var finding = Check(Ordinate(Corner, HoleCenter, System.Math.PI / 6, "9.99"));

        Assert.Equal(DimensionStatus.NotVerified, finding.Status);
        Assert.Equal(DimensionCheck.TurnedAxes, finding.Reason);
    }

    [Fact]
    public void AxesTurnedAQuarter_MeasureAlongTheOtherAxis()
    {
        var finding = Check(Ordinate(Corner, HoleCenter, -System.Math.PI / 2, "2.00"));

        Assert.Equal(DimensionStatus.Matches, finding.Status);
    }

    [Fact]
    public void NoteTypedOverAnOrdinate_IsNotVerifiedAndNeverDiffers()
    {
        var finding = Check(Ordinate(Corner, HoleCenter, AlongX, "SEE NOTE"));

        Assert.Equal(DimensionStatus.NotVerified, finding.Status);
        Assert.Equal(DimensionCheck.NotAValue, finding.Reason);
    }

    [Fact]
    public void OrdinatesOfAViewDrawnToAScale_MatchAtThatScale()
    {
        var result = DimensionCheck.Run(
            [
                Ordinate(Corner, HoleCenter, AlongX, "6.00"),
                Ordinate(Corner, HoleCenter, AlongY, "4.00"),
                Ordinate(Corner, new Vector(10, 4), AlongX, "20.00"),
                Ordinate(Corner, Corner, AlongX, "0"),
                Ordinate(Corner, Corner, AlongY, "0"),
            ],
            Plate
        );

        Assert.Equal(0, result.Differing);
        Assert.Equal("1:2", Assert.Single(result.Scales).Label);
    }

    [Fact]
    public void Ordinate_GivesExtractPartNoPoints()
    {
        Assert.Empty(Ordinate(Corner, HoleCenter, AlongX).ModelPoints);
    }
}
