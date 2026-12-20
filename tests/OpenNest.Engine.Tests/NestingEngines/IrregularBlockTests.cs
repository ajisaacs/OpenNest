using OpenNest.Engine.Jobs;
using OpenNest.Engine.NestingEngines.Irregular;
using OpenNest.Geometry;
using static OpenNest.Engine.Tests.NestingEngines.JobBuilder;
using static OpenNest.Engine.Tests.NestingEngines.Shapes;

namespace OpenNest.Engine.Tests.NestingEngines;

public class IrregularBlockTests
{
    private static readonly IReadOnlyDictionary<int, IReadOnlyList<PairPose>> NoPairs =
        new Dictionary<int, IReadOnlyList<PairPose>>();

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    public void SmallDemandNeverPreparesAFill(int quantity)
    {
        var job = Job(new[] { Part("ell", LShape(9, 7, 3), quantity, RotationPolicy.Automatic) },
            new[] { Stock("sheet", 40, 60, spacing: 0.25) });
        var types = PartCatalog.Build(job);
        using var catalog = new BlockCatalog(0.25, types, NoPairs, new WorkCounter(), long.MaxValue);
        Assert.Empty(catalog.Get(types[0], quantity, new Box(0, 0, 60, 40), CancellationToken.None));
        Assert.Equal(0, catalog.PreparationCount);
    }

    [Fact]
    public void FillProposalIsTrimmedAndCertifiedWithoutChangingSingleRotations()
    {
        var job = Job(new[] { Part("ell", LShape(9, 7, 3), 7, RotationPolicy.Automatic) },
            new[] { Stock("sheet", 40, 60, spacing: 0.25) });
        var types = PartCatalog.Build(job);
        var original = types[0].Orientations.ToArray();
        using var catalog = new BlockCatalog(0.25, types, NoPairs, new WorkCounter(), long.MaxValue);
        var block = catalog.Get(types[0], 7, new Box(0, 0, 60, 40), CancellationToken.None);
        Assert.Equal(7, block.Count);
        Assert.Equal(original, types[0].Orientations);
        var geometry = JobPartGeometry.Read(job.Parts[0].Geometry);
        for (var i = 0; i < block.Count; i++)
            for (var j = i + 1; j < block.Count; j++)
                Assert.True(NestLayoutCheck.Clears(geometry,
                    new NestJobPlacement("ell", i, block[i].X, block[i].Y, block[i].Orientation.Rotation), geometry,
                    new NestJobPlacement("ell", j, block[j].X, block[j].Y, block[j].Orientation.Rotation), 0.25));
        Assert.Same(block, catalog.Get(types[0], 7, new Box(0, 0, 60, 40), CancellationToken.None));
    }

    [Fact]
    public void DemandBeyondTheRectanglesCapacityReusesOneFill()
    {
        // A 20 x 20 box holds at most 400 / 39 copies of the ell's material, so wanting 40 or 60
        // asks for the same Fill: one preparation, charged as for the capped copies.
        var job = Job(new[] { Part("ell", LShape(9, 7, 3), 60, RotationPolicy.Automatic) },
            new[] { Stock("sheet", 40, 60, spacing: 0.25) });
        var types = PartCatalog.Build(job);
        var counter = new WorkCounter();
        using var catalog = new BlockCatalog(0.25, types, NoPairs, counter, long.MaxValue);
        var box = new Box(0, 0, 20, 20);
        var block = catalog.Get(types[0], 60, box, CancellationToken.None);
        var charged = counter.Value;
        Assert.NotEmpty(block);
        Assert.Same(block, catalog.Get(types[0], 40, box, CancellationToken.None));
        Assert.Equal(1, catalog.PreparationCount);
        Assert.Equal(charged, counter.Value);
        Assert.True(charged < 60L * 60 * types[0].Orientations[0].Outline.Count);
    }

    [Fact]
    public void RationedCatalogKeepsEachDemandBeyondCapacityApart()
    {
        // Rationed, as before the capacity cap: wanting 60 and then 40 copies in a box that holds
        // at most 10 asks for two Fills, each charged for every copy wanted.
        var job = Job(new[] { Part("ell", LShape(9, 7, 3), 60, RotationPolicy.Automatic) },
            new[] { Stock("sheet", 40, 60, spacing: 0.25) });
        var types = PartCatalog.Build(job);
        var counter = new WorkCounter();
        using var catalog = new BlockCatalog(0.25, types, NoPairs, counter, long.MaxValue) { Rationed = true };
        var box = new Box(0, 0, 20, 20);
        Assert.NotEmpty(catalog.Get(types[0], 60, box, CancellationToken.None));
        Assert.Equal(60L * 60 * types[0].Orientations[0].Outline.Count, counter.Value);
        Assert.NotEmpty(catalog.Get(types[0], 40, box, CancellationToken.None));
        Assert.Equal(2, catalog.PreparationCount);
        Assert.True(catalog.Capped);
    }

    [Fact]
    public void DemandWithinTheRectanglesCapacityIsNotCapped()
    {
        var job = Job(new[] { Part("ell", LShape(9, 7, 3), 60, RotationPolicy.Automatic) },
            new[] { Stock("sheet", 40, 60, spacing: 0.25) });
        var types = PartCatalog.Build(job);
        using var catalog = new BlockCatalog(0.25, types, NoPairs, new WorkCounter(), long.MaxValue);
        catalog.Get(types[0], 5, new Box(0, 0, 20, 20), CancellationToken.None);
        Assert.False(catalog.Capped);
        catalog.Get(types[0], 60, new Box(0, 0, 20, 20), CancellationToken.None);
        Assert.True(catalog.Capped);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2.1)]
    public void InvalidInternalSpacingRejectsTheWholeProposal(double offset)
    {
        var program = Shapes.Rectangle(2, 2);
        var job = Job(new[] { Part("box", program, 3, RotationPolicy.Automatic) },
            new[] { Stock("sheet", 20, 20, spacing: 0.25) });
        var type = PartCatalog.Build(job)[0];
        var drawing = new Drawing("box", program);
        var members = Enumerable.Range(0, 3).Select(i => new OpenNest.Part(drawing)
        { Location = new Vector(i * offset, 0) }).ToArray();
        var orientations = type.Orientations.ToList();
        Assert.Empty(BlockCatalog.Resolve(type, members, orientations, 0.25));
        Assert.Equal(type.Orientations, orientations);
    }

    [Fact]
    public void PhysicalFreeRectanglesExcludeOccupiedMaterialAndClearance()
    {
        var job = Job(new[] { Rectangle("box", 4, 10, 1) }, new[] { Stock("sheet", 10, 20) });
        var type = PartCatalog.Build(job)[0];
        var part = new Placed(type.Orientations[0], 8, 0);
        var rectangles = BlockCatalog.Rectangles(new Box(0, 0, 20, 10), new[] { part }, 0.25);
        Assert.NotEmpty(rectangles);
        Assert.All(rectangles, box => Assert.True(box.Right <= 7.75 || box.Left >= 12.25));
    }

    [Fact]
    public void RepeatedEllBlockCompetesWithPairsOnAnOpenSheet()
    {
        var stock = Stock("sheet", 30, 40, spacing: 0.25);
        var job = Job(new[] { Part("ell", LShape(9, 7, 3), 44, RotationPolicy.Automatic) }, new[] { stock });
        var types = PartCatalog.Build(job);
        var pairs = PairCatalog.Build(types, 0.25, 40, 30, CancellationToken.None);
        using var blocks = new BlockCatalog(0.25, types, pairs, new WorkCounter(), long.MaxValue);
        var before = new FrontierPacker(types, new NoFitCache(0.25), pairs, stock,
            PackAxis.X, 1, new WorkCounter()).Fill(new[] { 44 }, CancellationToken.None);
        var after = new FrontierPacker(types, new NoFitCache(0.25), pairs, stock,
            PackAxis.X, 1, new WorkCounter(), blocks).Fill(new[] { 44 }, CancellationToken.None);
        Assert.True(after.Parts.Count > before.Parts.Count,
            $"Before {before.Parts.Count}; after {after.Parts.Count}");
        var result = new NestJobResultBuilder(job);
        result.AddSheet(stock, after.Parts.Select(p => ("ell", p.X, p.Y, p.Orientation.Rotation)));
        LayoutAssert.Valid(job, result.Build(NestJobStopReason.StockExhausted));
    }

    [Fact]
    public void UndersizedRectangleKeepsSinglesFallback()
    {
        var stock = Stock("sheet", 3, 3, spacing: 0.25);
        var job = Job(new[] { Rectangle("box", 2, 2, 3) }, new[] { stock });
        var types = PartCatalog.Build(job);
        using var blocks = new BlockCatalog(0.25, types, NoPairs, new WorkCounter(), long.MaxValue);
        Assert.Empty(blocks.Get(types[0], 3, new Box(0, 0, 3, 3), CancellationToken.None));
        Assert.Equal(0, blocks.PreparationCount);
        var fill = new FrontierPacker(types, new NoFitCache(0.25), NoPairs, stock,
            PackAxis.X, 1, new WorkCounter(), blocks).Fill(new[] { 3 }, CancellationToken.None);
        Assert.Single(fill.Parts);
    }

    [Fact]
    public void RectangleNarrowerThanThePartIsChargedAsAnEmptyProposal()
    {
        var job = Job(new[] { Part("ell", LShape(9, 7, 3), 20, RotationPolicy.Automatic) },
            new[] { Stock("sheet", 40, 200, spacing: 0.25) });
        var types = PartCatalog.Build(job);
        var counter = new WorkCounter();
        using var blocks = new BlockCatalog(0.25, types, NoPairs, counter, long.MaxValue);
        var strip = new Box(0, 0, 200, 2.5);
        Assert.Empty(blocks.Get(types[0], 20, strip, CancellationToken.None));
        // Counted and charged as the Fill would have been, so later decisions do not change: for
        // the 13 copies the strip's 500 square inches could hold of the ell's 39, not all 20.
        Assert.Equal(1, blocks.PreparationCount);
        Assert.Equal(13L * 13 * types[0].Orientations[0].Outline.Count, counter.Value);
        Assert.Empty(blocks.Band(types[0], 20, strip, CancellationToken.None));
    }

    [Fact]
    public void BandOfARoundHeadedPartIsCertifiedAsTheLayoutCheckJudgesIt()
    {
        // Fill sets each round head the spacing from its neighbor's stem. The spacing outlines
        // circumscribe the head's arc by more than the spacing slack, so the outlines alone put
        // those pairs too close and the band used to be lost at every length; the native contours
        // the layout check confirms on keep the spacing.
        var job = Job(new[] { Part("lollipop", Lollipop(1.2, 1, 4), 40, RotationPolicy.Automatic) },
            new[] { Stock("sheet", 30, 40, spacing: 0.25) });
        var stock = job.Plates[0];
        var types = PartCatalog.Build(job);
        using var catalog = new BlockCatalog(0.25, types, NoPairs, new WorkCounter(), long.MaxValue);
        // A box a little smaller than the work area: members' bounds are grown by their arc
        // flattening tolerance, so the band is seated a margin inside the sheet below.
        const double margin = 0.01;
        var band = catalog.Band(types[0], 40,
            new Box(0, 0, stock.WorkArea.Length - 2 * margin, stock.WorkArea.Width - 2 * margin), CancellationToken.None);
        Assert.Equal(40, band.Count);
        var geometry = JobPartGeometry.Read(job.Parts[0].Geometry);
        var prepared = band.Select((p, i) => NestLayoutCheck.Prepare(geometry,
            new NestJobPlacement("lollipop", i, p.X, p.Y, p.Orientation.Rotation), 0.25)).ToArray();
        var outlinesAlone = 0;
        for (var i = 0; i < prepared.Length; i++)
            for (var j = i + 1; j < prepared.Length; j++)
            {
                Assert.True(NestLayoutCheck.KeepsSpacing(prepared[i], prepared[j]));
                if (!NestLayoutCheck.Clears(prepared[i], prepared[j]))
                    outlinesAlone++;
            }
        // The case this guards: without such pairs the band never needed the confirmation.
        Assert.True(outlinesAlone > 0);
        var left = band.Min(m => m.Left) - stock.WorkArea.Left - margin;
        var bottom = band.Min(m => m.Bottom) - stock.WorkArea.Bottom - margin;
        var result = new NestJobResultBuilder(job);
        result.AddSheet(stock, band.Select(p => ("lollipop", p.X - left, p.Y - bottom, p.Orientation.Rotation)));
        LayoutAssert.Valid(job, result.Build(NestJobStopReason.Completed));
    }

    [Fact]
    public void ForbiddenRotationsAreRejectedBeforeAddingGroupOrientations()
    {
        var program = LShape(9, 7, 3);
        var job = Job(new[] { Part("ell", program, 3, RotationPolicy.Fixed(0)) },
            new[] { Stock("sheet", 40, 60, spacing: 0.25) });
        var type = PartCatalog.Build(job)[0];
        var drawing = new Drawing("ell", program);
        var members = Enumerable.Range(0, 3).Select(i =>
        {
            var part = OpenNest.Part.CreateAtOrigin(drawing, System.Math.PI / 2);
            part.Offset(new Vector(i * 12, 0));
            return part;
        }).ToArray();
        var orientations = type.Orientations.ToList();
        Assert.Empty(BlockCatalog.Resolve(type, members, orientations, 0.25));
        Assert.Equal(type.Orientations, orientations);
    }

    [Fact]
    public void CancellationDuringCertificationPropagates()
    {
        var program = Shapes.Rectangle(2, 2);
        var job = Job(new[] { Part("box", program, 3, RotationPolicy.Automatic) },
            new[] { Stock("sheet", 20, 20, spacing: 0.25) });
        var type = PartCatalog.Build(job)[0];
        var drawing = new Drawing("box", program);
        using var cancellation = new CancellationTokenSource();
        var members = new CancelingMembers(Enumerable.Range(0, 3)
            .Select(i => new OpenNest.Part(drawing) { Location = new Vector(i * 3, 0) }).ToArray(), cancellation);
        Assert.Throws<OperationCanceledException>(() => BlockCatalog.Resolve(type, members,
            type.Orientations.ToList(), 0.25, cancellation.Token));
    }

    private sealed class CancelingMembers(OpenNest.Part[] parts, CancellationTokenSource cancellation)
        : IReadOnlyList<OpenNest.Part>
    {
        public int Count => parts.Length;
        public OpenNest.Part this[int index] => parts[index];
        public IEnumerator<OpenNest.Part> GetEnumerator()
        {
            foreach (var part in parts)
                yield return part;
            cancellation.Cancel();
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    [Fact]
    public void CancellationIsNotConvertedIntoAnEmptyProposal()
    {
        var job = Job(new[] { Rectangle("box", 2, 2, 3) }, new[] { Stock("sheet", 10, 20) });
        var types = PartCatalog.Build(job);
        using var catalog = new BlockCatalog(0.25, types, NoPairs, new WorkCounter(), long.MaxValue);
        Assert.Throws<OperationCanceledException>(() =>
            catalog.Get(types[0], 3, new Box(0, 0, 20, 10), new CancellationToken(true)));
    }
}
