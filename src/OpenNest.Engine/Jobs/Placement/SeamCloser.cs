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

    /// <summary>Sides closer than this coincide.</summary>
    private const double Coincident = 1e-9;

    /// <summary>The ways to close a sheet's seams, for a caller that keeps the first its check
    /// passes: those that close the most first.</summary>
    public static readonly IReadOnlyList<(bool ShiftFree, bool Careful)> Ways =
        new[] { (true, false), (false, false), (true, true), (false, true) };

    /// <summary>A part's extent along the axis it moves on and across it.</summary>
    private readonly record struct Span(double Low, double High, double Near, double Far)
    {
        public bool Faces(Span other, double least = Rounding) =>
            System.Math.Min(Far, other.Far) - System.Math.Max(Near, other.Near) > least;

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
    /// shifts by a hair where that leaves fewer seams open. With <paramref name="careful"/>, no
    /// group is moved past a part it faces: a part high up in a group can lie above parts the group
    /// would otherwise not wait for, and a part a little too far off to touch can still be in the
    /// way. That can leave more seams open, so it is for a layout the caller's check refused.
    /// Groups that lie below each other in a ring are settled in rounds, or moved as one where that
    /// leaves fewer seams open.
    /// </summary>
    public static IReadOnlyList<Vector> Moves(IReadOnlyList<Box> boxes,
        IReadOnlyList<Box> occupants, Box work, int loose = int.MaxValue,
        bool shiftFree = false, bool careful = false)
    {
        var x = Moves(boxes.Select(AlongX).ToArray(), occupants.Select(AlongX).ToArray(),
            work.Left, loose, shiftFree, careful);
        var moved = boxes.Select((box, i) => box.Translate(x[i], 0));
        var y = Moves(moved.Select(AlongY).ToArray(), occupants.Select(AlongY).ToArray(),
            work.Bottom, loose, shiftFree, careful);
        return x.Zip(y, (dx, dy) => new Vector(dx, dy)).ToArray();
    }

    private static Span AlongX(Box box) => new(box.Left, box.Right, box.Bottom, box.Top);

    private static Span AlongY(Box box) => new(box.Bottom, box.Top, box.Left, box.Right);

    private static double[] Moves(Span[] spans, Span[] occupants, double edge, int loose,
        bool shiftFree, bool careful)
    {
        var row = new Row(spans, occupants, edge, loose, careful);
        var apart = row.Settled(shiftFree);
        if (!careful)
            return apart!.Moves;
        var joined = row.WithRingsJoined().Settled(shiftFree)!.Moves;
        return apart == null || row.OpenSeams(joined) < apart.Open.Count ? joined : apart.Moves;
    }

    /// <summary>A high side below a part's low side, before anything moves. Its part is
    /// <see cref="Fixed"/> for the sheet's edge and for an occupant. When the two sides were not
    /// meant to meet, too far apart or only corner to corner, it is a stop: the part must not be
    /// moved past it.</summary>
    private readonly record struct Below(double High, int Part, double Low, bool Touches);

    /// <summary>The move that sets a group against a side, and the free group that side moves
    /// with, or <see cref="Fixed"/>.</summary>
    private readonly record struct Contact(double Move, int Root, bool Touches);

    /// <summary>A seam left open because its group meets a higher side: how wide it is and the
    /// free groups the two sides move with.</summary>
    private readonly record struct OpenSeam(double Gap, int LowRoot, int HighRoot);

    private sealed record Settling(double[] Moves, List<OpenSeam> Open);

    /// <summary>The root of a side that moves with no free group: it goes back to the sheet's edge
    /// or an occupant.</summary>
    private const int Fixed = -1;

    /// <summary>The root of a part that waits for those below it to settle.</summary>
    private const int Unsettled = -2;

    /// <summary>Parts that move together, and the sides below them.</summary>
    private sealed record Group(List<int> Parts, List<Below> Below, bool IsHeld);

    /// <summary>The parts along one axis, in the groups that move together.</summary>
    private sealed class Row
    {
        /// <summary>The most shifts tried on one axis. Few seams stay open between tags, but odd
        /// shapes can leave many that no shift closes.</summary>
        private const int MaxTries = 50;

        /// <summary>As <see cref="MaxTries"/>, on a sheet closed with care: that leaves more seams
        /// open, so more shifts are worth a try.</summary>
        private const int MaxCarefulTries = 200;

        /// <summary>The most rounds the groups are settled in. Those of a ring whose parts overlap
        /// all the way around would push each other up without end.</summary>
        private const int MaxRounds = 50;

        private readonly Span[] spans;
        private readonly List<Group> groups;
        private readonly bool inRounds;
        private readonly int maxTries;

        public Row(Span[] spans, Span[] occupants, double edge, int loose, bool careful)
        {
            this.spans = spans;
            var lowestFirst = InterlockedGroups(spans, loose)
                .OrderBy(parts => parts.Min(i => spans[i].Low)).ThenBy(parts => parts.Min())
                .Select(parts => new Group(parts, new(),
                    parts.Any(i => i < loose && occupants.Any(spans[i].Interlocks)))).ToList();
            var sides = new HighSides(occupants, edge, careful);
            if (careful)
                foreach (var group in lowestFirst)
                    AddTo(sides, group);
            foreach (var group in lowestFirst)
            {
                FindBelow(group, sides);
                if (!careful)
                    AddTo(sides, group);
            }
            groups = lowestFirst;
            inRounds = careful;
            maxTries = careful ? MaxCarefulTries : MaxTries;
        }

        private Row(Row row)
        {
            (spans, maxTries) = (row.spans, row.maxTries);
            groups = new SettlingOrder(row.groups, spans.Length).Groups;
        }

        /// <summary>The same row with every group after those below it, which settles it in one
        /// round. Groups in a ring move as one and stay as packed to each other.</summary>
        public Row WithRingsJoined() => new(this);

        /// <summary>How many of the row's seams <paramref name="moves"/> leave open.</summary>
        public int OpenSeams(double[] moves) =>
            groups.Sum(group => group.Below.Count(side => side.Touches
                && System.Math.Abs(moves[group.Parts[0]] - MoveTo(side, moves)) > Coincident));

        /// <summary>The move that sets a part against the side below it.</summary>
        private static double MoveTo(Below side, double[] moves) =>
            side.High + (side.Part == Fixed ? 0 : moves[side.Part]) - side.Low;

        private void AddTo(HighSides sides, Group group)
        {
            foreach (var i in group.Parts)
                sides.Add(spans[i], i);
        }

        /// <summary>A held group does not move, whatever is below it.</summary>
        private void FindBelow(Group group, HighSides sides)
        {
            if (group.IsHeld)
                return;
            var own = group.Parts.ToHashSet();
            group.Below.AddRange(group.Parts.SelectMany(i => sides.Below(spans[i]))
                .Where(side => !own.Contains(side.Part)));
        }

        private double[] NoShifts => new double[groups.Count];

        /// <summary>The groups settled, or null when a ring does not come to rest.</summary>
        public Settling? Settled(bool shiftFree) =>
            shiftFree ? SettleShifted() : Settle(NoShifts);

        /// <summary>Settles the groups, then shifts free ones while that leaves fewer seams
        /// open.</summary>
        private Settling? SettleShifted()
        {
            var shifts = NoShifts;
            var best = Settle(shifts);
            if (best == null)
                return null;
            var untried = new Queue<(int Root, double Shift)>(best.Open.SelectMany(ClosingShifts));
            for (var tries = 0; tries < maxTries && untried.TryDequeue(out var next); tries++)
            {
                var shifted = (double[])shifts.Clone();
                shifted[next.Root] += next.Shift;
                var settled = Settle(shifted);
                if (settled == null || settled.Open.Count >= best.Open.Count)
                    continue;
                (shifts, best) = (shifted, settled);
                untried = new(best.Open.SelectMany(ClosingShifts));
            }
            return best;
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

        /// <summary>The moves, or null when the groups do not come to rest. In a ring a group comes
        /// before one that lies below it, so with care the groups are settled again, against the
        /// moves so far, until none changes. When all that are left wait for each other, the lowest
        /// is free.</summary>
        private Settling? Settle(double[] shifts)
        {
            var moves = new double[spans.Length];
            var roots = new int[spans.Length];
            Array.Fill(roots, Unsettled);
            for (var round = 0; round < MaxRounds; round++)
            {
                var (lastMoves, lastRoots) = ((double[])moves.Clone(), (int[])roots.Clone());
                var open = SettleOnce(shifts, moves, roots);
                if (inRounds && !(roots.SequenceEqual(lastRoots) && AreSame(moves, lastMoves)))
                    continue;
                var waiting = groups.FindIndex(group => roots[group.Parts[0]] == Unsettled);
                if (waiting < 0)
                    return new Settling(moves, open);
                Move(groups[waiting], new(shifts[waiting], waiting, true), moves, roots);
            }
            return null;
        }

        private static bool AreSame(double[] moves, double[] others) =>
            moves.Zip(others).All(pair => System.Math.Abs(pair.First - pair.Second) <= Coincident);

        /// <summary>Settles every group in turn and returns the seams left open. A group sits
        /// against the farthest of the sides it touches, and waits while none of them is settled;
        /// one that touches nothing is free and moves by its shift. Neither goes past a
        /// stop.</summary>
        private List<OpenSeam> SettleOnce(double[] shifts, double[] moves, int[] roots)
        {
            var open = new List<OpenSeam>();
            for (var g = 0; g < groups.Count; g++)
            {
                var group = groups[g];
                var contacts = Contacts(group, moves, roots);
                var isFree = roots[group.Parts[0]] == g || !group.Below.Any(side => side.Touches);
                if (!isFree && !contacts.Any(contact => contact.Touches))
                    continue;
                var met = Met(contacts, isFree, group.IsHeld ? new(0, Fixed, true)
                    : new(shifts[g], g, true));
                open.AddRange(contacts
                    .Where(contact => contact.Touches && met.Move - contact.Move > Coincident)
                    .Select(contact =>
                        new OpenSeam(met.Move - contact.Move, contact.Root, met.Root)));
                Move(group, met, moves, roots);
            }
            return open;
        }

        private static void Move(Group group, Contact to, double[] moves, int[] roots)
        {
            foreach (var i in group.Parts)
                (moves[i], roots[i]) = (to.Move, to.Root);
        }

        /// <summary>The sides below the group where they are now. One not settled yet is
        /// left out.</summary>
        private static List<Contact> Contacts(Group group, double[] moves, int[] roots)
        {
            var contacts = new List<Contact>(group.Below.Count);
            foreach (var side in group.Below)
            {
                var root = side.Part == Fixed ? Fixed : roots[side.Part];
                if (root != Unsettled)
                    contacts.Add(new(MoveTo(side, moves), root, side.Touches));
            }
            return contacts;
        }

        /// <summary>The farthest side touched, or <paramref name="free"/> for a free group, unless
        /// another side lies farther still.</summary>
        private static Contact Met(List<Contact> contacts, bool isFree, Contact free) =>
            (isFree ? new[] { free } : contacts.Where(contact => contact.Touches))
                .Concat(contacts).MaxBy(contact => contact.Move);
    }

    /// <summary>
    /// Puts every group after those below it, else lowest first. Groups that lie below each other
    /// in a ring have no such order and become one group, which keeps them as packed to each other.
    /// </summary>
    private sealed class SettlingOrder
    {
        private readonly List<Group> ordered = new();
        private readonly HashSet<Group> done = new(ReferenceEqualityComparer.Instance);
        private readonly Group[] groupOf;

        /// <summary>Groups that wait for the one above them on the stack.</summary>
        private readonly Stack<(Group Group, Queue<int> Unseen)> waiting = new();

        public SettlingOrder(IReadOnlyList<Group> lowestFirst, int parts)
        {
            groupOf = new Group[parts];
            foreach (var group in lowestFirst)
                Claim(group);
            foreach (var group in lowestFirst)
                if (ReferenceEquals(groupOf[group.Parts[0]], group) && !done.Contains(group))
                    AddAfterThoseBelow(group);
        }

        public List<Group> Groups => ordered;

        private void Claim(Group group)
        {
            foreach (var i in group.Parts)
                groupOf[i] = group;
        }

        private void AddAfterThoseBelow(Group first)
        {
            Wait(first);
            while (waiting.TryPeek(out var top))
            {
                if (!top.Unseen.TryDequeue(out var part))
                {
                    waiting.Pop();
                    done.Add(top.Group);
                    ordered.Add(top.Group);
                    continue;
                }
                var below = groupOf[part];
                if (ReferenceEquals(below, top.Group) || done.Contains(below))
                    continue;
                if (waiting.Any(other => ReferenceEquals(other.Group, below)))
                    JoinRing(below);
                else
                    Wait(below);
            }
        }

        private void Wait(Group group) =>
            waiting.Push((group, new(group.Below.Select(b => b.Part).Where(i => i != Fixed))));

        /// <summary>Makes one group of <paramref name="lowest"/> and all that wait on it.</summary>
        private void JoinRing(Group lowest)
        {
            var ring = new List<(Group Group, Queue<int> Unseen)>();
            do
                ring.Add(waiting.Pop());
            while (!ReferenceEquals(ring[^1].Group, lowest));
            var parts = ring.SelectMany(entry => entry.Group.Parts).ToList();
            var members = parts.ToHashSet();
            var joined = new Group(parts, ring.SelectMany(entry => entry.Group.Below)
                .Where(side => !members.Contains(side.Part)).ToList(), IsHeld: false);
            Claim(joined);
            waiting.Push((joined, new(ring.SelectMany(entry => entry.Unseen))));
        }
    }

    /// <summary>The high sides of parts and occupants and the sheet's edge, before anything moves.
    /// A sheet can hold thousands of parts, so they are kept in cells.</summary>
    private sealed class HighSides
    {
        private const double CellSize = 0.01;

        /// <summary>How far below a part a side can still be in its way. Each part moves by all the
        /// gaps before it in its row; on a 144 in sheet of 0.4 in tags that came to 0.1.</summary>
        private const double StopReach = 0.2;

        private readonly Dictionary<long, List<(Span Span, int Part)>> cells = new();
        private readonly double edge;
        private readonly double reach;
        private readonly double leastFacing;

        /// <summary>With <paramref name="stops"/>, sides a part must not pass are found
        /// too.</summary>
        public HighSides(Span[] occupants, double edge, bool stops)
        {
            this.edge = edge;
            (reach, leastFacing) = stops ? (StopReach, Coincident) : (Rounding, Rounding);
            foreach (var occupant in occupants)
                Add(occupant, Fixed);
        }

        public void Add(Span span, int part)
        {
            var cell = CellOf(span.High);
            if (!cells.TryGetValue(cell, out var sides))
                cells[cell] = sides = new();
            sides.Add((span, part));
        }

        /// <summary>The sides below the span and within reach.</summary>
        public IEnumerable<Below> Below(Span span)
        {
            if (IsBelow(edge, span))
                yield return new(edge, Fixed, span.Low, IsNear(edge, span));
            var last = CellOf(span.Low + Rounding);
            for (var cell = CellOf(span.Low - reach); cell <= last; cell++)
                foreach (var (other, part) in cells.GetValueOrDefault(cell) ?? new())
                    if (IsBelow(other.High, span) && span.Faces(other, leastFacing))
                        yield return new(other.High, part, span.Low,
                            IsNear(other.High, span) && span.Faces(other));
        }

        private bool IsBelow(double side, Span span) =>
            side - span.Low <= Rounding && span.Low - side <= reach;

        private static bool IsNear(double side, Span span) => span.Low - side <= Rounding;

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
