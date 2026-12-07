#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using OpenNest.Engine.CirclePacking;
using OpenNest.Engine.Jobs;
using OpenNest.Engine.Jobs.Cutouts;

namespace OpenNest.Engine.NestingEngines.Circles;

/// <summary>
/// Round-part nesting engine: every part is packed as its minimum enclosing circle
/// (<see cref="Item"/>), so blanks, washers, flanges and gears by their tip circle pack as discs
/// with exact tangent placement. Rings already nested inside rings by the cutout pre-pass arrive as
/// their outer frame and pack the same way.
///
/// Bids only on round jobs: when any readable part fills less than
/// <see cref="MinFillRatio"/> of its enclosing circle, it returns everything unplaced at once, so
/// Default discards it at almost no cost and keeps routing such jobs to Irregular and Rectangles.
///
/// Sheet by sheet (<see cref="SheetByStock"/>), each available stock is packed bottom-left (rows)
/// and left-bottom (columns), plain and seeded with a hexagonal lattice of the type with the most
/// remaining area, and bottom-left over a square lattice of it, and each way again with the
/// order of its discs searched for a shorter layout (<see cref="DiscPacker.PackSqueezed"/>);
/// the candidate with the lowest estimated whole-job cost wins. The whole job runs once with that free choice and once
/// preferring each offered stock, and the best result by <see cref="CandidateScore"/> is kept;
/// its last sheet, and its last two sheets together, are then re-packed onto each single stock
/// and replaced when that lowers the whole job's cost. Each run or tail that beats the best so
/// far is reported as a whole-job plan (<see cref="NestJobStage.PlanImproved"/>).
/// Deterministic: no clocks or randomness; the only stop besides completion is the host token.
/// </summary>
public sealed class CirclesNestingEngine : INestingEngine
{
    /// <summary>Parts below this outline-to-enclosing-circle area ratio waste too much as discs;
    /// the same threshold the cutout circle packer uses.</summary>
    public const double MinFillRatio = CutoutCirclePacker.MinFillRatio;

    /// <summary>How many of a result's last sheets the tail re-plan re-packs together, at most.</summary>
    private const int MaxTailSheets = 2;

    private static readonly (DiscOrder Order, DiscSeed Seed)[] Variants =
    {
        (DiscOrder.BottomLeft, DiscSeed.None), (DiscOrder.LeftBottom, DiscSeed.None),
        (DiscOrder.BottomLeft, DiscSeed.Hexagonal), (DiscOrder.LeftBottom, DiscSeed.Hexagonal),
        (DiscOrder.BottomLeft, DiscSeed.Square),
    };

    public NestJobResult Solve(
        NestJob job,
        IProgress<NestJobProgress>? progress = null,
        CancellationToken token = default
    )
    {
        ArgumentNullException.ThrowIfNull(job);
        token.ThrowIfCancellationRequested();

        if (ReadDiscs(job, out var remaining) is not { } types)
            return new NestJobResultBuilder(job, progress).Build(NestJobStopReason.NoPlacementFound);

        var search = new Search(job, types, progress, token);
        var best = search.ReplanTail(search.BestRun(remaining));
        CandidateProgress.ReportCommits(best.Result, progress);
        return best.Result;
    }

    /// <summary>
    /// The job's parts as discs, one per requirement in requirement order, with the quantity of
    /// each that can be placed at all; null (no bid) when a readable part is not round enough.
    /// </summary>
    private static List<DiscType>? ReadDiscs(NestJob job, out int[] remaining)
    {
        var types = new List<DiscType>(job.Parts.Count);
        remaining = new int[job.Parts.Count];
        for (var i = 0; i < job.Parts.Count; i++)
        {
            var part = job.Parts[i];
            var geometry = JobPartGeometry.TryRead(part.Geometry);
            var rotations = part.Rotation.EnumerateAngles(maxSamples: 1);
            var item = geometry == null ? null : Item.Create(geometry);
            if (item != null && item.FillRatio < MinFillRatio)
            {
                NestTrace.Current?.Write("circles.noBid",
                    new { part = part.Id, fillRatio = item.FillRatio, required = MinFillRatio });
                return null;
            }
            // Unreadable parts keep a placeholder so type indices match requirement order.
            var type = new DiscType(i, part, item ?? new Item(), rotations.Count > 0 ? rotations[0] : 0,
                geometry?.MaterialArea ?? 0);
            types.Add(type);
            if (item != null && rotations.Count > 0 && job.Plates.Any(s => DiscPacker.Fits(s, type)))
                remaining[i] = part.Quantity;
        }
        return types;
    }

    /// <summary>One solve: the whole-job runs and the tail re-plan, numbering every candidate
    /// they score in the order it was made so ties keep the earlier one.</summary>
    private sealed class Search(
        NestJob job,
        IReadOnlyList<DiscType> types,
        IProgress<NestJobProgress>? progress,
        CancellationToken token)
    {
        private int candidates;

        /// <summary>
        /// The best whole-job run. Sheet-by-sheet cost estimates can take a large sheet first and
        /// then need a second sheet anyway, so the job runs once choosing stock freely and once
        /// preferring each offered stock in turn.
        /// </summary>
        public CandidateScore BestRun(int[] remaining)
        {
            var demand = types.Select(t => new SheetDemand(t.Index, t.Id, t.Priority, t.MaterialArea)).ToArray();
            var forward = progress == null ? null : new CandidateProgress(progress);
            var preferences = new NestPlateStock?[] { null }
                .Concat(job.Plates.Count > 1 ? job.Plates : Array.Empty<NestPlateStock>());
            CandidateScore? best = null;
            foreach (var preferred in preferences)
            {
                token.ThrowIfCancellationRequested();
                var timer = Stopwatch.StartNew();
                var result = SheetByStock.Run(job, demand, remaining.ToArray(), Pack, forward, token,
                    preferred: preferred);
                var scored = CandidateScore.Of(job, result, candidates++);
                NestTrace.Current?.Write("circles.run", new
                {
                    run = scored.Order,
                    preferredStock = preferred?.Id,
                    ms = timer.ElapsedMilliseconds,
                    valid = scored.Valid,
                    unplaced = scored.Unplaced,
                    cost = scored.Cost,
                    sheets = scored.Result.Plates.Count,
                });
                if (best == null || scored.IsBetterThan(best))
                {
                    best = scored;
                    CandidateProgress.ReportPlan(best.Result, progress);
                }
            }
            return best!;
        }

        /// <summary>
        /// The last sheet is packed from whatever demand is left, often on a larger sheet than it
        /// needs: re-packs the last sheet, then the last two together, onto each single stock.
        /// </summary>
        public CandidateScore ReplanTail(CandidateScore chosen)
        {
            var index = types.ToDictionary(t => t.Id, t => t.Index, StringComparer.Ordinal);
            for (var tail = 1; tail <= System.Math.Min(MaxTailSheets, chosen.Result.Plates.Count); tail++)
                chosen = ReplanTail(chosen, tail, index);
            return chosen;
        }

        /// <summary>Re-packs the last <paramref name="tail"/> sheets onto each single stock,
        /// keeping every replacement that beats the best so far.</summary>
        private CandidateScore ReplanTail(CandidateScore chosen, int tail, Dictionary<string, int> index)
        {
            var sheets = chosen.Result.Plates;
            var keep = sheets.Take(sheets.Count - tail).ToList();
            var replaced = sheets.Skip(keep.Count).ToList();
            var left = new int[types.Count];
            foreach (var pose in replaced.SelectMany(p => p.Placements))
                left[index[pose.PartId]]++;
            var count = left.Sum();
            var replacedCost = replaced.Sum(p => NestJobCost.NetSheetCost(job, p));
            foreach (var stock in job.Plates)
            {
                token.ThrowIfCancellationRequested();
                if (stock.Quantity is int available && keep.Count(p => p.StockId == stock.Id) >= available)
                    continue;
                foreach (var layout in Pack(stock, left))
                {
                    // Only a complete, cheaper tail can lower the whole job's cost.
                    if (layout.Poses.Count < count || layout.Envelope is not { } envelope
                        || NestJobCost.NetSheetCost(job.Options, stock, envelope) >= replacedCost)
                        continue;
                    var result = WithTail(keep, layout, chosen.Result.StopReason);
                    var scored = CandidateScore.Of(job, result, candidates++);
                    if (!scored.IsBetterThan(chosen))
                        continue;
                    chosen = scored;
                    NestTrace.Current?.Write("circles.tailImproved",
                        new { tail, stock = stock.Id, unplaced = chosen.Unplaced, cost = chosen.Cost });
                    CandidateProgress.ReportPlan(chosen.Result, progress);
                }
            }
            return chosen;
        }

        /// <summary>The kept sheets as they are, followed by one sheet holding the tail's layout.</summary>
        private NestJobResult WithTail(
            IReadOnlyList<NestJobPlateResult> keep, SheetLayout tail, NestJobStopReason stopReason)
        {
            var builder = new NestJobResultBuilder(job);
            foreach (var sheet in keep)
                builder.AddSheet(job.Plates.Single(s => s.Id == sheet.StockId),
                    sheet.Placements.Select(p => (p.PartId, p.X, p.Y, p.Rotation)));
            builder.AddSheet(tail.Stock, tail.Poses);
            return builder.Build(stopReason);
        }

        /// <summary>Every candidate layout of the remaining demand on one sheet of this stock.</summary>
        private IEnumerable<SheetLayout> Pack(NestPlateStock stock, IReadOnlyList<int> left)
        {
            if (!types.Any(t => left[t.Index] > 0 && DiscPacker.Fits(stock, t)))
                yield break;
            // First, and along the sheet's longer side first, so a shortened layout wins a tie
            // with the layout it shortens; a sheet the order search does not shorten offers none.
            var work = stock.WorkArea;
            var columns = work.Right - work.Left >= work.Top - work.Bottom;
            foreach (var order in columns
                ? new[] { DiscOrder.LeftBottom, DiscOrder.BottomLeft }
                : new[] { DiscOrder.BottomLeft, DiscOrder.LeftBottom })
                if (DiscPacker.PackSqueezed(types, left, stock, order, token) is { } squeezed)
                    yield return squeezed;
            foreach (var (order, seed) in Variants)
                yield return DiscPacker.Pack(types, left, stock, order, seed, token);
        }
    }
}
