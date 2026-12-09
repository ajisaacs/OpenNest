using System.Globalization;
using OpenNest.Clamps;
using OpenNest.Engine.Jobs;
using OpenNest.Engine.NestingEngines.Rectangles;
using OpenNest.Engine.RectanglePacking;
using OpenNest.Geometry;
using static OpenNest.Engine.Tests.NestingEngines.JobBuilder;

namespace OpenNest.Engine.Tests.NestingEngines;

/// <summary>
/// Rectangles seeds a sheet with a pinwheel of one part type when four blocks turning around the
/// sheet hold more boxes than any grid or guillotine layout, which the greedy free-list rules miss.
/// </summary>
public class RectanglesPinwheelTests
{
    // A 30.40 x 21.65 plate on a 60 x 120 sheet at 0.25 spacing: greedy packing and the best
    // guillotine layout hold 8; four turned and one upright along the bottom, three upright on top
    // and one turned standing on the bottom-right upright hold 9.
    private static NestJob PlateJob(int quantity, bool clamps, double edge = 0.25, double length = 120) => Job(
        [Rectangle("plate", 30.40, 21.65, quantity, RotationPolicy.Automatic)],
        [PlateStock(clamps, edge, length)]);

    private static NestPlateStock PlateStock(bool clamps, double edge = 0.25, double length = 120) =>
        Stock("sheet", 60, length, spacing: 0.25, edge: new Spacing(edge, edge, edge, edge),
            clampZones: clamps ? Clamps() : null);

    private static ClampZone[] Clamps() =>
        [.. new[] { 19.25, 39.25, 59.25, 79.25, 99.25, 119.25 }
            .Select((x, i) => new ClampZone($"clamp-{i + 1}", new Box(x, 0, 1.5, 0.625)))];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void PinwheelFitsNinePlatesOnOneSheet(bool clamps)
    {
        var job = PlateJob(9, clamps);

        var result = new RectanglesNestingEngine().Solve(job);

        LayoutAssert.Valid(job, result);
        Assert.Equal(NestJobStatus.Complete, result.Status);
        Assert.Single(result.Plates);
        Assert.Equal(9, result.Plates[0].Placements.Count);
    }

    [Theory]
    // Edge spacing under half the part spacing starts the clamp keep-outs a little above the bin
    // edge; they must still count as edge clamps, or the bottom row is dropped.
    [InlineData(0.1)]
    [InlineData(0.0)]
    public void PinwheelFitsNineWithClampsAndNarrowEdgeSpacing(double edge)
    {
        var job = PlateJob(9, clamps: true, edge);

        var result = new RectanglesNestingEngine().Solve(job);

        LayoutAssert.Valid(job, result);
        Assert.Single(result.Plates);
        Assert.Equal(9, result.Plates[0].Placements.Count);
    }

    [Fact]
    public void RoundedCornerPlatesStillPinwheel()
    {
        // Arc sides widen each orientation's box a hair, so the turn's sides are not an exact swap.
        var job = Job(
            [Part("rounded", RoundedRectangle(30.40, 21.65, 1), 18, RotationPolicy.Automatic)],
            [PlateStock(clamps: true)]);

        var result = new RectanglesNestingEngine().Solve(job);

        LayoutAssert.Valid(job, result);
        Assert.Equal(NestJobStatus.Complete, result.Status);
        Assert.Equal([9, 9], result.Plates.Select(p => p.Placements.Count));
    }

    [Fact]
    public void FillerPartsPackAroundThePinwheel()
    {
        var job = Job(
            [
                Rectangle("plate", 30.40, 21.65, 9, RotationPolicy.Automatic),
                Rectangle("tab", 4, 3, 12, RotationPolicy.Automatic),
            ],
            [PlateStock(clamps: true)]);

        var result = new RectanglesNestingEngine().Solve(job);

        LayoutAssert.Valid(job, result);
        Assert.Equal(NestJobStatus.Complete, result.Status);
        Assert.Single(result.Plates);
        Assert.Equal(21, result.Plates[0].Placements.Count);
    }

    [Fact]
    public void LowerPriorityTypeIsNotSeededWhileAHigherTierWaits()
    {
        // The tab outranks the plate, so the plate is never seeded while a tab is left: the first
        // sheet packs plates greedily (8) around the tab.
        var job = Job(
            [
                Rectangle("plate", 30.40, 21.65, 9, RotationPolicy.Automatic),
                Part("tab", OpenNest.Engine.Tests.NestingEngines.Shapes.Rectangle(4, 3), 1,
                    RotationPolicy.Automatic, priority: 1),
            ],
            [PlateStock(clamps: true)]);

        var result = new RectanglesNestingEngine { LargeFirstRuns = false }.Solve(job);

        LayoutAssert.Valid(job, result);
        var first = result.Plates[0].Placements;
        Assert.Contains(first, p => p.PartId == "tab");
        Assert.Equal(8, first.Count(p => p.PartId == "plate"));
    }

    [Fact]
    public void SqueezedBinIsSeededWithinItsLimit()
    {
        // On a 121-long sheet four upright plates fit across the top, so a guillotine layout holds
        // 9; squeezed to 118.5 it holds 8, and only the pinwheel (118.25 long) holds 9.
        var job = PlateJob(9, clamps: true, length: 121);
        var types = BoxCatalog.Build(job);
        var stock = job.Plates[0];

        var plans = SheetPacker.PackSeeded(types, [9], stock, 0,
            [(FitRule.BestShortSide, PickMode.Global)], new PinwheelSearch(), CancellationToken.None,
            maxBinWidth: 118.5).ToList();

        var plan = Assert.Single(plans);
        Assert.Equal(9, plan.Parts.Count);
        var limit = stock.WorkArea.Left + 118.5 - stock.PartSpacing;
        Assert.All(plan.Parts, p => Assert.True(p.Left + p.Orientation.Width <= limit + 1e-9, $"part ends at {p.Left + p.Orientation.Width}"));
    }

    [Fact]
    public void SearchesAreMemoizedAndBudgeted()
    {
        var job = PlateJob(9, clamps: true);
        var types = BoxCatalog.Build(job);
        var search = new PinwheelSearch();

        var first = SheetPacker.PackSeeded(types, [9], job.Plates[0], 0,
            [(FitRule.BestShortSide, PickMode.Global)], search, CancellationToken.None).Single();
        var spent = PinwheelSearch.SolveBudget - search.Budget;
        var second = SheetPacker.PackSeeded(types, [9], job.Plates[0], 0,
            [(FitRule.BestShortSide, PickMode.Global)], search, CancellationToken.None).Single();

        Assert.True(spent > 0);
        Assert.Equal(PinwheelSearch.SolveBudget - spent, search.Budget);
        Assert.Equal(first.Parts, second.Parts);
        Assert.Empty(SheetPacker.PackSeeded(types, [9], job.Plates[0], 0,
            [(FitRule.BestShortSide, PickMode.Global)], new PinwheelSearch(budget: 0), CancellationToken.None));
    }

    [Fact]
    public void InteriorKeepOutNeverHoldsABox()
    {
        var keepOut = new Rect(60, 28, 2, 2);
        var sheet = new MaxRectsSheet(119.75, 59.75);
        sheet.Block(keepOut);

        var found = PinwheelPattern.Find(sheet, (30.65, 21.9), (21.9, 30.65), int.MaxValue);

        if (found != null)
        {
            var boxes = found.Boxes.Select(b => b.Box).ToArray();
            Assert.All(boxes, b => Assert.False(b.Overlaps(keepOut), $"{b} covers the keep-out"));
            for (var i = 0; i < boxes.Length; i++)
                for (var j = i + 1; j < boxes.Length; j++)
                    Assert.False(boxes[i].Overlaps(boxes[j]));
        }
    }

    private static OpenNest.CNC.Program RoundedRectangle(double w, double h, double r)
    {
        var program = new OpenNest.CNC.Program();
        program.Codes.Add(new OpenNest.CNC.RapidMove(r, 0));
        program.Codes.Add(new OpenNest.CNC.LinearMove(w - r, 0));
        program.Codes.Add(new OpenNest.CNC.ArcMove(w, r, w - r, r, RotationType.CCW));
        program.Codes.Add(new OpenNest.CNC.LinearMove(w, h - r));
        program.Codes.Add(new OpenNest.CNC.ArcMove(w - r, h, w - r, h - r, RotationType.CCW));
        program.Codes.Add(new OpenNest.CNC.LinearMove(r, h));
        program.Codes.Add(new OpenNest.CNC.ArcMove(0, h - r, r, h - r, RotationType.CCW));
        program.Codes.Add(new OpenNest.CNC.LinearMove(0, r));
        program.Codes.Add(new OpenNest.CNC.ArcMove(r, 0, r, r, RotationType.CCW));
        return program;
    }

    [Fact]
    public void FullSheetsOfAPinwheelHoldNineEach()
    {
        var job = PlateJob(40, clamps: true);

        var result = new RectanglesNestingEngine().Solve(job);

        LayoutAssert.Valid(job, result);
        Assert.Equal(NestJobStatus.Complete, result.Status);
        Assert.Equal([9, 9, 9, 9, 4], result.Plates.Select(p => p.Placements.Count));
    }

    [Fact]
    public void PatternBeatsTheBestGuillotineLayout()
    {
        var sheet = new MaxRectsSheet(119.75, 59.75);

        var found = PinwheelPattern.Find(sheet, (30.65, 21.9), (21.9, 30.65), int.MaxValue);

        Assert.NotNull(found);
        Assert.Equal(8, found.Guillotine);
        Assert.Equal(9, found.Boxes.Count);
        Assert.Equal(9, sheet.Used.Count);
        var boxes = found.Boxes.Select(b => b.Box).ToArray();
        foreach (var box in boxes)
            Assert.True(new Rect(0, 0, 119.75, 59.75).Contains(box), $"{box} leaves the bin");
        for (var i = 0; i < boxes.Length; i++)
            for (var j = i + 1; j < boxes.Length; j++)
                Assert.False(boxes[i].Overlaps(boxes[j]), $"{boxes[i]} overlaps {boxes[j]}");
        // Five boxes one way and four turned, whichever chirality wins.
        Assert.Equal([4, 5], found.Boxes.GroupBy(b => b.Size).Select(g => g.Count()).Order());
    }

    [Fact]
    public void PatternStopsAtTheDemand()
    {
        var found = PinwheelPattern.Find(new MaxRectsSheet(119.75, 59.75), (30.65, 21.9), (21.9, 30.65), 2);

        Assert.Null(found); // two boxes fit any grid; nothing to gain
    }

    [Fact]
    public void PatternAvoidsEdgeKeepOuts()
    {
        var sheet = new MaxRectsSheet(119.75, 59.75);
        sheet.Block(new Rect(19, -0.25, 1.75, 0.875));
        sheet.Block(new Rect(119, -0.25, 1.75, 0.875));

        var found = PinwheelPattern.Find(sheet, (30.65, 21.9), (21.9, 30.65), int.MaxValue);

        Assert.NotNull(found);
        Assert.Equal(9, found.Boxes.Count);
        Assert.All(found.Boxes, b => Assert.True(b.Box.Y >= 0.625 - 1e-9, $"{b.Box} starts in the keep-out"));
    }

    [Fact]
    public void SmallBoxesSkipTheSearch() =>
        Assert.Null(PinwheelPattern.Find(new MaxRectsSheet(119.75, 59.75), (1.25, 2.25), (2.25, 1.25), int.MaxValue));

    [Fact]
    public void PlainGridAlreadyOptimalKeepsItsCountAndPacks()
    {
        // 16 boxes fill a 20 x 40 sheet exactly: no pinwheel can beat the grid, so no seeded packs.
        var job = Job([Rectangle("tile", 10, 5, 16, RotationPolicy.Automatic)], [Stock("sheet", 20, 40)]);
        var calls = 0;

        var result = new RectanglesNestingEngine { SheetPacked = _ => calls++ }.Solve(job);

        LayoutAssert.Valid(job, result);
        Assert.Single(result.Plates);
        Assert.Equal(16, result.Plates[0].Placements.Count);
        Assert.Equal(12, calls);
    }

    [Fact]
    public void PinwheelLayoutsAreDeterministic()
    {
        static string[] Poses(NestJobResult result) => result.Plates
            .SelectMany(sheet => sheet.Placements.Select(p => string.Join('|', sheet.PlateIndex, p.PartId,
                p.X.ToString("R", CultureInfo.InvariantCulture), p.Y.ToString("R", CultureInfo.InvariantCulture),
                p.Rotation.ToString("R", CultureInfo.InvariantCulture))))
            .ToArray();

        var first = Poses(new RectanglesNestingEngine().Solve(PlateJob(20, clamps: true)));
        var second = Poses(new RectanglesNestingEngine().Solve(PlateJob(20, clamps: true)));

        Assert.Equal(first, second);
    }
}
