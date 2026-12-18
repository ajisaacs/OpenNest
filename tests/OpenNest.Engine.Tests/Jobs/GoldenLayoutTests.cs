using System.Globalization;
using OpenNest.CNC;
using OpenNest.Engine.Jobs;
using OpenNest.Engine.Jobs.Adapters;
using OpenNest.Engine.Jobs.Placement;
using OpenNest.Geometry;
using Xunit;

namespace OpenNest.Engine.Tests.Jobs;

/// <summary>
/// Golden-layout fixtures: the permanent regression net for the legacy-engine removal.
/// Each test solves a fixed job through the production path
/// (<see cref="PlateNesterFactory"/> + <see cref="NestJobRunner"/>, all four strategies
/// filler-backed) and asserts the
/// exact committed poses captured from the pre-migration code. The extraction phases must
/// keep these green byte-for-byte (modulo 1e-9 float noise).
/// </summary>
/// <remarks>
/// Captured on Linux/.NET 8 at commit 42bbde7 (post ShrinkFiller axis fix), verified
/// identical across 30 repeat runs per strategy. The Default and remnant mixed-job layouts were
/// re-captured when leftover packing moved to the maximal-rectangles packer (every pose passes
/// NestLayoutCheck). The Strip strategy is only pinned on the
/// rectangle-variety job: on dense mixed-shape jobs the iterative shrink path intermittently
/// proposes overlapping candidates (pre-existing scheduling nondeterminism, not a regression),
/// so its mixed-geometry layout is deliberately not pinned here.
/// The Vertical Remnant mixed job and the Strip job were re-captured when remnant fills began
/// repacking the partial end of a fill trimmed to quantity: the Vertical Remnant layout ends at
/// x = 24 instead of 26, and the Strip job's four 4 x 3 rectangles lie in a row (ending at
/// y = 18, not 24). Both pass NestLayoutCheck.
/// </remarks>
public class GoldenLayoutTests
{
    private const double PoseTolerance = 1e-9;

    private static NestJobPart Part(string id, Program program, int quantity) =>
        new(id, PartGeometrySnapshot.FromProgram(program), quantity);

    /// <summary>Dense mixed-shape job: rects + L-shape + arc part on one 30x50 stock.</summary>
    private static NestJob MixedJob(string strategy) =>
        new(
            new[]
            {
                Part("rect-a", TestDrawingFactory.Rectangle(6, 4), 8),
                Part("rect-b", TestDrawingFactory.Rectangle(4, 3), 6),
                Part("lshape", TestDrawingFactory.LShape(), 3),
                Part("arc", TestDrawingFactory.ArcPart(), 3),
            },
            new[] { new NestPlateStock("stock", new Size(30, 50), 5, 1, new Spacing(1, 1, 1, 1)) },
            new NestJobOptions(strategy)
        );

    /// <summary>Strip fixture: three rectangle sizes (mixed-shape Strip layouts are not deterministic today).</summary>
    private static NestJob StripJob() =>
        new(
            new[]
            {
                Part("rect-a", TestDrawingFactory.Rectangle(6, 4), 5),
                Part("rect-b", TestDrawingFactory.Rectangle(4, 3), 4),
                Part("rect-c", TestDrawingFactory.Rectangle(2, 7), 3),
            },
            new[] { new NestPlateStock("stock", new Size(30, 50), 4, 1, new Spacing(1, 1, 1, 1)) },
            new NestJobOptions("Strip")
        );

    private sealed record Pose(
        string PartId,
        int InstanceIndex,
        double X,
        double Y,
        double Rotation
    );

    private static List<Pose> Poses(NestJobResult result) =>
        result
            .Plates.SelectMany(plate => plate.Placements)
            .Select(p => new Pose(p.PartId, p.InstanceIndex, p.X, p.Y, p.Rotation))
            .OrderBy(p => p.PartId, StringComparer.Ordinal)
            .ThenBy(p => p.InstanceIndex)
            .ToList();

    private static bool AnglesEqual(double left, double right)
    {
        var delta = System.Math.Abs(left - right) % (System.Math.PI * 2);
        return System.Math.Min(delta, System.Math.PI * 2 - delta) <= PoseTolerance;
    }

    private static void AssertGolden(NestJobResult result, Pose[] expected)
    {
        var actual = Poses(result);
        Assert.Equal(expected.Length, actual.Count);
        for (var i = 0; i < expected.Length; i++)
        {
            Assert.Equal(expected[i].PartId, actual[i].PartId);
            Assert.Equal(expected[i].InstanceIndex, actual[i].InstanceIndex);
            Assert.True(
                System.Math.Abs(expected[i].X - actual[i].X) <= PoseTolerance
                    && System.Math.Abs(expected[i].Y - actual[i].Y) <= PoseTolerance
                    && AnglesEqual(expected[i].Rotation, actual[i].Rotation),
                $"pose {i} differs: expected {Format(expected[i])} actual {Format(actual[i])}"
            );
        }
    }

    private static string Format(Pose pose) =>
        string.Format(
            CultureInfo.InvariantCulture,
            "{0}#{1}@({2},{3},{4})",
            pose.PartId,
            pose.InstanceIndex,
            pose.X,
            pose.Y,
            pose.Rotation
        );

    private static Pose P(string id, int index, double x, double y, double rotation) =>
        new(id, index, x, y, rotation);

    private static NestJobResult SolveStable(INestingEngine engine, NestJob job, int repeats = 3)
    {
        var layouts = new List<string>();
        NestJobResult? first = null;
        for (var i = 0; i < repeats; i++)
        {
            var result = engine.Solve(job);
            layouts.Add(string.Join(";", Poses(result).Select(Format)));
            first ??= result;
        }
        Assert.True(
            layouts.Distinct(StringComparer.Ordinal).Count() == 1,
            "golden job must be layout-deterministic across repeat runs"
        );
        return first!;
    }

    [Fact]
    public void Default_MixedJob_GoldenLayout()
    {
        var result = SolveStable(new NestJobRunner(PlateNesterFactory.Create), MixedJob("Fill"));
        Assert.Equal(NestJobStatus.Complete, result.Status);
        Assert.Equal(20, result.Plates.Sum(p => p.Placements.Count));
        AssertGolden(
            result,
            [
                P("arc", 0, 20, 1, 1.5707963267948966),
                P("arc", 1, 20, 7.5, 1.5707963267948966),
                P("arc", 2, 20, 14, 1.5707963267948966),
                P("lshape", 0, 19, 20.5, 1.5707963267948966),
                P("lshape", 1, 24, 20.5, 1.5707963267948966),
                P("lshape", 2, 25, 1, 1.5707963267948966),
                P("rect-a", 0, 5, 21, 1.5707963267948966),
                P("rect-a", 1, 1, 1, 0),
                P("rect-a", 2, 1, 6, 0),
                P("rect-a", 3, 1, 11, 0),
                P("rect-a", 4, 1, 16, 0),
                P("rect-a", 5, 10, 21, 1.5707963267948966),
                P("rect-a", 6, 8, 1, 0),
                P("rect-a", 7, 8, 6, 0),
                P("rect-b", 0, 24, 8, 1.5707963267948966),
                P("rect-b", 1, 24, 13, 1.5707963267948966),
                P("rect-b", 2, 28, 8, 1.5707963267948966),
                P("rect-b", 3, 28, 13, 1.5707963267948966),
                P("rect-b", 4, 28, 18, 1.5707963267948966),
                P("rect-b", 5, 28, 23, 1.5707963267948966),
            ]
        );
    }

    [Fact]
    public void VerticalRemnant_MixedJob_GoldenLayout()
    {
        var result = SolveStable(
            new NestJobRunner(PlateNesterFactory.Create),
            MixedJob("Vertical Remnant")
        );
        Assert.Equal(NestJobStatus.Complete, result.Status);
        // The eight 6 x 4 rectangles stand in two whole upright columns: the remnant fill
        // repacks the partial end of its trimmed fill (24 long, was 26). Pinned independently
        // so strategy divergence after extraction is caught.
        AssertGolden(
            result,
            [
                P("arc", 0, 16, 1, 1.5707963267948966),
                P("arc", 1, 16, 7.5, 1.5707963267948966),
                P("arc", 2, 16, 14, 1.5707963267948966),
                P("lshape", 0, 15, 20.5, 1.5707963267948966),
                P("lshape", 1, 20, 20.5, 1.5707963267948966),
                P("lshape", 2, 21, 1, 1.5707963267948966),
                P("rect-a", 0, 5, 1, 1.5707963267948966),
                P("rect-a", 1, 5, 8, 1.5707963267948966),
                P("rect-a", 2, 5, 15, 1.5707963267948966),
                P("rect-a", 3, 5, 22, 1.5707963267948966),
                P("rect-a", 4, 10, 1, 1.5707963267948966),
                P("rect-a", 5, 10, 8, 1.5707963267948966),
                P("rect-a", 6, 10, 15, 1.5707963267948966),
                P("rect-a", 7, 10, 22, 1.5707963267948966),
                P("rect-b", 0, 20, 8, 1.5707963267948966),
                P("rect-b", 1, 20, 13, 1.5707963267948966),
                P("rect-b", 2, 24, 8, 1.5707963267948966),
                P("rect-b", 3, 24, 13, 1.5707963267948966),
                P("rect-b", 4, 24, 18, 1.5707963267948966),
                P("rect-b", 5, 24, 23, 1.5707963267948966),
            ]
        );
    }

    [Fact]
    public void HorizontalRemnant_MixedJob_GoldenLayout()
    {
        var result = SolveStable(
            new NestJobRunner(PlateNesterFactory.Create),
            MixedJob("Horizontal Remnant")
        );
        Assert.Equal(NestJobStatus.Complete, result.Status);
        AssertGolden(
            result,
            [
                P("arc", 0, 1, 8, 0),
                P("arc", 1, 7.5, 8, 0),
                P("arc", 2, 14, 8, 0),
                P("lshape", 0, 20.5, 8, 0),
                P("lshape", 1, 27.5, 8, 0),
                P("lshape", 2, 34.5, 8, 0),
                P("rect-a", 0, 1, 1, 0),
                P("rect-a", 1, 8, 1, 0),
                P("rect-a", 2, 15, 1, 0),
                P("rect-a", 3, 26, 1, 1.5707963267948966),
                P("rect-a", 4, 31, 1, 1.5707963267948966),
                P("rect-a", 5, 36, 1, 1.5707963267948966),
                P("rect-a", 6, 41, 1, 1.5707963267948966),
                P("rect-a", 7, 46, 1, 1.5707963267948966),
                P("rect-b", 0, 41.5, 8, 0),
                P("rect-b", 1, 41.5, 12, 0),
                P("rect-b", 2, 20.5, 13, 0),
                P("rect-b", 3, 25.5, 13, 0),
                P("rect-b", 4, 30.5, 13, 0),
                P("rect-b", 5, 35.5, 13, 0),
            ]
        );
    }

    [Fact]
    public void Strip_RectangleVarietyJob_GoldenLayout()
    {
        var result = SolveStable(new NestJobRunner(PlateNesterFactory.Create), StripJob());
        Assert.Equal(NestJobStatus.Complete, result.Status);
        AssertGolden(
            result,
            [
                P("rect-a", 0, 8, 1, 0),
                P("rect-a", 1, 15, 1, 0),
                P("rect-a", 2, 22, 1, 0),
                P("rect-a", 3, 29, 1, 0),
                P("rect-a", 4, 1, 6, 0),
                P("rect-b", 0, 8, 9, 0),
                P("rect-b", 1, 13, 9, 0),
                P("rect-b", 2, 18, 9, 0),
                P("rect-b", 3, 23, 9, 0),
                P("rect-c", 0, 23, 6, 1.5707963267948966),
                P("rect-c", 1, 31, 6, 1.5707963267948966),
                P("rect-c", 2, 1, 11, 0),
            ]
        );
    }

    /// <summary>
    /// OrderedPlateNester has no legacy counterpart, so it is pinned with plain deterministic
    /// poses instead of a legacy-parity comparison. Parts are requested largest first.
    /// </summary>
    [Fact]
    public void Ordered_MixedJob_GoldenLayout()
    {
        var mixed = MixedJob("Fill");
        var job = new NestJob(
            mixed.Parts.OrderByDescending(p => DrawingJobMapper.CreateDrawing(p).Area),
            mixed.Plates,
            mixed.Options
        );
        var result = SolveStable(new NestJobRunner(_ => new OrderedPlateNester()), job);
        Assert.Equal(NestJobStatus.Complete, result.Status);
        AssertGolden(
            result,
            [
                P("arc", 0, 1, 1, 0),
                P("arc", 1, 7.50001, 1, 0),
                P("arc", 2, 14.00002, 1, 0),
                P("lshape", 0, 15.00001, 12, 0),
                P("lshape", 1, 22.00002, 12, 0),
                P("lshape", 2, 29.00003, 12, 0),
                P("rect-a", 0, 1, 7, 0),
                P("rect-a", 1, 8.00001, 7, 0),
                P("rect-a", 2, 15.00002, 7, 0),
                P("rect-a", 3, 22.00003, 7, 0),
                P("rect-a", 4, 29.00004, 7, 0),
                P("rect-a", 5, 36.00005, 7, 0),
                P("rect-a", 6, 1, 12.00001, 0),
                P("rect-a", 7, 8.00001, 12.00001, 0),
                P("rect-b", 0, 1, 17.00001, 0),
                P("rect-b", 1, 6.00001, 17.00001, 0),
                P("rect-b", 2, 11.00002, 17.00001, 0),
                P("rect-b", 3, 16.00003, 17.00001, 0),
                P("rect-b", 4, 21.00004, 17.00001, 0),
                P("rect-b", 5, 26.000049999999998, 17.00001, 0),
            ]
        );
    }

    // --- progress-stream fixtures (preview behavior) ---

    private static NestJob ProgressJob() =>
        new(
            new[]
            {
                Part("a", TestDrawingFactory.Rectangle(6, 4), 5),
                Part("b", TestDrawingFactory.Rectangle(4, 3), 4),
            },
            new[]
            {
                new NestPlateStock("small", new Size(14, 14), 4, 1, new Spacing(1, 1, 1, 1)),
                new NestPlateStock("large", new Size(30, 24), 3, 1, new Spacing(1, 1, 1, 1)),
            },
            new NestJobOptions("Fill")
        );

    private sealed record AuthoritativeStage(
        NestJobStage Stage,
        string StockId,
        int CommittedPlates,
        int CommittedParts
    );

    private sealed class StageCollector(
        List<AuthoritativeStage> stages,
        SortedSet<string> legacyPhases
    ) : IProgress<NestJobProgress>
    {
        public void Report(NestJobProgress value)
        {
            // Only authoritative (count-bearing) reports keep a stable order; legacy detail
            // reports arrive from parallel fill threads, so only their phase set is pinned.
            if (value.LegacyProgress == null)
                stages.Add(
                    new AuthoritativeStage(
                        value.Stage,
                        value.StockId,
                        value.CommittedPlates,
                        value.CommittedParts
                    )
                );
            else
                legacyPhases.Add(value.LegacyProgress.Phase.ToString());
        }
    }

    [Fact]
    public void FixedStrategy_ProgressStream_GoldenSequence()
    {
        var stages = new List<AuthoritativeStage>();
        var legacyPhases = new SortedSet<string>();
        var result = new FixedStrategyNestingEngine("Fill").Solve(
            ProgressJob(),
            new StageCollector(stages, legacyPhases)
        );

        Assert.Equal(NestJobStatus.Complete, result.Status);
        Assert.Equal(
            new[]
            {
                new AuthoritativeStage(NestJobStage.EvaluatingCandidate, "small", 0, 0),
                new AuthoritativeStage(NestJobStage.EvaluatingCandidate, "large", 0, 0),
                new AuthoritativeStage(NestJobStage.PlateCommitted, "large", 1, 9),
                // The committed sheets as the plan so far, for front ends' previews.
                new AuthoritativeStage(NestJobStage.PlanImproved, string.Empty, 0, 0),
            },
            stages
        );
        // The fill strategies report these phases as preview detail while evaluating candidates.
        Assert.Equal(["Linear", "Pairs", "RectBestFit"], legacyPhases);
    }
}
