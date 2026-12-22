#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Engine.Jobs;

namespace OpenNest.Engine.NestingEngines.Irregular;

// The passes for plans of several sheets, whose waste is on sheets the tail re-plan never reaches.
public sealed partial class IrregularNestingEngine
{
    /// <summary>Fewest sheets packed again together: one more than a tail re-plan takes up, as
    /// fewer sheets hold too few parts to share out better and seldom save material.</summary>
    internal const int MinThinSet = 4;

    /// <summary>Sets of thin sheets in a row that save no material before the pass ends.</summary>
    internal const int MaxThinMisses = 2;

    /// <summary>Fewest sheets a plan needs for the value-correction pass.</summary>
    internal const int MinCorrectedPlan = 3;

    /// <summary>Decodes of the value-correction pass: two of each variant.</summary>
    internal static int CorrectionRounds => 2 * Variants.Length;

    /// <summary>How strongly one plan moves a type's weight: the exponent on its sheets'
    /// relative cost.</summary>
    private const double CorrectionExponent = 0.45;

    /// <summary>Most a corrected weight may favor a type; its inverse is the least.</summary>
    internal const double MaxCorrectedWeight = 10;

    /// <summary>
    /// The sets of sheets to pack again, by index: every sheet filled below the plan's average,
    /// then the thinner half of those, and so on while <see cref="MinThinSet"/> are left, each with
    /// the last sheet, whose free space the others' parts can use.
    /// </summary>
    internal static IEnumerable<int[]> ThinSets(IReadOnlyList<SheetFill> sheets)
    {
        double Fill(int sheet) => sheets[sheet].PartArea / sheets[sheet].Stock.Area;
        var average = sheets.Sum(s => s.PartArea) / sheets.Sum(s => s.Stock.Area);
        var last = sheets.Count - 1;
        var thin = Enumerable.Range(0, last).Where(i => Fill(i) < average)
            .OrderBy(Fill).ThenByDescending(i => i).ToArray();
        for (var count = thin.Length; count + 1 >= MinThinSet; count /= 2)
            yield return thin.Take(count).Append(last).ToArray();
    }

    /// <summary>
    /// The next decode's type weights after a plan (sequential value correction). A copy costs the
    /// sheet area its sheet spends per unit of part area; a type whose copies cost more than the
    /// plan's average gains weight and one packed densely loses it.
    /// </summary>
    internal static double[] CorrectedWeights(IReadOnlyList<double> weights,
        IReadOnlyList<SheetFill> sheets)
    {
        var cost = new double[weights.Count];
        var copies = new int[weights.Count];
        foreach (var sheet in sheets.Where(s => s.PartArea > 0))
            foreach (var part in sheet.Parts)
            {
                cost[part.Orientation.TypeIndex] += sheet.Stock.Area / sheet.PartArea;
                copies[part.Orientation.TypeIndex]++;
            }

        var average = sheets.Sum(s => s.Stock.Area) / sheets.Sum(s => s.PartArea);
        double Corrected(double weight, int type)
        {
            if (copies[type] == 0)
                return weight;
            var relativeCost = cost[type] / copies[type] / average;
            return System.Math.Clamp(weight * System.Math.Pow(relativeCost, CorrectionExponent),
                1 / MaxCorrectedWeight, MaxCorrectedWeight);
        }
        return weights.Select(Corrected).ToArray();
    }

    private sealed partial class Search
    {
        /// <summary>
        /// Packs the best plan's thinnest sheets again (<see cref="ThinSets"/>), starting over from
        /// each plan that beats it, until <see cref="MaxThinMisses"/> sets in a row save nothing: a
        /// plan of the same cost and a better offcut is kept, but is no reason to go on.
        /// </summary>
        public void ThinSheets()
        {
            if (Best.Unplaced != 0 || !ThinSets(Best.Sheets).Any())
            {
                Skip("ThinSheets", $"parts unplaced, or fewer than {MinThinSet} sheets to pack again");
                return;
            }

            var plan = Best;
            var tried = new HashSet<string>(StringComparer.Ordinal);
            for (var misses = 0; misses < MaxThinMisses;)
            {
                var set = ThinSets(plan.Sheets)
                    .FirstOrDefault(s => tried.Add(solver.DemandKey(plan, s)));
                if (set == null)
                    break;
                var rebuilt = solver.OnFreshBlocks(() => solver.RebuildSheets(plan, set));
                var saved = rebuilt.Cost < plan.Cost - CostTie * System.Math.Max(1, plan.Cost);
                misses = saved ? 0 : misses + 1;
                if (ReferenceEquals(rebuilt, plan))
                    continue;
                plan = rebuilt;
                ReportIfBest(plan);
            }
            if (!ReferenceEquals(plan, Best))
                Offer(plan);
        }

        /// <summary>
        /// Decodes the variants in turn, each on weights corrected by the plan before it
        /// (<see cref="CorrectedWeights"/>), starting from the best plan, and offers the best found.
        /// Metered apart and preparing no Lattice blocks, so the passes after it run as without it.
        /// </summary>
        public void ValueCorrection()
        {
            if (Best.Sheets.Count < MinCorrectedPlan || demand.Count(d => d > 0) < 2)
            {
                Skip("ValueCorrection",
                    $"fewer than {MinCorrectedPlan} sheets, or a single part type");
                return;
            }

            var found = solver.Apart(CorrectedPlan);
            if (!ReferenceEquals(found, Best))
                Offer(found);
        }

        private Plan CorrectedPlan()
        {
            var leader = Best;
            var weights = CorrectedWeights(types.Select(_ => 1.0).ToArray(), leader.Sheets);
            for (var round = 0; round < CorrectionRounds && solver.Work.Value < WorkBudget; round++)
            {
                token.ThrowIfCancellationRequested();
                var (axis, beta) = Variants[round % Variants.Length];
                var plan = solver.Plan(demand, new Strategy(axis, beta, weights));
                if (plan.IsBetterThan(leader))
                {
                    leader = plan;
                    ReportIfBest(plan);
                }
                weights = CorrectedWeights(weights, plan.Sheets);
            }
            return leader;
        }
    }

    private sealed partial class Solver
    {
        /// <summary>The Lattice catalogs of a pass run <see cref="OnFreshBlocks"/>, per spacing;
        /// null outside one.</summary>
        private Dictionary<double, BlockCatalog>? freshBlocks;

        /// <summary>First orientation index of the next <see cref="OnFreshBlocks"/> catalog: from
        /// above the last-sheet bandings' and each past the one before, as no-fit polygons are kept
        /// per index and outlive the catalogs.</summary>
        private int freshOrientations = 600_000;

        /// <summary>Orientation indices left for each <see cref="OnFreshBlocks"/> catalog: far more
        /// than its eight preparations per type can add.</summary>
        private const int FreshOrientationRoom = 1_000;

        /// <summary>
        /// Runs <paramref name="pass"/> on a work meter and Lattice catalogs of its own, so its
        /// sheets are offered blocks however much of either the solve has spent, and the passes
        /// after it run as without it.
        /// </summary>
        public Plan OnFreshBlocks(Func<Plan> pass)
        {
            var meter = Work;
            Work = new WorkCounter();
            freshBlocks = new Dictionary<double, BlockCatalog>();
            try
            {
                return pass();
            }
            finally
            {
                foreach (var catalog in freshBlocks.Values)
                    catalog.Dispose();
                freshBlocks = null;
                Work = meter;
            }
        }

        private BlockCatalog FreshBlocksFor(NestPlateStock stock,
            Dictionary<double, BlockCatalog> catalogs)
        {
            var spacing = Clearance(stock);
            if (!catalogs.TryGetValue(spacing, out var found))
            {
                catalogs[spacing] = found = new BlockCatalog(spacing, types, PairsFor(stock), Work,
                    workBudget, engine.DrawingFor, freshOrientations);
                freshOrientations += FreshOrientationRoom;
            }
            return found;
        }

        /// <summary>The parts on some of a plan's sheets, as a key: the same parts pack the same.</summary>
        public string DemandKey(Plan plan, int[] sheets) =>
            string.Join(",", DemandOf(sheets.Select(i => plan.Sheets[i])));

        private int[] DemandOf(IEnumerable<SheetFill> sheets)
        {
            var demand = new int[types.Count];
            foreach (var part in sheets.SelectMany(s => s.Parts))
                demand[part.Orientation.TypeIndex]++;
            return demand;
        }

        /// <summary>
        /// The plan with the parts of the given sheets decoded again as a job of their own, under
        /// every variant until the work budget is spent; the plan given when none beats it.
        /// </summary>
        public Plan RebuildSheets(Plan plan, int[] indices)
        {
            var kept = plan.Sheets.Where((_, i) => !indices.Contains(i)).ToList();
            var demand = DemandOf(indices.Select(i => plan.Sheets[i]));
            var used = kept.GroupBy(s => s.Stock.Id)
                .ToDictionary(g => g.Key, g => g.Count(), StringComparer.Ordinal);
            var cap = job.Options.MaxPlates - kept.Count;

            var best = plan;
            foreach (var (axis, beta) in Variants)
            {
                token.ThrowIfCancellationRequested();
                if (Work.Value >= workBudget)
                    break;
                var run = Decode(demand, new Strategy(axis, beta), used, cap, null);
                if (run.Sheets.Sum(s => s.Parts.Count) != demand.Sum())
                    continue;
                var sheets = kept.Concat(run.Sheets).ToList();
                var cost = NestJobCost.RequireFinite(sheets.Sum(s => NetCost(job.Options, s)));
                var candidate = PlanOf(job, sheets, cost, 0, NestJobStopReason.Completed);
                if (candidate.IsBetterThan(best))
                    best = candidate;
            }
            NestTrace.Current?.Write("irregular.thinSheets", new
            {
                sheets = indices.Length,
                parts = demand.Sum(),
                work = Work.Value,
                costBefore = plan.Cost,
                cost = best.Cost,
                improved = !ReferenceEquals(best, plan),
            });
            return best;
        }
    }
}
