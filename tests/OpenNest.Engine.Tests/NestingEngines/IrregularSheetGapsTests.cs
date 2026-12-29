using OpenNest.CutOffs;
using OpenNest.Engine.Jobs;
using OpenNest.Engine.NestingEngines.Irregular;
using OpenNest.Geometry;
using static OpenNest.Engine.Tests.NestingEngines.JobBuilder;
using static OpenNest.Engine.Tests.NestingEngines.Shapes;

namespace OpenNest.Engine.Tests.NestingEngines;

public class IrregularSheetGapsTests
{
    private const int Wedge = 0;
    private const int Tab = 1;
    private const int Panel = 2;

    /// <summary>A wedge that leaves half its sheet empty, a panel and small tabs.</summary>
    private static NestJob WedgePanelAndTabs(int panels, int tabs, int tabPriority = 0,
        double wedgeLength = 118, double spacing = 0.25, CutOffAxis? offcutCut = null,
        double tabHeight = 9) =>
        Job(new[]
        {
            Part("wedge", Polyline((0, 0), (wedgeLength, 0), (0, 46)), 1,
                RotationPolicy.Automatic),
            Part("tab", Rectangle(4, tabHeight), tabs, RotationPolicy.Automatic, tabPriority),
            Part("panel", Rectangle(60, 46), 1, RotationPolicy.Automatic),
        }.Take(panels == 0 ? 2 : 3).ToArray(),
            new[] { Stock("sheet", 48, 120, spacing, new Spacing(0.25, 0.25)) },
            new NestJobOptions(offcutCut: offcutCut));

    [Fact]
    public void SmallPartsMoveIntoAnotherSheetsScrapAndGrowTheDrop()
    {
        var job = WedgePanelAndTabs(panels: 1, tabs: 8);

        var result = FillGaps(job, new[] { (Wedge, 0.0, 0.0) },
            Row(8, 60.25).Prepend((Panel, 0.0, 0.0)).ToArray());

        LayoutAssert.Valid(job, result);
        Assert.Equal(new[] { 9, 1 }, result.Plates.Select(p => p.Placements.Count));
        // Only the panel is left on its sheet: the drop runs from it to the far edge.
        Assert.True(NestJobCost.CompactnessOffcut(job, result.Plates[1]) > 59 * 47);
    }

    [Fact]
    public void ASheetWhosePartsAllFitInScrapIsSaved()
    {
        var job = WedgePanelAndTabs(panels: 0, tabs: 6);

        var result = FillGaps(job, new[] { (Wedge, 0.0, 0.0) }, Row(6, 0));

        LayoutAssert.Valid(job, result);
        Assert.Equal(7, Assert.Single(result.Plates).Placements.Count);
    }

    [Fact]
    public void ASheetKeepsItsOwnDrop()
    {
        // The wedge ends halfway, so its sheet has a drop as well as a gap beside the slant.
        var job = WedgePanelAndTabs(panels: 1, tabs: 12, wedgeLength: 60);

        var result = FillGaps(job, new[] { (Wedge, 0.0, 0.0) },
            Row(12, 60.25).Prepend((Panel, 0.0, 0.0)).ToArray());

        LayoutAssert.Valid(job, result);
        Assert.True(result.Plates[0].Placements.Count > 1);
        Assert.True(NestJobCost.CompactnessOffcut(job, result.Plates[0]) > 59 * 47);
    }

    [Fact]
    public void PartsOfDifferentPrioritiesStayOnTheirSheets()
    {
        var job = WedgePanelAndTabs(panels: 0, tabs: 6, tabPriority: 1);

        var result = FillGaps(job, new[] { (Wedge, 0.0, 0.0) }, Row(6, 0));

        Assert.Equal(new[] { 1, 6 }, result.Plates.Select(p => p.Placements.Count));
    }

    [Fact]
    public void PartsNestedLineOnLineStayTogether()
    {
        // At zero spacing the tabs share their edges; moved beside a slant they would stop short.
        var job = WedgePanelAndTabs(panels: 0, tabs: 6, spacing: 0);

        var result = FillGaps(job, new[] { (Wedge, 0.0, 0.0) }, Row(6, 0));

        Assert.Equal(new[] { 1, 6 }, result.Plates.Select(p => p.Placements.Count));
    }

    [Fact]
    public void ADropAlongTheTopGrowsWhenOnlyThatCounts()
    {
        // A full row of tabs and six more on top of it, which set where the drop starts.
        var job = WedgePanelAndTabs(panels: 0, tabs: 34, offcutCut: CutOffAxis.Horizontal,
            tabHeight: 20);
        var second = Row(6, 0).Select(p => (p.Item1, p.Item2, 20.25));

        var result = FillGaps(job, new[] { (Wedge, 0.0, 0.0) },
            Row(28, 0).Concat(second).ToArray());

        LayoutAssert.Valid(job, result);
        // More tabs than that move, and those left are the row along the bottom.
        Assert.Equal(2, result.Plates.Count);
        Assert.True(NestJobCost.CompactnessOffcut(job, result.Plates[1]) > 27 * 119);
    }

    [Fact]
    public void EachBetterPlanIsReportedAsItIsFound()
    {
        var job = WedgePanelAndTabs(panels: 0, tabs: 6);
        var sheets = new List<int>();

        FillGaps(job, new IrregularNestingEngine(), sheets.Add,
            new[] { (Wedge, 0.0, 0.0) }, Row(3, 0), Row(3, 0));

        Assert.Equal(new[] { 2, 1 }, sheets);
    }

    [Fact]
    public void TheWorkLimitHoldsWithinOneSheetsMoves()
    {
        var job = WedgePanelAndTabs(panels: 0, tabs: 6);

        var result = FillGaps(job, new IrregularNestingEngine { MaxGapWork = 1 }, null,
            new[] { (Wedge, 0.0, 0.0) }, Row(6, 0));

        Assert.Equal(new[] { 1, 6 }, result.Plates.Select(p => p.Placements.Count));
    }

    /// <summary>Tabs standing side by side from <paramref name="left"/> on.</summary>
    private static (int, double, double)[] Row(int tabs, double left) =>
        Enumerable.Range(0, tabs).Select(i => (Tab, left + i * 4.25, 0.0)).ToArray();

    /// <summary>The pass on a plan of the given sheets, each part at its first orientation with its
    /// lower left corner at a distance from the work area's.</summary>
    private static NestJobResult FillGaps(NestJob job,
        params (int Type, double X, double Y)[][] sheets) =>
        FillGaps(job, new IrregularNestingEngine(), null, sheets);

    private static NestJobResult FillGaps(NestJob job, IrregularNestingEngine engine,
        Action<int>? improved, params (int Type, double X, double Y)[][] sheets)
    {
        var types = PartCatalog.Build(job);
        var stock = job.Plates[0];
        var plan = sheets.Select(parts => new SheetFill(stock, parts.Select(p =>
        {
            var pose = types[p.Type].Orientations[0];
            return new Placed(pose, stock.WorkArea.Left + p.X - pose.MinX,
                stock.WorkArea.Bottom + p.Y - pose.MinY);
        }).ToList(), parts.Sum(p => types[p.Type].Area)));
        return engine.FillGapsForTesting(job, plan.ToArray(), improved);
    }
}
