using OpenNest.Converters;
using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.Tests.Dimensions;

/// <summary>
/// The dimension check once the drawing has been scaled or flipped: a 10 x 4 plate.
/// </summary>
public class DimensionCheckMovedTests
{
    private static readonly List<Entity> Plate =
    [
        new Line(0, 0, 10, 0), new Line(10, 0, 10, 4), new Line(10, 4, 0, 4), new Line(0, 4, 0, 0),
        new Circle(3, 2, 0.75),
    ];

    private static readonly Vector Origin = new(0, 0);

    private static SourceDimension Width(string text = null, double scale = 1, string drawn = null) => new()
    {
        Kind = SourceDimensionKind.Linear,
        First = new Vector(0, 0),
        Second = new Vector(10, 0),
        Text = text,
        DrawnText = drawn,
        Scale = scale,
    };

    private static SourceDimension Height(string text) => new()
    {
        Kind = SourceDimensionKind.Linear,
        First = new Vector(10, 0),
        Second = new Vector(10, 4),
        Direction = System.Math.PI / 2,
        Text = text,
    };

    private static SourceDimension Hole(string text) => new()
    {
        Kind = SourceDimensionKind.Diameter,
        First = new Vector(3, 2),
        Second = new Vector(3.75, 2),
        Text = text,
    };

    private static DimensionCheckResult Scaled(double factor, params SourceDimension[] dimensions) =>
        DimensionCheck.Run(dimensions, Plate).Moved(DrawingTransform.Scale(factor, Origin));

    [Fact]
    public void ScalingAHalfSizeView_ByWhatItsTextsImply_ClearsIt()
    {
        var before = DimensionCheck.Run([Width("20.00"), Height("8.00"), Hole("3.00")], Plate);
        Assert.Equal("1:2", Assert.Single(before.Scales).Label);

        var after = before.Moved(DrawingTransform.Scale(2, Origin));
        Assert.Equal(0, after.Issues);
        Assert.Equal(3, after.Verified);
        Assert.All(after.Findings, f => Assert.Equal((DimensionStatus.Matches, null), (f.Status, f.Scale)));
        Assert.Equal(20, after.Findings[0].Measured.Value, 9);
        Assert.Equal(new Vector(20, 0), after.Findings[0].Dimension.Second);
    }

    [Fact]
    public void ScalingAView_ByTheFactorItsStyleStates_ClearsIt()
    {
        var after = Scaled(2, Width("20.00", 2), Width(null, 2, "20.00"));

        Assert.Equal(0, after.Issues);
        Assert.All(after.Findings, f => Assert.Equal((DimensionStatus.Matches, null), (f.Status, f.Scale)));
    }

    // Too few to imply a scale by themselves, but the user has said what it is.
    [Fact]
    public void ScalingToTheTypedSize_ClearsTwoDifferingDimensions()
    {
        Assert.Equal(2, DimensionCheck.Run([Width("20.00"), Height("8.00")], Plate).Differing);
        Assert.Equal(0, Scaled(2, Width("20.00"), Height("8.00")).Issues);
    }

    [Fact]
    public void AWrongValue_StillDiffers_AndSaysTheNewSize()
    {
        var after = Scaled(2, Width("20.00"), Height("8.50"));

        Assert.Equal(1, after.Differing);
        Assert.Equal("8.000", after.Findings[1].MeasuredText);
    }

    // A style that states one scale, on a view drawn to another and resized to its typed size.
    [Fact]
    public void TheTypedSize_CountsBeforeTheStylesFactor()
    {
        var after = Scaled(4, Width("40.00", 2));
        Assert.Equal(0, after.Issues);
        Assert.Equal(40, after.Findings[0].Measured.Value, 9);

        // Turned over afterwards, it is still the resized drawing.
        Assert.Equal(0, after.Moved(DrawingTransform.Flip(Origin)).Issues);
    }

    [Fact]
    public void AWrongValueInAStatedScale_IsMeasuredAtThatScale()
    {
        var after = Scaled(2, Width("45.00", 4));

        Assert.Equal(1, after.Differing);
        Assert.Equal(40, after.Findings[0].Measured.Value, 9);
    }

    [Fact]
    public void ASlopeStatingItsHorizontalDistance_DoesSoAtTheNewSize()
    {
        var slope = new SourceDimension
        {
            Kind = SourceDimensionKind.Aligned,
            First = Origin,
            Second = new Vector(10, 4),
            Text = "20.00",
        };
        Assert.Equal(DimensionStatus.Matches, Scaled(2, slope).Findings[0].Status);
        Assert.Equal(0, Scaled(2, slope).Issues);
    }

    [Theory]
    [InlineData("10.00", null)]
    [InlineData(null, "10.00")]
    [InlineData(null, null)]
    public void ScalingAFullSizeDrawing_FlagsIt(string typed, string drawn)
    {
        var after = Scaled(2, Width(typed, 1, drawn));

        Assert.Equal("2:1", Assert.Single(after.Scales).Label);
        Assert.Equal(DimensionStatus.Matches, after.Findings[0].Status);
    }

    [Fact]
    public void ScalingBack_RestoresTheResult()
    {
        SourceDimension[] dimensions = [Width("10.00"), Height("4.10"), Width("20.0", 2), Hole("SEE NOTE"), Width("10.00", 2)];
        var before = DimensionCheck.Run(dimensions, Plate);
        var back = before.Moved(DrawingTransform.Scale(4, Origin)).Moved(DrawingTransform.Scale(0.25, Origin));

        Assert.Equal(
            before.Findings.Select(f => (f.Status, f.Scale, f.MeasuredText)),
            back.Findings.Select(f => (f.Status, f.Scale, f.MeasuredText)));
    }

    // Drawn in millimeters and dimensioned in them: in inches it is the same part.
    [Fact]
    public void ConvertingUnits_LeavesEveryResult_AndMovesItsPoints()
    {
        SourceDimension[] dimensions = [Width("10.00"), Height("4.50"), Hole("1.50")];
        var before = DimensionCheck.Run(dimensions, Plate);
        var after = before.Moved(DrawingTransform.ConvertUnits(1 / 25.4, Origin));

        Assert.Equal(
            before.Findings.Select(f => (f.Status, f.Scale, f.MeasuredText)),
            after.Findings.Select(f => (f.Status, f.Scale, f.MeasuredText)));
        Assert.Equal(10 / 25.4, after.Findings[0].Dimension.Second.X, 9);
    }

    [Fact]
    public void Flipping_LeavesEveryResult_AndMovesItsPoints()
    {
        var slope = new SourceDimension
        {
            Kind = SourceDimensionKind.Aligned,
            First = new Vector(0, 0),
            Second = new Vector(10, 4),
            Text = "4.00",
        };
        var elsewhere = new SourceDimension
        {
            Kind = SourceDimensionKind.Linear,
            First = new Vector(1, 1),
            Second = new Vector(2, 1),
            Space = "VIEW",
        };
        var before = DimensionCheck.Run([Width("10.25"), Height("4.00"), slope, elsewhere], Plate);
        var after = before.Moved(DrawingTransform.Flip(new Vector(5, 2)));

        Assert.Equal(
            before.Findings.Select(f => (f.Status, f.MeasuredText, f.Reason)),
            after.Findings.Select(f => (f.Status, f.MeasuredText, f.Reason)));
        Assert.Equal(new Vector(0, 4), after.Findings[1].Dimension.Second);
        Assert.Equal(new Vector(2, 1), after.Findings[3].Dimension.Second);
    }

    [Fact]
    public void AFileWithNoDimensions_HasNoneAfterScaling() =>
        Assert.Empty(DimensionCheckResult.None.Moved(DrawingTransform.Scale(2, Origin)).Findings);
}
