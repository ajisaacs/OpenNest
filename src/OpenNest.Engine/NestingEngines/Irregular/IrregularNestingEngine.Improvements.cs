#nullable enable
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using OpenNest.Engine.Jobs;

namespace OpenNest.Engine.NestingEngines.Irregular;

public sealed partial class IrregularNestingEngine
{
    // The passes that improve a plan already made: each returns the plan it was given unless it
    // found one that beats it.
    private sealed partial class Solver
    {
        /// <summary>Most sheets, counted from the last, a tail re-plan takes up.</summary>
        private const int MaxTail = 3;

        private readonly Dictionary<int, IReadOnlyList<Orientation>> squeezeOrientations = new();

        private readonly Dictionary<string, IReadOnlyList<Orientation>> contactOrientations =
            new(StringComparer.Ordinal);

        /// <summary>Work after which <see cref="Interlock"/> starts no further sheet.</summary>
        private const long MaxInterlockWork = InterlockSqueeze.MaxWork;

        /// <summary>Next private orientation index: far above the catalog's, pair and block poses.</summary>
        private int solvedOrientations = 1_000_000;

        /// <summary>
        /// Takes the parts off the last k sheets (k = 1..3) and re-plans just that demand with
        /// every stock forced as the first sheet, under every variant; the cheapest complete
        /// re-plan that beats the current tail replaces it. Tails are small and effort is metered.
        /// </summary>
        public Plan ImproveTail(Plan plan, long budget)
        {
            engine.TailReplanning?.Invoke(budget - Work.Value);
            var timer = Stopwatch.StartNew();
            var (workBefore, trialsBefore, costBefore) = (Work.Value, stockTrials, plan.Cost);
            var replaced = new List<int>();
            var sheets = plan.Sheets.ToList();
            for (var k = 1; k <= System.Math.Min(MaxTail, sheets.Count); k++)
            {
                if (Work.Value >= budget)
                    break;
                var prefix = sheets.Take(sheets.Count - k).ToList();
                var tail = sheets.Skip(sheets.Count - k).ToList();
                var tailNet = tail.Sum(s => NetCost(job.Options, s));
                var replan = ReplanTail(prefix, tail, tailNet);
                if (replan == null)
                    continue;
                sheets = prefix.Concat(replan.Sheets).ToList();
                plan = plan with { Sheets = sheets.ToList(), Cost = plan.Cost - (tailNet - replan.Net) };
                engine.TailReplaced?.Invoke(k);
                replaced.Add(k);
            }
            NestTrace.Current?.Write("irregular.tailReplan", new
            {
                ms = timer.ElapsedMilliseconds,
                budget = budget - workBefore,
                work = Work.Value - workBefore,
                stockTrials = stockTrials - trialsBefore,
                tailsReplaced = replaced,
                costBefore,
                cost = plan.Cost,
            });
            return plan;
        }

        /// <summary>
        /// The cheapest decode of the tail's parts that places them all for less than
        /// <paramref name="tailNet"/>, the stock the sheets before it used counted as spent; null
        /// when none does.
        /// </summary>
        private Run? ReplanTail(List<SheetFill> prefix, List<SheetFill> tail, double tailNet)
        {
            var tailParts = tail.Sum(s => s.Parts.Count);
            var tailDemand = new int[types.Count];
            foreach (var part in tail.SelectMany(s => s.Parts))
                tailDemand[part.Orientation.TypeIndex]++;
            var used = prefix
                .GroupBy(s => s.Stock.Id)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            int? cap = job.Options.MaxPlates is int max ? max - prefix.Count : null;

            Run? best = null;
            var bestNet = tailNet - (NestJobCost.UsesExplicitCosts(job) ? 0 : CostTie * System.Math.Max(1, tailNet));
            foreach (var (axis, beta) in Variants)
                foreach (var first in job.Plates)
                {
                    token.ThrowIfCancellationRequested();
                    var run = Decode(tailDemand, new Strategy(axis, beta), used, cap, first);
                    if (run.Sheets.Sum(s => s.Parts.Count) != tailParts || run.Net >= bestNet)
                        continue;
                    best = run;
                    bestNet = run.Net;
                }
            return best;
        }

        /// <summary>
        /// Drops sheets while it can: the parts of a complete plan on one stock are split over
        /// one sheet fewer (by area, largest first onto the lightest sheet, then dealt in a snake)
        /// and each sheet packed by <see cref="EdgeFirstFill"/>. A split that packs every sheet
        /// replaces the plan when it beats it.
        /// </summary>
        public Plan ReduceSheets(Plan plan)
        {
            while (plan.Unplaced == 0 && plan.Sheets.Count >= 2)
            {
                token.ThrowIfCancellationRequested();
                var fewer = OnOneSheetFewer(plan);
                if (fewer == null)
                    break;
                plan = fewer;
            }
            return plan;
        }

        /// <summary>
        /// The plan's parts packed on one sheet fewer, when the first split that packs beats the
        /// plan; null otherwise, and for a plan on outlined or mixed stock, with too many parts or
        /// with more part area than the fewer sheets hold.
        /// </summary>
        private Plan? OnOneSheetFewer(Plan plan)
        {
            var stock = plan.Sheets[0].Stock;
            if (stock.Outline != null || plan.Sheets.Any(s => !ReferenceEquals(s.Stock, stock)))
            {
                Skip("ReduceSheets", "outlined or mixed stock");
                return null;
            }
            var instances = plan.Sheets.SelectMany(s => s.Parts).Select(p => p.Orientation.TypeIndex)
                .OrderByDescending(t => types[t].Area).ThenBy(t => t).ToList();
            var target = plan.Sheets.Count - 1;
            var room = stock.WorkArea.Length * stock.WorkArea.Width;
            if (instances.Count > MaxReduceParts || instances.Sum(t => types[t].Area) > target * room)
            {
                Skip("ReduceSheets", instances.Count > MaxReduceParts
                    ? $"{instances.Count} parts, more than the {MaxReduceParts} it tries"
                    : $"part area does not fit {target} sheet(s)");
                return null;
            }

            foreach (var bins in Splits(instances, target))
            {
                var sheets = PackEdgeFirst(stock, bins);
                NestTrace.Current?.Write("irregular.reduceSplit", new { sheets = target, packed = sheets != null });
                if (sheets == null)
                    continue;
                var candidate = PlanOf(job, sheets, NestJobCost.RequireFinite(sheets.Sum(s => NetCost(job.Options, s))), 0,
                    NestJobStopReason.Completed);
                return candidate.IsBetterThan(plan) ? candidate : null;
            }
            return null;
        }

        /// <summary>Each bin's parts packed edge first on a sheet of its own; null when a bin does not pack.</summary>
        private List<SheetFill>? PackEdgeFirst(NestPlateStock stock, int[][] bins)
        {
            var sheets = new List<SheetFill>();
            foreach (var bin in bins)
            {
                var fill = new EdgeFirstFill(types, CacheFor(stock), stock, ClampsFor(stock), Work,
                    () => new FrontierPacker(types, CacheFor(stock), PairsFor(stock), stock, PackAxis.X, 1.0, Work,
                        clamps: ClampsFor(stock)),
                    Orient).Fill(bin, token);
                if (fill == null)
                    return null;
                sheets.Add(fill);
            }
            return sheets;
        }

        /// <summary>Per-sheet demands for <paramref name="count"/> sheets: largest part first onto
        /// the lightest sheet, then the same parts dealt out in a snake.</summary>
        private IEnumerable<int[][]> Splits(IReadOnlyList<int> instances, int count)
        {
            var greedy = Enumerable.Range(0, count).Select(_ => new int[types.Count]).ToArray();
            var load = new double[count];
            foreach (var t in instances)
            {
                var lightest = 0;
                for (var i = 1; i < count; i++)
                    if (load[i] < load[lightest] - 1e-9)
                        lightest = i;
                greedy[lightest][t]++;
                load[lightest] += types[t].Area;
            }
            yield return greedy;
            if (count < 2)
                yield break;
            var snake = Enumerable.Range(0, count).Select(_ => new int[types.Count]).ToArray();
            for (var i = 0; i < instances.Count; i++)
            {
                var round = i / count;
                var slot = i % count;
                snake[round % 2 == 0 ? slot : count - 1 - slot][instances[i]]++;
            }
            if (!snake.Zip(greedy).All(p => p.First.SequenceEqual(p.Second)))
                yield return snake;
        }

        /// <summary>First orientation index of the catalogs of <see cref="BandLastSheet"/>: above
        /// the other catalogs' and below the solved ones.</summary>
        private const int TailOrientations = 500_000;

        /// <summary>The work meter of <see cref="BandLastSheet"/>, which its catalogs keep.</summary>
        private readonly WorkCounter tailWork = new();

        /// <summary>The Lattice catalogs of <see cref="BandLastSheet"/>, per spacing.</summary>
        private readonly Dictionary<double, BlockCatalog> tailBlocks = new();

        /// <summary>The last sheets <see cref="BandLastSheet"/> has banded, by stock and demand;
        /// null where the sheet did not band whole. Read and written on the banding worker only.</summary>
        private readonly Dictionary<string, SheetFill?> tailBands = new(StringComparer.Ordinal);

        /// <summary>The last <see cref="BandLastSheet"/> queued: each runs after the one before.</summary>
        private Task tailQueue = Task.CompletedTask;

        /// <summary>
        /// Starts packing the plan's last sheet again as bands (<see cref="BandedFill.Fill"/>, full
        /// height only): each like-part group as its Lattice pattern, side by side, as a person
        /// fills the end of a job. The frontier packer is offered Lattice blocks only on an empty
        /// sheet, so the groups that end a job behind other parts go down one copy at a time and
        /// end ragged. The task's plan is the one given unless the banded sheet holds every part
        /// and the plan then beats it; null when the last sheet has no group to band.
        ///
        /// It runs on a work meter, Lattice catalogs and drawings of its own and changes nothing
        /// the other passes read, so they run as without it, and it runs beside them: on a worker,
        /// one sheet after another in the order asked, so its own meter and catalogs see the same
        /// sequence as if each ran when asked. What it reads of the solver is resolved here first.
        /// </summary>
        public Task<Plan>? BandLastSheet(Plan plan)
        {
            if (plan.Unplaced != 0 || plan.Sheets.Count == 0)
                return null;
            var last = plan.Sheets[^1];
            var stock = last.Stock;
            var demand = new int[types.Count];
            foreach (var part in last.Parts)
                demand[part.Orientation.TypeIndex]++;
            if (stock.Outline != null || !demand.Any(d => d >= GroupedFill.MinGroup))
                return null;

            var cache = CacheFor(stock);
            var pairs = PairsFor(stock);
            var clamps = ClampsFor(stock);
            var catalog = TailBlocksFor(stock, pairs);
            var key = stock.Id + ":" + string.Join(",", demand);
            var task = tailQueue.ContinueWith(_ =>
            {
                if (!tailBands.TryGetValue(key, out var fill))
                {
                    FrontierPacker Gaps() => new(types, cache, pairs, stock, PackAxis.X, 1.0, tailWork, clamps: clamps);
                    fill = new BandedFill(types, catalog, stock, clamps, Gaps, CompareSheets,
                        tailWork, tailWork.Value + workBudget, lowerBands: false,
                        bandLimit: catalog.BandEffort + engine.MaxBandEffort).Fill(demand, token);
                    if (fill != null && fill.Parts.Count != last.Parts.Count)
                        fill = null;
                    tailBands[key] = fill;
                    NestTrace.Current?.Write("irregular.bandLastSheet",
                        new { parts = last.Parts.Count, bandedWhole = fill != null });
                }
                if (fill == null)
                    return plan;
                var candidate = plan with
                {
                    Sheets = plan.Sheets.Take(plan.Sheets.Count - 1).Append(fill).ToList(),
                    Cost = NestJobCost.RequireFinite(plan.Cost - NetCost(job.Options, last) + NetCost(job.Options, fill)),
                };
                return candidate.IsBetterThan(plan) ? candidate : plan;
            }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.Default);
            tailQueue = task;
            return task;
        }

        /// <summary>Waits for every <see cref="BandLastSheet"/> queued, ignoring how they ended.</summary>
        private void WaitForTail()
        {
            try
            {
                tailQueue.Wait();
            }
            catch (AggregateException)
            {
                // A failed or cancelled banding is seen by whoever reads its task.
            }
        }

        /// <summary>Lattice patterns for this stock's spacing, for <see cref="BandLastSheet"/> alone,
        /// on drawings of its own: two Fills of one drawing must not run at once (see
        /// <see cref="BlockCatalog.PrefetchDrawing"/>), and its Fills run beside the solve's.</summary>
        private BlockCatalog TailBlocksFor(NestPlateStock stock, IReadOnlyDictionary<int, IReadOnlyList<PairPose>> pairs)
        {
            var spacing = Clearance(stock);
            if (!tailBlocks.TryGetValue(spacing, out var found))
                tailBlocks[spacing] = found = new BlockCatalog(spacing, types, pairs, tailWork, workBudget,
                    drawingFor: null, TailOrientations);
            return found;
        }

        /// <summary>
        /// Packs the last sheet of a complete plan again inside ever shorter strips
        /// (<see cref="OrderedSqueeze"/>), along each of <see cref="SqueezeAxes"/>; a shorter
        /// sheet replaces it when the plan then beats the one given.
        /// </summary>
        public Plan Squeeze(Plan plan)
        {
            if (plan.Unplaced != 0 || plan.Sheets.Count == 0)
                return plan;
            var last = plan.Sheets[^1];
            var stock = last.Stock;
            if (stock.Outline != null || last.Parts.Count < 2 || last.Parts.Count > OrderedSqueeze.MaxParts)
            {
                Skip("SqueezeLastSheet",
                    $"outlined stock, or {last.Parts.Count} part(s) outside 2..{OrderedSqueeze.MaxParts}");
                return plan;
            }
            return Shorten(plan, new[] { plan.Sheets.Count - 1 }, "irregular.squeeze", axis =>
                new OrderedSqueeze(types, CacheFor(stock), stock, ClampsFor(stock), Work,
                    SqueezeOrientations).Fill(last.Parts, axis, token));
        }

        /// <summary>
        /// Packs the sheets of a complete plan that hold only a few parts again, searching their
        /// rotations as well as their order (<see cref="InterlockSqueeze"/>): the last sheet first,
        /// then the others in order, sheets of the same stock and parts once for all of them. A
        /// shorter sheet replaces them when the plan then beats the one given. No sheet's search
        /// starts once the pass has spent <see cref="MaxInterlockWork"/>.
        /// </summary>
        public Plan Interlock(Plan plan)
        {
            if (plan.Unplaced != 0 || plan.Sheets.Count == 0)
                return plan;
            var alike = Enumerable.Range(0, plan.Sheets.Count).Reverse()
                .GroupBy(i => plan.Sheets[i].Stock.Id + ":" + string.Join(",", DemandOf(plan.Sheets[i])))
                .Select(g => g.ToArray()).ToList();
            var limit = Work.Value + MaxInterlockWork;
            var searched = 0;
            foreach (var indices in alike.Take(1).Concat(alike.Skip(1).Reverse()))
            {
                var sheet = plan.Sheets[indices[0]];
                var demand = DemandOf(sheet);
                if (sheet.Stock.Outline != null || !InterlockSqueeze.Applies(demand))
                    continue;
                if (Work.Value >= limit)
                    break;
                searched++;
                plan = InterlockAlike(plan, indices, demand);
            }
            if (searched < alike.Count)
                Skip("InterlockSheets", $"{alike.Count - searched} of {alike.Count} different sheet(s): "
                    + "outlined stock, too many parts or mixes, or work spent");
            return plan;
        }

        /// <summary>The plan with its sheets of one stock and part mix interlocked.</summary>
        private Plan InterlockAlike(Plan plan, int[] indices, int[] demand)
        {
            var stock = plan.Sheets[indices[0]].Stock;
            // Sheets alike may be packed differently; the search is to beat the shortest.
            var shortest = indices.Select(i => plan.Sheets[i]).MaxBy(s => Offcut(job.Options, s))!;
            var present = types.Where(t => demand[t.Index] > 0).ToList();
            return Shorten(plan, indices, "irregular.interlock", axis =>
                new InterlockSqueeze(types, CacheFor(stock), stock, ClampsFor(stock), Work,
                    type => ContactOrientations(type, present)).Fill(shortest.Parts, axis, token));
        }

        /// <summary>How many copies of each type a sheet holds.</summary>
        private int[] DemandOf(SheetFill sheet)
        {
            var demand = new int[types.Count];
            foreach (var part in sheet.Parts)
                demand[part.Orientation.TypeIndex]++;
            return demand;
        }

        /// <summary>The plan with the sheets at <paramref name="indices"/>, which hold the same
        /// parts, as <paramref name="pack"/> packs them along one of <see cref="SqueezeAxes"/>, the
        /// best of those that beat it; the plan itself when none does.</summary>
        private Plan Shorten(Plan plan, int[] indices, string trace, Func<PackAxis, SheetFill?> pack)
        {
            var best = plan;
            foreach (var axis in SqueezeAxes(job, plan.Sheets[indices[0]].Stock))
            {
                token.ThrowIfCancellationRequested();
                var fill = pack(axis);
                NestTrace.Current?.Write(trace, new { axis, sheets = indices.Length, packed = fill != null });
                if (fill == null)
                    continue;
                var sheets = plan.Sheets.ToList();
                foreach (var index in indices)
                    sheets[index] = fill;
                var saved = indices.Sum(i => NetCost(job.Options, plan.Sheets[i]) - NetCost(job.Options, fill));
                var candidate = plan with
                {
                    Sheets = sheets,
                    Cost = NestJobCost.RequireFinite(plan.Cost - saved),
                };
                if (candidate.IsBetterThan(best))
                    best = candidate;
            }
            return best;
        }

        /// <summary>
        /// The catalog's orientations, or for a part that may turn freely its quarter turns and the
        /// rotations that lay it along a neighbor's edge (<see cref="ContactAngles"/>). The
        /// catalog's other angles are left out: they crowd better sheets out of the beam. Built
        /// once per type and set of neighbors, as the angles depend on both.
        /// </summary>
        private IReadOnlyList<Orientation> ContactOrientations(PartType type,
            IReadOnlyList<PartType> neighbors)
        {
            var key = type.Index + ":" + string.Join(",", neighbors.Select(n => n.Index));
            if (contactOrientations.TryGetValue(key, out var found))
                return found;
            var all = type.Orientations.ToList();
            if (type.Perimeter != null && all.Count > 0
                && type.Part.Rotation.Kind == RotationPolicyKind.Automatic)
            {
                all.RemoveAll(o => !ContactAngles.IsQuarterTurn(o.Rotation));
                var angles = all.Select(o => o.Rotation).Concat(ContactAngles.For(type, neighbors));
                var distinct = RotationCandidates.DistinctOutlines(type.Perimeter, angles);
                foreach (var angle in distinct.Skip(all.Count))
                    if (Orient(type, angle) is { } extra)
                        all.Add(extra);
            }
            return contactOrientations[key] = all;
        }

        /// <summary>
        /// The orientations the squeeze offers <paramref name="type"/>: the catalog's, and for a
        /// part that may turn freely also every <see cref="SqueezeAngleStep"/> that gives another
        /// outline. Built once per type per solve, as each owns no-fit polygons.
        /// </summary>
        private IReadOnlyList<Orientation> SqueezeOrientations(PartType type)
        {
            if (squeezeOrientations.TryGetValue(type.Index, out var found))
                return found;
            var all = type.Orientations.ToList();
            if (type.Perimeter != null && all.Count > 0 && type.Part.Rotation.Kind == RotationPolicyKind.Automatic)
            {
                var angles = all.Select(o => o.Rotation).ToList();
                for (var turn = 0; turn * SqueezeAngleStep < 2 * System.Math.PI - 1e-9; turn++)
                    angles.Add(turn * SqueezeAngleStep);
                foreach (var angle in RotationCandidates.DistinctOutlines(type.Perimeter, angles).Skip(all.Count))
                    if (Orient(type, angle) is { } extra)
                        all.Add(extra);
            }
            return squeezeOrientations[type.Index] = all;
        }

        /// <summary>A pose of <paramref name="type"/> at a solved angle, with its own NFP cache key.</summary>
        private Orientation? Orient(PartType type, double angle) =>
            PartCatalog.CreateOrientation(type, solvedOrientations++, angle);
    }
}
