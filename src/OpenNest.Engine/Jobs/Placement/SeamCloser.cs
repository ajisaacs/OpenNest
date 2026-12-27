using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Geometry;

namespace OpenNest.Engine.Jobs.Placement;

/// <summary>
/// Makes the sides of neighboring parts coincide on a sheet without part spacing. Fills and
/// packers place to a tolerance or a coordinate grid, so parts meant to touch can stand a hair
/// apart or overlap by as much. Each part is set against its neighbor to the left, then the one
/// below. The moves add up along a row, so the caller must check the result.
/// </summary>
internal static class SeamCloser
{
    /// <summary>The widest gap or overlap between two sides that is rounding, not layout: a little
    /// more than the 6e-4 Irregular can leave between parts meant to touch (each footprint's margin
    /// rounded outward, up to 2.5e-4, and up to 1e-4 for the position).</summary>
    private const double Rounding = 7e-4;

    /// <summary>A part's extent along the axis it moves on and across it.</summary>
    private readonly record struct Span(double Low, double High, double Near, double Far)
    {
        public bool Faces(Span other) =>
            System.Math.Min(Far, other.Far) - System.Math.Max(Near, other.Near) > Rounding;

        public bool Interlocks(Span other) =>
            Faces(other)
            && System.Math.Min(High, other.High) - System.Math.Max(Low, other.Low) > Rounding;
    }

    /// <summary>
    /// How far each of <paramref name="boxes"/> moves to close its seams with the others, with
    /// <paramref name="occupants"/>, which stay, and with the work area's left and bottom edges.
    /// Parts whose boxes overlap are interlocked and move together; those interlocked with an
    /// occupant stay.
    /// </summary>
    public static IReadOnlyList<Vector> Moves(IReadOnlyList<Box> boxes,
        IReadOnlyList<Box> occupants, Box work)
    {
        var x = Moves(boxes.Select(AlongX).ToArray(), occupants.Select(AlongX).ToArray(),
            work.Left);
        var moved = boxes.Select((box, i) => box.Translate(x[i], 0));
        var y = Moves(moved.Select(AlongY).ToArray(), occupants.Select(AlongY).ToArray(),
            work.Bottom);
        return x.Zip(y, (dx, dy) => new Vector(dx, dy)).ToArray();
    }

    private static Span AlongX(Box box) => new(box.Left, box.Right, box.Bottom, box.Top);

    private static Span AlongY(Box box) => new(box.Bottom, box.Top, box.Left, box.Right);

    /// <summary>The moves along one axis, lowest group first so that each follows the parts it
    /// touches.</summary>
    private static double[] Moves(Span[] spans, Span[] occupants, double edge)
    {
        var moves = new double[spans.Length];
        var settled = occupants.Select(span => (Before: span, End: span.High)).ToList();
        foreach (var group in InterlockedGroups(spans).OrderBy(g => g.Min(i => spans[i].Low)))
        {
            var isHeld = group.Any(i => occupants.Any(spans[i].Interlocks));
            var move = isHeld ? 0 : Move(group.Select(i => spans[i]), settled, edge);
            foreach (var i in group)
            {
                moves[i] = move;
                settled.Add((spans[i], spans[i].High + move));
            }
        }
        return moves;
    }

    /// <summary>The move that sets a group against the farthest of the sides it touches; none
    /// when it touches nothing.</summary>
    private static double Move(IEnumerable<Span> group, List<(Span Before, double End)> settled,
        double edge)
    {
        var moves = new List<double>();
        foreach (var span in group)
        {
            if (System.Math.Abs(span.Low - edge) <= Rounding)
                moves.Add(edge - span.Low);
            moves.AddRange(settled
                .Where(other => System.Math.Abs(span.Low - other.Before.High) <= Rounding
                    && span.Faces(other.Before))
                .Select(other => other.End - span.Low));
        }
        return moves.DefaultIfEmpty(0).Max();
    }

    private static List<List<int>> InterlockedGroups(Span[] spans)
    {
        var groups = new List<List<int>>();
        var left = Enumerable.Range(0, spans.Length).ToList();
        while (left.Count > 0)
        {
            var group = new List<int> { left[0] };
            left.RemoveAt(0);
            for (var next = 0; next < group.Count; next++)
            {
                var member = spans[group[next]];
                group.AddRange(left.Where(i => spans[i].Interlocks(member)));
                left.RemoveAll(i => spans[i].Interlocks(member));
            }
            groups.Add(group);
        }
        return groups;
    }
}
