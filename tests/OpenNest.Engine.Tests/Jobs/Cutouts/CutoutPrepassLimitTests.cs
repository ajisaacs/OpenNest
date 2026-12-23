using OpenNest.Engine.Jobs;
using OpenNest.Engine.Jobs.Cutouts;
using OpenNest.Engine.NestingEngines;
using OpenNest.Geometry;
using TestShapes = OpenNest.Engine.Tests.NestingEngines.Shapes;

namespace OpenNest.Engine.Tests.Jobs.Cutouts;

/// <summary>An engine under a time limit bounds the cutout pre-pass too; what the pre-pass had not
/// finished stays ordinary demand. The tests end the pre-pass at a chosen point, not at a time.</summary>
[Collection("Cutout pipeline registry")]
public class CutoutPrepassLimitTests
{
    private const int Copies = 3;

    private static readonly NestPipelineRequest Request = new("Rectangles",
        new[] { new NestItem { Drawing = new Drawing("frame", TestShapes.Ring(20, 10)), Quantity = Copies },
            new NestItem { Drawing = new Drawing("insert", TestShapes.Rectangle(6, 6)), Quantity = Copies } },
        new[] { new NestPlateStock("sheet", new Size(48, 96), null, 0.25) });

    /// <summary>Rectangles with a stand-in for its time limit; keeps every job it is asked to solve.</summary>
    private sealed class Limited(
        Func<NestJob, Func<CancellationToken, CutoutPipelinePrepass?>, CancellationToken, CutoutPipelinePrepass?> limit)
        : INestingEngine, ICutoutPrepassLimiter
    {
        public List<NestJob> Jobs { get; } = new();

        public CutoutPipelinePrepass? PrepareCutouts(NestJob job,
            Func<CancellationToken, CutoutPipelinePrepass?> prepare, CancellationToken token) => limit(job, prepare, token);

        public NestJobResult Solve(NestJob job, IProgress<NestJobProgress>? progress = null,
            CancellationToken token = default)
        {
            Jobs.Add(job);
            return NestingEngineRegistry.Create("Rectangles").Solve(job, progress, token);
        }
    }

    private sealed class Stub(Func<NestJob, CancellationToken, NestJobResult> solve) : INestingEngine
    {
        public NestJobResult Solve(NestJob job, IProgress<NestJobProgress>? progress = null,
            CancellationToken token = default) => solve(job, token);
    }

    private static CutoutPipelinePrepass? PrepareUntil(NestJob job, CancellationToken token, int bundles)
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
        if (bundles == 0)
            stop.Cancel();
        return CutoutPipelinePrepass.Prepare(job, token, stop.Token, made =>
        {
            if (made == bundles)
                stop.Cancel();
        });
    }

    private static int Proxies(NestJob job) => job.Parts.Count(p => p.Id.StartsWith(CutoutPipelinePrepass.ProxyPrefix));

    private static NestJob Job() => NestPipeline.CreateJob(Request, default).Job;

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(Copies)]
    public void APrepassOutOfTimeKeepsItsFinishedBundlesAndEveryPart(int finished)
    {
        var engine = new Limited((job, _, token) => PrepareUntil(job, token, finished));

        var result = NestPipeline.Run(engine, "Rectangles", Request);

        Assert.Equal(finished, Proxies(Assert.Single(engine.Jobs)));
        Assert.True(result.CanKeep);
        Assert.True(result.IsValid, string.Join("; ", result.Violations));
        Assert.Equal(NestJobStatus.Complete, result.Status);
        foreach (var item in Request.Items)
            Assert.Equal(Copies, result.Plates.Sum(p =>
                p.Quantity * p.Parts.Count(part => ReferenceEquals(part.BaseDrawing, item.Drawing))));
    }

    [Fact]
    public void ThePipelineGivesTheLimiterThePrepassItWouldRun()
    {
        var engine = new Limited((_, prepare, token) => prepare(token));

        NestPipeline.Run(engine, "Rectangles", Request);

        Assert.Equal(Copies, Proxies(Assert.Single(engine.Jobs)));
    }

    [Fact]
    public void TheCallersCancellationDuringThePrepassStillCancelsTheRun()
    {
        using var caller = new CancellationTokenSource();
        var engine = new Limited((job, _, token) =>
        {
            using var stop = CancellationTokenSource.CreateLinkedTokenSource(token);
            return CutoutPipelinePrepass.Prepare(job, token, stop.Token, _ => caller.Cancel());
        });

        Assert.ThrowsAny<OperationCanceledException>(() =>
            NestPipeline.Run(engine, "Rectangles", Request, token: caller.Token));
        Assert.Empty(engine.Jobs);
    }

    [Fact]
    public void ADeadlineEndsAPrepassThatWouldRunOnAndStillSolves()
    {
        var job = Job();
        var solved = new NestJobResultBuilder(job).Build(NestJobStopReason.NoPlacementFound);
        var engine = new DeadlineNestingEngine(new Stub((_, token) =>
        {
            token.ThrowIfCancellationRequested();
            return solved;
        }), TimeSpan.FromSeconds(4));
        var ended = false;

        ((ICutoutPrepassLimiter)engine).PrepareCutouts(job, stop =>
        {
            // Released by the limit; the long wait only keeps a broken limit from hanging the run.
            ended = stop.WaitHandle.WaitOne(TimeSpan.FromMinutes(1));
            return null;
        }, default);

        Assert.True(ended);
        Assert.Same(solved, engine.Solve(job));
    }

    [Fact]
    public void ADeadlinesPrepassFollowsTheCallersCancellation()
    {
        using var caller = new CancellationTokenSource();
        caller.Cancel();
        ICutoutPrepassLimiter engine = new DeadlineNestingEngine(new Stub((_, _) => null!), TimeSpan.FromMinutes(5));

        engine.PrepareCutouts(Job(), stop =>
        {
            Assert.True(stop.IsCancellationRequested);
            return null;
        }, caller.Token);
    }
}
