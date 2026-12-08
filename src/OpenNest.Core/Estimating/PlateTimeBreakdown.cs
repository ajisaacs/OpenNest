using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.CNC;
using OpenNest.CommonLines;
using OpenNest.Geometry;

namespace OpenNest.Estimating;

/// <summary>
/// One part's share of a sheet's machine time, for one copy of the plate. <see cref="Cut"/>,
/// <see cref="Pierce"/>, <see cref="Etch"/> and <see cref="Travel"/> come from the part's own
/// simulation steps (travel into the part is charged to it), with common-line time split with the
/// partner; <see cref="CutOffShare"/> and <see cref="ClampShare"/> are its area-weighted shares of
/// the sheet's cut-offs and clamp removal. See docs/nest-estimates.md.
/// </summary>
public sealed record PartTime(
    int PartIndex,
    Part Part,
    TimeSpan Cut,
    TimeSpan Pierce,
    int PierceCount,
    TimeSpan Etch,
    TimeSpan Travel,
    TimeSpan CutOffShare,
    TimeSpan ClampShare)
{
    /// <summary>Everything charged to the part on one copy of the plate.</summary>
    public TimeSpan Total => Cut + Pierce + Etch + Travel + CutOffShare + ClampShare;
}

/// <summary>
/// A plate's machine time split over its parts, built from a finished <see cref="CutSimulation"/>.
/// Times are per copy of the plate; multiply by <see cref="Quantity"/> (or use
/// <see cref="TotalForQuantity"/> and <see cref="PartTotalForQuantity"/>) for every copy.
/// The parts' totals sum exactly to <see cref="Total"/> whenever the plate has a real
/// (non-cut-off) part; with none, <see cref="Parts"/> is empty and the cut-off and clamp time stay
/// unspread. See docs/nest-estimates.md.
/// </summary>
public sealed class PlateTimeBreakdown
{
    private PlateTimeBreakdown(IReadOnlyList<PartTime> parts, TimeSpan cutOffs, TimeSpan clamps, TimeSpan total,
        int quantity)
    {
        Parts = parts;
        CutOffs = cutOffs;
        Clamps = clamps;
        Total = total;
        Quantity = quantity;
    }

    /// <summary>The plate's non-cut-off parts in plate order, one line each.</summary>
    public IReadOnlyList<PartTime> Parts { get; }

    /// <summary>Time the cut-off parts take on one copy (travel and pierces included), before spreading.</summary>
    public TimeSpan CutOffs { get; }

    /// <summary>Clamp-removal time on one copy (<see cref="Plate.ClampRemovalMinutes"/>), before spreading.</summary>
    public TimeSpan Clamps { get; }

    /// <summary>One copy's time: the simulation's total plus <see cref="Clamps"/>.</summary>
    public TimeSpan Total { get; }

    /// <summary>The plate's <see cref="Plate.Quantity"/>: how many identical sheets are cut.</summary>
    public int Quantity { get; }

    /// <summary>
    /// Every copy's time: equals <see cref="Timing.CalculateTime(Plate, CutParameters)"/> for the
    /// parameters the simulation was built with.
    /// </summary>
    public TimeSpan TotalForQuantity => Total * Quantity;

    /// <summary>A part's time over every copy of the plate.</summary>
    public TimeSpan PartTotalForQuantity(PartTime part)
    {
        ArgumentNullException.ThrowIfNull(part);
        return part.Total * Quantity;
    }

    /// <summary>
    /// Splits <paramref name="simulation"/>, built from <paramref name="plate"/>, over the plate's
    /// parts.
    /// </summary>
    /// <exception cref="ArgumentException">The simulation was built from a plate with a different part count.</exception>
    public static PlateTimeBreakdown From(CutSimulation simulation, Plate plate)
    {
        ArgumentNullException.ThrowIfNull(simulation);
        ArgumentNullException.ThrowIfNull(plate);
        var parts = plate.Parts;
        if (simulation.PartCount != parts.Count)
            throw new ArgumentException("The simulation was not built from this plate.", nameof(simulation));

        var count = parts.Count;
        var cut = new long[count];
        var pierce = new long[count];
        var pierces = new int[count];
        var etch = new long[count];
        var travel = new long[count];
        foreach (var step in simulation.Steps)
        {
            var i = step.PartIndex;
            switch (step.Kind)
            {
                case CutSimulationStepKind.Rapid:
                    travel[i] += step.Duration.Ticks;
                    break;
                case CutSimulationStepKind.Pierce:
                    pierce[i] += step.Duration.Ticks;
                    pierces[i]++;
                    break;
                case CutSimulationStepKind.Cut:
                    cut[i] += step.Duration.Ticks;
                    break;
                case CutSimulationStepKind.Scribe:
                    etch[i] += step.Duration.Ticks;
                    break;
            }
        }

        SplitCommonLines(simulation, plate, cut);

        var isCutOff = parts.Select(part => part.BaseDrawing?.IsCutOff == true).ToArray();
        var cutOffTicks = 0L;
        for (var i = 0; i < count; i++)
        {
            if (isCutOff[i])
                cutOffTicks += cut[i] + pierce[i] + etch[i] + travel[i];
        }

        var clamps = TimeSpan.FromMinutes(plate.ClampRemovalMinutes);
        var real = Enumerable.Range(0, count).Where(i => !isCutOff[i]).ToArray();
        var areas = real.Select(i => UsableArea(parts[i].BaseDrawing)).ToArray();
        var cutOffShares = Spread(cutOffTicks, areas);
        var clampShares = Spread(clamps.Ticks, areas);

        var lines = new List<PartTime>(real.Length);
        for (var k = 0; k < real.Length; k++)
        {
            var i = real[k];
            lines.Add(new PartTime(i, parts[i], TimeSpan.FromTicks(cut[i]), TimeSpan.FromTicks(pierce[i]), pierces[i],
                TimeSpan.FromTicks(etch[i]), TimeSpan.FromTicks(travel[i]), TimeSpan.FromTicks(cutOffShares[k]),
                TimeSpan.FromTicks(clampShares[k])));
        }

        return new PlateTimeBreakdown(lines, TimeSpan.FromTicks(cutOffTicks), clamps, simulation.TotalTime + clamps,
            plate.Quantity);
    }

    // A drawing's material area for weighting; an unreadable area weighs nothing.
    internal static double UsableArea(Drawing drawing)
    {
        var area = drawing?.Area ?? 0;
        return double.IsFinite(area) && area > 0 ? area : 0;
    }

    /// <summary>
    /// Splits <paramref name="pool"/> ticks in proportion to <paramref name="weights"/> (equally when
    /// they sum to zero). Each share is rounded down and the remainder goes to the heaviest entry
    /// (the first of equals), so the shares sum to the pool exactly.
    /// </summary>
    internal static long[] Spread(long pool, IReadOnlyList<double> weights)
    {
        var shares = new long[weights.Count];
        if (weights.Count == 0 || pool == 0)
            return shares;

        var total = weights.Sum();
        var equal = !(total > 0) || !double.IsFinite(total);
        var heaviest = 0;
        var assigned = 0L;
        for (var i = 0; i < weights.Count; i++)
        {
            var fraction = equal ? 1.0 / weights.Count : weights[i] / total;
            shares[i] = (long)System.Math.Floor(pool * fraction);
            assigned += shares[i];
            if (weights[i] > weights[heaviest])
                heaviest = i;
        }
        shares[heaviest] += pool - assigned;
        return shares;
    }

    /// <summary>
    /// Moves half of each shared common-line span's cutting time from the part whose program cuts
    /// it to its partner. A straight cut counts toward a span where it lies along it: half a kerf off
    /// the span's centerline for a compensated edge (the member's own perimeter), on the centerline
    /// for an older program's <see cref="LayerType.CommonLine"/> cut, both within
    /// <see cref="CommonLineGeometry.GapTolerance"/>. Only the overlapping fraction of the cut moves;
    /// leads and pierces stay with the part that makes them.
    /// </summary>
    private static void SplitCommonLines(CutSimulation simulation, Plate plate, long[] cut)
    {
        if (plate.CommonLines is not { Count: > 0 } groups)
            return;

        var parts = plate.Parts;
        var spans = new List<(CommonLineSpan Span, int First, int Second, double Kerf)>();
        foreach (var group in groups)
        {
            foreach (var span in CommonLineGeometry.Check(group).Spans)
            {
                var first = IndexOf(parts, span.First);
                var second = IndexOf(parts, span.Second);
                if (first >= 0 && second >= 0 && first != second && span.Length > 0)
                    spans.Add((span, first, second, group.Kerf));
            }
        }
        if (spans.Count == 0)
            return;

        foreach (var step in simulation.Steps)
        {
            if (step.Kind != CutSimulationStepKind.Cut || step.IsArc || step.Length <= 0
                || step.Duration <= TimeSpan.Zero
                || step.Layer is not (LayerType.Cut or LayerType.Display or LayerType.CommonLine))
                continue;

            var covered = 0.0;
            foreach (var (span, first, second, kerf) in spans)
            {
                if (step.PartIndex != first && step.PartIndex != second)
                    continue;
                var fraction = Overlap(step, span, step.Layer == LayerType.CommonLine ? 0 : kerf / 2);
                if (fraction <= 0)
                    continue;
                // Spans of one edge never overlap; the cap only guards rounding at their ends.
                fraction = System.Math.Min(fraction, 1 - covered);
                if (fraction <= 0)
                    continue;
                covered += fraction;
                var shared = (long)System.Math.Round(step.Duration.Ticks * fraction);
                var half = shared / 2;
                var partner = step.PartIndex == first ? second : first;
                cut[step.PartIndex] -= half;
                cut[partner] += half;
            }
        }
    }

    // The fraction of a straight step lying along a span, offset from its centerline by the expected amount.
    private static double Overlap(CutSimulationStep step, CommonLineSpan span, double expectedOffset)
    {
        var length = span.Length;
        var along = new Vector((span.End.X - span.Start.X) / length, (span.End.Y - span.Start.Y) / length);
        double Offset(Vector point) => (point.X - span.Start.X) * along.Y - (point.Y - span.Start.Y) * along.X;
        double At(Vector point) => (point.X - span.Start.X) * along.X + (point.Y - span.Start.Y) * along.Y;
        var tolerance = CommonLineGeometry.GapTolerance;
        var offset = Offset(step.Start);
        if (System.Math.Abs(Offset(step.End) - offset) > tolerance
            || System.Math.Abs(System.Math.Abs(offset) - expectedOffset) > tolerance)
            return 0;
        var from = System.Math.Max(0, System.Math.Min(At(step.Start), At(step.End)));
        var to = System.Math.Min(length, System.Math.Max(At(step.Start), At(step.End)));
        return to > from ? System.Math.Min(1, (to - from) / step.Length) : 0;
    }

    private static int IndexOf(IList<Part> parts, Part part)
    {
        for (var i = 0; i < parts.Count; i++)
        {
            if (ReferenceEquals(parts[i], part))
                return i;
        }
        return -1;
    }
}
