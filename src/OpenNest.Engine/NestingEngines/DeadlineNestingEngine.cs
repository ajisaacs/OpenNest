#nullable enable
using System;
using System.Diagnostics;
using System.Threading;
using OpenNest.Engine.Jobs;
using OpenNest.Engine.Jobs.Cutouts;

namespace OpenNest.Engine.NestingEngines;

/// <summary>
/// Runs another engine under a wall-clock limit. When the engine finishes in time its result
/// is returned unchanged. When the limit cancels it, the best whole-job plan it reported
/// (<see cref="NestJobStage.PlanImproved"/>) is returned instead, provided that plan passes
/// <see cref="NestLayoutCheck"/>; plans are ranked like <see cref="CandidateScore"/> ranks
/// results, and a tie goes to the later plan, as engines report only plans they rank higher.
/// With no valid plan by the limit, the solve fails with a <see cref="TimeoutException"/>.
/// Cancellation by the caller's own token is never turned into a result. A result the engine
/// returns, even after the limit, is its own and is returned unchanged. The engine sees the
/// job with <see cref="NestJobOptions.SearchUntilCancelled"/> set, so an engine that supports
/// it keeps improving its plan until the limit.
/// </summary>
/// <remarks>
/// The engine's plate commits are not forwarded: the returned result's commits are reported
/// once it is known. Plans are forwarded only when they beat every plan shown so far. A
/// limited solve depends on the clock, so it is not reproducible like an unlimited one, and
/// the engine may overrun the limit by however long it takes to observe cancellation. Plans
/// are expected from the solve thread, as the built-in engines report them. Cancellation
/// callbacks run on a dedicated clock thread that the solve joins before returning, so a
/// callback must not wait on the solve thread. <see cref="NestPipeline"/>'s cutout pre-pass may
/// take up to half the limit, and the solve after it gets what is left, so one instance must not
/// run two jobs at once.
/// </remarks>
public sealed class DeadlineNestingEngine : INestingEngine, ICutoutPrepassLimiter
{
    /// <summary>The longest limit accepted: about 49.7 days, kept from the original timer bound.
    /// </summary>
    public static readonly TimeSpan MaxLimit = TimeSpan.FromMilliseconds(uint.MaxValue - 1.0);

    private readonly INestingEngine inner;
    private TimeSpan prepassTime;

    public DeadlineNestingEngine(INestingEngine inner, TimeSpan limit)
    {
        ArgumentNullException.ThrowIfNull(inner);
        if (limit <= TimeSpan.Zero || limit > MaxLimit)
            throw new ArgumentOutOfRangeException(
                nameof(limit),
                $"The time limit must be positive and at most {MaxLimit}."
            );
        this.inner = inner;
        Limit = limit;
    }

    public TimeSpan Limit { get; }

    public NestJobResult Solve(
        NestJob job,
        IProgress<NestJobProgress>? progress = null,
        CancellationToken token = default
    )
    {
        ArgumentNullException.ThrowIfNull(job);
        token.ThrowIfCancellationRequested();
        // Engines that can keep searching until cancelled may use all the time.
        job = new NestJob(job.Parts, job.Plates, job.Options.WithSearchUntilCancelled(true));
        var result = SolveUntilLimit(job, progress, token);
        token.ThrowIfCancellationRequested();
        if (result == null)
            throw new InvalidOperationException("The engine returned no result.");
        CandidateProgress.ReportCommits(result, progress);
        return result;
    }

    private NestJobResult SolveUntilLimit(NestJob job, IProgress<NestJobProgress>? progress, CancellationToken token)
    {
        using var deadline = new DeadlineClock(TakeSolveTime(), token);
        var plans = new BestPlan(job, progress);
        try
        {
            return inner.Solve(job, plans, deadline.Token);
        }
        catch (OperationCanceledException)
            when (!token.IsCancellationRequested && deadline.Token.IsCancellationRequested)
        {
            if (plans.Best is not { Valid: true } best)
                throw new TimeoutException(
                    $"No valid layout was found within the {Limit.TotalSeconds:0.###} s time limit."
                );
            return best.Result;
        }
    }

    /// <summary>Runs the cutout pre-pass within half the limit; the solve after it gets the rest.</summary>
    CutoutPipelinePrepass? ICutoutPrepassLimiter.PrepareCutouts(NestJob job,
        Func<CancellationToken, CutoutPipelinePrepass?> prepare, CancellationToken token)
    {
        var started = Stopwatch.StartNew();
        using var deadline = new DeadlineClock(Limit / 2, token);
        var prepass = prepare(deadline.Token);
        prepassTime = started.Elapsed;
        return prepass;
    }

    // What the pre-pass left, at least half the limit however late it noticed its own.
    private TimeSpan TakeSolveTime()
    {
        var left = Limit - prepassTime;
        prepassTime = TimeSpan.Zero;
        return left > Limit / 2 ? left : Limit / 2;
    }

    /// <summary>Keeps the best reported plan and forwards everything but plate commits.</summary>
    private sealed class BestPlan(NestJob job, IProgress<NestJobProgress>? inner)
        : IProgress<NestJobProgress>
    {
        public CandidateScore? Best { get; private set; }

        public void Report(NestJobProgress value)
        {
            if (value == null || value.Stage == NestJobStage.PlateCommitted)
                return;
            if (value.Stage != NestJobStage.PlanImproved)
            {
                inner?.Report(value);
                return;
            }
            if (value.Plan == null)
                return;

            CandidateScore plan;
            try
            {
                plan = CandidateScore.Of(job, value.Plan, 0);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // A plan that cannot be scored is never kept or shown.
                return;
            }
            if (Best != null && Best.IsBetterThan(plan))
            {
                if (plan.Valid)
                    CandidateProgress.ReportAlternative(plan.Result, inner);
                return;
            }
            Best = plan;
            inner?.Report(value);
        }
    }
}
