using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Dimensions
{
    /// <summary>
    /// Where a drawing's views are shortened with break lines, for dimensions measuring along one
    /// direction. A break is a kinked line and its exact copy further along: edges of the part
    /// stop at the first and go on from the second, and none runs between them.
    /// </summary>
    internal sealed class ViewBreaks
    {
        // How closely the two lines of a break match, and pieces of one meet.
        private const double Match = 0.002;

        // Nearer copies than this are a line drawn double, not a break.
        private const double SmallestGap = 5 * Match;

        // A break line is kinked: at least three pieces, not all leaning alike.
        private const int FewestPieces = 3;
        private const double SmallestKink = 0.1;

        // A break line runs once across the part, turning back a little at most; the outline of a
        // tab goes down one side and up the other.
        private const double MostTurningBack = 1.25;

        // The gap of a break, in lengths of its lines. Copies farther apart are separate views.
        private const double WidestGap = 2;

        // How far above or below a break, in lengths of its lines, its view still reaches.
        private const double ViewReach = 3;

        // An edge stops at a break line within this share of the line's length.
        private const double EdgeReach = 0.02;

        // A line repeated along the part, such as a row of slots, is matched with its nearest
        // copies only.
        private const int CopiesTried = 2;
        private const int CopiesSearched = 64;

        private readonly double direction;
        private readonly List<Edge> edges = new();
        private readonly List<Piece> pieces = new();
        private readonly Dictionary<(long, long), List<int>> piecesByHeight = new();
        private readonly Dictionary<(long, long), List<int>> piecesByEnd = new();
        private readonly List<Break> breaks = new();
        private List<double>[] gapsToCopies;

        private ViewBreaks(double direction)
        {
            this.direction = direction;
        }

        public static ViewBreaks Find(IReadOnlyList<Entity> geometry, double direction)
        {
            var found = new ViewBreaks(direction);
            foreach (var entity in geometry)
                found.Add(entity);
            found.Index();
            found.FindBreaks();
            return found;
        }

        /// <summary>
        /// True when a break lies between <paramref name="from"/> and <paramref name="to"/>, in
        /// the view one of <paramref name="features"/> is on.
        /// </summary>
        public bool IsBetween(Vector from, Vector to, params Vector[] features)
        {
            var (start, end) = (Turned(from).X, Turned(to).X);
            if (start > end)
                (start, end) = (end, start);
            var heights = features.Select(feature => Turned(feature).Y).ToList();
            return breaks.Any(line =>
                line.Middle > start && line.Middle < end && heights.Any(line.IsBeside));
        }

        // Turned so the dimensions measure along X.
        private Vector Turned(Vector point) => point.Rotate(-direction);

        private void Add(Entity entity)
        {
            switch (entity)
            {
                case Line line:
                    Add(Turned(line.StartPoint), Turned(line.EndPoint), 0);
                    break;
                case Arc arc:
                    Add(Turned(arc.StartPoint()), Turned(arc.EndPoint()), arc.Radius);
                    break;
            }
        }

        private void Add(Vector a, Vector b, double radius)
        {
            var length = a.DistanceTo(b);
            if (!(length > Tolerance.Epsilon))
                return;

            if (radius == 0 && System.Math.Abs(a.Y - b.Y) <= 0.001 * length)
                edges.Add(new Edge(
                    System.Math.Min(a.X, b.X), System.Math.Max(a.X, b.X), (a.Y + b.Y) / 2));
            else
                pieces.Add(a.Y <= b.Y ? new Piece(a, b, radius) : new Piece(b, a, radius));
        }

        private void Index()
        {
            edges.Sort((a, b) => a.Y.CompareTo(b.Y));
            pieces.Sort((a, b) => a.Low.X.CompareTo(b.Low.X));
            gapsToCopies = new List<double>[pieces.Count];
            for (var i = 0; i < pieces.Count; i++)
            {
                ListAt(piecesByHeight, HeightCell(pieces[i])).Add(i);
                ListAt(piecesByEnd, Cell(pieces[i].Low)).Add(i);
                ListAt(piecesByEnd, Cell(pieces[i].High)).Add(i);
            }
        }

        private void FindBreaks()
        {
            var tried = new HashSet<(int Piece, long Gap)>();
            for (var i = 0; i < pieces.Count; i++)
            {
                if (!pieces[i].IsSlanted)
                    continue;

                foreach (var gap in GapsToCopies(i))
                {
                    if (tried.Contains((i, Cell(gap))))
                        continue;
                    var line = LineCopiedAt(gap, i);
                    tried.UnionWith(line.Select(piece => (piece, Cell(gap))));
                    if (IsBreak(line.Select(piece => pieces[piece]).ToList(), gap) is { } found)
                        breaks.Add(found);
                }
            }
        }

        private List<double> GapsToCopies(int index) =>
            gapsToCopies[index] ??= FindGapsToCopies(index);

        // How far along the piece's nearest exact copies are.
        private List<double> FindGapsToCopies(int index)
        {
            var piece = pieces[index];
            var gaps = new List<double>();
            foreach (var cell in Around(HeightCell(piece)))
            {
                if (!piecesByHeight.TryGetValue(cell, out var alike))
                    continue;

                // Listed from left to right, so the nearest copies follow the piece.
                var next = alike.BinarySearch(index);
                next = next < 0 ? ~next : next + 1;
                gaps.AddRange(alike
                    .Skip(next)
                    .Take(CopiesSearched)
                    .Where(other => piece.IsCopiedBy(pieces[other]))
                    .Select(other => pieces[other].Low.X - piece.Low.X)
                    .Where(gap => gap > SmallestGap)
                    .Take(CopiesTried));
            }

            gaps.Sort();
            return gaps.Take(CopiesTried).ToList();
        }

        // The pieces connected to this one that are all copied the same distance along.
        private HashSet<int> LineCopiedAt(double gap, int first)
        {
            var line = new HashSet<int> { first };
            var reached = new Stack<int>(line);
            while (reached.TryPop(out var index))
            {
                foreach (var next in Touching(pieces[index]))
                {
                    if (!line.Contains(next)
                        && GapsToCopies(next).Any(g => System.Math.Abs(g - gap) <= Match))
                    {
                        line.Add(next);
                        reached.Push(next);
                    }
                }
            }

            return line;
        }

        private IEnumerable<int> Touching(Piece piece) =>
            Around(Cell(piece.Low))
                .Concat(Around(Cell(piece.High)))
                .SelectMany(cell => piecesByEnd.GetValueOrDefault(cell) ?? []);

        private Break? IsBreak(List<Piece> line, double gap)
        {
            var kink = line.Max(piece => piece.Lean) - line.Min(piece => piece.Lean);
            if (line.Count < FewestPieces || kink < SmallestKink)
                return null;

            var low = line.Min(piece => piece.Low.Y);
            var high = line.Max(piece => piece.High.Y);
            if (line.Sum(piece => piece.High.Y - piece.Low.Y) > MostTurningBack * (high - low)
                || gap > WidestGap * (high - low))
                return null;

            var reach = System.Math.Max(SmallestGap, EdgeReach * (high - low));
            var stopping = new List<double>();
            var resuming = new List<double>();
            foreach (var edge in EdgesBetween(low - reach, high + reach))
            {
                foreach (var x in line.SelectMany(piece => piece.At(edge.Y, reach)))
                {
                    if (edge.Left < x + gap / 4 && edge.Right > x + gap * 3 / 4)
                        return null;
                    if (System.Math.Abs(edge.Right - x) <= reach)
                        stopping.Add(edge.Y);
                    if (System.Math.Abs(edge.Left - x - gap) <= reach)
                        resuming.Add(edge.Y);
                }
            }

            if (!InterruptsThePart(stopping, resuming))
                return null;

            var left = line.Min(piece => piece.Left);
            var right = line.Max(piece => piece.Right) + gap;
            return new Break((left + right) / 2, low, high);
        }

        // At least two edges, the part's two sides, stop at one line and go on from the other at
        // the same height. A notch and the next one like it have no such edges.
        private static bool InterruptsThePart(List<double> stopping, List<double> resuming)
        {
            var heights = stopping
                .Where(y => resuming.Any(other => System.Math.Abs(other - y) <= Match))
                .ToList();
            return heights.Count > 0 && heights.Max() - heights.Min() > SmallestGap;
        }

        private IEnumerable<Edge> EdgesBetween(double low, double high)
        {
            var first = edges.BinarySearch(
                new Edge(0, 0, low), Comparer<Edge>.Create((a, b) => a.Y < b.Y ? -1 : 1));
            return edges.Skip(~first).TakeWhile(edge => edge.Y <= high);
        }

        private static long Cell(double value) => (long)System.Math.Round(value / Match);

        private static (long, long) Cell(Vector point) => (Cell(point.X), Cell(point.Y));

        private static (long, long) HeightCell(Piece piece) =>
            (Cell(piece.Low.Y), Cell(piece.High.Y));

        private static IEnumerable<(long, long)> Around((long X, long Y) cell)
        {
            for (var x = -1; x <= 1; x++)
            {
                for (var y = -1; y <= 1; y++)
                    yield return (cell.X + x, cell.Y + y);
            }
        }

        private static List<int> ListAt(
            Dictionary<(long, long), List<int>> lists, (long, long) cell)
        {
            if (!lists.TryGetValue(cell, out var list))
                lists[cell] = list = new List<int>();
            return list;
        }

        // A line along the part, which a break interrupts.
        private readonly record struct Edge(double Left, double Right, double Y);

        // Part of a line across the part, from its lower end to its higher.
        private readonly record struct Piece(Vector Low, Vector High, double Radius)
        {
            public double Left => System.Math.Min(Low.X, High.X);

            public double Right => System.Math.Max(Low.X, High.X);

            // How far it leans along the part: 0 straight across, 1 or -1 nearly along it.
            public double Lean => (High.X - Low.X) / Low.DistanceTo(High);

            public bool IsSlanted => System.Math.Abs(Lean) >= SmallestKink / 2;

            public bool IsCopiedBy(Piece other)
            {
                var gap = other.Low.X - Low.X;
                return System.Math.Abs(other.Low.Y - Low.Y) <= Match
                    && System.Math.Abs(other.High.Y - High.Y) <= Match
                    && System.Math.Abs(other.High.X - High.X - gap) <= Match
                    && System.Math.Abs(other.Radius - Radius) <= Match;
            }

            // Where the piece is along the part at a height it reaches.
            public IEnumerable<double> At(double y, double reach)
            {
                if (y < Low.Y - reach || y > High.Y + reach)
                    yield break;

                var height = High.Y - Low.Y;
                var share = height > 0 ? System.Math.Clamp((y - Low.Y) / height, 0, 1) : 0;
                yield return Low.X + share * (High.X - Low.X);
            }
        }

        private readonly record struct Break(double Middle, double Low, double High)
        {
            public bool IsBeside(double height) =>
                height >= Low - ViewReach * (High - Low)
                && height <= High + ViewReach * (High - Low);
        }
    }
}
