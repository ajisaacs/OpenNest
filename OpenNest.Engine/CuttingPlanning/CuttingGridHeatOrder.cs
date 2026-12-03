using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenNest.Geometry;

namespace OpenNest.Engine.CuttingPlanning;

/// <summary>How a heat-aware grid order picks its next line (prototype).</summary>
internal enum GridHeatMode
{
    /// <summary>Every other line out, the lines skipped on the way back.</summary>
    Alternate,

    /// <summary>
    /// The nearest line whose start is estimated at or under <see cref="GridHeatSetting.LimitCelsius"/>
    /// when the head would reach it; the coolest start when none is.
    /// </summary>
    Limit,
}

/// <summary>A heat-aware grid order's mode and, for <see cref="GridHeatMode.Limit"/>, its start limit in °C.</summary>
internal sealed record GridHeatSetting(GridHeatMode Mode, double LimitCelsius = 0);

/// <summary>
/// PROTOTYPE. Reorders the lines of a large grid's serpentine (<see cref="CuttingGridOrder.Lines"/>)
/// so that no line starts where the cut so far left the sheet hot. Each line keeps its parts in
/// order and is cut from whichever end lies nearer the tool; only which line comes next changes.
/// The temperature is <see cref="CuttingHeatOrder.HeatEstimate"/>, keeping every part's heat. A
/// move to a line whose straight rapid passes over a part already cut is a heat jump: the search
/// reaches that line's first part with the head raised, as for <see cref="CuttingHeatOrder"/>.
/// Runs only with a heat weight and <see cref="Setting"/> set; otherwise the serpentine stands.
/// </summary>
internal static class CuttingGridHeatOrder
{
    /// <summary>The prototype's switch, set by measurement harnesses; null keeps the serpentine.</summary>
    internal static GridHeatSetting Setting { get; set; }

    /// <returns>The order and the parts it reaches across parts already cut.</returns>
    internal static (int[] Order, int[] Jumps) Plan(int[][] lines, Vector start, IReadOnlyList<CuttingHeatItem> items,
        CuttingHeat heat, GridHeatSetting setting, CancellationToken token)
    {
        var estimate = new CuttingHeatOrder.HeatEstimate(heat, int.MaxValue);
        var boxes = lines.Select(line => line.Select(part => items[part].Extent).ToList().GetBoundingBox()).ToArray();
        var cut = new bool[lines.Length];
        var order = new List<int>(lines.Sum(line => line.Length));
        var jumps = new List<int>();
        var position = start;
        var last = -1;
        var alternate = setting.Mode == GridHeatMode.Alternate ? AlternateLines(lines.Length).GetEnumerator() : null;
        for (var step = 0; step < lines.Length; step++)
        {
            token.ThrowIfCancellationRequested();
            int line;
            bool reversed;
            bool jump;
            if (alternate != null)
            {
                alternate.MoveNext();
                line = alternate.Current;
                reversed = NearerEnd(lines[line], position, items);
                jump = Crosses(position, items[First(lines[line], reversed)].Arrival, lines, boxes, cut, items, last);
            }
            else
                (line, reversed, jump) = ByLimit(lines, boxes, cut, position, items, estimate, setting.LimitCelsius, last);
            var parts = reversed ? lines[line].Reverse().ToArray() : lines[line];
            if (jump)
                jumps.Add(parts[0]);
            foreach (var part in parts)
            {
                var item = items[part];
                estimate.Cut(item, estimate.TravelSeconds(position.DistanceTo(item.Arrival)));
                order.Add(part);
                position = item.Exit;
                last = part;
            }
            cut[line] = true;
        }
        return (order.ToArray(), jumps.ToArray());
    }

    // 0, 2, 4, ... then the lines skipped, from the far end back.
    private static IEnumerable<int> AlternateLines(int count)
    {
        for (var line = 0; line < count; line += 2)
            yield return line;
        for (var line = count % 2 == 0 ? count - 1 : count - 2; line >= 1; line -= 2)
            yield return line;
    }

    private static (int Line, bool Reversed, bool Jump) ByLimit(int[][] lines, Box[] boxes, bool[] cut, Vector position,
        IReadOnlyList<CuttingHeatItem> items, CuttingHeatOrder.HeatEstimate estimate, double limit, int last)
    {
        var candidates = new List<(int Line, bool Reversed, double Travel, double Temperature)>();
        for (var line = 0; line < lines.Length; line++)
        {
            if (cut[line])
                continue;
            foreach (var reversed in new[] { false, true })
            {
                var first = items[First(lines[line], reversed)];
                var travel = estimate.TravelSeconds(position.DistanceTo(first.Arrival));
                candidates.Add((line, reversed, travel, estimate.TemperatureAt(first.Extent.Center, estimate.Time + travel)));
            }
        }
        var cool = candidates.Where(c => c.Temperature <= limit).OrderBy(c => c.Travel).ThenBy(c => c.Line).ToList();
        if (cool.Count == 0)
        {
            var coolest = candidates.OrderBy(c => c.Temperature).ThenBy(c => c.Travel).First();
            return (coolest.Line, coolest.Reversed, Crosses(position, items[First(lines[coolest.Line], coolest.Reversed)].Arrival,
                lines, boxes, cut, items, last));
        }
        // Nearest first; a move across cut parts also costs the head raise.
        (int Line, bool Reversed, bool Jump) best = default;
        var bestCost = double.PositiveInfinity;
        foreach (var candidate in cool)
        {
            if (candidate.Travel >= bestCost)
                break;
            var jump = Crosses(position, items[First(lines[candidate.Line], candidate.Reversed)].Arrival, lines, boxes, cut,
                items, last);
            var cost = candidate.Travel + (jump ? CuttingHeatOrder.RaiseSeconds : 0);
            if (cost < bestCost)
                (best, bestCost) = ((candidate.Line, candidate.Reversed, jump), cost);
        }
        return best;
    }

    private static bool NearerEnd(int[] line, Vector position, IReadOnlyList<CuttingHeatItem> items) =>
        position.DistanceTo(items[line[^1]].Arrival) < position.DistanceTo(items[line[0]].Arrival);

    private static int First(int[] line, bool reversed) => reversed ? line[^1] : line[0];

    // Whether the straight move passes over a part already cut, other than the one it leaves.
    private static bool Crosses(Vector from, Vector to, int[][] lines, Box[] boxes, bool[] cut,
        IReadOnlyList<CuttingHeatItem> items, int leaving)
    {
        for (var line = 0; line < lines.Length; line++)
        {
            if (!cut[line] || !CuttingHeatOrder.SegmentHitsBox(from, to, boxes[line]))
                continue;
            foreach (var part in lines[line])
                if (part != leaving && CuttingHeatOrder.SegmentHitsBox(from, to, items[part].Extent))
                    return true;
        }
        return false;
    }
}
