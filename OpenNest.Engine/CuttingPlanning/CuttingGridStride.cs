using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenNest.Engine.CuttingPlanning;

/// <summary>
/// A grid's stride: cut every <see cref="Lines"/>th line per pass, and in each line every
/// <see cref="Parts"/>th part, filling the lines and parts skipped on later passes. (1, 1) is the
/// plain serpentine.
/// </summary>
internal readonly record struct GridStride(int Lines, int Parts)
{
    internal bool IsPlain => Lines <= 1 && Parts <= 1;

    public override string ToString() => $"{Lines}x{Parts}";
}

/// <summary>
/// With a heat start limit, a large grid's lines are cut in strided passes so the sheet's heat is
/// spread before any line is cut beside a hot one, and a plate's lattice is cut apart from its
/// other parts. The passes become the plain order the limit walks
/// (<see cref="CuttingHeatOrder.PlanLines"/>, <see cref="CuttingHeatOrder.PlanPieces"/>), which
/// keeps the next pass piece when it starts under the limit, raising the head over parts already
/// cut. Without a limit the serpentine stands. See docs/plate-heat-map.md#grid-strides-and-clusters.
/// </summary>
internal static class CuttingGridStride
{
    /// <summary>
    /// Every third line per pass: on a 0.12 in washer grid it cut the hottest part start by about a
    /// third for about 1% more cut time; every other part as well cooled more but multiplied travel.
    /// </summary>
    internal static readonly GridStride Default = new(3, 1);

    private static readonly System.Threading.AsyncLocal<GridStride?> stride = new();
    private static readonly System.Threading.AsyncLocal<bool?> clusters = new();

    /// <summary>
    /// A stride a measurement harness asks for in place of <see cref="Default"/>, for its own flow
    /// of work only; (1, 1) is the serpentine.
    /// </summary>
    internal static GridStride? Override { get => stride.Value; set => stride.Value = value; }

    /// <summary>The stride a heat-aware grid order cuts with.</summary>
    internal static GridStride Current => Override ?? Default;

    /// <summary>
    /// Whether, with a heat start limit, a plate is split into its lattice (the parts of its most
    /// common size, when they form a grid) and the rest, cut as single parts, in one heat walk
    /// (<see cref="CuttingHeatOrder.PlanPieces"/>). On unless a measurement harness turns it off
    /// for its own flow of work.
    /// </summary>
    internal static bool Clusters => ClustersOverride ?? true;

    /// <summary>Set by a measurement harness to compare with the clusters on or off.</summary>
    internal static bool? ClustersOverride { get => clusters.Value; set => clusters.Value = value; }

    /// <summary>
    /// The serpentine's <paramref name="lines"/> (neighbors on the plate next to each other in the
    /// list) cut as passes: for each part residue in turn, the lines of each line phase, every
    /// <see cref="GridStride.Lines"/>th line, passes alternating direction, each pass starting
    /// with the phase whose first line lies farthest from the last line cut. A piece is one line's
    /// parts of one residue, in the line's order.
    /// </summary>
    internal static int[][] Pieces(int[][] lines, GridStride stride)
    {
        var lineStride = System.Math.Clamp(stride.Lines, 1, System.Math.Max(1, lines.Length));
        var partStride = System.Math.Max(1, stride.Parts);
        var pieces = new List<int[]>();
        var last = -1;
        var ascending = true;
        for (var residue = 0; residue < partStride; residue++)
        {
            var phases = Enumerable.Range(0, lineStride).ToList();
            while (phases.Count != 0)
            {
                var phase = phases.OrderByDescending(p => last < 0 ? -p : System.Math.Abs(First(p) - last)).First();
                phases.Remove(phase);
                var passLines = Enumerable.Range(0, lines.Length).Where(line => line % lineStride == phase);
                foreach (var line in ascending ? passLines : passLines.Reverse())
                {
                    var parts = lines[line].Where((_, index) => index % partStride == residue).ToArray();
                    if (parts.Length == 0)
                        continue;
                    pieces.Add(parts);
                    last = line;
                }
                ascending = !ascending;

                int First(int p)
                {
                    var members = Enumerable.Range(0, lines.Length).Where(line => line % lineStride == p);
                    return ascending ? members.First() : members.Last();
                }
            }
        }
        return pieces.ToArray();
    }
}
