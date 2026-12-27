using OpenNest.CNC;
using OpenNest.Engine.Jobs;
using OpenNest.Geometry;
using TestShapes = OpenNest.Engine.Tests.NestingEngines.Shapes;

namespace OpenNest.Engine.Tests.Jobs;

/// <summary>At part spacing 0 parts may share an edge: the layout check judges contact on their
/// true contours, not on outlines rounded to a 1e-4 grid, and still rejects shared material.
/// </summary>
public class NestLayoutCheckZeroSpacingTests
{
    private static readonly Program TiltedSquare =
        TestShapes.Polyline((0, 0), (1, 2), (-1, 3), (-2, 1));

    private static bool IsAccepted(Program program, double spacing,
        params (double X, double Y, double Rotation)[] poses)
    {
        var job = new NestJob(
            new[] { new NestJobPart("p", PartGeometrySnapshot.FromProgram(program), poses.Length) },
            new[] { new NestPlateStock("sheet", new Size(48, 96), partSpacing: spacing) });
        var placements = poses.Select((pose, i) =>
            new NestJobPlacement("p", i, pose.X, pose.Y, pose.Rotation)).ToList();
        var result = new NestJobResult(NestJobStatus.Complete, NestJobStopReason.Completed,
            new[] { new NestJobPlateResult(0, job.Plates[0], placements) },
            Array.Empty<PartFulfillment>(), Array.Empty<StockUsage>());
        return NestLayoutCheck.Violations(job, result).Count == 0;
    }

    [Theory]
    [InlineData(1.09375, 0.53125)] // 1/32 in sizes, off the 1e-4 grid.
    [InlineData(1.015625, 0.515625)]
    [InlineData(1.23456, 0.98765)]
    [InlineData(40 / 25.4, 20 / 25.4)]
    public void AGridOfTouchingTagsPasses(double width, double height)
    {
        var poses = Enumerable.Range(0, 100)
            .Select(i => (i % 10 * width, i / 10 * height, 0.0)).ToArray();

        Assert.True(IsAccepted(TestShapes.Rectangle(width, height), 0, poses));
    }

    [Theory]
    [InlineData(0, true)]
    [InlineData(0.00015, false)]
    [InlineData(0.01, false)]
    public void TiltedSquaresTouchButDoNotOverlap(double depth, bool expected)
    {
        const double angle = 0.4636;
        // One side of the square, turned: the second square stands exactly beyond it.
        var step = new Vector(2, -1).Rotate(angle) * (1 - depth / System.Math.Sqrt(5));

        Assert.Equal(expected, IsAccepted(TiltedSquare, 0,
            (10, 10, angle), (10 + step.X, 10 + step.Y, angle)));
    }

    [Fact]
    public void RoundPartsMayTouch()
    {
        var disc = TestShapes.Disc(1);

        Assert.True(IsAccepted(disc, 0, (5, 5, 0), (5 + 2 * System.Math.Cos(0.7),
            5 + 2 * System.Math.Sin(0.7), 0)));
        Assert.False(IsAccepted(disc, 0, (5, 5, 0), (5 + 1.99 * System.Math.Cos(0.7),
            5 + 1.99 * System.Math.Sin(0.7), 0)));
    }

    [Fact]
    public void StackedAndCrossingPartsFail()
    {
        var bar = TestShapes.Rectangle(4.09375, 1.03125);

        Assert.False(IsAccepted(bar, 0, (5, 5, 0), (5, 5, 0)));
        Assert.False(IsAccepted(bar, 0, (5, 5, 0), (7, 4, System.Math.PI / 2)));
    }

    [Fact]
    public void ASpacingIsStillEnforced()
    {
        var tag = TestShapes.Rectangle(1.09375, 0.53125);

        Assert.True(IsAccepted(tag, 0.125, (5, 5, 0), (5 + 1.09375 + 0.125, 5, 0)));
        Assert.False(IsAccepted(tag, 0.125, (5, 5, 0), (5 + 1.09375 + 0.124, 5, 0)));
        Assert.False(IsAccepted(tag, 0.125, (5, 5, 0), (5 + 1.09375, 5, 0)));
    }
}
