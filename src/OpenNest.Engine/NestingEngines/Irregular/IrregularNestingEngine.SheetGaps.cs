#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Engine.Jobs;
using OpenNest.Geometry;

namespace OpenNest.Engine.NestingEngines.Irregular;

// The pass that moves parts of one finished sheet into the scrap of the others.
public sealed partial class IrregularNestingEngine
{
    private sealed partial class Solver
    {
        /// <summary>
        /// Moves parts of one sheet of a complete plan into the free space of the others, each
        /// sheet's in turn from the last, so the sheet they leave is saved or gets a longer drop. A
        /// sheet with a drop takes parts only beside those it has, never in the drop. The moves off
        /// a sheet are kept when the plan then beats the one before, and that plan is
        /// <paramref name="improved"/> at once, so a time limit does not lose it. Parts change
        /// sheets whatever their priority, so only for jobs of one priority; and not where sides may
        /// touch, as parts sharing edges would leave them for spots where they share none.
        /// </summary>
        public Plan FillGaps(Plan plan, Action<Plan> improved)
        {
            if (plan.Unplaced != 0 || plan.Sheets.Count < 2
                || plan.Sheets.Any(s => s.Stock.Outline != null)
                || types.Any(t => t.Flush)
                || job.Parts.Select(p => p.Priority).Distinct().Count() != 1)
            {
                Skip("SheetGaps", "parts unplaced, a single sheet, outlined stock, touching sides "
                    + "or mixed priorities");
                return plan;
            }
            var limit = Work.Value + engine.MaxGapWork;
            for (var from = plan.Sheets.Count - 1; from >= 0 && Work.Value < limit; from--)
            {
                var better = MoveIntoGaps(plan, from, limit);
                if (ReferenceEquals(better, plan))
                    continue;
                plan = better;
                improved(plan);
            }
            return plan;
        }

        /// <summary>The plan with what fits elsewhere moved off one sheet, or the plan itself when
        /// that does not beat it. No sheet is offered parts once that would pass
        /// <paramref name="limit"/> work.</summary>
        private Plan MoveIntoGaps(Plan plan, int from, long limit)
        {
            var sheets = plan.Sheets.ToList();
            var source = sheets[from];
            var left = DemandOf(source);
            for (var to = 0; to < sheets.Count && left.Any(copies => copies > 0); to++)
            {
                token.ThrowIfCancellationRequested();
                if (to == from)
                    continue;
                if (Work.Value + WorkToSeat(sheets[to], left) > limit)
                    break;
                var added = FillAround(sheets[to], left);
                if (added.Parts.Count == 0)
                    continue;
                foreach (var part in added.Parts)
                    left[part.Orientation.TypeIndex]--;
                sheets[to] = sheets[to] with
                {
                    Parts = sheets[to].Parts.Concat(added.Parts).ToList(),
                    PartArea = sheets[to].PartArea + added.PartArea,
                };
            }

            var moved = source.Parts.Count - left.Sum();
            if (moved == 0)
                return plan;
            sheets[from] = Keeping(source, left);
            sheets.RemoveAll(s => s.Parts.Count == 0);
            // The change alone, so that a cost left as it was compares equal: the plan's may have
            // been summed another way, and priced plans compare exactly.
            var saved = TotalCost(plan.Sheets) - TotalCost(sheets);
            var cost = NestJobCost.RequireFinite(plan.Cost - saved);
            var candidate = PlanOf(job, sheets, cost, 0, plan.Reason);
            var better = candidate.IsBetterThan(plan);
            NestTrace.Current?.Write("irregular.sheetGaps", new
            {
                from,
                moved,
                better,
                work = Work.Value,
                offcutBefore = plan.Offcut,
                offcut = candidate.Offcut,
            });
            return better ? candidate : plan;
        }

        private double TotalCost(IEnumerable<SheetFill> sheets) =>
            sheets.Sum(s => NetCost(job.Options, s));

        /// <summary>Least work of offering <paramref name="demand"/> to a sheet: each of its parts
        /// blocks space for every orientation offered.</summary>
        private long WorkToSeat(SheetFill sheet, int[] demand) =>
            (long)sheet.Parts.Count
            * types.Where(t => demand[t.Index] > 0).Sum(t => t.Orientations.Count);

        /// <summary>Parts of <paramref name="demand"/> that fit the sheet around those it has, largest
        /// first and each as low as it goes: anywhere on a sheet without a drop, else no farther
        /// than its parts reach.</summary>
        private SheetFill FillAround(SheetFill sheet, int[] demand)
        {
            var stock = sheet.Stock;
            var area = Offcut(job.Options, sheet) > 0 ? Envelope(sheet) : stock.WorkArea;
            var packer = new FrontierPacker(types, CacheFor(stock), PairsFor(stock), stock,
                PackAxis.X, 1.0, Work, clamps: ClampsFor(stock), within: area);
            return packer.Fill(demand, token, sheet.Parts, front: area.Right);
        }

        /// <summary>The sheet with only <paramref name="copies"/> of each type: those that reach
        /// least along the sheet or least across it, whichever leaves the larger drop.</summary>
        private SheetFill Keeping(SheetFill sheet, int[] copies)
        {
            var along = KeepingLeast(sheet, copies, p => p.Right);
            var across = KeepingLeast(sheet, copies, p => p.Top);
            return Offcut(job.Options, across) > Offcut(job.Options, along) ? across : along;
        }

        private SheetFill KeepingLeast(SheetFill sheet, int[] copies, Func<Placed, double> reach)
        {
            var kept = sheet.Parts.GroupBy(p => p.Orientation.TypeIndex)
                .SelectMany(g => g.OrderBy(reach).Take(copies[g.Key]))
                .ToHashSet(ReferenceEqualityComparer.Instance);
            var parts = sheet.Parts.Where(kept.Contains).ToList();
            var area = parts.Sum(p => types[p.Orientation.TypeIndex].Area);
            return sheet with { Parts = parts, PartArea = area };
        }
    }
}
