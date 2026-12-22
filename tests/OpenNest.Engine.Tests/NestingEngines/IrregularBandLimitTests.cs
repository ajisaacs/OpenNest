using System.Text.Json;
using OpenNest.Engine.Jobs;
using OpenNest.Engine.Jobs.Adapters;
using OpenNest.Engine.NestingEngines;
using OpenNest.Engine.NestingEngines.Irregular;
using OpenNest.Geometry;
using static OpenNest.Engine.Tests.NestingEngines.JobBuilder;

namespace OpenNest.Engine.Tests.NestingEngines;

/// <summary>
/// The banded pass builds Lattice patterns, each a whole Fill: it builds none it already knows,
/// packs no sheet that cannot lead to a better plan and stops building past its limit.
/// </summary>
public class IrregularBandLimitTests
{
    private static readonly Dictionary<int, IReadOnlyList<PairPose>> NoPairs = new();

    [Fact]
    public void ABoxThatRanOutOfRoomAnswersFewerCopiesWithoutAnotherFill()
    {
        var types = PartCatalog.Build(Job([Part("ell", Shapes.LShape(9, 7, 3), 40, RotationPolicy.Automatic)],
            [Stock("sheet", 20, 40, spacing: 0.25)]));
        var box = new Box(0, 0, 40, 20);
        var fills = 0;
        var counter = new WorkCounter();
        using var fresh = new BlockCatalog(0.25, types, NoPairs, new WorkCounter(), long.MaxValue);
        using var catalog = new BlockCatalog(0.25, types, NoPairs, counter, long.MaxValue, part =>
        {
            fills++;
            return DrawingJobMapper.CreateDrawing(part);
        });

        // The box's area could hold 20 ells, its shape fewer.
        var all = catalog.Band(types[0], 20, box, CancellationToken.None);
        Assert.InRange(all.Count, 4, 18);
        var charged = counter.Value;

        var fewer = catalog.Band(types[0], all.Count + 1, box, CancellationToken.None);
        var exact = catalog.Band(types[0], all.Count, box, CancellationToken.None);
        Assert.Equal(1, fills);
        Assert.Equal(all, fewer);
        Assert.Equal(all, exact);
        Assert.Equal(fresh.Band(types[0], all.Count + 1, box, CancellationToken.None).Select(p => (p.X, p.Y)),
            fewer.Select(p => (p.X, p.Y)));
        // Each is charged as if filled, so the search decides as before.
        Assert.True(counter.Value > charged);

        // Fewer copies than it holds may come in another pattern.
        Assert.Equal(all.Count - 1, catalog.Band(types[0], all.Count - 1, box, CancellationToken.None).Count);
        Assert.Equal(2, fills);
    }

    private static NestJob BandedJob() => Job(
        [
            Part("large", Shapes.Rectangle(22.5, 7.2), 20, RotationPolicy.Automatic),
            Part("small", Shapes.LShape(9, 7, 3), 20, RotationPolicy.Automatic),
        ],
        [Stock("large", 60, 120, spacing: 0.25), Stock("small", 48, 60, spacing: 0.25)]);

    private static List<(string, string, double, double, double)> Placements(NestJobResult result) =>
        result.Plates.SelectMany(p => p.Placements.Select(q => (p.Stock.Id, q.PartId, q.X, q.Y, q.Rotation))).ToList();

    [Fact]
    public void SheetsThatCannotBeatTheBestPlanAreNotPacked()
    {
        var all = 0;
        var pruned = 0;
        var job = BandedJob();

        var full = new IrregularNestingEngine { PruneStockTrials = false, SheetPacked = () => all++ }.Solve(job);
        var skipped = new IrregularNestingEngine { SheetPacked = () => pruned++ }.Solve(job);

        LayoutAssert.Valid(job, skipped);
        Assert.Equal(Placements(full), Placements(skipped));
        Assert.True(pruned < all, $"packed {pruned} of {all} sheets");
    }

    /// <summary>Parts like the help tutorial's: banded, they end the sheet well short of where the
    /// search without bands does.</summary>
    private static NestJob TutorialJob() => Job([
            Part("gusset", Shapes.Triangle(9, 7), 30, RotationPolicy.Automatic),
            Part("ell", Shapes.LShape(12, 8, 4), 20, RotationPolicy.Automatic),
            Part("plate", Shapes.Rectangle(10, 6), 10, RotationPolicy.Automatic),
            Part("flange", Shapes.Disc(4), 12, RotationPolicy.Automatic),
        ], [Stock("sheet", 60, 120, spacing: 0.3)]);

    private static double End(NestJob job, NestJobResult result) =>
        NestResultMaterializer.Materialize(job, result).Nest.Plates.Single().Parts.Max(p => p.BoundingBox.Right);

    [Fact]
    public void PastItsLimitTheBandedPlanTakesTheOrdinaryFill()
    {
        var job = TutorialJob();
        var none = new IrregularNestingEngine { MaxBandEffort = 0, BandLastSheet = false }.Solve(job);
        var without = new IrregularNestingEngine { BandLikeParts = false, BandLastSheet = false }.Solve(job);
        var banded = new IrregularNestingEngine { BandLastSheet = false }.Solve(job);

        LayoutAssert.Valid(job, none);
        Assert.Equal(Placements(without), Placements(none));
        Assert.Equal(0, BandEffort(job, limit: 0));
        Assert.True(End(job, banded) < End(job, none) - 0.1, $"{End(job, banded):F2} against {End(job, none):F2}");
    }

    /// <summary>The band effort of the solve's banded decode, from its log.</summary>
    private static long BandEffort(NestJob job, long limit)
    {
        var directory = Directory.CreateTempSubdirectory("opennest-bands-").FullName;
        try
        {
            string path;
            using (var trace = NestTrace.Start(directory, job)!)
            {
                path = trace.EventsPath;
                new IrregularNestingEngine { MaxBandEffort = limit, BandLastSheet = false }.Solve(job);
            }
            return File.ReadLines(path).Select(line => JsonDocument.Parse(line).RootElement)
                .Single(e => e.GetProperty("event").GetString() == "irregular.decode"
                    && e.GetProperty("rule").GetString() == "Banded")
                .GetProperty("bandEffort").GetInt64();
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }

    [Theory]
    [InlineData(4)] // One pattern for each of the four types.
    [InlineData(12)]
    public void OneFillStopsBuildingAtItsLimit(int patterns)
    {
        var job = TutorialJob();
        var stock = job.Plates[0];
        var types = PartCatalog.Build(job);
        var demand = types.Select(t => t.Part.Quantity).ToArray();

        (SheetFill Fill, long Patterns) Banded(long limit, bool strips)
        {
            var work = new WorkCounter();
            var cache = new NoFitCache(0.3);
            using var blocks = new BlockCatalog(0.3, types, NoPairs, work, long.MaxValue);
            FrontierPacker Gaps() => new(types, cache, NoPairs, stock, PackAxis.X, 1.0, work);
            FrontierPacker Within(Box box) => new(types, cache, NoPairs, stock, PackAxis.Y, 1.0, work, within: box);
            var banded = new BandedFill(types, blocks, stock, clamps: null, Gaps,
                (a, b) => b.PartArea.CompareTo(a.PartArea), work, long.MaxValue, bandLimit: limit);
            var fill = strips ? banded.FillStrips(demand, Within, CancellationToken.None, beamWidth: 1)
                : banded.Fill(demand, CancellationToken.None);
            Assert.NotNull(fill);
            return (fill, blocks.BandEffort / BlockCatalog.PlainBandEffort);
        }

        var limited = Banded(patterns * BlockCatalog.PlainBandEffort, strips: false);
        Assert.InRange(limited.Patterns, 4, patterns);
        Assert.True(Banded(long.MaxValue, strips: false).Patterns > 2 * patterns);
        Assert.Equal(demand.Sum(), limited.Fill.Parts.Count);

        // Out of allowance, the strips are packed as columns.
        var columns = Banded(0, strips: true);
        Assert.Equal(0, columns.Patterns);
        Assert.Equal(demand.Sum(), columns.Fill.Parts.Count);
    }
}
