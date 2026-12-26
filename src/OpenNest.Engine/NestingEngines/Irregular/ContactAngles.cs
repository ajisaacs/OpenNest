#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Engine.NestingEngines.Irregular;

/// <summary>
/// Rotations at which a part lies edge to edge with a neighbor standing at a quarter turn. An even
/// step of angles misses them: a slanted side matched a degree off leaves a wedge along its length.
/// </summary>
internal static class ContactAngles
{
    /// <summary>Longest hull edges taken per part, edges square to each other counted once.</summary>
    private const int EdgesPerPart = 2;

    /// <summary>Most rotations returned.</summary>
    internal const int MaxAngles = 24;

    /// <summary>Rotations closer than this, in radians, count as one.</summary>
    private const double SameAngle = 0.002;

    private const double QuarterTurn = System.Math.PI / 2;

    public static bool IsQuarterTurn(double angle) => Apart(angle, 0, QuarterTurn) < SameAngle;

    /// <summary>Rotations of <paramref name="type"/> beside the quarter turns, in the neighbors'
    /// order.</summary>
    public static IReadOnlyList<double> For(PartType type, IEnumerable<PartType> neighbors)
    {
        var angles = new List<double>();
        var own = LongestEdges(type);
        foreach (var edge in neighbors.SelectMany(LongestEdges))
            foreach (var mine in own)
                for (var turn = 0; turn < 4; turn++)
                {
                    var angle = Normalize(edge - mine + turn * QuarterTurn);
                    if (IsQuarterTurn(angle)
                        || angles.Any(a => Apart(a, angle, 4 * QuarterTurn) < SameAngle))
                        continue;
                    angles.Add(angle);
                    if (angles.Count == MaxAngles)
                        return angles;
                }
        return angles;
    }

    /// <summary>Directions of the longest hull edges at rotation zero, longest first.</summary>
    private static IReadOnlyList<double> LongestEdges(PartType type)
    {
        if (type.Perimeter == null)
            return Array.Empty<double>();
        var hull = ConvexHull.Compute(type.Perimeter.ToPolygonWithTolerance(0.01).Vertices).Vertices;
        var edges = hull.Select((from, i) => (From: from, To: hull[(i + 1) % hull.Count]))
            .Select(e => (Length: e.From.DistanceTo(e.To),
                Angle: PortableMath.Atan2(e.To.Y - e.From.Y, e.To.X - e.From.X)))
            .Where(e => e.Length > Tolerance.Epsilon)
            .OrderByDescending(e => e.Length);
        var longest = new List<double>();
        foreach (var (_, angle) in edges)
        {
            if (longest.All(a => Apart(a, angle, QuarterTurn) >= SameAngle))
                longest.Add(angle);
            if (longest.Count == EdgesPerPart)
                break;
        }
        return longest;
    }

    private static double Normalize(double angle)
    {
        var turn = angle % (4 * QuarterTurn);
        return turn < 0 ? turn + 4 * QuarterTurn : turn;
    }

    /// <summary>How far two angles are apart, turns of <paramref name="period"/> aside.</summary>
    private static double Apart(double a, double b, double period) =>
        System.Math.Abs(System.Math.IEEERemainder(a - b, period));
}
