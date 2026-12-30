using System.Collections.Generic;
using System.Linq;
using OpenNest.Math;

namespace OpenNest.Geometry
{
    /// <summary>
    /// The lines and arcs drawn inside a part that close nothing: fold lines, hidden edges, a
    /// chamfer's inner line. Cut with the part, they leave its outline open. Losing a hole is worse
    /// than a line too many, so what closes, or nearly does, is not among them.
    /// </summary>
    internal static class OpenLines
    {
        /// <summary>
        /// The lines and arcs of <paramref name="inside"/> that are part of nothing closed.
        /// <paramref name="outline"/> is the part's; its own entities may not be inside, and all of
        /// the part's holes should be.
        /// </summary>
        public static List<Entity> Find(Shape outline, IEnumerable<Entity> inside)
        {
            var lines = new List<Edge>();
            var holes = new List<Circle>();
            foreach (var entity in inside)
            {
                if (entity is Circle hole)
                    holes.Add(hole);
                if (EntityEndpoints.TryGet(entity, out var start, out var end))
                    lines.Add(new Edge(entity, start, end));
            }

            // An assembly, which no line left out will close, would take seconds.
            if (lines.Count > MostLines)
                return [];

            // Fold lines and a chamfer's miters end on the outline. Without them, those that cross
            // the part close nothing.
            var sides = lines
                .Where(line => !IsOn(outline, line.Start) && !IsOn(outline, line.End))
                .ToHashSet();
            bool IsChamfer(Run run) => IsBeside(run.Edges.Where(sides.Contains), outline);

            var crossings = Crossings([.. sides]);
            if (crossings.Count > MostCrossings)
                return [];

            // Those joined at their ends only, where fold lines that cross close nothing.
            List<Run> EndToEnd(double gapShare) => Runs(lines, gapShare, isCut: false)
                .Where(run => GoesInside(run, outline))
                .ToList();

            var openings = Runs([.. sides], gapShare: 0, crossings: crossings)
                .Where(run => run.HasLoop)
                .Concat(Runs([.. sides], GapShare, crossings: crossings)
                    .Where(run => run.HasLoop && !IsChamfer(run) && !IsThread(run, holes)))
                .Concat(EndToEnd(0).Where(IsLoop))
                .Concat(Runs([.. sides], GapShare)
                    .Where(run => (run.HasLoop || TurnsBack(run))
                        && !IsChamfer(run)
                        && !IsThread(run, holes)))
                .Concat(EndToEnd(GapShare)
                    .Where(run => (IsLoop(run) || IsNotch(run, outline)) && !IsChamfer(run)))
                .ToList();

            // A chamfer's closed inner line, or the fold lines around a pan's base, would be cut as
            // a hole the size of the part. While other lines are left open that is seen.
            if (openings.Exists(run =>
                    run.HasLoop && IsLarge(run.Edges.Select(edge => edge.Entity), outline))
                || holes.Exists(hole => IsLarge([hole], outline)))
                return [];

            var kept = openings
                .SelectMany(run => run.Edges)
                .ToHashSet();

            // What is joined to an opening stays with it, so the part is still seen to be open.
            return Runs(lines, GapShare)
                .Where(run => !run.Edges.Exists(kept.Contains))
                .SelectMany(run => run.Edges)
                .Select(edge => edge.Entity)
                .ToList();
        }

        // Sides can run on past the corners of an opening. Only lines count: the marks at the
        // middle of a hole cross the arc of its thread, and close nothing.
        private static List<Vector> Crossings(List<Edge> sides)
        {
            var lines = sides.Select(side => side.Entity).OfType<Line>().ToList();
            var crossings = new List<Vector>();
            for (var i = 0; i < lines.Count; i++)
                for (var k = i + 1; k < lines.Count; k++)
                    if (Intersect.Intersects(lines[i], lines[k], out var at))
                        crossings.Add(at);
            return crossings;
        }

        private static bool IsLarge(IEnumerable<Entity> closed, Shape outline)
        {
            var (part, bounds) = (outline.BoundingBox, closed.ToList().GetBoundingBox());
            return bounds.Length > LargeShare * part.Length
                && bounds.Width > LargeShare * part.Width;
        }

        private const double LargeShare = 0.33;
        private const int MostLines = 3000;

        // A hatch has many more, and would take minutes.
        private const int MostCrossings = 20000;

        // A line and its copy in pieces lead back to where they started, but close nothing.
        private static bool IsLoop(Run run) =>
            run.HasLoop && Runs(run.Edges, GapShare).Exists(cut => cut.HasLoop);

        // An opening with every corner on the outline would cut the part in pieces: those are the
        // fold lines of a pan, which meet at its corner notches.
        private static bool GoesInside(Run run, Shape outline) =>
            run.Edges.Exists(edge => edge.Entity is Arc)
            || run.At.Keys.Any(corner => !IsOn(outline, run.Points[corner]));

        // The corners of an opening can fall short of each other by this share of the shorter side.
        private const double GapShare = 0.02;

        // An opening can miss a side: what is left of it comes back to nearer where it started than
        // this share of the way it went, as three sides of a square do. A right angle does not. Any
        // two corners will do, since a line can lead on from where the side is missing.
        private static bool TurnsBack(Run run) =>
            run.At.Keys.Any(from => run.DistancesFrom(from).Any(far =>
                run.Points[from].DistanceTo(run.Points[far.Key]) < BackShare * far.Value));

        private const double BackShare = 0.68;

        // Lines that go from the outline and back to it some way around, where the edge is drawn on
        // through a notch. A fold line goes straight across.
        private static bool IsNotch(Run run, Shape outline)
        {
            var ends = run.At
                .Where(corner => corner.Value.Count == 1)
                .Select(corner => corner.Key)
                .ToList();
            return ends is [var from, var to]
                && Reaches(from)
                && Reaches(to)
                && run.Points[from].DistanceTo(run.Points[to])
                    < StraightShare * run.DistancesFrom(from)[to];

            bool Reaches(int end) => DistanceTo(outline, run.Points[end]) <= System.Math.Max(
                Tolerance.ChainTolerance, GapShare * run.At[end][0].Length);
        }

        private const double StraightShare = 0.95;

        // As a chamfer's inner line runs: along most of the outline, close to it, and as far from
        // it all along. The bore of a thin ring, all arcs, looks the same.
        private static bool IsBeside(IEnumerable<Edge> edges, Shape outline)
        {
            var run = edges.ToList();
            if (!run.Exists(edge => edge.Entity is Line))
                return false;

            var (part, bounds) = (
                outline.BoundingBox, run.Select(edge => edge.Entity).GetBoundingBox());
            var size = System.Math.Min(part.Length, part.Width);
            var away = run.Select(edge => DistanceTo(outline, edge.Middle)).ToList();
            return bounds.Length >= MostShare * part.Length
                && bounds.Width >= MostShare * part.Width
                && away.Max() <= BesideShare * size
                && away.Max() - away.Min() <= EvenShare * away.Max();
        }

        private const double MostShare = 0.8;
        private const double BesideShare = 0.03;
        private const double EvenShare = 0.1;

        // Three quarters of a circle around a tapped hole, or in it, stand for its thread.
        private static bool IsThread(Run run, List<Circle> holes) =>
            run.Edges.TrueForAll(edge => edge.Entity is Arc arc && holes.Exists(hole =>
                hole.Center.DistanceTo(arc.Center) <= ThreadOff * hole.Radius
                && arc.Radius <= ThreadShare * hole.Radius
                && hole.Radius <= ThreadShare * arc.Radius));

        // The coarsest threads are a third larger outside than inside.
        private const double ThreadShare = 1.4;
        private const double ThreadOff = 0.01;

        private static bool IsOn(Shape outline, Vector point) =>
            DistanceTo(outline, point) <= Tolerance.ChainTolerance;

        private static double DistanceTo(Shape outline, Vector point) =>
            outline.ClosestPointTo(point, out _).DistanceTo(point);

        /// <summary>A line or an arc and its ends.</summary>
        private sealed record Edge(Entity Entity, Vector Start, Vector End)
        {
            public double Length { get; } = Entity.Length;

            public Vector Middle { get; } =
                Entity is Arc arc ? arc.MidPoint() : ((Line)Entity).MidPoint;

            /// <summary>How far along it a point on it is.</summary>
            public double Along(Vector point)
            {
                if (Entity is not Arc arc)
                    return Start.DistanceTo(point);
                var turn = arc.Center.AngleTo(point) - arc.Center.AngleTo(Start);
                return arc.Radius * Angle.NormalizeRad(arc.IsReversed ? -turn : turn);
            }
        }

        /// <summary>A stretch between two corners of a run.</summary>
        private readonly record struct Stretch(int From, int To, double Length);

        /// <summary>Lines and arcs that are joined, cut where others end on them.</summary>
        private sealed class Run(
            List<Edge> edges, List<Stretch> stretches, IReadOnlyList<Vector> points)
        {
            public List<Edge> Edges { get; } = edges;

            public IReadOnlyList<Vector> Points { get; } = points;

            /// <summary>The stretches that meet at each corner.</summary>
            public Dictionary<int, List<Stretch>> At { get; } = stretches
                .SelectMany(stretch =>
                    new[] { (At: stretch.From, Of: stretch), (At: stretch.To, Of: stretch) })
                .GroupBy(end => end.At, end => end.Of)
                .ToDictionary(corner => corner.Key, corner => corner.ToList());

            // Joined without a loop, there is one corner more than there are stretches.
            public bool HasLoop => stretches.Count >= At.Count;

            /// <summary>How far each corner is along a run without a loop.</summary>
            public Dictionary<int, double> DistancesFrom(int corner)
            {
                var far = new Dictionary<int, double> { [corner] = 0 };
                var next = new Queue<int>([corner]);
                while (next.TryDequeue(out var at))
                    foreach (var stretch in At[at])
                    {
                        var to = stretch.From == at ? stretch.To : stretch.From;
                        if (far.TryAdd(to, far[at] + stretch.Length))
                            next.Enqueue(to);
                    }
                return far;
            }
        }

        // Lines joined at their ends and, where they are cut there, where others end along them or
        // cross them. Point 2i is the start of edge i and 2i + 1 is its end; the crossings follow.
        private static List<Run> Runs(
            List<Edge> edges, double gapShare, bool isCut = true, List<Vector> crossings = null)
        {
            var points = edges
                .SelectMany(s => new[] { s.Start, s.End })
                .Concat(crossings ?? [])
                .ToList();
            var byX = Enumerable.Range(0, points.Count).OrderBy(end => points[end].X).ToList();
            var corners = new Groupings(points.Count);
            double Reach(int point) => point >= 2 * edges.Count
                ? Tolerance.ChainTolerance
                : System.Math.Max(Tolerance.ChainTolerance, gapShare * edges[point / 2].Length);
            for (var i = 0; i < byX.Count; i++)
                for (var k = i + 1; k < byX.Count
                    && points[byX[k]].X - points[byX[i]].X <= Reach(byX[i]); k++)
                {
                    var (a, b) = (byX[i], byX[k]);
                    var reach = System.Math.Min(Reach(a), Reach(b));
                    var apart = points[a].DistanceTo(points[b]);

                    // Lines side by side, as those of a fold are, do not meet at their ends.
                    if (apart <= Tolerance.ChainTolerance
                        || apart <= reach && (a / 2 == b / 2
                            || edges[a / 2].Middle.DistanceTo(edges[b / 2].Middle) > reach))
                        corners.Join(a, b);
                }

            var xs = byX.Select(end => points[end].X).ToList();
            var runs = new Groupings(points.Count);
            var stretches = new List<Stretch>();
            var middles = new Dictionary<(int, int), List<Vector>>();
            for (var i = 0; i < edges.Count; i++)
            {
                var edge = edges[i];
                var (from, to) = (corners.Of(2 * i), corners.Of(2 * i + 1));
                var way = new List<(int Corner, double Along)> { (from, 0) };
                var bounds = edge.Entity.BoundingBox.Offset(Tolerance.ChainTolerance);
                var first = xs.BinarySearch(bounds.Left);
                first = first < 0 ? ~first : first;
                while (first > 0 && xs[first - 1] >= bounds.Left)
                    first--;
                for (var k = first; isCut && k < xs.Count && xs[k] <= bounds.Right; k++)
                {
                    var (corner, point) = (corners.Of(byX[k]), points[byX[k]]);
                    if (corner != from && corner != to && bounds.Contains(point)
                        && !way.Exists(passed => passed.Corner == corner)
                        && edge.Entity.ClosestPointTo(point).DistanceTo(point)
                            <= Tolerance.ChainTolerance)
                        way.Add((corner, edge.Along(point)));
                }
                way.Sort((a, b) => a.Along.CompareTo(b.Along));
                way.Add((to, edge.Length));

                for (var k = 1; k < way.Count; k++)
                {
                    var ((a, start), (b, end)) = (way[k - 1], way[k]);
                    runs.Join(a, b);

                    // A copy closes nothing with what it copies.
                    var middle = PointAlong(edge, (start + end) / 2);
                    var ends = (System.Math.Min(a, b), System.Math.Max(a, b));
                    if (!middles.TryGetValue(ends, out var known))
                        middles[ends] = known = [];
                    if (known.Exists(other => other.DistanceTo(middle) <= CopyTolerance))
                        continue;
                    known.Add(middle);
                    stretches.Add(new Stretch(a, b, end - start));
                }
            }

            var stretchesOf = stretches.ToLookup(stretch => runs.Of(stretch.From));
            return edges
                .Select((edge, i) => (edge, Run: runs.Of(corners.Of(2 * i))))
                .GroupBy(item => item.Run, item => item.edge)
                .Select(run => new Run(run.ToList(), stretchesOf[run.Key].ToList(), points))
                .ToList();
        }

        private const double CopyTolerance = 0.0005;

        private static Vector PointAlong(Edge edge, double along)
        {
            if (edge.Entity is not Arc arc)
                return edge.Length <= 0
                    ? edge.Start
                    : edge.Start + (edge.End - edge.Start) * (along / edge.Length);
            if (arc.Radius <= 0)
                return edge.Start;
            var turn = along / arc.Radius;
            var angle = arc.Center.AngleTo(edge.Start) + (arc.IsReversed ? -turn : turn);
            return new Vector(
                arc.Center.X + arc.Radius * PortableMath.Cos(angle),
                arc.Center.Y + arc.Radius * PortableMath.Sin(angle));
        }

        private sealed class Groupings(int count)
        {
            private readonly int[] parents = Enumerable.Range(0, count).ToArray();

            public int Of(int item)
            {
                while (parents[item] != item)
                    item = parents[item] = parents[parents[item]];
                return item;
            }

            public void Join(int a, int b) => parents[Of(b)] = Of(a);
        }
    }
}
