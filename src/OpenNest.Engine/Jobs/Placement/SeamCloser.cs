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
    /// With <paramref name="shiftFree"/>, a group that touches nothing on its low side also
    /// shifts by a hair where that leaves fewer seams open.
    /// </summary>
    public static IReadOnlyList<Vector> Moves(IReadOnlyList<Box> boxes,
        IReadOnlyList<Box> occupants, Box work, int loose = int.MaxValue,
        bool shiftFree = false)
    {
        var x = Moves(boxes.Select(AlongX).ToArray(), occupants.Select(AlongX).ToArray(),
            work.Left, loose, shiftFree);
        var moved = boxes.Select((box, i) => box.Translate(x[i], 0));
        var y = Moves(moved.Select(AlongY).ToArray(), occupants.Select(AlongY).ToArray(),
            work.Bottom, loose, shiftFree);
        return x.Zip(y, (dx, dy) => new Vector(dx, dy)).ToArray();
    }

    private static Span AlongX(Box box) => new(box.Left, box.Right, box.Bottom, box.Top);

    private static Span AlongY(Box box) => new(box.Bottom, box.Top, box.Left, box.Right);

    private static double[] Moves(Span[] spans, Span[] occupants, double edge, int loose,
        bool shiftFree)
    {
        var row = new Row(spans, occupants, edge, loose);
        return (shiftFree ? row.SettleShifted() : row.Settle(row.NoShifts)).Moves;
    }

    /// <summary>A side a group touches: the move that meets it, and the free group that side
    /// moves with, or <see cref="Fixed"/>.</summary>
    private readonly record struct Contact(double Move, int Root);

    /// <summary>A seam left open because its group meets a higher side: how wide it is and the
    /// free groups the two sides move with.</summary>
    private readonly record struct OpenSeam(double Gap, int LowRoot, int HighRoot);

    private sealed record Settled(double[] Moves, List<OpenSeam> Open);

    /// <summary>The root of a side that moves with no free group: it goes back to the sheet's edge
    /// or an occupant.</summary>
    private const int Fixed = -1;

    /// <summary>The parts along one axis, in the groups that move together.</summary>
    private sealed class Row
    {
        /// <summary>Sides closer than this coincide.</summary>
        private const double Coincident = 1e-9;

        /// <summary>The most shifts tried on one axis. Few seams stay open between tags, but odd
        /// shapes can leave many that no shift closes.</summary>
        private const int MaxTries = 50;

        private readonly Span[] spans;
        private readonly Span[] occupants;
        private readonly double edge;
        private readonly List<List<int>> groups;
        private readonly bool[] isHeld;

        public Row(Span[] spans, Span[] occupants, double edge, int loose)
        {
            this.spans = spans;
            this.occupants = occupants;
            this.edge = edge;
            groups = InterlockedGroups(spans, loose).OrderBy(g => g.Min(i => spans[i].Low))
                .ThenBy(g => g.Min()).ToList();
            isHeld = groups.Select(group =>
                group.Any(i => i < loose && occupants.Any(spans[i].Interlocks))).ToArray();
        }

        public double[] NoShifts => new double[groups.Count];

        /// <summary>Settles the groups, then shifts free ones while that leaves fewer seams
        /// open.</summary>
        public Settled SettleShifted()
        {
            var shifts = NoShifts;
            var best = Settle(shifts);
            var tries = 0;
            while (tries < MaxTries && Improved(ref shifts, best, ref tries) is { } better)
                best = better;
            return best;
        }

        private Settled Improved(ref double[] shifts, Settled best, ref int tries)
        {
            foreach (var (root, shift) in best.Open.SelectMany(ClosingShifts))
            {
                if (tries++ >= MaxTries)
                    return null;
                var shifted = (double[])shifts.Clone();
                shifted[root] += shift;
                var settled = Settle(shifted);
                if (settled.Open.Count >= best.Open.Count)
                    continue;
                shifts = shifted;
                return settled;
            }
            return null;
        }

        /// <summary>The shifts of a free group that would close the seam: the higher side down, or
        /// the lower one up.</summary>
        private static IEnumerable<(int Root, double Shift)> ClosingShifts(OpenSeam seam)
        {
            if (seam.LowRoot == seam.HighRoot)
                yield break;
            if (seam.HighRoot != Fixed)
                yield return (seam.HighRoot, -seam.Gap);
            if (seam.LowRoot != Fixed)
                yield return (seam.LowRoot, seam.Gap);
        }

        /// <summary>The moves, lowest group first so that each follows the parts it touches. A
        /// group sits against the farthest of the sides it touches; one that touches nothing is
        /// free and moves by its shift.</summary>
        public Settled Settle(double[] shifts)
        {
            var moves = new double[spans.Length];
            var open = new List<OpenSeam>();
            var sides = new HighSides();
            foreach (var span in occupants)
                sides.Add(span, span.High, Fixed);
            for (var g = 0; g < groups.Count; g++)
            {
                var contacts = isHeld[g] ? new() : Contacts(groups[g], sides);
                var met = contacts.Count > 0 ? contacts.MaxBy(contact => contact.Move)
                    : isHeld[g] ? new Contact(0, Fixed) : new Contact(shifts[g], g);
                open.AddRange(contacts.Where(contact => met.Move - contact.Move > Coincident)
                    .Select(contact =>
                        new OpenSeam(met.Move - contact.Move, contact.Root, met.Root)));
                foreach (var i in groups[g])
                {
                    moves[i] = met.Move;
                    sides.Add(spans[i], spans[i].High + met.Move, met.Root);
                }
            }
            return new Settled(moves, open);
        }

        private List<Contact> Contacts(List<int> group, HighSides sides)
        {
            var contacts = new List<Contact>();
            foreach (var span in group.Select(i => spans[i]))
            {
                if (System.Math.Abs(span.Low - edge) <= Rounding)
                    contacts.Add(new Contact(edge - span.Low, Fixed));
                contacts.AddRange(sides.TouchedBy(span)
                    .Select(side => new Contact(side.End - span.Low, side.Root)));
            }
            return contacts;
        }
    }

    /// <summary>The high sides of the parts settled so far, found by where they were before
    /// moving. A sheet can hold thousands of parts, so they are kept in cells.</summary>
    private sealed class HighSides
    {
        private const double CellSize = 0.01;

        private readonly Dictionary<long, List<(Span Before, double End, int Root)>> cells = new();

        public void Add(Span before, double end, int root)
        {
            var cell = CellOf(before.High);
            if (!cells.TryGetValue(cell, out var sides))
                cells[cell] = sides = new();
            sides.Add((before, end, root));
        }

        /// <summary>Where the sides the span touches are now, and what they move with.</summary>
        public IEnumerable<(double End, int Root)> TouchedBy(Span span)
        {
            var last = CellOf(span.Low + Rounding);
            for (var cell = CellOf(span.Low - Rounding); cell <= last; cell++)
                foreach (var (before, end, root) in cells.GetValueOrDefault(cell) ?? new())
                    if (System.Math.Abs(span.Low - before.High) <= Rounding && span.Faces(before))
                        yield return (end, root);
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
