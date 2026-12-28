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

    /// <summary>The upper tag's corner reaches past the left one's, so the two move together: down
    /// 0.0005 to the sheet edge, but for the tag under the upper one, which stays.</summary>
    [Fact]
    public void AGroupStopsAtAPartUnderItsUpperMember()
    {
        var closed = SeamsClosed([], (Tag(2, 2.06, 0.3), 0, 0.0005),
            (Tag(3, 1, 0.3), 1.94, 2.0002), (Tag(1.9, 1, 0.3), 2.5, 1));

        Assert.Equal(closed[2].Top, closed[1].Bottom, 9);
    }

    /// <summary>The last tag follows a row that closes up by 0.0008, past a tag that stood 0.0008
    /// off: too far to be a seam.</summary>
    [Fact]
    public void ATagStopsAtANeighborTooFarOffToTouch()
    {
        var closed = SeamsClosed([], (Tag(2, 1, 0), 0, 0), (Tag(2, 1, 0), 2.0004, 0),
            (Tag(2, 1, 0), 4.0008, 0), (Tag(1, 1, 0), 6.0012, 0.5), (Tag(6.0004, 1, 0), 0, 1));

        Assert.Equal(closed[0].Right, closed[1].Left, 9);
        Assert.Equal(closed[1].Right, closed[2].Left, 9);
        Assert.Equal(closed[4].Right, closed[3].Left, 9);
    }

    /// <summary>A hundred seams of 0.0004 add up: the last tag follows its row by 0.04, past a tag
    /// that stood 0.03 off.</summary>
    [Fact]
    public void ATagAtTheEndOfALongRowStopsAtANeighborFarOff()
    {
        const int count = 100;
        var row = Enumerable.Range(0, count).Select(i => (Tag(0.5, 1, 0), i * 0.5004, 0.0));
        var tags = row.Append((Tag(1, 1, 0), count * 0.5004, 0.5))
            .Append((Tag(50.01, 1, 0), 0, 1)).ToArray();

        var closed = SeamsClosed([], tags);

        Assert.All(Enumerable.Range(1, count - 1),
            i => Assert.Equal(closed[i - 1].Right, closed[i].Left, 9));
        Assert.Equal(50.01, closed[count].Left, 9);
    }

    /// <summary>The last tag follows the two below it down by 0.0008 and would enter the corner of
    /// the one before them, 0.0003 wide: too little for the layout check to see.</summary>
    [Fact]
    public void ATagStopsAtANeighborsCorner()
    {
        var closed = SeamsClosed([], (Tag(2, 2.06, 0.3), 0, 0.0005),
            (Tag(3, 1, 0.3), 1.94, 2.0002), (Tag(1.9, 1, 0.3), 2.5, 1),
            (Tag(1.0003, 1, 0), 6, 0), (Tag(1, 0.5, 0), 7.5, 0), (Tag(1, 0.4996, 0), 7.5, 0.5004),
            (Tag(1.5, 1, 0), 7, 1.0004));

        Assert.Equal(closed[4].Top, closed[5].Bottom, 9);
        Assert.Equal(closed[3].Top, closed[6].Bottom, 9);
    }

    [Fact]
    public void ATagStopsAtAClamp()
    {
        var clamp = new ClampZone("clamp", new Box(0, 0, 1, 1));

        var closed = SeamsClosed([clamp], (Tag(0.9998, 1, 0), 0, 1), (Tag(1, 1, 0), 1.0002, 0.5));

        Assert.Equal(1, closed[1].Left, 9);
    }

    /// <summary>The first three tags interlock at their corners. The fourth lies on the lowest of
    /// them and under the highest, and on a tag that stays: closing the seam below the first would
    /// push the highest into it, so the three go down only until the highest meets it.</summary>
    [Fact]
    public void AnInterlockedGroupMeetsATagBetweenItsMembers()
    {
        var closed = SeamsClosed([], (Tag(2.06, 1, 0.3), 2, 0.0005),
            (Tag(2, 1.1202, 0.3), 4, 0.9405), (Tag(2.06, 1, 0.3), 2, 2.0007),
            (Tag(2.9, 1, 0.3), 1, 1.0006), (Tag(1.9, 1.0006, 0), 0, 0));

        Assert.Equal([0.0004, 0.9404, 2.0006, 1.0006], Bottoms(closed.Take(4)));
    }

    /// <summary>As above, with a stack of two tags between the members that rests on the lowest
    /// one: all but one of the seams around the ring can close. The last five tags are those of
    /// <see cref="ATagStopsAtANeighborTooFarOffToTouch"/>, so the sheet needs care.</summary>
    [Fact]
    public void AStackBetweenTheMembersOfAnInterlockedGroupClosesItsSeams()
    {
        var closed = SeamsClosed([], (Tag(2.06, 1, 0.3), 2, 0.0005),
            (Tag(2, 1.1208, 0.3), 4, 0.9405), (Tag(2.06, 1, 0.3), 2, 2.0013),
            (Tag(2.9, 0.5, 0), 1, 1.0009), (Tag(2.9, 0.5, 0), 1, 1.5011),
            (Tag(2, 1, 0), 20, 0), (Tag(2, 1, 0), 22.0004, 0), (Tag(2, 1, 0), 24.0008, 0),
            (Tag(1, 1, 0), 26.0012, 0.5), (Tag(6.0004, 1, 0), 20, 1));

        Assert.Equal([0, 0.94, 2.0008, 1, 1.5], Bottoms(closed.Take(5)));
    }

    /// <summary>Closing the seams inside the ring would push its highest tag 0.0003 past the top
    /// of the sheet. The ring moves as one instead, and the other seams still close.</summary>
    [Fact]
    public void ARingWithoutRoomToCloseMovesAsOne()
    {
        var closed = SeamsClosed([], (Tag(2.06, 1, 0.3), 2, 6.9997),
            (Tag(2, 1.1201, 0.3), 4, 7.9397), (Tag(2.06, 1, 0.3), 2, 8.9998),
            (Tag(1.1, 1, 0.3), 1, 8.0004), (Tag(1.9, 8.0003, 0), 0, 0), (Tag(4, 6.999, 0), 2, 0),
            (Tag(2, 1, 0), 20, 0), (Tag(2, 1, 0), 22.0004, 0), (Tag(2, 1, 0), 24.0008, 0),
            (Tag(1, 1, 0), 26.0012, 0.5), (Tag(6.0004, 1, 0), 20, 1));

        Assert.Equal([6.9996, 7.9396, 8.9997, 8.0003], Bottoms(closed.Take(4)));
        Assert.Equal(closed[6].Right, closed[7].Left, 9);
    }

    /// <summary>The highest member's box is packed 0.0002 into that of the tag it lies on, at their
    /// round corners. That is more than the gap below the tag: each would push the other up without
    /// end, so the ring stays as packed. A tag elsewhere still meets the sheet's edge. The last
    /// five tags make the sheet need care.</summary>
    [Fact]
    public void ARingThatCannotComeToRestStaysAsPacked()
    {
        var closed = SeamsClosed([], (Tag(2.06, 1, 0.3), 2, 0.0005),
            (Tag(2, 1.1199, 0.3), 4, 0.9405), (Tag(2.06, 1, 0.3), 2, 2.0004),
            (Tag(1.1, 1, 0.3), 1, 1.0006), (Tag(1.9, 1.0006, 0), 0, 0), (Tag(2, 1, 0), 40, 0.0004),
            (Tag(2, 1, 0), 20, 0), (Tag(2, 1, 0), 22.0004, 0), (Tag(2, 1, 0), 24.0008, 0),
            (Tag(1, 1, 0), 26.0012, 0.5), (Tag(6.0004, 1, 0), 20, 1));

        Assert.Equal([0.0005, 0.9405, 2.0004, 1.0006], Bottoms(closed.Take(4)));
        Assert.Equal(0, closed[5].Bottom, 9);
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

    /// <summary>The boxes of <paramref name="tags"/>, each packed with its corner at X and Y, once
    /// the sheet's seams are closed. Two more tags, 0.0003 apart and above the others, must always
    /// meet.</summary>
    private static List<Box> SeamsClosed(ClampZone[] clamps,
        params (Program Tag, double X, double Y)[] tags)
    {
        var pair = Tag(1, 1, 0);
        var all = tags.Append((pair, 10, 8)).Append((pair, 11.0003, 8)).ToList();
        var job = Job(all.Select((tag, i) => Part($"tag {i}", tag.Item1, 1)).ToArray(),
            [Stock("sheet", 10, 60, clampZones: clamps)]);
        var types = PartCatalog.Build(job, flush: true);
        var packed = all.Select((tag, i) => (tag, types[i].Orientations[0]))
            .Select(t => new Placed(t.Item2, t.tag.Item2 - t.Item2.MinX,
                t.tag.Item3 - t.Item2.MinY)).ToList();
        LayoutAssert.Valid(job, ResultOf(job, packed));

        var closed = IrregularNestingEngine.SeamsClosed(job, types,
            new SheetFill(job.Plates[0], packed, 1));

        LayoutAssert.Valid(job, ResultOf(job, closed));
        Assert.Equal(closed[^2].Right, closed[^1].Left, 9);
        return closed.Select(p => new Box(p.Left, p.Bottom, p.Right - p.Left, p.Top - p.Bottom))
            .ToList();
    }

    private static IEnumerable<double> Bottoms(IEnumerable<Box> boxes) =>
        boxes.Select(box => System.Math.Round(box.Bottom, 9));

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
