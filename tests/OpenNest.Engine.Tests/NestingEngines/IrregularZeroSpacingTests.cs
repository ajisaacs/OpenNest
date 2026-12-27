using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenNest.Clamps;
using OpenNest.CNC;
using OpenNest.Engine.Jobs;
using OpenNest.Engine.Jobs.Adapters;
using OpenNest.Engine.NestingEngines;
using OpenNest.Engine.NestingEngines.Default;
using OpenNest.Engine.NestingEngines.Irregular;
using OpenNest.Geometry;
using static OpenNest.Engine.Tests.NestingEngines.JobBuilder;

namespace OpenNest.Engine.Tests.NestingEngines;

/// <summary>
/// Tags nested line on line: without part spacing the straight sides of neighbors must coincide,
/// so a program that merges overlapping edges finds one line and not two a few thousandths apart.
/// </summary>
public class IrregularZeroSpacingTests
{
    private const double Coincident = 1e-9;

    /// <summary>Sides closer than this were meant to touch.</summary>
    private const double Meant = 0.0195;

    [Theory]
    [InlineData(2.5, 1, 0.125, 0.25, 99)]
    [InlineData(1.5, 0.875, 0.0625, 0, 216)]
    [InlineData(1.09375, 0.53125, 0.0625, 0, 462)] // Sides off Clipper's grid from here on.
    [InlineData(1.23456, 0.98765, 0.05, 0, 228)]
    [InlineData(7.0 / 3, 10.0 / 9, 0.1, 0, 105)]
    [InlineData(1.09375, 0.53125, 0, 0, 462)]
    [InlineData(0.71875, 0.46875, 0, 0.25, 800)] // 16 rows fill the sheet exactly.
    public void TagsShareTheirSidesAndFillThePlainGrid(double w, double h, double r,
        double edge, int grid)
    {
        var job = Job([Part("tag", Tag(w, h, r), grid)], [Sheet(edge)],
            new NestJobOptions(maxPlates: 1));

        var result = new IrregularNestingEngine().Solve(job);

        LayoutAssert.Valid(job, result);
        Assert.Equal(grid, result.Plates.Sum(p => p.Placements.Count));
        AssertSidesCoincide(job, result);
    }

    [Theory]
    [InlineData(0.125, 0.0625)]
    [InlineData(0, 0)]
    public void TwoTagSizesOnOneSheetShareTheirSides(double largeRadius, double smallRadius)
    {
        var job = TwoSizes(largeRadius, smallRadius);

        var result = new IrregularNestingEngine().Solve(job);

        LayoutAssert.Valid(job, result);
        Assert.Equal(28, result.Plates.Single().Placements.Count);
        AssertSidesCoincide(job, result);
    }

    /// <summary>A stack of tags with nothing to its left stands 0.0004 off the stack above it, and
    /// another tag rests against both.</summary>
    [Fact]
    public void ATagBesideAFreeStackAndAHeldOneMeetsBoth()
    {
        var job = Job([Part("large", Tag(5.5, 3.1, 0.125), 2),
            Part("small", Tag(2, 1.5, 0.0625), 36)],
            [Stock("sheet", 10, 16)], new NestJobOptions(maxPlates: 1));

        var result = new IrregularNestingEngine().Solve(job);

        LayoutAssert.Valid(job, result);
        Assert.Equal(38, result.Plates.Single().Placements.Count);
        AssertSidesCoincide(job, result);
    }

    [Fact]
    public void DefaultSharesTheSidesOfTwoTagSizes()
    {
        var job = TwoSizes(0.125, 0.0625);

        var result = new DefaultNestingEngine().Solve(job);

        LayoutAssert.Valid(job, result);
        AssertSidesCoincide(job, result);
    }

    /// <summary>Columns of off-grid parts that fill the sheet to a ten-thousandth: rounding a
    /// position the wrong way leaves no room to close the seams.</summary>
    [Fact]
    public void ATightSheetOfOffGridPartsIsValid()
    {
        var job = Job([Part("a", Triangle(2.6744836, 1.6180995), 12, RotationPolicy.Automatic),
            Part("b", Tag(3.7180812, 2.3265336, 0), 2, RotationPolicy.Automatic),
            Part("c", Triangle(2.4019441, 2.8979772), 11, RotationPolicy.Automatic)],
            [Stock("sheet", 13, 18, quadrant: 4)]);

        LayoutAssert.Valid(job, new IrregularNestingEngine().Solve(job));
    }

    /// <summary>Two triangles on a sheet exactly as high as they are packed, their boxes
    /// overlapping by less than a seam: closing it sets the upper one past the sheet.</summary>
    [Fact]
    public void ASheetWhoseSeamsCannotCloseIsKeptAsPacked()
    {
        const double overlap = 0.0004;
        var job = Job([Part("triangle", Triangle(2, 1), 2, RotationPolicy.Automatic)],
            [Stock("sheet", 2 - overlap, 2)]);
        var types = PartCatalog.Build(job, flush: true);
        var upright = PartCatalog.CreateOrientation(types[0], 100, 0)!;
        var turned = PartCatalog.CreateOrientation(types[0], 101, System.Math.PI)!;
        var packed = new[] { new Placed(upright, 0, 0), new Placed(turned, 2, 2 - overlap) };
        LayoutAssert.Valid(job, ResultOf(job, packed));

        var kept = IrregularNestingEngine.SeamsClosed(job, types,
            new SheetFill(job.Plates[0], packed, 2));

        Assert.Equal(packed, kept);
    }

    /// <summary>Before any seam is closed, a sheet must already pass the layout check: it is what
    /// is kept when closing them fails. Parts set against a sheet edge off Clipper's grid stand off
    /// it, and their neighbors' positions are rounded to it.</summary>
    [Fact]
    public void SheetsAreValidAsPacked()
    {
        var random = new System.Random(5);
        for (var round = 0; round < 60; round++)
        {
            var job = OffGridJob(random);
            LayoutAssert.Valid(job, AsPacked(job));
        }
    }

    /// <summary>A half disc on the sheet edge stands off the grid: plans once overlapped it by
    /// 0.00005, and closing their seams failed too.</summary>
    [Fact]
    public void EveryPlanBesideAnOffGridPartIsValid()
    {
        var channel = Shapes.Polyline((0, 0), (2.0069, 0), (2.0069, 1.1886), (1.70975, 1.1886),
            (1.70975, 0.29715), (0.29715, 0.29715), (0.29715, 1.1886), (0, 1.1886));
        var clamp = new ClampZone("clamp", new Box(0, 4, 0.5, 1.25));
        var job = Job([Part("channel", channel, 3, RotationPolicy.Automatic),
            Part("tall", Triangle(1.5702, 3.2611), 4, RotationPolicy.Automatic),
            Part("half", HalfDisc(1.36625), 2, RotationPolicy.Automatic),
            Part("wide", Triangle(2.549, 1.7885), 3, RotationPolicy.Automatic)],
            [Stock("sheet", 10, 12, edge: new Spacing(0.5, 0.25), clampZones: [clamp])]);
        var plans = new PlanLog();

        var result = new IrregularNestingEngine().Solve(job, plans);

        LayoutAssert.Valid(job, result);
        Assert.NotEmpty(plans.Plans);
        Assert.All(plans.Plans, plan => Assert.Empty(NestLayoutCheck.Violations(job, plan)));
    }

    [Fact]
    public void ATimeLimitStillReturnsAValidPlan()
    {
        var job = Job([Part("a", Triangle(3.07781, 3.16273), 4, RotationPolicy.Automatic),
            Part("b", Tag(2.37713, 1.64421, 0.21), 12, RotationPolicy.Automatic),
            Part("c", Tag(2.52151, 3.01623, 0), 4, RotationPolicy.Automatic)],
            [Stock("sheet", 8, 13, edge: new Spacing(0.25, 0.25))]);
        var engine = new DeadlineNestingEngine(new IrregularNestingEngine(),
            System.TimeSpan.FromSeconds(3));

        var result = engine.Solve(job);

        LayoutAssert.Valid(job, result);
        Assert.Equal(20, result.Plates.Sum(p => p.Placements.Count));
    }

    /// <summary>Rounded tags leave a small free island at every crossing of four. Cut out of the
    /// sheet one by one, each tag meets the islands of all before it, which took minutes on a
    /// large sheet; the vertices cut must only grow with the number of tags.</summary>
    [Fact]
    public void FreeRoomBesideManyRoundedTagsTakesWorkInProportionToThem()
    {
        const int columns = 20, rows = 40;
        var tag = Tag(1.09375, 0.53125, 0.0625);
        var job = Job([Part("tag", tag, columns * rows + 3)],
            [Stock("sheet", rows * 0.53125, columns * 1.09375 + 0.5)]);
        var types = PartCatalog.Build(job, flush: true);
        var pairs = new Dictionary<int, IReadOnlyList<PairPose>>();
        using var blocks = new BlockCatalog(0, types, pairs, new WorkCounter(), long.MaxValue);
        var packer = new FrontierPacker(types, new NoFitCache(0), pairs, job.Plates[0],
            PackAxis.X, 1, new WorkCounter(), blocks);

        packer.Fill([3], CancellationToken.None,
            GridOf(types[0].Orientations[0], columns, rows));

        Assert.InRange(packer.FreeRegionVertices.Value, 1, 100 * columns * rows);
    }

    [Fact]
    public void FreeRectanglesBesideTouchingTagsMatchCuttingThemOutOneByOne()
    {
        var job = Job([Part("tag", Tag(1.09375, 0.53125, 0.0625), 200)], [Sheet(0)]);
        var tag = PartCatalog.Build(job, flush: true)[0].Orientations[0];
        var placed = GridOf(tag, 10, 20);
        var work = job.Plates[0].WorkArea;

        var together = BlockCatalog.Rectangles(work, placed, 0, flush: true);
        var oneByOne = BlockCatalog.Rectangles(work, placed, 0);

        Assert.Equal(2, together.Count);
        Assert.Equal(oneByOne.Select(b => (b.Left, b.Bottom, b.Right, b.Top)),
            together.Select(b => (b.Left, b.Bottom, b.Right, b.Top)));
    }

    [Fact]
    public void RoundEndsStillClearEachOther()
    {
        var job = Job([Part("slug", Shapes.Obround(3, 1), 40),
            Part("disc", Shapes.Disc(0.5), 40)], [Sheet(0)], new NestJobOptions(maxPlates: 1));

        LayoutAssert.Valid(job, new IrregularNestingEngine().Solve(job));
    }

    private sealed class PlanLog : System.IProgress<NestJobProgress>
    {
        public ConcurrentQueue<NestJobResult> Plans { get; } = new();

        public void Report(NestJobProgress value)
        {
            if (value.Plan != null)
                Plans.Enqueue(value.Plan);
        }
    }

    /// <summary>Three kinds of parts on one sheet, no side or edge on a round number.</summary>
    private static NestJob OffGridJob(System.Random random)
    {
        double Size(double least, double most) => least + (most - least) * random.NextDouble();
        var edge = Size(0, 0.3);
        return Job([
            Rectangle("box", Size(1, 3), Size(1, 2), 6, RotationPolicy.Automatic, Size(0, 1),
                Size(0, 1)),
            Part("tag", Tag(Size(1, 2), Size(1, 2), 0.1), 6, RotationPolicy.Automatic),
            Part("triangle", Triangle(Size(1, 3), Size(1, 2)), 4, RotationPolicy.Automatic)],
            [Stock("sheet", Size(6, 9), Size(8, 12), edge: new Spacing(edge, edge))]);
    }

    /// <summary>One sheet as the packer leaves it, its seams still open.</summary>
    private static NestJobResult AsPacked(NestJob job)
    {
        var stock = job.Plates[0];
        var types = PartCatalog.Build(job, flush: true);
        var pairs = PairCatalog.Build(types, 0, stock.WorkArea.Length, stock.WorkArea.Width,
            CancellationToken.None);
        var packer = new FrontierPacker(types, new NoFitCache(0), pairs, stock, PackAxis.X, 1,
            new WorkCounter());
        var fill = packer.Fill(job.Parts.Select(p => p.Quantity).ToList(), CancellationToken.None);
        return ResultOf(job, fill.Parts);
    }

    private static NestJobResult ResultOf(NestJob job, IReadOnlyList<Placed> parts)
    {
        var result = new NestJobResultBuilder(job, null);
        result.AddSheet(job.Plates[0], parts.Select(p =>
            (job.Parts[p.Orientation.TypeIndex].Id, p.X, p.Y, p.Orientation.Rotation)));
        return result.Build(NestJobStopReason.Completed);
    }

    /// <summary>Touching copies from the sheet's corner on.</summary>
    private static List<Placed> GridOf(Orientation tag, int columns, int rows) =>
        Enumerable.Range(0, columns * rows)
            .Select(i => new Placed(tag, i % columns * tag.Width - tag.MinX,
                i / columns * tag.Height - tag.MinY))
            .ToList();

    private static NestPlateStock Sheet(double edge) =>
        Stock("sheet", 12, 24, edge: new Spacing(edge, edge));

    private static NestJob TwoSizes(double largeRadius, double smallRadius) =>
        Job([Part("large", Tag(2.5, 1, largeRadius), 14),
            Part("small", Tag(1.5, 0.875, smallRadius), 14)],
            [Stock("sheet", 6, 12)], new NestJobOptions(maxPlates: 1));

    private static Program Triangle(double w, double h) =>
        Shapes.Polyline((0, 0), (w, 0), (0, h));

    private static Program HalfDisc(double r)
    {
        var program = new Program();
        program.Codes.Add(new RapidMove(0, 0));
        program.Codes.Add(new LinearMove(2 * r, 0));
        program.Codes.Add(new ArcMove(0, 0, r, 0, RotationType.CCW));
        return program;
    }

    private static Program Tag(double w, double h, double r) =>
        r > 0 ? Shapes.RoundedRectangle(w, h, r) : Shapes.Rectangle(w, h);

    private static void AssertSidesCoincide(NestJob job, NestJobResult result)
    {
        var plate = NestResultMaterializer.Materialize(job, result).Nest.Plates.Single();
        var boxes = plate.Parts.Select(NestLayoutCheck.MaterialBounds).ToList();
        var gaps = boxes.SelectMany(a => boxes.SelectMany(b => Gaps(a, b)))
            .Select(System.Math.Abs).Where(gap => gap < Meant).ToList();

        Assert.NotEmpty(gaps);
        var off = gaps.Where(gap => gap > Coincident).ToList();
        Assert.True(off.Count == 0,
            $"{off.Count} of {gaps.Count} sides off, by up to {off.DefaultIfEmpty().Max()}");
    }

    /// <summary>From a's right side to b's left and from a's top to b's bottom, where they face
    /// each other.</summary>
    private static IEnumerable<double> Gaps(Box a, Box b)
    {
        if (System.Math.Min(a.Top, b.Top) - System.Math.Max(a.Bottom, b.Bottom) > 0.01)
            yield return b.Left - a.Right;
        if (System.Math.Min(a.Right, b.Right) - System.Math.Max(a.Left, b.Left) > 0.01)
            yield return b.Bottom - a.Top;
    }
}
