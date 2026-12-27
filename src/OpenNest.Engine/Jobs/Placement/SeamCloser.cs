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
    /// occupant stay. The parts from index <paramref name="loose"/> on, packed with a margin
    /// inside their boxes, always move on their own: the margin takes up what they move by.
    /// </summary>
    public static IReadOnlyList<Vector> Moves(IReadOnlyList<Box> boxes,
        IReadOnlyList<Box> occupants, Box work, int loose = int.MaxValue)
    {
        var x = Moves(boxes.Select(AlongX).ToArray(), occupants.Select(AlongX).ToArray(),
            work.Left, loose);
        var moved = boxes.Select((box, i) => box.Translate(x[i], 0));
        var y = Moves(moved.Select(AlongY).ToArray(), occupants.Select(AlongY).ToArray(),
            work.Bottom, loose);
        return x.Zip(y, (dx, dy) => new Vector(dx, dy)).ToArray();
    }

    private static Span AlongX(Box box) => new(box.Left, box.Right, box.Bottom, box.Top);

    private static Span AlongY(Box box) => new(box.Bottom, box.Top, box.Left, box.Right);

    /// <summary>The moves along one axis, lowest group first so that each follows the parts it
    /// touches.</summary>
    private static double[] Moves(Span[] spans, Span[] occupants, double edge, int loose)
    {
        var moves = new double[spans.Length];
        var settled = new HighSides();
        foreach (var span in occupants)
            settled.Add(span, span.High);
        foreach (var group in InterlockedGroups(spans, loose).OrderBy(g => g.Min(i => spans[i].Low))
            .ThenBy(g => g.Min()))
        {
            var isHeld = group.Any(i => i < loose && occupants.Any(spans[i].Interlocks));
            var move = isHeld ? 0 : Move(group.Select(i => spans[i]), settled, edge);
            foreach (var i in group)
            {
                moves[i] = move;
                settled.Add(spans[i], spans[i].High + move);
            }
        }
        return moves;
    }

    /// <summary>The move that sets a group against the farthest of the sides it touches; none
    /// when it touches nothing.</summary>
    private static double Move(IEnumerable<Span> group, HighSides settled, double edge)
    {
        var moves = new List<double>();
        foreach (var span in group)
        {
            if (System.Math.Abs(span.Low - edge) <= Rounding)
                moves.Add(edge - span.Low);
            moves.AddRange(settled.TouchedBy(span).Select(end => end - span.Low));
        }
        return moves.DefaultIfEmpty(0).Max();
    }

    /// <summary>The high sides of the parts settled so far, found by where they were before
    /// moving. A sheet can hold thousands of parts, so they are kept in cells.</summary>
    private sealed class HighSides
    {
        private const double CellSize = 0.01;

        private readonly Dictionary<long, List<(Span Before, double End)>> cells = new();

        public void Add(Span before, double end)
        {
            var cell = CellOf(before.High);
            if (!cells.TryGetValue(cell, out var sides))
                cells[cell] = sides = new();
            sides.Add((before, end));
        }

        /// <summary>Where the sides the span touches are now.</summary>
        public IEnumerable<double> TouchedBy(Span span)
        {
            var last = CellOf(span.Low + Rounding);
            for (var cell = CellOf(span.Low - Rounding); cell <= last; cell++)
                foreach (var (before, end) in cells.GetValueOrDefault(cell) ?? new())
                    if (System.Math.Abs(span.Low - before.High) <= Rounding && span.Faces(before))
                        yield return end;
        }

        private static long CellOf(double position) => (long)System.Math.Floor(position / CellSize);
    }

    /// <summary>The parts joined by interlocking, directly or through others. Taken from low to
    /// high, a part can only interlock with those that reach past its low side. A loose part is
    /// a group of its own.</summary>
    private static IEnumerable<List<int>> InterlockedGroups(Span[] spans, int loose)
    {
        var groupOf = new List<int>[spans.Length];
        var reaching = new List<int>();
        foreach (var i in Enumerable.Range(0, spans.Length).OrderBy(i => spans[i].Low))
        {
            groupOf[i] = new() { i };
            if (i >= loose)
                continue;
            reaching.RemoveAll(other => spans[other].High - spans[i].Low <= Rounding);
            foreach (var other in reaching.Where(other => spans[i].Interlocks(spans[other])))
                Join(groupOf, i, other);
            reaching.Add(i);
        }
        return groupOf.Distinct();
    }

    private static void Join(List<int>[] groupOf, int first, int second)
    {
        var kept = groupOf[first];
        var joined = groupOf[second];
        if (ReferenceEquals(kept, joined))
            return;
        kept.AddRange(joined);
        foreach (var member in joined)
            groupOf[member] = kept;
    }
}
