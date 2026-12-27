using System.Threading;
using OpenNest.Clamps;
using OpenNest.Engine.Jobs;
using OpenNest.Engine.NestingEngines.Irregular;
using OpenNest.Geometry;
using static OpenNest.Engine.Tests.NestingEngines.JobBuilder;
using static OpenNest.Engine.Tests.NestingEngines.Shapes;

namespace OpenNest.Engine.Tests.NestingEngines;

public class IrregularInterlockTests
{
    /// <summary>Three parts with a slanted side and a smaller one whose side slants less.</summary>
    private static NestJob FlaredPartsAndWedge(RotationPolicy rotation, params ClampZone[] clamps) =>
        FlaredPartsAndWedges(3, 1, rotation, clamps);

    private static NestJob FlaredPartsAndWedges(int flared, int wedges, RotationPolicy rotation,
        params ClampZone[] clamps) =>
        Job(new[]
        {
            Part("flared", Polyline((0, 0), (48, 0), (48, 12), (12, 31), (0, 31)), flared, rotation),
            Part("wedge", Polyline((0, 0), (36, 0), (36, 6), (20, 22), (0, 22)), wedges, rotation),
        }, new[]
        {
            Stock("sheet", 60, 120, spacing: 0.25, edge: new Spacing(0.25, 0.25), clampZones: clamps),
        });

    [Fact]
    public void FewPartsInterlockIntoAShorterSheet()
    {
        var job = FlaredPartsAndWedge(RotationPolicy.Automatic);

        var before = new IrregularNestingEngine { InterlockSheets = false }.Solve(job);
        var after = new IrregularNestingEngine().Solve(job);

        LayoutAssert.Valid(job, after);
        Assert.Equal(NestJobStatus.Complete, after.Status);
        Assert.Single(after.Plates);
        // The sheet is 60 wide: at least ten more inches of drop.
        var drop = NestJobCost.CompactnessOffcut(job, after);
        var dropBefore = NestJobCost.CompactnessOffcut(job, before);
        Assert.True(drop > dropBefore + 600, $"{drop} against {dropBefore}");
    }

    [Fact]
    public void EverySheetOfAPlanInterlocks()
    {
        // Two sheets of three flared parts and a wedge, then one of wedges alone.
        var job = FlaredPartsAndWedges(6, 4, RotationPolicy.Automatic);

        var result = Interlock(job, new[] { 0, 0, 0, 1 }, new[] { 0, 0, 0, 1 }, new[] { 1, 1 });

        // Every sheet was packed again: as given, their parts overlap.
        LayoutAssert.Valid(job, result);
        Assert.Equal(new[] { 4, 4, 2 }, result.Plates.Select(p => p.Placements.Count));
    }

    [Fact]
    public void TheAnglesAPartIsOfferedFollowItsNeighborsOnTheSheet()
    {
        // The last sheet is searched first, and its bars have no slanted side to lie along.
        var mixed = new[] { 0, 0, 0, 0, 1 };
        var alone = BarsAndTriangle(bars: 4);
        var behindBars = BarsAndTriangle(bars: 6);

        var expected = Interlock(alone, mixed);
        var result = Interlock(behindBars, mixed, new[] { 0, 0 });

        Assert.Equal(NestJobCost.CompactnessOffcut(alone, expected.Plates[0]),
            NestJobCost.CompactnessOffcut(behindBars, result.Plates[0]), 3);
    }

    private static NestJob BarsAndTriangle(int bars) =>
        Job(new[]
        {
            Part("bar", Rectangle(40, 14), bars, RotationPolicy.Automatic),
            Part("triangle", Polyline((0, 0), (50, 0), (0, 30)), 1, RotationPolicy.Automatic),
        }, new[] { Stock("sheet", 60, 120, spacing: 0.25, edge: new Spacing(0.25, 0.25)) });

    /// <summary>The interlocking pass on a plan of the given sheets, each a list of part types.</summary>
    private static NestJobResult Interlock(NestJob job, params int[][] sheets)
    {
        var types = PartCatalog.Build(job);
        var stock = job.Plates[0];
        var plan = sheets.Select(parts =>
            new SheetFill(stock, FromEndToEnd(types, stock, parts), parts.Sum(t => types[t].Area)));
        return new IrregularNestingEngine().InterlockForTesting(job, plan.ToArray());
    }

    /// <summary>The first part at the start of the sheet and the rest stacked at its far corner,
    /// overlapping: a sheet with no drop, for a search that packs the parts again.</summary>
    private static List<Placed> FromEndToEnd(
        IReadOnlyList<global::OpenNest.Engine.NestingEngines.Irregular.PartType> types, NestPlateStock stock,
        params int[] parts)
    {
        var work = stock.WorkArea;
        return parts.Select(t => types[t].Orientations[0])
            .Select((o, i) => i == 0
                ? new Placed(o, work.Left - o.MinX, work.Bottom - o.MinY)
                : new Placed(o, work.Right - o.MaxX, work.Top - o.MaxY)).ToList();
    }

    [Fact]
    public void TheSameSheetInterlocksTheSameWay()
    {
        var job = FlaredPartsAndWedge(RotationPolicy.Automatic);

        var first = new IrregularNestingEngine().Solve(job);
        var second = new IrregularNestingEngine().Solve(job);

        Assert.Equal(first.Plates.Single().Placements, second.Plates.Single().Placements);
    }

    [Fact]
    public void LockedPartsAreNotTurned()
    {
        var job = FlaredPartsAndWedge(RotationPolicy.Fixed(0));

        var result = new IrregularNestingEngine().Solve(job);

        LayoutAssert.Valid(job, result);
        Assert.All(result.Plates.SelectMany(p => p.Placements), p => Assert.Equal(0, p.Rotation));
    }

    [Fact]
    public void PartsKeepClearOfClamps()
    {
        var job = FlaredPartsAndWedge(RotationPolicy.Automatic,
            new ClampZone("clamp", new Box(20, 0, 4, 2)));
        var types = PartCatalog.Build(job);
        var stock = job.Plates[0];
        var current = FromEndToEnd(types, stock, 0, 0, 1);

        var fill = new InterlockSqueeze(types, new NoFitCache(stock.PartSpacing), stock,
            new ClampObstacles(stock), new WorkCounter(), type => type.Orientations)
            .Fill(current, PackAxis.X, CancellationToken.None);

        Assert.NotNull(fill);
        var builder = new NestJobResultBuilder(job);
        builder.AddSheet(stock, fill!.Parts.Select(p =>
            (types[p.Orientation.TypeIndex].Part.Id, p.X, p.Y, p.Orientation.Rotation)));
        var result = builder.Build(NestJobStopReason.NoPlacementFound);
        Assert.Empty(NestLayoutCheck.Violations(job, result));
    }

    [Fact]
    public void OnlySheetsOfFewPartsAndMixesAreSearched()
    {
        Assert.True(InterlockSqueeze.Applies(new[] { 4, 1 }));
        Assert.False(InterlockSqueeze.Applies(new[] { 1 }));
        Assert.True(InterlockSqueeze.Applies(new[] { InterlockSqueeze.MaxParts }));
        Assert.False(InterlockSqueeze.Applies(new[] { InterlockSqueeze.MaxParts + 1 }));
        Assert.True(InterlockSqueeze.Applies(new[] { 1, 1, 1, 1, 1, 1 }));
        Assert.False(InterlockSqueeze.Applies(new[] { 1, 1, 1, 1, 1, 1, 1 }));
    }

    [Fact]
    public void APartIsTurnedToLieAlongItsNeighborsSlantedSide()
    {
        var types = PartCatalog.Build(FlaredPartsAndWedge(RotationPolicy.Automatic));

        var angles = ContactAngles.For(types[0], types);

        // The wedge's side falls 16 over 16.
        var slant = System.Math.Atan2(16, 16);
        Assert.Contains(angles, a =>
            System.Math.Abs(System.Math.IEEERemainder(a + slant, System.Math.PI / 2)) < 1e-6);
        Assert.True(angles.Count <= ContactAngles.MaxAngles);
    }
}
