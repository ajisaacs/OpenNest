using System;
using System.Diagnostics;
using System.Threading;
using OpenNest.Data.MaterialLedger;
using OpenNest.Engine.Jobs;
using OpenNest.Engine.Jobs.Cutouts;
using OpenNest.Engine.NestingEngines;

namespace OpenNest.Mcp.Database;

/// <summary>
/// Runs every solve of one Auto Nest (MaterialLedger stock, then the plate defaults, and any the
/// pipeline adds) under a single wall-clock limit counted from its creation. A solve on ledger
/// stock gets half of the time left, so the plate defaults still have theirs. A solve with no
/// valid layout by then answers with an empty one instead of failing, so what an earlier stage
/// placed is kept and the next stage takes over. The cutout pre-pass before a solve counts too: it
/// gets at most half of that solve's time, and none once the limit is reached.
/// </summary>
internal sealed class StagedDeadlineEngine(INestingEngine inner, TimeSpan limit) : INestingEngine, ICutoutPrepassLimiter
{
    private readonly Stopwatch clock = Stopwatch.StartNew();

    // A late stage still gets a moment to place the simple jobs; short limits keep it in proportion.
    private readonly TimeSpan minimum = limit / 4 < SolveBudget.MinimumShare ? limit / 4 : SolveBudget.MinimumShare;

    /// <summary>True once a solve ran out of time with no layout.</summary>
    public bool TimedOut { get; private set; }

    public TimeSpan Limit => limit;

    public NestJobResult Solve(NestJob job, IProgress<NestJobProgress> progress = null, CancellationToken token = default)
    {
        var share = Share(job);
        try
        {
            return new DeadlineNestingEngine(inner, share > minimum ? share : minimum).Solve(job, progress, token);
        }
        catch (TimeoutException) when (!token.IsCancellationRequested)
        {
            TimedOut = true;
            return new NestJobResultBuilder(job).Build(NestJobStopReason.NoPlacementFound);
        }
    }

    CutoutPipelinePrepass ICutoutPrepassLimiter.PrepareCutouts(NestJob job,
        Func<CancellationToken, CutoutPipelinePrepass> prepare, CancellationToken token)
    {
        using var deadline = new DeadlineClock(Share(job) / 2, token);
        return prepare(deadline.Token);
    }

    /// <summary>The time left for this stage; zero or less once the limit is reached.</summary>
    private TimeSpan Share(NestJob job)
    {
        var left = limit - clock.Elapsed;
        return OffersLedgerStock(job) ? left / 2 : left;
    }

    private static bool OffersLedgerStock(NestJob job) =>
        job.Plates.Count > 0 && LedgerStockMapper.IsLedgerId(job.Plates[0].Id);
}
