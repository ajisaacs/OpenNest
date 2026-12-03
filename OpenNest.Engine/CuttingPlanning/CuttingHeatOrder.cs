using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenNest.CNC.Thermal;
using OpenNest.Geometry;

namespace OpenNest.Engine.CuttingPlanning;

/// <summary>
/// What a heat-aware part order needs: the weight (travel seconds worth one degree Celsius), the
/// sheet's material and thickness, and the feeds and pierce time the cut is timed with.
/// </summary>
internal sealed record CuttingHeat(double Weight, ThermalParameters Thermal, CutParameters Times)
{
    /// <summary>Null unless a positive weight, a thickness and usable feeds make heat matter.</summary>
    internal static CuttingHeat For(double weight, ThermalParameters thermal, CutParameters times) =>
        double.IsFinite(weight) && weight > 0 && thermal is { Thickness: > 0 } && double.IsFinite(thermal.Thickness)
            && times is { Feedrate: > 0, RapidTravelRate: > 0 } && double.IsFinite(times.Feedrate)
            && double.IsFinite(times.RapidTravelRate)
            ? new(weight, thermal, times) : null;
}

/// <summary>
/// One part as the heat-aware order sees it: where the tool reaches and leaves it, its cut extent
/// (where its heat goes and what a rapid passes over once it is cut), its cut length and pierces,
/// and whether it may be reached with the head raised: only a part whose program the planner
/// writes, since the rapid into a program kept as given cannot be marked.
/// </summary>
internal readonly record struct CuttingHeatItem(Vector Arrival, Vector Exit, Box Extent, double CutLength, int Pierces,
    bool CanRaise = true);

/// <summary>
/// Spreads Plan Cutting's heat by cutting the plate in blocks. The parts are grouped into blocks
/// (two halves cut from opposite ends of the sheet toward each other, or a grid of squares), each
/// toured on its own like the plain order, and the cut moves between blocks: each next part is the
/// next of the current block or of another, whichever costs least in travel seconds plus
/// <see cref="CuttingHeat.Weight"/> times the heat estimated where it is cut
/// (<see cref="HeatEstimate"/>). A move to another block whose straight line passes over the
/// extent of a part already cut is a jump: it also costs <see cref="RaiseSeconds"/>, and the search
/// reaches that part with the head raised instead of keeping it head-down. Within a block the tour
/// is the plain tour's and stays strict. Of the plain tour and each block layout, the order with
/// the least of that cost, summed over the order, is kept; ties keep the plain tour. A proposal like
/// the plain tour: the search still checks every motion along it. See docs/plate-heat-map.md#sequencing.
/// </summary>
internal static class CuttingHeatOrder
{
    /// <summary>What a jump's head raise and lowering is taken to cost, in seconds.</summary>
    internal const double RaiseSeconds = 2;

    // What reaching a part head-down across cut parts costs: more than any other move.
    private const double BlockedSeconds = 1e9;

    // Fewer parts than this per front leave nothing to alternate.
    private const int MinimumFrontParts = 2;

    // Grid layouts tried: this many squares along the parts' long side.
    private static readonly int[] GridDivisions = [2, 3, 4, 6];

    /// <param name="plain">The plain tour of <paramref name="parts"/>.</param>
    /// <param name="items">Every part's data, by ordinal.</param>
    /// <param name="blockTour">Tours some parts from a start, toward an endpoint when one is given,
    /// as the plain order would.</param>
    /// <returns>The cheapest order, and the parts it jumps to across parts already cut (none for
    /// the plain tour).</returns>
    internal static (int[] Order, int[] Jumps) Plan(int[] plain, IReadOnlyList<int> parts, Vector start,
        IReadOnlyList<CuttingHeatItem> items, IReadOnlyList<IReadOnlyCollection<int>> prerequisites, CuttingHeat heat,
        Func<IReadOnlyList<int>, Vector, Vector?, int[]> blockTour, CancellationToken token)
    {
        if (heat == null || parts.Count < 2 * MinimumFrontParts)
            return (plain, []);
        var best = (Order: plain, Jumps: Array.Empty<int>());
        var bestCost = Cost(plain, [], start, items, heat);
        foreach (var blocks in Layouts(parts, start, items, blockTour))
        {
            token.ThrowIfCancellationRequested();
            if (Interleave(blocks, parts, start, items, prerequisites, heat, token) is not { } candidate)
                continue;
            var cost = Cost(candidate.Order, candidate.Jumps, start, items, heat);
            if (cost < bestCost - 1e-9)
                (best, bestCost) = (candidate, cost);
        }
        return best;
    }

    /// <summary>
    /// The order's travel seconds, plus <see cref="RaiseSeconds"/> per jump, plus the weight times
    /// the heat estimated where each part is cut: the sum the next part is chosen by.
    /// </summary>
    internal static double Cost(IReadOnlyList<int> order, IReadOnlyCollection<int> jumps, Vector start,
        IReadOnlyList<CuttingHeatItem> items, CuttingHeat heat)
    {
        var estimate = new HeatEstimate(heat);
        var position = start;
        var total = jumps.Count * RaiseSeconds;
        foreach (var part in order)
        {
            var item = items[part];
            var travel = estimate.TravelSeconds(position.DistanceTo(item.Arrival));
            total += travel + heat.Weight * estimate.TemperatureAt(item.Extent.Center, estimate.Time + travel);
            estimate.Cut(item, travel);
            position = item.Exit;
        }
        return total;
    }

    // The block layouts tried: two fronts across the long axis and across the short one, then grids.
    private static IEnumerable<int[][]> Layouts(IReadOnlyList<int> parts, Vector start,
        IReadOnlyList<CuttingHeatItem> items, Func<IReadOnlyList<int>, Vector, Vector?, int[]> blockTour)
    {
        var bounds = parts.Select(p => items[p].Extent).ToList().GetBoundingBox();
        var alongX = bounds.Length >= bounds.Width; // Length runs along X.
        foreach (var axis in new[] { alongX, !alongX })
            yield return Fronts(parts, start, items, bounds, axis, blockTour);
        var longSide = System.Math.Max(bounds.Length, bounds.Width);
        if (!(longSide > 0))
            yield break;
        foreach (var division in GridDivisions)
        {
            var side = longSide / division;
            var columns = System.Math.Max(1, (int)System.Math.Round(bounds.Length / side));
            var rows = System.Math.Max(1, (int)System.Math.Round(bounds.Width / side));
            var cellWidth = bounds.Length / columns;
            var cellHeight = bounds.Width / rows;
            var cells = parts.GroupBy(part =>
            {
                var center = items[part].Extent.Center;
                var column = cellWidth > 0 ? System.Math.Clamp((int)((center.X - bounds.Left) / cellWidth), 0, columns - 1) : 0;
                var row = cellHeight > 0 ? System.Math.Clamp((int)((center.Y - bounds.Bottom) / cellHeight), 0, rows - 1) : 0;
                return row * columns + column;
            }).OrderBy(cell => cell.Key).ToArray();
            if (cells.Length < 2)
                continue;
            yield return cells.Select(cell =>
            {
                var column = cell.Key % columns;
                var row = cell.Key / columns;
                // Each block is toured from its corner nearest the start, where the cut comes from.
                var corner = new Vector(
                    System.Math.Clamp(start.X, bounds.Left + column * cellWidth, bounds.Left + (column + 1) * cellWidth),
                    System.Math.Clamp(start.Y, bounds.Bottom + row * cellHeight, bounds.Bottom + (row + 1) * cellHeight));
                return blockTour(cell.ToArray(), corner, null);
            }).ToArray();
        }
    }

    // The two halves of the parts, split along the axis where their cut length is shared equally,
    // each toured from its own end of the parts toward the split.
    private static int[][] Fronts(IReadOnlyList<int> parts, Vector start, IReadOnlyList<CuttingHeatItem> items,
        Box bounds, bool alongX, Func<IReadOnlyList<int>, Vector, Vector?, int[]> blockTour)
    {
        double Along(Vector point) => alongX ? point.X : point.Y;
        double Across(Vector point) => alongX ? point.Y : point.X;
        Vector At(double along, double across) => alongX ? new Vector(along, across) : new Vector(across, along);

        var (low, high) = alongX ? (bounds.Left, bounds.Right) : (bounds.Bottom, bounds.Top);
        var (lowAcross, highAcross) = alongX ? (bounds.Bottom, bounds.Top) : (bounds.Left, bounds.Right);
        var nearLow = System.Math.Abs(Along(start) - low) <= System.Math.Abs(Along(start) - high);
        // Nearest the start first; equal positions keep the given order.
        var sorted = parts.OrderBy(p => nearLow ? Along(items[p].Extent.Center) : -Along(items[p].Extent.Center)).ToArray();
        var weights = sorted.Select(p => System.Math.Max(items[p].CutLength, 1e-9)).ToArray();
        var half = weights.Sum() / 2;
        var split = 0;
        for (var sum = 0.0; split < sorted.Length && sum + weights[split] <= half; split++)
            sum += weights[split];
        split = System.Math.Clamp(split, MinimumFrontParts, sorted.Length - MinimumFrontParts);
        var near = sorted.Take(split).ToArray();
        var far = sorted.Skip(split).ToArray();
        var meetAlong = (Along(items[near[^1]].Extent.Center) + Along(items[far[0]].Extent.Center)) / 2;
        var meet = At(meetAlong, (lowAcross + highAcross) / 2);
        var farStart = At(nearLow ? high : low, System.Math.Clamp(Across(start), lowAcross, highAcross));
        return [blockTour(near, start, meet), blockTour(far, farStart, meet)];
    }

    // Cuts along the blocks, each step the next part of whichever block costs least: travel seconds
    // plus weighted heat, plus RaiseSeconds for a move to another block across a part already cut,
    // which becomes a jump. Null when no block's next part may be cut (a prerequisite waits deeper
    // in another block).
    private static (int[] Order, int[] Jumps)? Interleave(int[][] blocks, IReadOnlyList<int> parts, Vector start,
        IReadOnlyList<CuttingHeatItem> items, IReadOnlyList<IReadOnlyCollection<int>> prerequisites, CuttingHeat heat,
        CancellationToken token)
    {
        var inSet = parts.ToHashSet();
        var cut = new HashSet<int>();
        var cutExtents = new List<(int Part, Box Extent)>(parts.Count);
        var heads = new int[blocks.Length];
        var estimate = new HeatEstimate(heat);
        var order = new int[parts.Count];
        var jumps = new List<int>();
        var position = start;
        var current = -1;
        var last = -1;
        for (var step = 0; step < order.Length; step++)
        {
            token.ThrowIfCancellationRequested();
            var chosen = -1;
            var chosenCost = double.MaxValue;
            var chosenJump = false;
            // The current block first, so a tie keeps cutting along it.
            foreach (var block in Enumerable.Range(0, blocks.Length).OrderBy(b => b == current ? 0 : 1))
            {
                if (heads[block] >= blocks[block].Length)
                    continue;
                var part = blocks[block][heads[block]];
                if (prerequisites[part].Any(p => inSet.Contains(p) && !cut.Contains(p)))
                    continue;
                var item = items[part];
                var jump = block != current && current >= 0 && Crosses(position, item.Arrival, cutExtents, last, part);
                // A part that cannot be reached head-up is reached head-down, as the plain tour's
                // leg would be, and only when no other block's part may come next.
                var blocked = jump && !item.CanRaise;
                if (blocked)
                    jump = false;
                var travel = estimate.TravelSeconds(position.DistanceTo(item.Arrival));
                var cost = (blocked ? BlockedSeconds : 0) + travel + (jump ? RaiseSeconds : 0)
                    + heat.Weight * estimate.TemperatureAt(item.Extent.Center, estimate.Time + travel);
                if (cost < chosenCost)
                    (chosen, chosenCost, chosenJump) = (block, cost, jump);
            }
            if (chosen < 0)
                return null;
            var next = blocks[chosen][heads[chosen]++];
            var nextItem = items[next];
            estimate.Cut(nextItem, estimate.TravelSeconds(position.DistanceTo(nextItem.Arrival)));
            order[step] = next;
            if (chosenJump)
                jumps.Add(next);
            cut.Add(next);
            cutExtents.Add((next, nextItem.Extent));
            position = nextItem.Exit;
            current = chosen;
            last = next;
        }
        return (order, jumps.ToArray());
    }

    // Whether the straight move from one point to another passes over the cut extent of a part
    // already cut, other than the part it leaves and the part it reaches.
    private static bool Crosses(Vector from, Vector to, List<(int Part, Box Extent)> cut, int leaving, int reaching)
    {
        foreach (var (part, extent) in cut)
            if (part != leaving && part != reaching && SegmentHitsBox(from, to, extent))
                return true;
        return false;
    }

    // Liang-Barsky clipping of the segment against the box.
    internal static bool SegmentHitsBox(Vector from, Vector to, Box box)
    {
        var t0 = 0.0;
        var t1 = 1.0;
        var dx = to.X - from.X;
        var dy = to.Y - from.Y;
        return Clip(-dx, from.X - box.Left) && Clip(dx, box.Right - from.X)
            && Clip(-dy, from.Y - box.Bottom) && Clip(dy, box.Top - from.Y);

        bool Clip(double p, double q)
        {
            if (System.Math.Abs(p) < 1e-12)
                return q >= 0;
            var r = q / p;
            if (p < 0)
            {
                if (r > t1)
                    return false;
                if (r > t0)
                    t0 = r;
            }
            else
            {
                if (r < t0)
                    return false;
                if (r < t1)
                    t1 = r;
            }
            return true;
        }
    }

    /// <summary>
    /// A cheap stand-in for <see cref="PlateHeatSimulation"/> for choosing an order: each cut part
    /// leaves a Gaussian blob of the heat its cut put in (absorbed power times its torch-on time),
    /// as wide as the part to begin with, widening as the heat conducts (4αΔt) and fading with the
    /// loss from both faces. Torch-on time is the part's cut length at the outside feed plus its
    /// pierces; travel runs at the rapid rate. It ignores kerfs, dropped slugs and the support bed.
    /// Like the grid model, its temperatures are relative, for comparing orders.
    /// </summary>
    internal sealed class HeatEstimate
    {
        /// <summary>
        /// The most recent parts whose heat is summed; older blobs have spread into a near-uniform
        /// background that hardly changes which part is next.
        /// </summary>
        internal const int MaxDeposits = 200;

        private readonly Queue<Deposit> deposits = new();
        private readonly double diffusivity;
        private readonly double heatCapacity;
        private readonly double loss;
        private readonly double squareMeters;
        private readonly double absorbedPower;
        private readonly double feedRate;
        private readonly double rapidRate;
        private readonly double pierceSeconds;
        private readonly int maxDeposits;

        internal HeatEstimate(CuttingHeat heat, int maxDeposits = MaxDeposits)
        {
            this.maxDeposits = maxDeposits;
            var thermal = heat.Thermal;
            var meters = thermal.MetersPerUnit;
            var material = thermal.Material;
            diffusivity = material.Diffusivity / (meters * meters);
            heatCapacity = material.Density * material.SpecificHeat * thermal.Thickness * meters;
            loss = 2 * thermal.SurfaceCoefficient / heatCapacity;
            squareMeters = meters * meters;
            absorbedPower = thermal.AbsorbedPower;
            var perSecond = thermal.Units == Units.Millimeters ? 1.0 : 1.0 / 60;
            feedRate = heat.Times.Feedrate * perSecond;
            rapidRate = heat.Times.RapidTravelRate * perSecond;
            pierceSeconds = System.Math.Max(0, heat.Times.PierceTime.TotalSeconds);
        }

        /// <summary>Seconds into the cut, after the parts cut so far.</summary>
        internal double Time { get; private set; }

        internal double TravelSeconds(double distance) => distance / rapidRate;

        internal double TorchSeconds(CuttingHeatItem item) =>
            System.Math.Max(0, item.CutLength) / feedRate + System.Math.Max(0, item.Pierces) * pierceSeconds;

        /// <summary>Travels <paramref name="travelSeconds"/> to the part, then cuts it, laying down its heat.</summary>
        internal void Cut(CuttingHeatItem item, double travelSeconds)
        {
            var torch = TorchSeconds(item);
            Time += travelSeconds + torch;
            if (torch <= 0)
                return;
            if (deposits.Count == maxDeposits)
                deposits.Dequeue();
            var extent = item.Extent;
            deposits.Enqueue(new(extent.Center, absorbedPower * torch, Time,
                (extent.Width * extent.Width + extent.Length * extent.Length) / 4));
        }

        /// <summary>The estimated temperature rise, in °C, at <paramref name="at"/> and <paramref name="time"/>.</summary>
        internal double TemperatureAt(Vector at, double time)
        {
            var total = 0.0;
            foreach (var deposit in deposits)
            {
                var elapsed = System.Math.Max(0, time - deposit.Time);
                var spread2 = 4 * diffusivity * elapsed + deposit.Spread2;
                if (spread2 <= 0)
                    continue;
                var dx = at.X - deposit.Center.X;
                var dy = at.Y - deposit.Center.Y;
                total += deposit.Energy / (heatCapacity * System.Math.PI * spread2 * squareMeters)
                    * System.Math.Exp(-(dx * dx + dy * dy) / spread2 - loss * elapsed);
            }
            return total;
        }

        private readonly record struct Deposit(Vector Center, double Energy, double Time, double Spread2);
    }
}
