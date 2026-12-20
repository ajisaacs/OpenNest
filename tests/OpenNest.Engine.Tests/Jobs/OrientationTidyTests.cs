using OpenNest.CNC;
using OpenNest.Engine.Jobs;
using OpenNest.Geometry;
using static OpenNest.Engine.Tests.NestingEngines.JobBuilder;

namespace OpenNest.Engine.Tests.Jobs;

public class OrientationTidyTests
{
    private const double Half = System.Math.PI;
    private static readonly NestJobOptions OneWay = new() { PartOrientation = PartOrientation.OneWay };

    /// <summary>A 10 x 4 plate with a 1 x 1 square hole near its left end.</summary>
    private static Program PlateWithHole()
    {
        var p = new Program();
        p.MoveTo(0, 0); p.LineTo(10, 0); p.LineTo(10, 4); p.LineTo(0, 4); p.LineTo(0, 0);
        p.MoveTo(1, 1.5); p.LineTo(1, 2.5); p.LineTo(2, 2.5); p.LineTo(2, 1.5); p.LineTo(1, 1.5);
        return p;
    }

    /// <summary>A right triangle, 10 along X and 6 up Y.</summary>
    private static Program Triangle()
    {
        var p = new Program();
        p.MoveTo(0, 0); p.LineTo(10, 0); p.LineTo(0, 6); p.LineTo(0, 0);
        return p;
    }

    /// <summary>The placement putting <paramref name="part"/>'s box at <paramref name="x"/>,
    /// <paramref name="y"/>, turned 0 or a half turn.</summary>
    private static NestJobPlacement At(NestJobPart part, int instance, double x, double y, bool turned)
    {
        var box = JobPartGeometry.TryRead(part.Geometry)!.Bounds;
        return turned
            ? new NestJobPlacement(part.Id, instance, x + box.Right, y + box.Top, Half)
            : new NestJobPlacement(part.Id, instance, x - box.Left, y - box.Bottom, 0);
    }

    private static NestJobResult Result(NestJob job, params NestJobPlacement[] placements) =>
        new(NestJobStatus.Complete, NestJobStopReason.Completed,
            new[] { new NestJobPlateResult(0, job.Plates[0], placements) },
            job.Parts.Select(p => new PartFulfillment(p.Id, p.Quantity, p.Quantity, 0)),
            new[] { new StockUsage(job.Plates[0].Id, 1, null) });

    [Fact]
    public void TurnsACopyWithRoomBackToTheCommonOrientation()
    {
        var job = Job(new[] { Part("plate", PlateWithHole(), 4) }, new[] { Stock("sheet", 40, 40, 0.25) }, OneWay);
        var part = job.Parts[0];
        var result = Result(job,
            At(part, 0, 1, 1, false), At(part, 1, 1, 10, false), At(part, 2, 1, 20, false), At(part, 3, 20, 1, true));
        Assert.Equal(1, OrientationMix.Turned(job, result));

        var tidied = OrientationTidy.Apply(job, result);

        Assert.Equal(0, OrientationMix.Turned(job, tidied));
        Assert.Empty(NestLayoutCheck.Violations(job, tidied));
        var moved = tidied.Plates[0].Placements[3];
        var expected = At(part, 3, 20, 1, false);
        Assert.Equal(0, moved.Rotation);
        Assert.Equal(expected.X, moved.X, 9);
        Assert.Equal(expected.Y, moved.Y, 9);
        // Nothing else moves.
        Assert.Equal(result.Plates[0].Placements.Take(3), tidied.Plates[0].Placements.Take(3));
    }

    [Fact]
    public void LeavesNestedPairsTurned()
    {
        var job = Job(new[] { Part("triangle", Triangle(), 3) }, new[] { Stock("sheet", 40, 40, 0.1) }, OneWay);
        var part = job.Parts[0];
        // The second copy fills the first one's open half; turned back it would lie on it.
        var result = Result(job,
            At(part, 0, 1, 1, false), At(part, 1, 1.3, 1, true), At(part, 2, 20, 20, false));
        Assert.Empty(NestLayoutCheck.Violations(job, result));

        Assert.Same(result, OrientationTidy.Apply(job, result));
    }

    [Fact]
    public void DoesNothingUnlessTheJobKeepsPartsOneWay()
    {
        var job = Job(new[] { Part("plate", PlateWithHole(), 2) }, new[] { Stock("sheet", 40, 40, 0.25) });
        var part = job.Parts[0];
        var result = Result(job, At(part, 0, 1, 1, false), At(part, 1, 20, 1, true));

        Assert.Same(result, OrientationTidy.Apply(job, result));
    }

    [Fact]
    public void StaysOffTheSheetEdge()
    {
        // The copy's box sits against the right edge: turned back about its center it still fits,
        // so the pass needs no room beyond the box it had.
        var job = Job(new[] { Part("plate", PlateWithHole(), 2) }, new[] { Stock("sheet", 10, 30) }, OneWay);
        var part = job.Parts[0];
        var result = Result(job, At(part, 0, 0, 0, false), At(part, 1, 20, 6, true));

        var tidied = OrientationTidy.Apply(job, result);

        Assert.Equal(0, OrientationMix.Turned(job, tidied));
        Assert.Empty(NestLayoutCheck.Violations(job, tidied));
    }

    [Fact]
    public void NeverWidensTheSheetsUsedExtent()
    {
        var job = Job(new[] { Part("plate", PlateWithHole(), 4) }, new[] { Stock("sheet", 40, 60, 0.25) }, OneWay);
        var part = job.Parts[0];
        var box = JobPartGeometry.TryRead(part.Geometry)!.Bounds;
        // A quarter-turned copy stands beside three stacked ones; turned back it would only fit
        // reaching past them into the drop.
        var standing = new NestJobPlacement(part.Id, 3, 12 + box.Top, 1 - box.Left, System.Math.PI / 2);
        var result = Result(job,
            At(part, 0, 1, 1, false), At(part, 1, 1, 5.5, false), At(part, 2, 1, 10, false), standing);
        Assert.Empty(NestLayoutCheck.Violations(job, result));

        Assert.Same(result, OrientationTidy.Apply(job, result));
    }

    [Fact]
    public void EqualCountsGoToTheCopyPlacedFirst()
    {
        var job = Job(new[] { Part("plate", PlateWithHole(), 4) }, new[] { Stock("sheet", 40, 40, 0.25) }, OneWay);
        var part = job.Parts[0];
        var result = Result(job,
            At(part, 0, 1, 1, true), At(part, 1, 1, 10, true), At(part, 2, 20, 1, false), At(part, 3, 20, 10, false));

        var tidied = OrientationTidy.Apply(job, result);

        Assert.All(tidied.Plates[0].Placements, p => Assert.Equal(Half, p.Rotation));
    }

    [Fact]
    public void LeavesCommonLinePartnersAsTheyLie()
    {
        var job = Job(new[] { Part("plate", PlateWithHole(), 3) }, new[] { Stock("sheet", 40, 40, 0.25) }, OneWay);
        var part = job.Parts[0];
        var result = new NestJobResult(NestJobStatus.Complete, NestJobStopReason.Completed,
            new[]
            {
                new NestJobPlateResult(0, job.Plates[0],
                    new[] { At(part, 0, 1, 1, false), At(part, 1, 1, 10, false), At(part, 2, 20, 1, true) },
                    new[] { new NestJobCommonLine(0.1, new[] { 1, 2 }) }),
            },
            new[] { new PartFulfillment(part.Id, 3, 3, 0) },
            new[] { new StockUsage(job.Plates[0].Id, 1, null) });

        Assert.Same(result, OrientationTidy.Apply(job, result));
    }

    private sealed class FixedEngine(Func<NestJob, NestJobResult> solve) : INestingEngine
    {
        public NestJobResult Solve(NestJob job, IProgress<NestJobProgress>? progress = null,
            CancellationToken token = default) => solve(job);
    }

    [Theory]
    [InlineData(PartOrientation.Any, 1)]
    [InlineData(PartOrientation.OneWay, 0)]
    public void PipelineTurnsCopiesBackOnlyWhenAsked(PartOrientation orientation, int turned)
    {
        var drawing = new Drawing("plate", PlateWithHole());
        var engine = new FixedEngine(job =>
        {
            var part = job.Parts[0];
            return Result(job, At(part, 0, 1, 1, false), At(part, 1, 1, 10, false), At(part, 2, 20, 1, true));
        });

        var result = NestPipeline.Run(engine, "fixed", new NestPipelineRequest("fixed",
            new[] { new NestItem { Drawing = drawing, Quantity = 3 } },
            new[] { Stock("sheet", 40, 40, 0.25) },
            new NestJobOptions { PartOrientation = orientation }));

        Assert.True(result.IsValid, string.Join("; ", result.Violations));
        Assert.Equal(turned, OrientationMix.Turned(result.Job, result.Raw));
        Assert.Equal(3, result.Plates.Single().Parts.Count);
    }
}
