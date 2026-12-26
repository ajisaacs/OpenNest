using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenNest.Math;

namespace OpenNest.Engine.Jobs.Placement;

/// <summary>A layout <see cref="LeftoverFillSearch"/> found; <see cref="Best"/> marks its best so far.</summary>
public sealed record LeftoverFillReport(LeftoverFillResult Layout, bool Best);

/// <summary>
/// Searches for a better <see cref="PlateLeftoverFill"/>. The fill places one drawing after
/// another, so the order decides which parts still fit and how much sheet is left. The first
/// layout is the plain fill's; the rest place the same items in other orders, whatever their
/// priority, but a layout is only better when it places more part area at the highest priority
/// where the two differ. With the same parts placed, fewer plates and then the larger free
/// strip on the last one win.
/// </summary>
public static class LeftoverFillSearch
{
    /// <summary>Orders tried in a row without a better layout before the search ends.</summary>
    private const int Patience = 60;

    /// <summary>Draws for an untried order before every order counts as tried.</summary>
    private const int Draws = 100;

    /// <summary>
    /// Runs until <see cref="Patience"/> orders bring nothing better or every order was tried,
    /// and returns the best layout. Each layout that keeps the layout rules goes to
    /// <paramref name="layouts"/> as it is found. The plates and items are not changed.
    /// </summary>
    public static LeftoverFillResult Run(
        IReadOnlyList<Plate> plates,
        IReadOnlyList<NestItem> items,
        string strategy,
        IProgress<NestProgress> progress,
        IProgress<LeftoverFillReport> layouts,
        CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(plates);
        ArgumentNullException.ThrowIfNull(items);
        var start = PlateLeftoverFill.DefaultOrder(items);
        var best = PlateLeftoverFill.RunInOrder(plates, start, strategy, progress, token);
        // A part fits the untouched plates or it never will: another order cannot place one.
        if (best.Plates.Count == 0)
            return best;
        if (best.Violations.Count == 0)
            layouts?.Report(new LeftoverFillReport(best, true));

        var orders = new Orders(start.Count);
        var bestOrder = orders.First;
        var bestScore = new Score(best, start);
        for (int tried = 1, idle = 0; idle < Patience; tried++, idle++)
        {
            token.ThrowIfCancellationRequested();
            var order = orders.Next(bestOrder);
            if (order == null)
                break;
            progress?.Report(new NestProgress
            {
                PlateNumber = plates.TakeWhile(p => !ReferenceEquals(p, best.Plates[^1].Plate)).Count() + 1,
                Description = $"Trying part order {tried + 1}, starting with {start[order[0]].Drawing.Name}",
            });
            var layout = PlateLeftoverFill.RunInOrder(plates, order.Select(i => start[i]).ToList(),
                strategy, null, token);
            if (layout.Plates.Count == 0 || layout.Violations.Count > 0)
                continue;
            var score = new Score(layout, start);
            var better = best.Violations.Count > 0 || score.IsBetterThan(bestScore);
            if (better)
            {
                (best, bestOrder, bestScore) = (layout, order, score);
                idle = -1;
            }
            layouts?.Report(new LeftoverFillReport(layout, better));
        }
        return best;
    }

    /// <summary>
    /// The orders to try, each once: every item first and every item last, then changes to the
    /// best order so far, with an unrelated order now and then. Always the same for the same job.
    /// </summary>
    private sealed class Orders
    {
        private readonly Random random = new(1);
        private readonly HashSet<string> tried = new(StringComparer.Ordinal);
        private readonly Queue<int[]> opening = new();

        public Orders(int count)
        {
            First = Enumerable.Range(0, count).ToArray();
            tried.Add(Key(First));
            foreach (var item in First)
                opening.Enqueue(Move(First, item, 0));
            foreach (var item in First)
                opening.Enqueue(Move(First, item, count - 1));
        }

        public int[] First { get; }

        /// <summary>An order not tried yet; null when none turns up.</summary>
        public int[] Next(int[] best)
        {
            while (opening.TryDequeue(out var order))
                if (tried.Add(Key(order)))
                    return order;
            for (var draw = 0; draw < Draws; draw++)
            {
                var order = random.Next(4) == 0
                    ? First.OrderBy(_ => random.Next()).ToArray()
                    : Move(best, random.Next(best.Length), random.Next(best.Length));
                if (tried.Add(Key(order)))
                    return order;
            }
            return null;
        }

        private static int[] Move(int[] order, int from, int to)
        {
            var moved = order.ToList();
            var item = moved[from];
            moved.RemoveAt(from);
            moved.Insert(to, item);
            return moved.ToArray();
        }

        private static string Key(int[] order) => string.Join(",", order);
    }

    /// <summary>What decides between two layouts of the same items.</summary>
    private sealed class Score
    {
        private readonly double[] areas;
        private readonly int plates;
        private readonly double strip;

        public Score(LeftoverFillResult layout, IReadOnlyList<NestItem> items)
        {
            var placed = layout.Placed();
            // Two items of one drawing share its parts; the higher priority counts them.
            areas = items.GroupBy(i => i.Drawing, ReferenceEqualityComparer.Instance)
                .Select(g => (Priority: g.Max(i => i.Priority), g.First().Drawing))
                .GroupBy(d => d.Priority)
                .OrderByDescending(g => g.Key)
                .Select(g => g.Sum(d => d.Drawing.Area * placed.GetValueOrDefault(d.Drawing)))
                .ToArray();
            plates = layout.Plates.Count;
            strip = plates == 0 ? 0 : SheetRemnant.Of(layout.Sheets(_ => null)[^1])?.Area ?? 0;
        }

        public bool IsBetterThan(Score other)
        {
            for (var i = 0; i < areas.Length; i++)
                if (System.Math.Abs(areas[i] - other.areas[i]) > Tolerance.Epsilon)
                    return areas[i] > other.areas[i];
            return plates != other.plates ? plates < other.plates : strip > other.strip + Tolerance.Epsilon;
        }
    }
}
