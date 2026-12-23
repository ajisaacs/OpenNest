using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenNest.Engine.Jobs;

namespace OpenNest.Mcp.Database;

/// <summary>
/// Remembers what the engine answered while a copy of a nest was tried, so the same layout can be
/// put on the nest itself without searching again. The replay goes through Auto Nest like any
/// solve, which validates the layout against the nest it is put on.
/// </summary>
internal sealed class TrialRecorder(INestingEngine inner) : INestingEngine
{
    private readonly List<(NestJob Job, NestJobResult Result)> solves = new();

    public NestJobResult Solve(NestJob job, IProgress<NestJobProgress> progress = null, CancellationToken token = default)
    {
        var result = inner.Solve(job, progress, token);
        solves.Add((job, result));
        return result;
    }

    /// <summary>An engine that gives the recorded answers in order, each only to the job it was made for.</summary>
    public INestingEngine Replay() => new Player(solves.ToList());

    private sealed class Player(IReadOnlyList<(NestJob Job, NestJobResult Result)> solves) : INestingEngine
    {
        private int next;

        public NestJobResult Solve(NestJob job, IProgress<NestJobProgress> progress = null, CancellationToken token = default)
        {
            token.ThrowIfCancellationRequested();
            if (next >= solves.Count || !SameQuestion(solves[next].Job, job))
                throw new InvalidOperationException("The trial's layout does not fit the nest.");
            return OnStockOf(job, solves[next++].Result);
        }

        // Ids are given in the nest's drawing order, which a copy read from its archive keeps.
        private static bool SameQuestion(NestJob asked, NestJob job) =>
            asked.Parts.Select(p => (p.Id, p.Quantity)).SequenceEqual(job.Parts.Select(p => (p.Id, p.Quantity)))
            && asked.Plates.Select(s => (s.Id, s.Quantity)).SequenceEqual(job.Plates.Select(s => (s.Id, s.Quantity)));

        private static NestJobResult OnStockOf(NestJob job, NestJobResult result) =>
            new(result.Status, result.StopReason,
                result.Plates.Select(plate => new NestJobPlateResult(plate.PlateIndex,
                    job.Plates.First(stock => stock.Id == plate.StockId), plate.Placements, plate.CommonLines)),
                result.Fulfillment, result.StockUsage);
    }
}
