using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.Tests.Dimensions;

public class DimensionCheckTests
{
    // A 10 x 4 plate with a 1.5 diameter hole and a rounded corner.
    private static readonly List<Entity> Plate =
    [
        new Line(0, 0, 10, 0),
        new Line(10, 0, 10, 4),
        new Line(10, 4, 0, 4),
        new Line(0, 4, 0, 0),
        new Circle(3, 2, 0.75),
        new Arc(8, 2, 0.5, 0, System.Math.PI / 2),
    ];

    private static SourceDimension Width(string text = null, double scale = 1) => new()
    {
        Kind = SourceDimensionKind.Linear,
        First = new Vector(0, 0),
        Second = new Vector(10, 0),
        Text = text,
        Scale = scale,
    };

    private static DimensionFinding Check(SourceDimension dimension, List<Entity> geometry = null) =>
        Assert.Single(DimensionCheck.Run([dimension], geometry ?? Plate).Findings);

    [Fact]
    public void UntypedDimensionOnTheGeometry_Matches()
    {
        var finding = Check(Width());

        Assert.Equal(DimensionStatus.Matches, finding.Status);
        Assert.Equal(10, finding.Measured.Value, 9);
        Assert.Equal("10.000", finding.Says);
    }

    [Theory]
    [InlineData("10.00", 1, DimensionStatus.Matches)]
    [InlineData("254.0 10.00", 1, DimensionStatus.Matches)]
    [InlineData("20.00", 2, DimensionStatus.Matches)]
    [InlineData("9.75", 1, DimensionStatus.NotVerified)]
    [InlineData("10.00", 2, DimensionStatus.NotVerified)]
    public void UntypedDimension_MatchesOnlyWhenTheNumberDrawnIsMeasured(
        string drawn, double scale, DimensionStatus expected)
    {
        var finding = Check(new SourceDimension
        {
            Kind = SourceDimensionKind.Linear,
            First = new Vector(0, 0),
            Second = new Vector(10, 0),
            DrawnText = drawn,
            Scale = scale,
        });

        Assert.Equal(expected, finding.Status);
        Assert.Equal(10 * scale, finding.Measured.Value, 9);
        Assert.Equal(
            expected == DimensionStatus.Matches ? null : DimensionCheck.NotAsDrawn, finding.Reason);
    }

    [Theory]
    [InlineData("3.00", DimensionStatus.Matches)]
    [InlineData("4.00", DimensionStatus.Matches)]
    [InlineData("5.00", DimensionStatus.Matches)]
    [InlineData("6.00", DimensionStatus.NotVerified)]
    public void UntypedAlignedDimension_MayDrawItsHorizontalOrVerticalDistance(
        string drawn, DimensionStatus expected)
    {
        var slope = new List<Entity> { new Line(0, 0, 3, 4) };
        var finding = Check(new SourceDimension
        {
            Kind = SourceDimensionKind.Aligned,
            First = new Vector(0, 0),
            Second = new Vector(3, 4),
            DrawnText = drawn,
        }, slope);

        Assert.Equal(expected, finding.Status);
    }

    [Fact]
    public void TypedValueTheGeometryDoesNotMeasure_Differs()
    {
        var finding = Check(Width("10.25"));

        Assert.Equal(DimensionStatus.Differs, finding.Status);
        Assert.True(finding.IsDiscrepancy);
        Assert.Equal("10.25", finding.Says);
        Assert.Equal("10.000", finding.MeasuredText);
    }

    [Fact]
    public void TypedValueTheGeometryRoundsTo_Matches()
    {
        Assert.Equal(DimensionStatus.Matches, Check(Width("10.0")).Status);
    }

    [Fact]
    public void DifferingValueMarkedNotToScale_IsItsOwnStatus()
    {
        var finding = Check(Width("180.00 NTS"));

        Assert.Equal(DimensionStatus.NotToScale, finding.Status);
        Assert.True(finding.IsDiscrepancy);
    }

    [Fact]
    public void MatchingValueMarkedNotToScale_Matches()
    {
        Assert.Equal(DimensionStatus.Matches, Check(Width("10.00 NTS")).Status);
    }

    [Fact]
    public void ReferenceDimension_IsStillCompared()
    {
        var finding = Check(Width("(29.500)"));

        Assert.Equal(DimensionStatus.Differs, finding.Status);
        Assert.True(finding.IsReference);
    }

    [Fact]
    public void StyleScale_IsAppliedToTheMeasurement()
    {
        var finding = Check(Width("20.00", scale: 2));

        Assert.Equal(DimensionStatus.Matches, finding.Status);
        Assert.Equal(20, finding.Measured.Value, 9);
    }

    [Fact]
    public void LinearDimension_MeasuresAlongItsDirectionOnly()
    {
        var diagonal = new SourceDimension
        {
            Kind = SourceDimensionKind.Linear,
            First = new Vector(0, 0),
            Second = new Vector(10, 4),
            Direction = System.Math.PI / 2,
            Text = "4.00",
        };

        Assert.Equal(DimensionStatus.Matches, Check(diagonal).Status);
    }

    [Fact]
    public void AlignedDimension_MeasuresTheStraightDistance()
    {
        var diagonal = new SourceDimension
        {
            Kind = SourceDimensionKind.Aligned,
            First = new Vector(0, 0),
            Second = new Vector(10, 4),
            Text = "10.77",
        };

        var finding = Check(diagonal);

        Assert.Equal(DimensionStatus.Matches, finding.Status);
        Assert.Equal(System.Math.Sqrt(116), finding.Measured.Value, 9);
    }

    [Theory]
    [InlineData("10.00", DimensionStatus.Matches)]
    [InlineData("4.00", DimensionStatus.Matches)]
    [InlineData("9.00", DimensionStatus.Differs)]
    public void AlignedDimensionTypedWithItsAxisDistance_Matches(string text, DimensionStatus status)
    {
        var diagonal = new SourceDimension
        {
            Kind = SourceDimensionKind.Aligned,
            First = new Vector(0, 0),
            Second = new Vector(10, 4),
            Text = text,
        };

        Assert.Equal(status, Check(diagonal).Status);
    }

    [Fact]
    public void LinearDimensionTypedWithAnotherAxisDistance_Differs()
    {
        var diagonal = new SourceDimension
        {
            Kind = SourceDimensionKind.Linear,
            First = new Vector(0, 0),
            Second = new Vector(10, 4),
            Text = "4.00",
        };

        Assert.Equal(DimensionStatus.Differs, Check(diagonal).Status);
    }

    [Fact]
    public void PointOffTheGeometry_IsNotVerified()
    {
        var floating = new SourceDimension
        {
            Kind = SourceDimensionKind.Linear,
            First = new Vector(0, 0),
            Second = new Vector(10.05, 0),
            Text = "12.00",
        };

        var finding = Check(floating);

        Assert.Equal(DimensionStatus.NotVerified, finding.Status);
        Assert.Equal(DimensionCheck.OffGeometry, finding.Reason);
        Assert.Null(finding.Measured);
        Assert.False(finding.IsDiscrepancy);
    }

    [Fact]
    public void PointOnAnEdgeOrACenter_IsOnTheGeometry()
    {
        var edgeToCenter = new SourceDimension
        {
            Kind = SourceDimensionKind.Linear,
            First = new Vector(0, 2),
            Second = new Vector(3, 2),
            Text = "3.00",
        };

        Assert.Equal(DimensionStatus.Matches, Check(edgeToCenter).Status);
    }

    [Theory]
    [InlineData(SourceDimensionKind.Radius, "R.75", DimensionStatus.Matches)]
    [InlineData(SourceDimensionKind.Radius, "R.786", DimensionStatus.Differs)]
    [InlineData(SourceDimensionKind.Diameter, "%%c1.50", DimensionStatus.Matches)]
    [InlineData(SourceDimensionKind.Diameter, "%%c1.75", DimensionStatus.Differs)]
    public void RadialDimension_MeasuresTheCurveAtItsCenter(
        SourceDimensionKind kind, string text, DimensionStatus status)
    {
        var radial = new SourceDimension
        {
            Kind = kind,
            First = new Vector(3, 2),
            Second = new Vector(3.75, 2),
            Text = text,
        };

        Assert.Equal(status, Check(radial).Status);
    }

    [Fact]
    public void RadialDimensionOnAnArc_MeasuresTheArc()
    {
        var radial = new SourceDimension
        {
            Kind = SourceDimensionKind.Radius,
            First = new Vector(8, 2),
            Second = new Vector(8.5, 2),
        };

        var finding = Check(radial);

        Assert.Equal(DimensionStatus.Matches, finding.Status);
        Assert.Equal(0.5, finding.Measured.Value, 9);
    }

    // The plate's hole is at (3, 2) with a radius of 0.75. CAD starts the line of a dimension to
    // it short of its center mark or past the hole's edge, straight below the center.
    private static SourceDimension HoleFromLeftEdge(Vector startsAt, string text) => new()
    {
        Kind = SourceDimensionKind.Linear,
        First = new Vector(0, 0),
        Second = startsAt,
        Text = text,
    };

    [Theory]
    [InlineData(3, 1.6)]
    [InlineData(3, 1.15)]
    [InlineData(3, 0.2)]
    [InlineData(3, 3.8)]
    public void HoleLocatedFromAPointInLineWithItsCenter_IsCompared(double x, double y)
    {
        var right = Check(HoleFromLeftEdge(new Vector(x, y), "3.00"));
        var wrong = Check(HoleFromLeftEdge(new Vector(x, y), "3.25"));

        Assert.Equal(DimensionStatus.Matches, right.Status);
        Assert.Equal(3, right.Measured.Value, 9);
        Assert.Equal(DimensionStatus.Differs, wrong.Status);
    }

    [Theory]
    [InlineData(3.002, 1.15)]
    [InlineData(3, 0.1)]
    [InlineData(3, 3.9)]
    public void PointBesideTheCenterLineOrFarFromTheHole_IsNotVerified(double x, double y)
    {
        var finding = Check(HoleFromLeftEdge(new Vector(x, y), "3.25"));

        Assert.Equal(DimensionStatus.NotVerified, finding.Status);
        Assert.Equal(DimensionCheck.OffGeometry, finding.Reason);
    }

    // Measuring up, a point below the hole is at no height of the hole's.
    [Fact]
    public void PointInLineTheOtherWay_IsNotVerified()
    {
        var height = new SourceDimension
        {
            Kind = SourceDimensionKind.Linear,
            First = new Vector(0, 0),
            Second = new Vector(3, 1.15),
            Direction = System.Math.PI / 2,
            Text = "2.00",
        };

        Assert.Equal(DimensionStatus.NotVerified, Check(height).Status);
    }

    [Fact]
    public void ArcLocatedFromAPointInLineWithItsCenter_IsCompared()
    {
        Assert.Equal(
            DimensionStatus.Matches, Check(HoleFromLeftEdge(new Vector(8, 1.4), "8.00")).Status);
    }

    [Fact]
    public void RadialDimensionWhosePointIsOffTheCurve_IsNotVerified()
    {
        var radial = new SourceDimension
        {
            Kind = SourceDimensionKind.Diameter,
            First = new Vector(3, 2),
            Second = new Vector(4, 2),
            Text = "%%c2.00",
        };

        var finding = Check(radial);

        Assert.Equal(DimensionStatus.NotVerified, finding.Status);
        Assert.Equal(DimensionCheck.NoCurve, finding.Reason);
    }

    [Fact]
    public void NoteTypedOverADimension_IsNotVerifiedAndNeverDiffers()
    {
        var finding = Check(Width("11 GA."));

        Assert.Equal(DimensionStatus.NotVerified, finding.Status);
        Assert.Equal(DimensionCheck.NotAValue, finding.Reason);
        Assert.Equal("11 GA.", finding.Says);
    }

    [Fact]
    public void Angles_AreNotVerified()
    {
        var angle = new SourceDimension { Kind = SourceDimensionKind.Angular, Text = "45" };

        var finding = Check(angle);

        Assert.Equal(DimensionStatus.NotVerified, finding.Status);
        Assert.Equal(DimensionCheck.AngleNotChecked, finding.Reason);
    }

    [Fact]
    public void DimensionOutsideModelSpace_IsNotVerified()
    {
        var inBlock = new SourceDimension
        {
            Kind = SourceDimensionKind.Linear,
            First = new Vector(0, 0),
            Second = new Vector(10, 0),
            Text = "12.00",
            Space = "DETAIL-A",
        };

        var finding = Check(inBlock);

        Assert.Equal(DimensionStatus.NotVerified, finding.Status);
        Assert.Equal(DimensionCheck.NotImported("DETAIL-A"), finding.Reason);
    }

    [Fact]
    public void Result_CountsVerifiedDifferingAndNotVerified()
    {
        var result = DimensionCheck.Run(
            [Width(), Width("10.25"), Width("180 NTS"), Width("SEE NOTE")],
            Plate
        );

        Assert.Equal(3, result.Verified);
        Assert.Equal(2, result.Differing);
        Assert.Equal(1, result.NotVerified);
    }

    [Fact]
    public void NothingVerified_IsNotAClearResult()
    {
        var result = DimensionCheck.Run([Width("SEE NOTE")], Plate);

        Assert.Equal(0, result.Verified);
        Assert.Equal(0, result.Differing);
        Assert.Equal(0, DimensionCheckResult.None.Verified);
    }

    [Theory]
    [InlineData(SourceDimensionKind.Linear, null, 2)]
    [InlineData(SourceDimensionKind.Diameter, null, 2)]
    [InlineData(SourceDimensionKind.Angular, null, 0)]
    [InlineData(SourceDimensionKind.Ordinate, null, 0)]
    [InlineData(SourceDimensionKind.Linear, "DETAIL-A", 0)]
    public void ModelPoints_AreOnlyThePointsReadInModelCoordinates(
        SourceDimensionKind kind, string space, int points)
    {
        var dimension = new SourceDimension
        {
            Kind = kind,
            First = new Vector(1, 2),
            Second = new Vector(3, 4),
            Space = space,
        };

        Assert.Equal(points, dimension.ModelPoints.Count());
    }
}
