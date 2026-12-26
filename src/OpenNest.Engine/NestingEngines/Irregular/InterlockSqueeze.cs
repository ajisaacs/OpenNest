#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Clipper2Lib;
using OpenNest.Engine.Jobs;
using OpenNest.Geometry;

namespace OpenNest.Engine.NestingEngines.Irregular;

/// <summary>
/// Shortens a sheet of a few parts by searching their rotations as well as their order.
///
/// <see cref="OrderedSqueeze"/> gives each part the rotation that lies lowest, so parts that only
/// interlock standing up, or turned to lie along a neighbor's slanted edge, never do. Here every
/// rotation of every part left is tried on each partial sheet, as near the strip's start as it
/// goes, then lowest. A beam of the partial sheets that end soonest is carried from part to part.
/// Only sheets holding the same parts are compared, so none is dropped for holding a larger part
/// than another.
///
/// Positions are vertices of exact free regions, as in <see cref="FrontierPacker"/>. Work is
/// counted, not timed, and candidates are ranked in a fixed order, so the result is deterministic.
/// </summary>
internal sealed class InterlockSqueeze(
    IReadOnlyList<PartType> types,
    NoFitCache nfps,
    NestPlateStock stock,
    ClampObstacles? clamps,
    WorkCounter counter,
    Func<PartType, IReadOnlyList<Orientation>> orientations)
{
    /// <summary>Most parts a sheet may hold: each adds a level to the beam.</summary>
    internal const int MaxParts = 12;

    /// <summary>Most different part mixes a partial sheet may hold, over all levels.</summary>
    internal const int MaxMixes = 64;

    /// <summary>Partial sheets carried per level, shared evenly by the level's mixes.</summary>
    private const int LevelWidth = 400;

    /// <summary>Most partial sheets carried for one mix.</summary>
    private const int MixWidth = 200;

    /// <summary>Work the search may spend; a level that would start past it ends the search.</summary>
    internal const long MaxWork = 3_000_000;

    /// <summary>Partial sheets whose ends and centers agree this closely count as one.</summary>
    private const double SameSheet = 0.01;

    /// <summary>Positions along the strip closer than this are level.</summary>
    private const double Tie = 1e-4;

    /// <summary>A partial sheet: its parts, how far they reach, their area, and the sum of each
    /// part's area times its center's position along the strip.</summary>
    private sealed record Partial(IReadOnlyList<Placed> Parts, double Reach, double Area,
        double Moment);

    /// <summary>Whether a sheet of these parts is small enough to search.</summary>
    internal static bool Applies(IReadOnlyList<int> demand)
    {
        var parts = demand.Sum();
        if (parts is < 2 or > MaxParts)
            return false;
        long mixes = 1;
        foreach (var count in demand)
            mixes = System.Math.Min(MaxMixes + 1, mixes * (count + 1));
        return mixes <= MaxMixes;
    }

    /// <summary>
    /// The parts of <paramref name="current"/> packed shorter along <paramref name="axis"/>, or
    /// null when the search finds no layout that ends sooner.
    /// </summary>
    public SheetFill? Fill(IReadOnlyList<Placed> current, PackAxis axis, CancellationToken token)
    {
        var demand = new int[types.Count];
        foreach (var part in current)
            demand[part.Orientation.TypeIndex]++;
        if (!Applies(demand) || stock.Outline != null)
            return null;

        var strip = StripRegion.Shorter(stock.WorkArea, axis, current);
        var limit = counter.Value + MaxWork;
        var level = new List<(int[] Left, List<Partial> Sheets)>
        {
            (demand, new List<Partial> { new(Array.Empty<Placed>(), 0, 0, 0) }),
        };
        for (var depth = 0; depth < current.Count; depth++)
        {
            if (level.Count == 0 || counter.Value >= limit)
                return null;
            level = Extend(level, strip, axis, token);
        }
        return level.Count == 0 ? null
            : new SheetFill(stock, level[0].Sheets[0].Parts,
                current.Sum(p => types[p.Orientation.TypeIndex].Area));
    }

    /// <summary>Every partial sheet with one more part on it, the best of each mix kept.</summary>
    private List<(int[] Left, List<Partial> Sheets)> Extend(
        List<(int[] Left, List<Partial> Sheets)> level, Box strip, PackAxis axis, CancellationToken token)
    {
        var next = new List<(int[] Left, List<Partial> Sheets)>();
        foreach (var (left, sheets) in level)
            foreach (var type in types.Where(t => left[t.Index] > 0))
            {
                var after = left.ToArray();
                after[type.Index]--;
                var index = next.FindIndex(m => m.Left.SequenceEqual(after));
                if (index < 0)
                {
                    index = next.Count;
                    next.Add((after, new List<Partial>()));
                }
                next[index].Sheets.AddRange(WithOneMore(sheets, type, strip, axis, token));
            }
        next.RemoveAll(m => m.Sheets.Count == 0);
        var width = System.Math.Min(MixWidth, LevelWidth / System.Math.Max(1, next.Count));
        return next.Select(m => (m.Left, Best(m.Sheets, width))).ToList();
    }

    private IEnumerable<Partial> WithOneMore(List<Partial> sheets, PartType type, Box strip,
        PackAxis axis, CancellationToken token)
    {
        var poses = orientations(type);
        var blockers = sheets[0].Parts.Count + (clamps?.Count ?? 0);
        counter.Add((long)sheets.Count * poses.Count * System.Math.Max(1, blockers));
        // Each partial sheet fills its own slot, so the order never depends on the threads.
        var found = new List<Partial>[sheets.Count];
        Parallel.For(0, sheets.Count, new ParallelOptions { CancellationToken = token }, i =>
            found[i] = poses.Select(o => Spot(o, sheets[i].Parts, strip, axis)).OfType<Placed>()
                .Select(part => Add(sheets[i], part, type.Area, axis)).ToList());
        return found.SelectMany(f => f);
    }

    private static Partial Add(Partial sheet, Placed part, double area, PackAxis axis)
    {
        var (start, end) = axis == PackAxis.X ? (part.Left, part.Right) : (part.Bottom, part.Top);
        return new Partial(sheet.Parts.Append(part).ToArray(),
            sheet.Parts.Count == 0 ? end : System.Math.Max(sheet.Reach, end),
            sheet.Area + area,
            sheet.Moment + area * (start + end) / 2);
    }

    /// <summary>The sheets ending soonest, then lying nearest the start; sheets alike in both
    /// count once.</summary>
    private static List<Partial> Best(List<Partial> sheets, int width) =>
        sheets.OrderBy(s => s.Reach).ThenBy(s => s.Moment)
            .DistinctBy(s => (System.Math.Round(s.Reach / SameSheet),
                System.Math.Round(s.Moment / s.Area / SameSheet)))
            .Take(width).ToList();

    /// <summary>Where the orientation goes nearest the strip's start, then lowest across it; null
    /// when it fits nowhere.</summary>
    private Placed? Spot(Orientation o, IReadOnlyList<Placed> placed, Box strip, PackAxis axis)
    {
        if (!StripRegion.Fits(o, strip))
            return null;
        Placed? best = null;
        foreach (var point in StripRegion.Vertices(o, strip, placed, clamps, nfps))
        {
            var spot = new Placed(o, point.x, point.y);
            if (best == null || Nearer(spot, best, axis))
                best = spot;
        }
        return best;
    }

    private static bool Nearer(Placed spot, Placed best, PackAxis axis)
    {
        var ahead = Along(spot, axis) - Along(best, axis);
        return ahead < -Tie || (ahead <= Tie && Across(spot, axis) < Across(best, axis));
    }

    private static double Along(Placed part, PackAxis axis) => axis == PackAxis.X ? part.X : part.Y;

    private static double Across(Placed part, PackAxis axis) => axis == PackAxis.X ? part.Y : part.X;
}
