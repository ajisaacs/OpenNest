using System.Collections.Generic;
using System.Linq;
using OpenNest.Math;

namespace OpenNest.Geometry
{
    /// <summary>
    /// The closed outlines a drawing's lines and arcs make, each followed around the outside of
    /// everything joined to it. <see cref="ShapeBuilder"/> takes whichever line comes next in the
    /// file, so where others meet an outline, as the edges of a chamfer do, it can end up on them.
    /// </summary>
    internal static class OuterBoundary
    {
        /// <summary>
        /// The closed outlines of <paramref name="entities"/>, circles included. Lines inside an
        /// outline or leading off it are in none. Outlines that only share a corner, or that a
        /// line joins, are separate. Entities are turned around to run along their outline.
        /// </summary>
        public static List<Shape> Find(IEnumerable<Entity> entities)
        {
            var all = entities.ToList();
            return ShapeBuilder.GetShapes(all.OfType<Circle>())
                .Concat(Groups(Edges(all)).SelectMany(Outlines))
                .ToList();
        }

        private static List<Shape> Outlines(List<Edge> joined)
        {
            // With nothing else joined to an outline, there is only one way around.
            var edges = joined.Where(edge => edge.From != edge.To).ToList();
            if (joined.Count > MostJoined || EdgesAt(edges).Values.All(at => at.Count == 2))
                return InFileOrder(joined);

            return Around(joined, edges) ?? InFileOrder(joined);
        }

        // A part has far fewer lines, and following more than these takes seconds.
        private const int MostJoined = 3000;

        private static List<Shape> InFileOrder(List<Edge> joined) =>
            ShapeBuilder.GetShapes(joined.Select(edge => edge.Entity))
                .Where(shape => shape.IsClosed())
                .ToList();

        // The outlines around the outside. Null where it cannot be followed from corner to corner
        // along whole lines of the file, as where lines cross, or may not be the part.
        private static List<Shape> Around(List<Edge> joined, List<Edge> whole)
        {
            var pieces = new Pieces(whole);
            var edges = WithoutLooseEnds(pieces.All);
            if (edges.Count == 0)
                return [];

            var steps = StepsAround(edges);
            if (steps.Count == 0)
                return null;

            var loops = Loops(steps).ToList();
            if (IsCrossed(loops.SelectMany(loop => loop).Select(step => step.Edge), pieces.All))
                return null;

            var outlines = loops.Select(pieces.Whole).ToList();
            if (outlines.Contains(null))
                return null;

            var shapes = outlines.Select(outline => ToShape(outline, copy: true)).ToList();
            var loose = Groups(pieces.All.Except(edges).ToList());
            return shapes.TrueForAll(shape => shape.IsClosed())
                && !loops.Exists(loop => FollowsAnInnerLine(loop, EdgesAt(edges)))
                && !loose.Exists(chain => RunsAlong(chain, shapes))
                && !loops.Exists(loop => IsCutShort(loop, loose))
                && !IsPartOfIt(joined, pieces, loops, shapes)
                    ? outlines.Select(outline => ToShape(outline, copy: false)).ToList()
                    : null;
        }

        // Lines projected from a part to its next view, or a dimension drawn as lines, enclose more
        // than the part. When the order of the file gives an outline that is mostly on the outside
        // too, but not all of it, the two cannot be told apart. The inner line of a chamfer is not
        // on the outside at all.
        private static bool IsPartOfIt(
            List<Edge> joined, Pieces pieces, List<List<Step>> loops, List<Shape> found)
        {
            var outside = loops.SelectMany(loop => loop).Select(step => step.Edge).ToHashSet();
            var smallest = SmallShare
                * found.Select(shape => shape.Area()).DefaultIfEmpty().Max();

            // Joining turns lines around, so it is tried on copies.
            var copies = new Dictionary<Entity, Edge>(ReferenceEqualityComparer.Instance);
            foreach (var edge in joined)
                copies[edge.Entity.Clone()] = edge;
            return ShapeBuilder.GetShapes(copies.Keys)
                .Where(shape => shape.IsClosed() && shape.Area() >= smallest)
                .Select(shape => shape.Entities.Select(entity => copies[entity]).ToList())
                .Where(outline => EdgesAt(outline).Values.All(at => at.Count == 2))
                .Any(outline =>
                {
                    var way = outline.SelectMany(pieces.Of).ToList();
                    var shared = way.Where(outside.Contains).Sum(edge => edge.Entity.Length)
                        / way.Sum(edge => edge.Entity.Length);
                    return shared > MostShared && shared < AllShared;
                });
        }

        private const double SmallShare = 0.1;
        private const double MostShared = 0.3;
        private const double AllShared = 0.99;

        // Where a side of a part is missing or has a gap in it, the way around goes in by a miter
        // of its chamfer, along the inner line and out by the next miter: a part a little too
        // small, which is worse than none. The inner line goes on inside from both of its ends. A
        // shallow notch with lines inside from its corners looks the same.
        private static bool FollowsAnInnerLine(
            List<Step> loop, Dictionary<int, List<Edge>> at)
        {
            var taken = loop.Select(step => step.Edge).ToHashSet();
            var corners = loop.Select(StartOf).ToList();
            var goesOn = Enumerable.Range(0, loop.Count)
                .Where(i => at[loop[i].From].Exists(edge => !taken.Contains(edge)))
                .ToList();
            for (var k = 0; goesOn.Count > 1 && k < goesOn.Count; k++)
            {
                var (first, last) = (goesOn[k], goesOn[(k + 1) % goesOn.Count]);
                var (before, after) = (TurnFrom(first, -1), TurnFrom(last, 1));
                var across = after.DistanceTo(before);
                if (across <= Tolerance.ChainTolerance)
                    continue;

                // How far to the right of the straight line across, which is inside.
                var isInside = true;
                for (var i = first; ; i = (i + 1) % loop.Count)
                {
                    var (a, b) = (after - before, corners[i] - before);
                    var depth = (a.Y * b.X - a.X * b.Y) / across;
                    isInside &= depth > Tolerance.ChainTolerance && depth < Shallow * across;
                    if (i == last)
                        break;
                }
                if (isInside)
                    return true;
            }
            return false;

            // The first corner from there on where the way turns: a miter can be in pieces.
            Vector TurnFrom(int from, int way)
            {
                int Next(int i) => (i + way + loop.Count) % loop.Count;
                var i = Next(from);
                for (; Next(i) != from; i = Next(i))
                {
                    var (a, b) = (corners[i] - corners[from], corners[Next(i)] - corners[i]);
                    if (System.Math.Abs(a.X * b.Y - a.Y * b.X)
                        > Straight * corners[i].DistanceTo(corners[from])
                            * corners[Next(i)].DistanceTo(corners[i]))
                        break;
                }
                return corners[i];
            }
        }

        private const double Shallow = 0.75;
        private const double Straight = 0.01;

        // Where a chamfer's inner line ends on the sides and the edge beyond it is open or gone,
        // both sides lead on past that line, the same way. Miters inside do too, at a corner that
        // goes in and the next that goes out, but they halve their corners.
        private static bool IsCutShort(List<Step> loop, List<List<Edge>> loose)
        {
            var at = EdgesAt(loose.SelectMany(chain => chain));
            var found = ToShape(loop, copy: true).ToPolygon();
            var before = loop.ToDictionary(step => step.To, step => StartOf(step));
            var after = loop.ToDictionary(step => step.From, step => StartOf(step.Back));
            return loop.Exists(step => Leading(step.From)
                .Any(one => Leading(step.To).Any(other =>
                    !(IsMiter(one) && IsMiter(other)) && IsSameWay(WayOf(one), WayOf(other)))));

            static Vector WayOf(Step step) => StartOf(step.Back) - StartOf(step);

            IEnumerable<Step> Leading(int corner) =>
                (at.GetValueOrDefault(corner) ?? [])
                    .Select(edge => new Step(edge, edge.From == corner));

            bool IsMiter(Step step)
            {
                var (at, to) = (StartOf(step), StartOf(step.Back));
                return found.ContainsPoint(Pieces.MiddleOf(step.Edge.Entity))
                    && System.Math.Abs(
                        CosAt(at, to, before[step.From]) - CosAt(at, to, after[step.From]))
                        <= Straight;
            }

            static double CosAt(Vector at, Vector a, Vector b)
            {
                var (one, other) = (a - at, b - at);
                return (one.X * other.X + one.Y * other.Y)
                    / (at.DistanceTo(a) * at.DistanceTo(b));
            }

            static bool IsSameWay(Vector a, Vector b) =>
                a.X * b.X + a.Y * b.Y > 0
                && System.Math.Abs(a.X * b.Y - a.Y * b.X)
                    <= Straight * a.DistanceTo(Vector.Zero) * b.DistanceTo(Vector.Zero);
        }

        // Where a part's own edge has a gap in it, what is found can follow the inner line of its
        // chamfer there: a part a little too small, which is worse than none. The rest of that
        // edge then runs along outside of what was found. A line leading off a corner is on
        // average half its length away from it.
        private static bool RunsAlong(List<Edge> loose, List<Shape> found)
        {
            var length = loose.Sum(edge => edge.Entity.Length);
            var middles = loose
                .Select(edge => (edge.Entity.Length, Middle: Pieces.MiddleOf(edge.Entity)))
                .ToList();
            return found.Exists(shape =>
            {
                var polygon = shape.ToPolygon();
                return length > StubShare * shape.Length
                    && middles.TrueForAll(piece => !polygon.ContainsPoint(piece.Middle))
                    && middles.Sum(piece => piece.Length
                        * shape.ClosestPointTo(piece.Middle, out _).DistanceTo(piece.Middle))
                        < LeadingOff * length * length;
            });
        }

        private const double LeadingOff = 0.45;

        // A shorter one is what is left of a trimmed line.
        private const double StubShare = 0.01;

        // What crosses an outline also encloses something outside it.
        private static bool IsCrossed(IEnumerable<Edge> outline, List<Edge> edges)
        {
            var byLeft = edges.OrderBy(edge => edge.Entity.BoundingBox.Left).ToList();
            return outline.Any(edge => byLeft
                .TakeWhile(other =>
                    other.Entity.BoundingBox.Left <= edge.Entity.BoundingBox.Right)
                .Any(other => other.From != edge.From && other.From != edge.To
                    && other.To != edge.From && other.To != edge.To
                    && other.Entity.BoundingBox.Intersects(edge.Entity.BoundingBox)
                    && (other.Entity is Arc arc
                        ? edge.Entity.Intersects(arc)
                        : edge.Entity.Intersects((Line)other.Entity))));
        }

        /// <summary>A line or an arc between two corners, which are numbered.</summary>
        private sealed record Edge(Entity Entity, int From, int To);

        /// <summary>An edge followed from one of its corners to the other.</summary>
        private readonly record struct Step(Edge Edge, bool Forward)
        {
            public int From => Forward ? Edge.From : Edge.To;

            public int To => Forward ? Edge.To : Edge.From;

            public Step Back => new(Edge, !Forward);
        }

        // Ends within the chain tolerance of each other are one corner.
        private static List<Edge> Edges(List<Entity> entities)
        {
            var joinable = new List<Entity>();
            var points = new List<Vector>();
            foreach (var entity in entities)
            {
                if (!EntityEndpoints.TryGet(entity, out var start, out var end)
                    || !IsPlaced(start) || !IsPlaced(end))
                    continue;
                joinable.Add(entity);
                points.Add(start);
                points.Add(end);
            }

            var corners = new Groupings(points.Count);
            var cells = new Dictionary<(long, long), List<int>>();
            for (var i = 0; i < points.Count; i++)
            {
                var (x, y) = Cell(points[i]);
                for (var dx = -1; dx <= 1; dx++)
                    for (var dy = -1; dy <= 1; dy++)
                        foreach (var other in cells.GetValueOrDefault((x + dx, y + dy)) ?? [])
                            if (points[other].DistanceTo(points[i]) <= Tolerance.ChainTolerance)
                                corners.Join(other, i);
                if (!cells.TryGetValue((x, y), out var cell))
                    cells[(x, y)] = cell = [];
                cell.Add(i);
            }

            return joinable
                .Select((entity, i) =>
                    new Edge(entity, corners.Of(2 * i), corners.Of(2 * i + 1)))
                .ToList();
        }

        private const double CellSize = 2 * Tolerance.ChainTolerance;

        private static bool IsPlaced(Vector point) =>
            System.Math.Abs(point.X) < 1e12 && System.Math.Abs(point.Y) < 1e12;

        private static (long X, long Y) Cell(Vector point) =>
            ((long)System.Math.Floor(point.X / CellSize),
                (long)System.Math.Floor(point.Y / CellSize));

        // Edges joined to each other, in the order of the file.
        private static List<List<Edge>> Groups(List<Edge> edges)
        {
            var groups = new Groupings(edges.Count);
            var at = new Dictionary<int, int>();
            for (var i = 0; i < edges.Count; i++)
                foreach (var corner in new[] { edges[i].From, edges[i].To })
                    if (!at.TryAdd(corner, i))
                        groups.Join(at[corner], i);
            return edges
                .Select((edge, i) => (Edge: edge, Group: groups.Of(i)))
                .GroupBy(item => item.Group, item => item.Edge)
                .Select(group => group.ToList())
                .ToList();
        }

        private static Dictionary<int, List<Edge>> EdgesAt(IEnumerable<Edge> edges)
        {
            var at = new Dictionary<int, List<Edge>>();
            foreach (var edge in edges)
                foreach (var corner in new[] { edge.From, edge.To })
                {
                    if (!at.TryGetValue(corner, out var list))
                        at[corner] = list = [];
                    list.Add(edge);
                }
            return at;
        }

        /// <summary>
        /// The edges of a drawing cut where others end on them, each stretch kept once: a side can
        /// be drawn whole and in pieces, or twice.
        /// </summary>
        private sealed class Pieces
        {
            private readonly Dictionary<(int, int), List<Edge>> between = [];

            // The way along each whole edge, by the stretch it starts with.
            private readonly Dictionary<Step, List<(Step Whole, List<Step> Way)>> wholes = [];

            public Pieces(List<Edge> edges)
            {
                var at = EdgesAt(edges);
                var corners = at
                    .Select(corner => (Id: corner.Key, Point: PointOf(corner.Value[0], corner.Key)))
                    .OrderBy(corner => corner.Point.X)
                    .ToList();
                var lefts = corners.Select(corner => corner.Point.X).ToList();
                foreach (var edge in edges)
                {
                    var way = Cut(edge, corners, lefts).Select(Kept).ToList();
                    ways[edge] = way.Select(step => step.Edge).ToList();
                    Add(new Step(edge, true), way);
                    Add(new Step(edge, false), way.Select(step => step.Back).Reverse().ToList());
                }
            }

            private readonly Dictionary<Edge, List<Edge>> ways = [];

            public List<Edge> All => between.Values.SelectMany(kept => kept).ToList();

            /// <summary>The stretches of a whole edge.</summary>
            public List<Edge> Of(Edge edge) => ways.GetValueOrDefault(edge) ?? [];

            /// <summary>
            /// The whole edges that make up a loop of stretches, or null when some of it is only
            /// a part of one.
            /// </summary>
            public List<Step> Whole(List<Step> loop)
            {
                for (var start = 0; start < loop.Count; start++)
                {
                    // How each place along the loop was reached, with whole edges only.
                    var by = new (Step Whole, int From)?[loop.Count + 1];
                    for (var i = 0; i < loop.Count; i++)
                    {
                        if (i > 0 && by[i] == null)
                            continue;
                        foreach (var (whole, way) in wholes.GetValueOrDefault(At(i)) ?? [])
                            if (i + way.Count <= loop.Count
                                && way.Select((step, k) => step == At(i + k)).All(same => same))
                                by[i + way.Count] ??= (whole, i);
                    }

                    if (by[loop.Count] == null)
                        continue;
                    var outline = new List<Step>();
                    for (var i = loop.Count; i > 0; i = by[i].Value.From)
                        outline.Insert(0, by[i].Value.Whole);
                    return outline;

                    Step At(int i) => loop[(start + i) % loop.Count];
                }
                return null;
            }

            private void Add(Step whole, List<Step> way)
            {
                if (!wholes.TryGetValue(way[0], out var list))
                    wholes[way[0]] = list = [];
                list.Add((whole, way));
            }

            // The stretch already there in place of one the same.
            private Step Kept(Edge piece)
            {
                var ends = (System.Math.Min(piece.From, piece.To),
                    System.Math.Max(piece.From, piece.To));
                if (!between.TryGetValue(ends, out var kept))
                    between[ends] = kept = [];
                var same = kept.Find(other =>
                    MiddleOf(other.Entity).DistanceTo(MiddleOf(piece.Entity))
                        <= Tolerance.ChainTolerance);
                if (same == null)
                    kept.Add(same = piece);
                return new Step(same, same.From == piece.From);
            }

            private static List<Edge> Cut(
                Edge edge,
                List<(int Id, Vector Point)> corners,
                List<double> lefts)
            {
                var bounds = edge.Entity.BoundingBox.Offset(Tolerance.ChainTolerance);
                var first = lefts.BinarySearch(bounds.Left);
                var cuts = new List<(int Id, Vector Point)>();
                for (var i = first < 0 ? ~first : first;
                    i < corners.Count && lefts[i] <= bounds.Right; i++)
                {
                    var (id, point) = corners[i];
                    if (id == edge.From || id == edge.To || !bounds.Contains(point))
                        continue;
                    var on = edge.Entity.ClosestPointTo(point);
                    if (on.DistanceTo(point) <= Tolerance.ChainTolerance)
                        cuts.Add((id, on));
                }

                var pieces = new List<Edge>();
                var rest = edge;
                foreach (var (id, point) in cuts.OrderBy(cut => Along(edge.Entity, cut.Point)))
                {
                    var (before, after) = Split(rest.Entity, point);
                    pieces.Add(new Edge(before, rest.From, id));
                    rest = new Edge(after, id, rest.To);
                }
                pieces.Add(rest);
                return pieces;
            }

            private static double Along(Entity entity, Vector point)
            {
                if (entity is not Arc arc)
                    return ((Line)entity).StartPoint.DistanceTo(point);
                var turn = arc.Center.AngleTo(point) - arc.StartAngle;
                return Angle.NormalizeRad(arc.IsReversed ? -turn : turn);
            }

            private static (Entity Before, Entity After) Split(Entity entity, Vector point)
            {
                if (entity is Arc arc)
                {
                    // A turned arc's angles can be past a full turn.
                    var angle = arc.Center.AngleTo(point);
                    var (start, end) = (
                        Angle.NormalizeRad(arc.StartAngle), Angle.NormalizeRad(arc.EndAngle));
                    return (
                        new Arc(arc.Center, arc.Radius, start, angle, arc.IsReversed),
                        new Arc(arc.Center, arc.Radius, angle, end, arc.IsReversed));
                }
                var line = (Line)entity;
                return (new Line(line.StartPoint, point), new Line(point, line.EndPoint));
            }

            private static Vector PointOf(Edge edge, int corner) =>
                StartOf(new Step(edge, edge.From == corner));

            public static Vector MiddleOf(Entity entity) =>
                entity is Arc arc ? arc.MidPoint() : ((Line)entity).MidPoint;
        }

        // Lines leading nowhere, taken off one after the other.
        private static List<Edge> WithoutLooseEnds(List<Edge> edges)
        {
            var at = EdgesAt(edges);
            var left = edges.ToHashSet();
            var loose = new Queue<int>(at.Where(c => c.Value.Count == 1).Select(c => c.Key));
            while (loose.Count > 0)
            {
                var corner = loose.Dequeue();
                if (at[corner].Count != 1)
                    continue;
                var edge = at[corner][0];
                left.Remove(edge);
                at[edge.From].Remove(edge);
                at[edge.To].Remove(edge);
                loose.Enqueue(edge.From == corner ? edge.To : edge.From);
            }
            return edges.Where(left.Contains).ToList();
        }

        // Clockwise, from the leftmost point back to it. Empty when it does not come back, as
        // lines too close to tell apart could cause.
        private static List<Step> StepsAround(List<Edge> edges)
        {
            var at = EdgesAt(edges);
            var start = Leftmost(edges, at);
            var steps = new List<Step>();
            var step = start;
            do
            {
                if (steps.Count == 2 * edges.Count)
                    return [];
                steps.Add(step);
                step = Next(at[step.To], step.To, step.Back);
            }
            while (step != start);
            return steps;
        }

        private static Step Leftmost(List<Edge> edges, Dictionary<int, List<Edge>> at)
        {
            var outermost = edges.MinBy(edge => edge.Entity.BoundingBox.Left);
            var left = outermost.Entity.BoundingBox.Left + Tolerance.ChainTolerance;
            foreach (var forward in new[] { true, false })
            {
                var step = new Step(outermost, forward);
                if (StartOf(step).X <= left)
                    return Next(at[step.From], step.From, null);
            }

            // Only an arc reaches further than its ends. Clockwise is up its left side.
            return new Step(outermost, ((Arc)outermost.Entity).IsReversed);
        }

        // The first edge clockwise from the one arrived by: what is outside stays on the left.
        // With none, from straight left, where nothing is. Going back is the last resort.
        private static Step Next(List<Edge> edges, int corner, Step? arrivedBy)
        {
            var steps = edges.Select(edge => new Step(edge, edge.From == corner)).ToList();
            var reach = steps.Min(ReachOf);
            var from = arrivedBy is { } back ? DirectionOf(back, reach) : System.Math.PI;
            return steps.MinBy(step => step == arrivedBy
                ? Angle.TwoPI
                : Angle.NormalizeRad(from - DirectionOf(step, reach)));
        }

        // Directions are compared where the edges have come this far from the corner: an arc and
        // a line tangent to it leave the corner the same way.
        private static double ReachOf(Step step) =>
            step.Edge.Entity is Arc arc
                ? arc.SweepAngle() < System.Math.PI
                    ? arc.Radius * PortableMath.Sin(arc.SweepAngle() / 2)
                    : arc.Radius
                : ((Line)step.Edge.Entity).Length / 2;

        private static double DirectionOf(Step step, double reach) =>
            StartOf(step).AngleTo(PointAlong(step, reach));

        // The point of the step this far from where it starts.
        private static Vector PointAlong(Step step, double reach)
        {
            var start = StartOf(step);
            if (step.Edge.Entity is not Arc arc)
                return start + (StartOf(step.Back) - start) * (reach / step.Edge.Entity.Length);

            var turn = 2 * PortableMath.Asin(reach / (2 * arc.Radius));
            var angle = arc.Center.AngleTo(start) + (arc.IsReversed == step.Forward ? -turn : turn);
            return new Vector(
                arc.Center.X + arc.Radius * PortableMath.Cos(angle),
                arc.Center.Y + arc.Radius * PortableMath.Sin(angle));
        }

        private static Vector StartOf(Step step)
        {
            EntityEndpoints.TryGet(step.Edge.Entity, out var start, out var end);
            return step.Forward ? start : end;
        }

        // A corner come back to closes a loop. A line between two outlines is followed there and
        // back, which closes nothing.
        private static IEnumerable<List<Step>> Loops(List<Step> steps)
        {
            var path = new List<Step>();
            var seen = new Dictionary<int, int>();
            foreach (var step in steps)
            {
                seen[step.From] = path.Count;
                path.Add(step);
                if (!seen.TryGetValue(step.To, out var first))
                    continue;

                var loop = path.GetRange(first, path.Count - first);
                path.RemoveRange(first, path.Count - first);
                foreach (var passed in loop)
                    seen.Remove(passed.From);
                if (loop.Count != 2 || loop[0].Edge != loop[1].Edge)
                    yield return loop;
            }
        }

        private static Shape ToShape(List<Step> outline, bool copy)
        {
            var shape = new Shape();
            foreach (var step in outline)
            {
                var entity = copy ? step.Edge.Entity.Clone() : step.Edge.Entity;
                if (!step.Forward)
                    entity.Reverse();
                shape.Entities.Add(entity);
            }
            shape.UpdateBounds();
            return shape;
        }

        /// <summary>Numbers put together into groups, each known by one of its own.</summary>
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
