using OpenNest.Engine.Jobs;
using OpenNest.Engine.NestingEngines.Irregular;
using OpenNest.Geometry;
using static OpenNest.Engine.Tests.NestingEngines.JobBuilder;
using static OpenNest.Engine.Tests.NestingEngines.Shapes;
using IrregularPartType = OpenNest.Engine.NestingEngines.Irregular.PartType;

namespace OpenNest.Engine.Tests.NestingEngines;

/// <summary>Round-sided parts, whose densest patterns set arcs exactly the spacing apart.</summary>
public class IrregularRoundPartTests
{
    private const double Spacing = 0.25;

    private static readonly IReadOnlyDictionary<int, IReadOnlyList<PairPose>> NoPairs =
        new Dictionary<int, IReadOnlyList<PairPose>>();

    private static NestJob CutDiscs(int quantity) =>
        Job(new[] { Part("disc", CutDisc(3, 0.8), quantity, RotationPolicy.Automatic) },
            new[] { Stock("sheet", 20, 40, spacing: Spacing) });

    private static NestLayoutCheck.PreparedPlacement Prepared(JobPartGeometry geometry,
        double x, double y, double rotation) =>
        NestLayoutCheck.Prepare(geometry, new NestJobPlacement("disc", 0, x, y, rotation), Spacing);

    private static BlockCatalog Catalog(IReadOnlyList<IrregularPartType> types) =>
        new(Spacing, types, NoPairs, new WorkCounter(), long.MaxValue);

    [Fact]
    public void ThePairThatSitsClosestIsOffered()
    {
        // The outlines alone put its arcs too close; the layout check does not.
        var job = CutDiscs(2);
        var types = PartCatalog.Build(job);
        var pairs = PairCatalog.Build(types, Spacing, 40, 20, CancellationToken.None);
        var geometry = JobPartGeometry.Read(job.Parts[0].Geometry);
        var verdicts = pairs[0].Select(p =>
        {
            var a = Prepared(geometry, 0, 0, p.A.Rotation);
            var b = Prepared(geometry, p.Dx, p.Dy, p.B.Rotation);
            return (Keeps: NestLayoutCheck.KeepsSpacing(a, b),
                Outlines: NestLayoutCheck.Clears(a, b));
        }).ToArray();
        Assert.All(verdicts, v => Assert.True(v.Keeps));
        Assert.Contains(verdicts, v => !v.Outlines);
    }

    [Fact]
    public void ABlockIsCertifiedAsTheLayoutCheckJudgesIt()
    {
        var job = CutDiscs(24);
        var types = PartCatalog.Build(job);
        using var catalog = Catalog(types);
        var block = catalog.Get(types[0], 24, new Box(0, 0, 40, 20), CancellationToken.None);
        Assert.NotEmpty(block);
        var geometry = JobPartGeometry.Read(job.Parts[0].Geometry);
        var prepared = block
            .Select(p => Prepared(geometry, p.X, p.Y, p.Orientation.Rotation)).ToArray();
        var outlinesAlone = 0;
        for (var i = 0; i < prepared.Length; i++)
            for (var j = i + 1; j < prepared.Length; j++)
            {
                Assert.True(NestLayoutCheck.KeepsSpacing(prepared[i], prepared[j]));
                if (!NestLayoutCheck.Clears(prepared[i], prepared[j]))
                    outlinesAlone++;
            }
        // The case this guards: without such pairs the block never needed the confirmation.
        Assert.True(outlinesAlone > 0);
    }

    [Fact]
    public void ABandThatTakesTheWholeHeightIsKept()
    {
        // Four rows of 2 set 0.25 apart take 8.75 of the height, but their bounds, grown for their
        // round ends, 8.754: the type used to get no band at any length.
        var stock = Stock("sheet", 8.752, 40, spacing: Spacing);
        var job = Job(new[] { Part("slot", Obround(6, 2), 12, RotationPolicy.Automatic) },
            new[] { stock });
        var types = PartCatalog.Build(job);
        var counter = new WorkCounter();
        using var catalog = new BlockCatalog(Spacing, types, NoPairs, counter, long.MaxValue);
        var fill = new BandedFill(types, catalog, stock, null,
            () => new FrontierPacker(types, new NoFitCache(Spacing), NoPairs, stock,
                PackAxis.X, 1, counter),
            (a, b) => b.PartArea.CompareTo(a.PartArea), counter, long.MaxValue)
            .Fill(new[] { 12 }, CancellationToken.None);
        Assert.NotNull(fill);
        Assert.Equal(12, fill.Parts.Count);
        var result = new NestJobResultBuilder(job);
        result.AddSheet(stock, fill.Parts.Select(p => ("slot", p.X, p.Y, p.Orientation.Rotation)));
        LayoutAssert.Valid(job, result.Build(NestJobStopReason.Completed));
    }

    [Fact]
    public void ATypeMayStandNoBandWhenItsCopiesFillTheOthersGaps()
    {
        // The boxes fit beside the ells; a band of their own takes a strip more of the sheet.
        var stock = Stock("sheet", 20, 60, spacing: Spacing);
        var types = PartCatalog.Build(Job(new[]
        {
            Part("ell", LShape(6, 8, 3), 3, RotationPolicy.Automatic),
            Part("box", Shapes.Rectangle(1, 2), 4, RotationPolicy.Automatic),
        }, new[] { stock }));
        var counter = new WorkCounter();
        using var catalog = Catalog(types);
        double End(SheetFill sheet) => sheet.Parts.Max(p => p.Right);
        var fill = new BandedFill(types, catalog, stock, null,
            () => new FrontierPacker(types, new NoFitCache(Spacing), NoPairs, stock,
                PackAxis.X, 1, counter),
            (a, b) => a.Parts.Count == 0 ? 1 : b.Parts.Count == 0 ? -1
                : a.PartArea != b.PartArea ? b.PartArea.CompareTo(a.PartArea)
                : End(a).CompareTo(End(b)),
            counter, long.MaxValue).Fill(new[] { 3, 4 }, CancellationToken.None);
        Assert.NotNull(fill);
        Assert.Equal(7, fill.Parts.Count);
        Assert.True(End(fill) < 7, $"ends at {End(fill)}");
    }

    [Fact]
    public void ColumnStripsBuildNoPatterns()
    {
        var stock = Stock("sheet", 14, 60, spacing: Spacing);
        var job = Job(new[]
        {
            Part("disc", CutDisc(3, 0.8), 8, RotationPolicy.Automatic),
            Part("slot", Obround(5, 2), 6, RotationPolicy.Automatic),
        }, new[] { stock });
        var types = PartCatalog.Build(job);
        var counter = new WorkCounter();
        var nfps = new NoFitCache(Spacing);
        using var catalog = Catalog(types);
        FrontierPacker Within(Box box) => new(types, nfps, NoPairs, stock, PackAxis.Y, 1, counter,
            within: box);
        var fill = new BandedFill(types, catalog, stock, null,
            () => new FrontierPacker(types, nfps, NoPairs, stock, PackAxis.X, 1, counter),
            (a, b) => b.PartArea.CompareTo(a.PartArea), counter, long.MaxValue, bandLimit: 0)
            .FillStrips(new[] { 8, 6 }, Within, CancellationToken.None);
        Assert.NotNull(fill);
        Assert.Equal(14, fill.Parts.Count);
        Assert.Equal(0, catalog.BandEffort);
        var result = new NestJobResultBuilder(job);
        result.AddSheet(stock, fill.Parts.Select(p =>
            (job.Parts[p.Orientation.TypeIndex].Id, p.X, p.Y, p.Orientation.Rotation)));
        LayoutAssert.Valid(job, result.Build(NestJobStopReason.Completed));
    }

    [Fact]
    public void ACatalogSharingFullBlocksGivesTheBlockItWouldFill()
    {
        var types = PartCatalog.Build(CutDiscs(60));
        var box = new Box(0, 0, 20, 20);
        using var ordinary = Catalog(types);
        var first = ordinary.Get(types[0], 60, box, CancellationToken.None);
        Assert.NotEmpty(first);
        var (sharedWork, ownWork) = (new WorkCounter(), new WorkCounter());
        using var shared = new BlockCatalog(Spacing, types, NoPairs, sharedWork, long.MaxValue)
        {
            Rationed = true,
            FullBlocks = ordinary.FullBlocks,
        };
        using var own = new BlockCatalog(Spacing, types, NoPairs, ownWork, long.MaxValue)
        {
            Rationed = true,
        };
        Assert.NotEmpty(ordinary.FullBlocks);
        var reused = shared.Get(types[0], 60, box, CancellationToken.None);
        var filled = own.Get(types[0], 60, box, CancellationToken.None);
        Assert.Equal(filled.Select(p => (p.X, p.Y, p.Orientation.Rotation)),
            reused.Select(p => (p.X, p.Y, p.Orientation.Rotation)));
        Assert.Equal(ownWork.Value, sharedWork.Value);

        // Fewer copies than the box holds is another pattern: the full one does not answer it.
        var fewer = shared.Get(types[0], first.Count - 1, box, CancellationToken.None);
        Assert.Equal(first.Count - 1, fewer.Count);
    }
}
