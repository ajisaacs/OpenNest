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
        Job(new[]
        {
            Part("flared", Polyline((0, 0), (48, 0), (48, 12), (12, 31), (0, 31)), 3, rotation),
            Part("wedge", Polyline((0, 0), (36, 0), (36, 6), (20, 22), (0, 22)), 1, rotation),
        }, new[]
        {
            Stock("sheet", 60, 120, spacing: 0.25, edge: new Spacing(0.25, 0.25), clampZones: clamps),
        });

    [Fact]
    public void FewPartsInterlockIntoAShorterSheet()
    {
        var job = FlaredPartsAndWedge(RotationPolicy.Automatic);

        var before = new IrregularNestingEngine { InterlockLastSheet = false }.Solve(job);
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
        // Only where the parts reach matters to the search: here, the end of the sheet.
        var current = new[] { 0, 0, 1 }.Select(t => types[t].Orientations[0])
            .Select(o => new Placed(o, stock.WorkArea.Right - o.MaxX, stock.WorkArea.Top - o.MaxY))
            .ToList();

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
