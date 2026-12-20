using OpenNest.CNC;
using OpenNest.Engine.Jobs;
using static OpenNest.Engine.Tests.NestingEngines.JobBuilder;

namespace OpenNest.Engine.Tests.Jobs;

public class OrientationMixTests
{
    private const double Half = System.Math.PI;
    private const double Quarter = System.Math.PI / 2;

    /// <summary>A 10 x 4 plate with a 1 x 1 square hole near its left end.</summary>
    private static Program PlateWithHole()
    {
        var p = new Program();
        p.MoveTo(0, 0); p.LineTo(10, 0); p.LineTo(10, 4); p.LineTo(0, 4); p.LineTo(0, 0);
        p.MoveTo(1, 1.5); p.LineTo(1, 2.5); p.LineTo(2, 2.5); p.LineTo(2, 1.5); p.LineTo(1, 1.5);
        return p;
    }

    private static PartGeometrySnapshot Snapshot(Program program) => PartGeometrySnapshot.FromProgram(program);

    [Fact]
    public void PlainRectangleTurnedHalfATurnLiesTheSameWay()
    {
        var rectangle = Snapshot(NestingEngines.Shapes.Rectangle(10, 4));
        Assert.Equal(OrientationMix.ClassOf(rectangle, 0), OrientationMix.ClassOf(rectangle, Half));
        Assert.NotEqual(OrientationMix.ClassOf(rectangle, 0), OrientationMix.ClassOf(rectangle, Quarter));
    }

    [Fact]
    public void SquareTurnedAQuarterLiesTheSameWay()
    {
        var square = Snapshot(NestingEngines.Shapes.Rectangle(5, 5));
        Assert.Equal(OrientationMix.ClassOf(square, 0), OrientationMix.ClassOf(square, Quarter));
        Assert.Equal(OrientationMix.ClassOf(square, 0), OrientationMix.ClassOf(square, -Quarter));
    }

    [Fact]
    public void OffCenterHoleMakesTheHalfTurnATurnedCopy()
    {
        var plate = Snapshot(PlateWithHole());
        Assert.NotEqual(OrientationMix.ClassOf(plate, 0), OrientationMix.ClassOf(plate, Half));
        // The same rotation, however it is written, is the same class.
        Assert.Equal(OrientationMix.ClassOf(plate, Half), OrientationMix.ClassOf(plate, -Half));
        Assert.Equal(OrientationMix.ClassOf(plate, 0), OrientationMix.ClassOf(plate, 2 * System.Math.PI));
    }

    [Fact]
    public void TurnedCountsCopiesOutsideEachTypesMostCommonOrientation()
    {
        var plate = Snapshot(PlateWithHole());
        var rectangle = Snapshot(NestingEngines.Shapes.Rectangle(10, 4));
        var turned = OrientationMix.Turned(new[]
        {
            (plate, 0.0), (plate, 0.0), (plate, 0.0), (plate, Half), (plate, Quarter),
            // Half a turn changes nothing on a plain rectangle.
            (rectangle, 0.0), (rectangle, Half), (rectangle, Half),
        });
        Assert.Equal(2, turned);
    }

    [Fact]
    public void WholeJobTurnedSumsTheSheets()
    {
        var parts = new[] { Part("plate", PlateWithHole(), 2) };
        var stock = new[] { Stock("sheet", 20, 40) };
        var result = new NestJobResultBuilder(Job(parts, stock), null);
        result.AddSheet(stock[0], new[] { ("plate", 1.0, 1.0, 0.0), ("plate", 25.0, 15.0, Half) });

        Assert.Equal(1, OrientationMix.Turned(Job(parts, stock), result.Build(NestJobStopReason.Completed)));
    }
}
