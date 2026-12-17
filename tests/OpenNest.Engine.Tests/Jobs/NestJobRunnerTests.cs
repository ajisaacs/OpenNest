using OpenNest.CNC;
using OpenNest.Engine.Jobs;
using OpenNest.Geometry;

namespace OpenNest.Engine.Tests.Jobs;

public class NestJobRunnerTests
{
    [Fact]
    public void EmptyJobCompletesWithoutPlatesOrPlacementWork()
    {
        var fake = new FakePlateNester();
        var factoryCalls = 0;
        var runner = new NestJobRunner(_ =>
        {
            factoryCalls++;
            return fake;
        });
        var job = new NestJob(
            Array.Empty<NestJobPart>(),
            new[]
            {
                new NestPlateStock("finite", new Size(100, 200), 2),
                new NestPlateStock("unlimited", new Size(100, 200)),
            }
        );

        var result = runner.Solve(job);

        Assert.Equal(NestJobStatus.Complete, result.Status);
        Assert.Equal(NestJobStopReason.Completed, result.StopReason);
        Assert.Empty(result.Plates);
        Assert.Empty(result.Fulfillment);
        Assert.Collection(
            result.StockUsage,
            usage =>
            {
                Assert.Equal(0, usage.Used);
                Assert.Equal(2, usage.Remaining);
            },
            usage =>
            {
                Assert.Equal(0, usage.Used);
                Assert.Null(usage.Remaining);
            }
        );
        Assert.Equal(0, factoryCalls);
        Assert.Equal(0, fake.Calls);
    }

    [Fact]
    public void PreCanceledEmptyJobThrows()
    {
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();
        var runner = new NestJobRunner(_ => new FakePlateNester());
        var job = new NestJob(Array.Empty<NestJobPart>(), Array.Empty<NestPlateStock>());
        Assert.Throws<OperationCanceledException>(() =>
            runner.Solve(job, token: cancellation.Token)
        );
    }

    [Fact]
    public void EmptyStockReturnsIncomplete()
    {
        var part = new NestJobPart(
            "part",
            PartGeometrySnapshot.FromProgram(TestDrawingFactory.Rectangle()),
            1
        );
        var job = new NestJob(new[] { part }, Array.Empty<NestPlateStock>());
        var runner = new NestJobRunner(_ => new FakePlateNester());
        var result = runner.Solve(job);
        Assert.Equal(NestJobStatus.Incomplete, result.Status);
        Assert.Equal(NestJobStopReason.StockExhausted, result.StopReason);
        Assert.Equal(1, Assert.Single(result.Fulfillment).Unplaced);
    }

    [Fact]
    public void JobOwnsCollectionsSettingsAndExactGeometryIncludingHoleArc()
    {
        var program = TestDrawingFactory.Rectangle();
        program.MoveTo(3.123456789, 4);
        program.ArcTo(3.123456789, 4, 4, 4, RotationType.CW);
        var geometry = PartGeometrySnapshot.FromProgram(program);
        var parts = new List<NestJobPart> { new("p", geometry, 3) };
        var size = new Size(100, 200);
        var edges = new Spacing(1, 2, 3, 4);
        var stocks = new List<NestPlateStock> { new("s", size, 0, 2, edges, 3) };
        var job = new NestJob(parts, stocks);
        parts.Clear();
        stocks.Clear();
        program.Codes.Clear();
        size.Width = 0;
        edges.Left = 999;

        Assert.Single(job.Parts);
        Assert.Equal(3, job.Parts[0].Quantity);
        Assert.Equal(7, geometry.Motions.Count);
        Assert.Equal(CodeType.RapidMove, geometry.Motions[5].Type);
        Assert.Equal(CodeType.ArcMove, geometry.Motions[6].Type);
        Assert.Equal(3.123456789, geometry.Motions[6].X);
        Assert.Equal(4, geometry.Motions[6].CenterX);
        Assert.Equal(RotationType.CW, geometry.Motions[6].Rotation);
        Assert.Equal(100, job.Plates[0].Size.Width);
        Assert.Equal(1, job.Plates[0].EdgeSpacing.Left);
        Assert.Equal(0, job.Plates[0].Quantity);
        Assert.Equal("Lattice", job.Options.PlacementStrategy);
        Assert.Throws<NotSupportedException>(() => ((IList<NestJobPart>)job.Parts).Clear());
    }

    [Fact]
    public void LegacyZeroStepMeansAutomaticNotFixed()
    {
        Assert.Equal(RotationPolicyKind.Automatic, RotationPolicy.FromLegacy(0, 1, 2).Kind);
        Assert.Equal(RotationPolicyKind.Fixed, RotationPolicy.Fixed(1).Kind);
        Assert.Equal(RotationPolicyKind.BoundedSweep, RotationPolicy.BoundedSweep(0, 1, 0.5).Kind);
    }

    [Fact]
    public void ReportsTheCommittedSheetsAsThePlanAfterEachCommit()
    {
        var part = new NestJobPart(
            "part",
            PartGeometrySnapshot.FromProgram(TestDrawingFactory.Rectangle(4, 3)),
            2
        );
        var job = new NestJob(new[] { part }, new[] { new NestPlateStock("stock", new Size(20, 30)) });
        var runner = new NestJobRunner(_ => new OnePerSheetNester());
        var reports = new List<NestJobProgress>();

        var result = runner.Solve(job, new InlineProgress(reports.Add));

        var plans = reports.Where(r => r.Stage == NestJobStage.PlanImproved).ToList();
        Assert.Equal(2, plans.Count);
        // Each follows its commit and shows the sheets committed so far, unchanged by later ones.
        Assert.Equal(NestJobStage.PlateCommitted, reports[reports.IndexOf(plans[0]) - 1].Stage);
        Assert.Single(plans[0].Plan!.Plates);
        Assert.Equal(NestJobStatus.Incomplete, plans[0].Plan!.Status);
        Assert.Equal(1, Assert.Single(plans[0].Plan!.Fulfillment).Unplaced);
        Assert.Equal(NestJobStatus.Complete, plans[1].Plan!.Status);
        Assert.Equal(
            result.Plates.SelectMany(p => p.Placements),
            plans[1].Plan!.Plates.SelectMany(p => p.Placements)
        );
        Assert.Equal(0, plans[1].CommittedPlates);
    }

    [Fact]
    public void ThePlanAtTheSheetLimit_GivesTheResultsStopReason()
    {
        var part = new NestJobPart(
            "part",
            PartGeometrySnapshot.FromProgram(TestDrawingFactory.Rectangle(4, 3)),
            2
        );
        var job = new NestJob(
            new[] { part },
            new[] { new NestPlateStock("stock", new Size(20, 30)) },
            new NestJobOptions("Lattice", maxPlates: 1)
        );
        var reports = new List<NestJobProgress>();

        var result = new NestJobRunner(_ => new OnePerSheetNester()).Solve(job, new InlineProgress(reports.Add));

        var plan = Assert.Single(reports, r => r.Stage == NestJobStage.PlanImproved).Plan!;
        Assert.Equal(NestJobStopReason.PlateLimitReached, result.StopReason);
        Assert.Equal(result.StopReason, plan.StopReason);
        Assert.Equal(NestJobStatus.Incomplete, plan.Status);
    }

    [Fact]
    public void ThePlanThatUsesTheLastSheet_SaysStockRanOut()
    {
        var part = new NestJobPart(
            "part",
            PartGeometrySnapshot.FromProgram(TestDrawingFactory.Rectangle(4, 3)),
            2
        );
        var job = new NestJob(new[] { part }, new[] { new NestPlateStock("stock", new Size(20, 30), 1) });
        var reports = new List<NestJobProgress>();

        var result = new NestJobRunner(_ => new OnePerSheetNester()).Solve(job, new InlineProgress(reports.Add));

        var plan = Assert.Single(reports, r => r.Stage == NestJobStage.PlanImproved).Plan!;
        Assert.Equal(NestJobStopReason.StockExhausted, result.StopReason);
        Assert.Equal(result.StopReason, plan.StopReason);
    }

    [Fact]
    public void UnderADeadline_ReturnsTheSheetsCommittedByTheLimit()
    {
        var part = new NestJobPart(
            "part",
            PartGeometrySnapshot.FromProgram(TestDrawingFactory.Rectangle(4, 3)),
            3
        );
        var job = new NestJob(new[] { part }, new[] { new NestPlateStock("stock", new Size(20, 30)) });
        var calls = 0;
        // Places the first sheet at once, then searches the second until the limit stops it.
        var nester = new DelegateNester((request, token) =>
        {
            if (calls++ > 0)
            {
                token.WaitHandle.WaitOne(TimeSpan.FromSeconds(30));
                token.ThrowIfCancellationRequested();
                throw new InvalidOperationException("the limit never cancelled the search");
            }
            return new PlateCandidate([new NestJobPlacement(request.Parts[0].Id, 0, 0, 0, 0)]);
        });

        var result = new OpenNest.Engine.NestingEngines.DeadlineNestingEngine(
            new NestJobRunner(_ => nester),
            TimeSpan.FromSeconds(1)
        ).Solve(job);

        Assert.Equal(NestJobStatus.Incomplete, result.Status);
        Assert.Single(Assert.Single(result.Plates).Placements);
        Assert.Equal(2, Assert.Single(result.Fulfillment).Unplaced);
    }

    [Fact]
    public void ReportsNoPlanWhenNothingCommits()
    {
        var part = new NestJobPart(
            "part",
            PartGeometrySnapshot.FromProgram(TestDrawingFactory.Rectangle(4, 3)),
            1
        );
        var job = new NestJob(new[] { part }, new[] { new NestPlateStock("stock", new Size(20, 30)) });
        var reports = new List<NestJobProgress>();

        new NestJobRunner(_ => new FakePlateNester()).Solve(job, new InlineProgress(reports.Add));

        Assert.DoesNotContain(reports, r => r.Stage == NestJobStage.PlanImproved);
    }

    private sealed class InlineProgress(Action<NestJobProgress> report) : IProgress<NestJobProgress>
    {
        public void Report(NestJobProgress value) => report(value);
    }

    private sealed class DelegateNester(Func<PlatePlacementRequest, CancellationToken, PlateCandidate> place)
        : IPlateNester
    {
        public PlateCandidate Place(
            PlatePlacementRequest request,
            IProgress<NestJobProgress>? progress = null,
            CancellationToken token = default
        ) => place(request, token);
    }

    /// <summary>Places one copy of the first remaining part at the origin of each sheet.</summary>
    private sealed class OnePerSheetNester : IPlateNester
    {
        public PlateCandidate Place(
            PlatePlacementRequest request,
            IProgress<NestJobProgress>? progress = null,
            CancellationToken token = default
        ) => new([new NestJobPlacement(request.Parts[0].Id, 0, 0, 0, 0)]);
    }

    private sealed class FakePlateNester : IPlateNester
    {
        public int Calls { get; private set; }

        public PlateCandidate Place(
            PlatePlacementRequest request,
            IProgress<NestJobProgress>? progress = null,
            CancellationToken token = default
        )
        {
            Calls++;
            return new PlateCandidate(Array.Empty<NestJobPlacement>());
        }
    }
}
