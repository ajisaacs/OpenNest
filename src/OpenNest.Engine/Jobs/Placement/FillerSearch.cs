using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenNest.Math;

namespace OpenNest.Engine.Jobs.Placement;

/// <summary>
/// Finds the most sets of filler parts that fit beside the parts already on the plates, where a
/// set holds each filler's <see cref="FillerPart.Ratio"/>. <see cref="LeftoverFillSearch"/>
/// favors part area, so asked for plenty of two parts it can give one of them all the space;
/// this search asks it for whole sets and keeps only layouts near the ratio.
/// </summary>
public static class FillerSearch
{
    /// <summary>Larger requests that may fail before one that fits: the fill is a heuristic, so
    /// a set count can fail where a larger one fits.</summary>
    private const int AllowedMisses = 2;

    /// <summary>
    /// Returns the layout with the most whole sets, then the most part area past them. Each
    /// filler stays within one more set, or one more set per copy of the most repeated plate with
    /// room. <paramref name="plates"/> are the nest's plates, in order: messages name a plate by
    /// its position here. Each better layout goes to <paramref name="layouts"/> as it is found. The
    /// plates and items are not changed.
    /// </summary>
    public static FillerFillResult Run(
        IReadOnlyList<Plate> plates,
        IReadOnlyList<FillerPart> fillers,
        string strategy,
        IProgress<NestProgress> progress,
        IProgress<LeftoverFillReport> layouts,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(plates);
        CheckFillers(fillers);
        // Without an area there is no telling how many copies the free space could take.
        if (fillers.Any(filler => filler.Item.Drawing.Area <= Tolerance.Epsilon))
            return FillerFillResult.Empty;
        // A single filler shares the space with nothing: its ratio only says how to count it.
        if (fillers is [{ Ratio: > 1 } only])
        {
            var copies = Run(plates, new[] { only with { Ratio = 1 } }, strategy, progress,
                layouts, token);
            return copies with { Sets = copies.Sets / only.Ratio };
        }
        var open = Keep(plates, plate => TakesAFiller(plate, fillers, strategy, token));
        return new Search(open, fillers, strategy, progress, layouts, token).Run();
    }

    /// <summary>The plates with null in place of those that fail <paramref name="test"/>: the
    /// fill passes over a null, so the others keep their numbers. Plates the fill skips stay, so
    /// that they are reported as skipped.</summary>
    private static List<Plate> Keep(IEnumerable<Plate> plates, Func<Plate, bool> test) =>
        plates.Select(plate => !PlateLeftoverFill.CanFill(plate) || test(plate) ? plate : null)
            .ToList();

    /// <summary>False when no filler goes on <paramref name="plate"/> within the layout rules:
    /// every layout adding to it would be refused, whatever the other plates hold, and its copies
    /// would loosen the ratio. The fill can miss with one copy where two go in.</summary>
    private static bool TakesAFiller(Plate plate, IReadOnlyList<FillerPart> fillers,
        string strategy, CancellationToken token) =>
        fillers.Any(filler => TakesCopies(plate, filler, 1, strategy, token))
        || fillers.Any(filler => TakesCopies(plate, filler, 2, strategy, token));

    private static bool TakesCopies(Plate plate, FillerPart filler, int copies, string strategy,
        CancellationToken token)
    {
        var layout = FillAlone(plate, new[] { filler }, _ => copies, strategy, token);
        return layout.Plates.Count > 0 && layout.Violations.Count == 0;
    }

    /// <summary>True when <paramref name="plate"/> keeps the layout rules with as many fillers as
    /// go in.</summary>
    private static bool KeepsRulesWhenFilled(Plate plate, IReadOnlyList<FillerPart> fillers,
        string strategy, CancellationToken token)
    {
        var area = plate.WorkArea().Area();
        var layout = FillAlone(plate, fillers,
            filler => (int)(area / filler.Item.Drawing.Area) + 1, strategy, token);
        return layout.Violations.Count == 0;
    }

    /// <summary>One quick fill of <paramref name="plate"/> by itself, asking each of its copies
    /// for <paramref name="perCopy"/> of each filler.</summary>
    private static LeftoverFillResult FillAlone(Plate plate, IEnumerable<FillerPart> fillers,
        Func<FillerPart, int> perCopy, string strategy, CancellationToken token)
    {
        var items = fillers
            .Select(filler => filler.Item.WithQuantity(perCopy(filler) * Copies(plate)))
            .ToList();
        return PlateLeftoverFill.RunInOrder(new[] { plate }, items, strategy, null, token);
    }

    private static int Copies(Plate plate) => System.Math.Max(1, plate.Quantity);

    private static void CheckFillers(IReadOnlyList<FillerPart> fillers)
    {
        ArgumentNullException.ThrowIfNull(fillers);
        if (fillers.Count == 0)
            throw new ArgumentException("Choose at least one filler part.", nameof(fillers));
        var drawings = new HashSet<Drawing>(ReferenceEqualityComparer.Instance);
        foreach (var filler in fillers)
        {
            if (filler?.Item?.Drawing == null)
                throw new ArgumentException("A filler part has no drawing.", nameof(fillers));
            if (filler.Ratio < 1)
                throw new ArgumentOutOfRangeException(nameof(fillers), "A ratio is at least 1.");
            if (!drawings.Add(filler.Item.Drawing))
                throw new ArgumentException("A drawing is a filler twice.", nameof(fillers));
        }
    }

    /// <summary>One run. It hears every layout <see cref="LeftoverFillSearch"/> tries, not only
    /// the one with the most part area, as another may hold more sets.</summary>
    private sealed class Search : IProgress<LeftoverFillReport>
    {
        private readonly IReadOnlyList<Plate> plates;
        private readonly IReadOnlyList<FillerPart> fillers;
        private readonly string strategy;
        private readonly IProgress<NestProgress> progress;
        private readonly IProgress<LeftoverFillReport> layouts;
        private readonly CancellationToken token;

        private readonly HashSet<int> tried = new();

        /// <summary>The fewest sets a request broke the layout rules with.</summary>
        private int fewestBroken = int.MaxValue;

        private readonly double setArea;

        /// <summary>Sets the free area could hold if none of it were lost.</summary>
        private readonly int room;

        /// <summary>Copies of the most repeated plate with room: it takes that many at
        /// once.</summary>
        private readonly int batch;

        /// <summary>The most copies that divide every plate's: the plates take parts in multiples
        /// of it, whatever is asked.</summary>
        private readonly int shared;

        private FillerFillResult best = FillerFillResult.Empty;
        private double bestExtraArea;

        public Search(IReadOnlyList<Plate> plates, IReadOnlyList<FillerPart> fillers,
            string strategy, IProgress<NestProgress> progress,
            IProgress<LeftoverFillReport> layouts, CancellationToken token)
        {
            this.plates = plates;
            this.fillers = fillers;
            this.strategy = strategy;
            this.progress = progress;
            this.layouts = layouts;
            this.token = token;

            var usable = plates.Where(PlateLeftoverFill.CanFill).ToList();
            var copies = usable.Select(Copies).DefaultIfEmpty(1).ToList();
            setArea = fillers.Sum(filler => filler.Ratio * filler.Item.Drawing.Area);
            room = (int)(usable.Sum(FreeArea) / setArea + Tolerance.Epsilon);
            batch = copies.Max();
            shared = copies.Aggregate(GreatestCommonDivisor);
        }

        private bool Found => best.Layout.Plates.Count > 0;

        public FillerFillResult Run()
        {
            // One filler has nothing to share the space with: ask for all that could fit. Below
            // the batch the most repeated plate may be asked for nothing.
            StepDown(fillers.Count == 1 ? room + batch : System.Math.Max(room, batch));
            CloseIn();
            if (fillers.Count > 1)
                StepUp();
            return best;
        }

        /// <summary>Asks for fewer sets until a layout is found or nothing is placed.</summary>
        private void StepDown(int start)
        {
            var sets = start;
            while (sets > 0)
            {
                var layout = Try(sets);
                if (Found)
                    return;
                if (layout.Plates.Count == 0)
                {
                    best = new FillerFillResult(layout, 0);
                    return;
                }
                // The part area it placed says how many sets the space can really take.
                var taken = (int)(PlacedArea(layout) / setArea);
                sets = System.Math.Min(sets - 1, taken);
                while (sets > 0 && WasTried(sets))
                    sets--;
            }
        }

        /// <summary>Halves the gap between the best and the fewest sets that broke the
        /// rules.</summary>
        private void CloseIn()
        {
            var above = fewestBroken;
            while (above < int.MaxValue && above - best.Sets > 1)
            {
                var middle = best.Sets + (above - best.Sets) / 2;
                if (!WasTried(middle))
                    Try(middle);
                if (best.Sets < middle)
                    above = middle;
            }
        }

        /// <summary>Asks for more sets than the best has until enough requests fail.</summary>
        private void StepUp()
        {
            while (NextAboveBest() is int sets)
                Try(sets);
        }

        /// <summary>The next request worth trying; null when none is left.</summary>
        private int? NextAboveBest()
        {
            var last = System.Math.Min(room + batch, best.Sets + AllowedMisses * shared + batch);
            for (var sets = best.Sets + 1; sets <= last && sets < fewestBroken; sets++)
                if (!WasTried(sets))
                    return sets;
            return null;
        }

        /// <summary>True when an earlier request asks every plate for the same copies.</summary>
        private bool WasTried(int sets) => tried.Any(other => fillers.All(filler =>
            other * filler.Ratio / shared == sets * filler.Ratio / shared));

        private LeftoverFillResult Try(int sets)
        {
            token.ThrowIfCancellationRequested();
            tried.Add(sets);
            var items = fillers.Select(f => f.Item.WithQuantity(sets * f.Ratio)).ToList();
            var layout = LeftoverFillSearch.Run(plates, items, strategy, progress, this, token);
            if (layout.Violations.Count == 0)
                return layout;
            var first = fewestBroken == int.MaxValue;
            fewestBroken = sets;
            if (first)
                TryWithoutRuleBreakers();
            return layout;
        }

        /// <summary>A plate that breaks the rules when filled has every larger request refused,
        /// even when the other plates could take more: sees what they hold without it.</summary>
        private void TryWithoutRuleBreakers()
        {
            var sound = Keep(plates, plate =>
                KeepsRulesWhenFilled(plate, fillers, strategy, token));
            if (sound.SequenceEqual(plates))
                return;
            var without = new Search(sound, fillers, strategy, progress, null, token).Run();
            if (without.Layout.Plates.Count > 0)
                Consider(without.Layout);
        }

        void IProgress<LeftoverFillReport>.Report(LeftoverFillReport report) =>
            Consider(report.Layout);

        /// <summary>Keeps a layout when it holds the ratio and beats the best so far.</summary>
        private void Consider(LeftoverFillResult layout)
        {
            var placed = layout.Placed();
            var sets = fillers.Min(f => placed.GetValueOrDefault(f.Item.Drawing) / f.Ratio);
            var most = sets + batch;
            if (fillers.Any(f => placed.GetValueOrDefault(f.Item.Drawing) > most * f.Ratio))
                return;
            var extraArea = PlacedArea(layout) - sets * setArea;
            if (Found && !IsBetter(sets, extraArea))
                return;
            best = new FillerFillResult(layout, sets);
            bestExtraArea = extraArea;
            layouts?.Report(new LeftoverFillReport(layout, true));
        }

        private bool IsBetter(int sets, double extraArea) => sets != best.Sets
            ? sets > best.Sets
            : extraArea > bestExtraArea + Tolerance.Epsilon;

        private static double PlacedArea(LeftoverFillResult layout) =>
            layout.Placed().Sum(placed => placed.Key.Area * placed.Value);

        /// <summary>The area new parts can add before the layout check refuses the plate for
        /// holding more part area than its work area, over every copy. A plate already past that
        /// is not checked for it: its whole work area is the only bound.</summary>
        private static double FreeArea(Plate plate)
        {
            var covered = plate.Parts
                .Where(part => !part.BaseDrawing.IsCutOff)
                .Sum(part => part.BaseDrawing.Area);
            var workArea = plate.WorkArea().Area();
            var free = covered > workArea + Tolerance.Epsilon ? workArea : workArea - covered;
            return free * Copies(plate);
        }

        private static int GreatestCommonDivisor(int a, int b) =>
            b == 0 ? a : GreatestCommonDivisor(b, a % b);
    }
}
