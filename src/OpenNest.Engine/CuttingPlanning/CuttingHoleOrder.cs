using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.Geometry;

namespace OpenNest.Engine.CuttingPlanning;

/// <summary>
/// Proposes the ORDER in which a part's remaining holes are cut when the perimeter entry is
/// already chosen: an open path from the tool's arrival through every hole center and ON to
/// the selected perimeter entry — the terminal edge is real rapid travel and is optimized,
/// not scored after the fact. It reuses <see cref="CuttingPartOrder"/>'s bounded nearest-
/// neighbor + 2-opt/Or-opt machinery (no exhaustive permutations) with an optional fixed
/// endpoint, so whole-part routing without an endpoint keeps byte-identical behavior.
/// This is a proposal only: the search still certifies every rapid and emitted lead along
/// it, exactly as it does for part orders.
/// </summary>
internal static class CuttingHoleOrder
{
    /// <summary>
    /// One representative point per hole ordinal of <paramref name="prepared"/>, in its LOCAL
    /// coordinates. The tool arriving inside a cutout from a part nested there says nothing
    /// useful about that cutout's center: it is routed from where the tool is instead, before
    /// a later hop to it has to cross the other parts nested in it.
    /// </summary>
    internal static Vector[] Centers(PreparedContours prepared, Vector localArrival, CancellationToken token)
    {
        var centers = prepared.HoleCenters(token).Select(c => c ?? Vector.Zero).ToArray();
        for (var hole = 0; hole < prepared.PerimeterOrdinal; hole++)
            if (prepared.HoleContains(hole, localArrival))
                centers[hole] = localArrival;
        return centers;
    }

    /// <summary>
    /// Orders <paramref name="holes"/> (stable ordinals, each appearing exactly once in the
    /// result, never the perimeter) to minimize arrival -&gt; holes -&gt; <paramref
    /// name="perimeterEntry"/> distance. <paramref name="centersByOrdinal"/> supplies one
    /// representative point per hole ordinal. Empty holes give an empty order. Without a
    /// perimeter entry the path is open: it ends at whichever hole keeps it shortest.
    /// </summary>
    internal static IReadOnlyList<int> Plan(IReadOnlyList<int> holes,
        IReadOnlyList<Vector> centersByOrdinal, Vector arrival, Vector? perimeterEntry,
        CancellationToken token = default)
    {
        if (holes == null)
            throw new ArgumentException("Hole ordinals are required.", nameof(holes));
        if (centersByOrdinal == null)
            throw new ArgumentException("Hole centers are required.", nameof(centersByOrdinal));
        token.ThrowIfCancellationRequested();
        if (holes.Count == 0)
            return Array.Empty<int>();

        var none = Array.Empty<int>();
        var prerequisites = holes.Select(_ => (IReadOnlyCollection<int>)none).ToList();
        var centers = holes.Select(hole => centersByOrdinal[hole]).ToList();
        var route = CuttingPartOrder.Plan(centers, arrival, prerequisites, token, perimeterEntry);
        return route.Select(index => holes[index]).ToArray();
    }

    /// <summary>
    /// The heat start limit's hole order (docs/cutting-planner.md#heat-start-limit): the rule
    /// <see cref="CuttingHeatOrder"/> applies to parts, applied to the part's holes, with the plain
    /// <paramref name="route"/> as the order it walks. Holes that form a lattice of at least
    /// <see cref="CuttingGridOrder.MinimumParts"/> are cut as strided lines
    /// (<see cref="CuttingGridStride.Pieces"/>), each from its nearer end; others one by one. The
    /// estimate holds this part's holes alone, from when the tool reaches the part. A move whose
    /// straight rapid passes over a hole already cut (its box widened by the largest hole's
    /// half-size, since the tool leaves a hole from its edge, not its center) is a jump: that hole's
    /// arrival is raised. The perimeter's is raised when the rapid onto it from the last hole passes
    /// over one. A limit the estimate never reaches keeps <paramref name="route"/> with no jumps.
    /// </summary>
    internal static (int[] Route, IReadOnlySet<int> Jumps, bool RaisePerimeter) PlanHeat(PreparedContours prepared,
        int[] route, IReadOnlyList<Vector> centersByOrdinal, Vector arrival, Vector perimeterEntry, CuttingHeat heat,
        CancellationToken token)
    {
        var none = (route, (IReadOnlySet<int>)new HashSet<int>(), false);
        if (heat == null || route.Length < 2)
            return none;
        var count = prepared.PerimeterOrdinal;
        var bounds = Enumerable.Range(0, count).Select(prepared.ContourBounds).ToArray();
        var margin = route.Max(hole => System.Math.Max(bounds[hole].Width, bounds[hole].Length)) / 2;
        var items = new CuttingHeatItem[count];
        foreach (var hole in route)
        {
            var box = bounds[hole];
            items[hole] = new(centersByOrdinal[hole], centersByOrdinal[hole],
                new Box(box.X - margin, box.Y - margin, box.Width + 2 * margin, box.Length + 2 * margin),
                prepared.ContourLength(hole), 1);
        }
        int[] order;
        int[] jumps;
        var job = new CuttingHeatJob(arrival, items, null, heat, token);
        var lines = route.Length >= CuttingGridOrder.MinimumParts
            ? CuttingGridOrder.Lines(route.Select(hole => bounds[hole]).ToArray(), arrival, token) : null;
        if (lines != null)
        {
            var stride = CuttingGridStride.Current;
            var pieces = (stride.IsPlain ? lines : CuttingGridStride.Pieces(lines, stride))
                .Select(line => line.Select(index => route[index]).ToArray()).ToArray();
            (order, jumps, _) = CuttingHeatOrder.PlanPieces(pieces, job, !stride.IsPlain);
        }
        else
            (order, jumps, _) = CuttingHeatOrder.Plan(route, job);
        if (ReferenceEquals(order, route) || order.SequenceEqual(route) && jumps.Length == 0)
            return none;
        var last = order[^1];
        var raisePerimeter = order.Any(hole => hole != last
            && CuttingHeatOrder.SegmentHitsBox(items[last].Exit, perimeterEntry, items[hole].Extent));
        return (order, jumps.ToHashSet(), raisePerimeter);
    }
}
