using System.Collections.Generic;
using System.Linq;
using OpenNest.Math;

namespace OpenNest.Geometry
{
    /// <summary>
    /// What a picked view is cut from: the drawing's own geometry on it, and what its block
    /// inserts add. An insert often draws over something the drawing cuts already, as the same
    /// edge or as a nut or a stud on its hole; cut as well, it would ruin the part.
    /// </summary>
    public sealed class PickedGeometry
    {
        // Two cuts this close are one: a turned copy in a file rounded to four places is off by
        // up to 0.0002.
        private const double SameCut = 0.0005;

        // But never more than this share of what is compared, or tiny features would run together.
        private const double SameCutShare = 0.05;

        // How many times the size of a hole a symbol drawn on it can be. A larger outline around
        // a small circle is more likely an opening with its center marked.
        private const double LargestSymbol = 5;

        private PickedGeometry(
            DrawingView view,
            List<Entity> entities,
            List<Entity> symbols,
            List<Arc> cornerArcs,
            IReadOnlyCollection<Entity> notCut)
        {
            Entities = [.. entities.Union(cornerArcs)];
            Symbols = symbols;

            // A block's copy of the edge can stand in for the drawing's own.
            var edge = view.Outline.Entities.ToHashSet();
            var isStoodInFor = !edge.IsSubsetOf(entities);
            var open = Geometry.OpenLines.Find(
                view.Outline,
                entities.Where(e => IsCut(e)
                    && !IsBreak(e)
                    && !notCut.Contains(e)
                    && !edge.Contains(e)
                    && !cornerArcs.Contains(e)
                    && !(isStoodInFor && IsRepeated(e, edge))));
            OpenLines = [.. open, .. cornerArcs];
        }

        /// <summary>The part's entities, the drawing's own first.</summary>
        public IReadOnlyList<Entity> Entities { get; }

        /// <summary>
        /// What inserts draw on the part's holes, left out: the drawing's own hole is the one to
        /// cut. Copies of what is cut are not listed.
        /// </summary>
        public IReadOnlyList<Entity> Symbols { get; }

        /// <summary>
        /// Those of <see cref="Entities"/> that are inside the part and close nothing, such as
        /// fold lines and a chamfer's inner line: cut as well, they would leave its outline open.
        /// With them are the arcs that round a corner its outline runs past, which are outside the
        /// part where the corner goes in.
        /// </summary>
        public IReadOnlyList<Entity> OpenLines { get; }

        /// <summary>
        /// The geometry of <paramref name="view"/> from <paramref name="drawn"/>, the drawing's
        /// own entities, and <paramref name="inserts"/>, those of each block insert.
        /// <paramref name="always"/> are drawn entities to keep wherever they are, as a bend's
        /// line is.
        /// </summary>
        public static PickedGeometry Of(
            DrawingView view,
            IEnumerable<Entity> drawn,
            IEnumerable<IReadOnlyList<Entity>> inserts,
            IReadOnlyCollection<Entity> always)
        {
            var all = drawn.ToList();
            var own = all
                .Where(e => always.Contains(e) || DrawingViews.Holds(view, e))
                .ToList();
            var blocks = inserts.ToList();
            var added = blocks
                .Select(insert => insert.Where(e => DrawingViews.Holds(view, e)).ToList())
                .Where(insert => insert.Count > 0)
                .ToList();
            var withOutline = blocks.Where(insert => insert.Any(view.Outline.Entities.Contains));
            var cornerArcs = CornerArcs(view, all.Concat(withOutline.SelectMany(insert => insert)));
            if (added.Count == 0)
                return new PickedGeometry(view, own, [], cornerArcs, always);

            // Only a closed outline of the drawing's settles that a block's is a copy. Loose
            // lines may leave the part open, and a bend's line is not cut.
            var outline = view.Outline.Entities.ToHashSet();
            var cuts = own.Where(e => IsCut(e) && !always.Contains(e)).ToList();
            var firm = Chains(cuts).Where(chain => chain.IsClosed)
                .SelectMany(chain => chain.Entities)
                .Union(cuts.Where(outline.Contains))
                .ToList();
            var loose = Chains(cuts.Except(firm));
            var holes = new HoleFinder(own, added, outline);
            var symbols = new List<Entity>();
            var kept = new List<Entity>(own);

            foreach (var insert in added)
            {
                // A turned insert in a rounded file does not quite close.
                var chains = Chains(insert.Where(IsCut), SameCut);
                var closed = chains.Where(chain => chain.IsClosed).ToList();
                var onHoles = OnHoles(closed, holes, outline);
                var left = onHoles.SelectMany(symbol => symbol.Shape.Entities).ToHashSet();
                if (left.Count > 0 && onHoles.Count == closed.Count)
                    left.UnionWith(chains
                        .Where(chain => onHoles.Exists(symbol => IsAt(chain, symbol.Hole)))
                        .SelectMany(chain => chain.Entities));
                symbols.AddRange(insert.Where(e => left.Contains(e) && !IsRepeated(e, own)));

                // An outline goes whole or stays whole, so that none is left open.
                foreach (var shape in closed.Where(shape => !left.Contains(shape.Entities[0])))
                {
                    left.UnionWith(shape.Entities);
                    if (shape.Entities.TrueForAll(e => IsRepeated(e, firm)))
                        continue;

                    var copies = loose
                        .Where(chain => chain.Entities.TrueForAll(
                            e => IsRepeated(e, shape.Entities)))
                        .ToList();
                    foreach (var copy in copies)
                    {
                        kept.RemoveAll(copy.Entities.Contains);
                        loose.Remove(copy);
                    }
                    kept.AddRange(shape.Entities);
                    firm.AddRange(shape.Entities);
                }

                var before = kept.Count;
                foreach (var entity in insert.Where(e => !left.Contains(e)))
                    if (!IsRepeated(entity, kept))
                        kept.Add(entity);
                loose.AddRange(Chains(kept.Skip(before).Where(IsCut)));
            }

            return new PickedGeometry(view, kept, symbols, cornerArcs, always);
        }

        // Cut with the sharp corner, such an arc would only cut across it.
        private static List<Arc> CornerArcs(DrawingView view, IEnumerable<Entity> drawn)
        {
            var edges = view.Outline.Entities.OfType<Line>().ToList();
            return drawn
                .OfType<Arc>()
                .Where(arc => IsCut(arc)
                    && CornerChange.ToRounded(arc, edges) != null)
                .ToList();
        }

        // Cut open on purpose. A file gives its entities a layer of its own by that name.
        private static bool IsBreak(Entity entity) => string.Equals(
            entity.Layer?.Name,
            SpecialLayers.Break.Name,
            System.StringComparison.OrdinalIgnoreCase);

        // A mark and a cut of the same shape are two things: without the cut, the hole is lost.
        private static bool IsCut(Entity entity) => !SpecialLayers.IsMark(entity.Layer);

        // The insert's outlines drawn on a hole. One smaller than the hole is a symbol only
        // beside one that is not, as a nut's thread is: alone, it may be the real hole inside a
        // circle that only shows something.
        private static List<(Chain Shape, Circle Hole)> OnHoles(
            List<Chain> closed, HoleFinder holes, HashSet<Entity> outline)
        {
            // An insert that draws the part's own edge draws the part, not hardware on it.
            var onHoles = closed
                .Select(shape => (Shape: shape, Hole: holes.Under(shape)))
                .Where(symbol => symbol.Hole != null
                    && symbol.Shape.Size <= LargestSymbol * symbol.Hole.Diameter
                    && !symbol.Shape.Entities.Exists(
                        e => outline.Contains(e) || IsRepeated(e, outline)))
                .ToList();
            var covered = onHoles
                .Where(symbol => symbol.Shape.Size >= symbol.Hole.Diameter - 2 * SameCut)
                .Select(symbol => symbol.Hole)
                .ToHashSet();
            return onHoles.Where(symbol => covered.Contains(symbol.Hole)).ToList();
        }

        // No further from the hole's middle than a symbol reaches, all of it.
        private static bool IsAt(Chain chain, Circle hole) =>
            hole.BoundingBox.Offset((LargestSymbol - 1) * hole.Radius).Contains(chain.Bounds);

        // Finds the holes the drawing itself cuts.
        private sealed class HoleFinder(
            List<Entity> own, List<List<Entity>> inserts, HashSet<Entity> outline)
        {
            private readonly List<Circle> holes = own
                .OfType<Circle>()
                .Where(IsCut)
                .OrderByDescending(circle => circle.Radius)
                .ToList();

            private readonly List<Circle> circles = own
                .Concat(inserts.SelectMany(insert => insert))
                .OfType<Circle>()
                .Where(IsCut)
                .ToList();

            /// <summary>
            /// The hole the shape is drawn around the middle of: the largest, of several around
            /// one middle. Null for none, and when it is drawn around more than one middle.
            /// </summary>
            public Circle Under(Chain shape)
            {
                var around = holes
                    .Where(hole => shape.Bounds.Contains(hole.Center)
                        && shape.Polygon.ContainsPoint(hole.Center)
                        && IsHole(hole))
                    .ToList();
                return around.TrueForAll(hole =>
                    hole.Center.DistanceTo(around[0].Center) <= SameCut)
                    ? around.FirstOrDefault()
                    : null;
            }

            // The part's own edge is none, and neither is a circle that others sit on: that is
            // a bolt circle.
            private bool IsHole(Circle hole) =>
                !outline.Contains(hole)
                && !IsRepeated(hole, outline)
                && !circles.Exists(other => Crosses(hole, other));

            private static bool Crosses(Circle a, Circle b)
            {
                var distance = a.Center.DistanceTo(b.Center);
                return distance > System.Math.Abs(a.Radius - b.Radius) + SameCut
                    && distance < a.Radius + b.Radius - SameCut;
            }
        }

        // Lines and arcs that are joined, or a circle.
        private sealed class Chain(List<Entity> entities, Shape shape, bool isClosed)
        {
            private Polygon polygon;

            public List<Entity> Entities { get; } = entities;

            public bool IsClosed { get; } = isClosed;

            public Box Bounds { get; } = shape.BoundingBox;

            public double Size => System.Math.Max(Bounds.Length, Bounds.Width);

            public Polygon Polygon => polygon ??= shape.ToPolygon();
        }

        // Found on copies, since joining lines into a shape turns them around.
        private static List<Chain> Chains(IEnumerable<Entity> entities, double? gap = null)
        {
            var originals = new Dictionary<Entity, Entity>(ReferenceEqualityComparer.Instance);
            foreach (var entity in entities.Where(e => e is Line or Arc or Circle))
                originals[entity.Clone()] = entity;
            var shapes = ShapeBuilder
                .GetShapes(originals.Keys.ToList(), gap)
                .ToLookup(Encloses);
            Chain ToChain(Shape shape, bool isClosed) =>
                new(shape.Entities.Select(e => originals[e]).ToList(), shape, isClosed);
            return shapes[true].Select(shape => ToChain(shape, true))
                .Concat(Joined(shapes[false].ToList()).Select(shape => ToChain(shape, false)))
                .ToList();
        }

        // A line or an arc and its copy lead back to the start, but close nothing.
        private static bool Encloses(Shape shape) =>
            shape.IsClosed()
            && !(shape.Entities is [var one, var copy]
                && ((one is Line && copy is Line) || IsRepeated(one, [copy])));

        // A shape is followed from the end of its first line only, so what is joined comes in
        // pieces that depend on the order of the file.
        private static List<Shape> Joined(List<Shape> pieces)
        {
            var parents = Enumerable.Range(0, pieces.Count).ToArray();
            int RootOf(int piece)
            {
                while (parents[piece] != piece)
                    piece = parents[piece] = parents[parents[piece]];
                return piece;
            }

            var at = new Dictionary<(double X, double Y), int>();
            for (var i = 0; i < pieces.Count; i++)
                foreach (var cell in pieces[i].Entities.SelectMany(Ends).SelectMany(Cells))
                    if (!at.TryAdd(cell, i))
                        parents[RootOf(i)] = RootOf(at[cell]);

            return Enumerable.Range(0, pieces.Count)
                .GroupBy(RootOf, i => pieces[i])
                .Select(run =>
                {
                    var whole = new Shape();
                    whole.Entities.AddRange(run.SelectMany(piece => piece.Entities));
                    whole.UpdateBounds();
                    return whole;
                })
                .ToList();
        }

        private static IEnumerable<Vector> Ends(Entity entity) =>
            entity switch
            {
                Line line => [line.StartPoint, line.EndPoint],
                Arc arc => [arc.StartPoint(), arc.EndPoint()],
                _ => [],
            };

        // The grid cells within half of SameCut of a point: two ends that close share one.
        private static IEnumerable<(double X, double Y)> Cells(Vector point)
        {
            const double size = 2 * SameCut;
            static IEnumerable<double> Along(double value) =>
                new[] { value - SameCut / 2, value + SameCut / 2 }
                    .Select(edge => System.Math.Floor(edge / size))
                    .Distinct();
            return Along(point.X).SelectMany(x => Along(point.Y).Select(y => (x, y)));
        }

        /// <summary>
        /// Whether <paramref name="others"/> cut, or mark, all of <paramref name="entity"/>
        /// already, in one piece or several.
        /// </summary>
        internal static bool IsRepeated(Entity entity, IEnumerable<Entity> others)
        {
            var size = entity switch
            {
                Line line => line.Length,
                Arc arc => System.Math.Min(arc.Length, arc.Radius),
                Circle circle => circle.Radius,
                _ => 0,
            };
            var tolerance = System.Math.Max(
                Tolerance.Epsilon, System.Math.Min(SameCut, SameCutShare * size));
            var near = entity.BoundingBox.Offset(2 * tolerance);
            var spans = others
                .Where(other => other != entity
                    && IsCut(other) == IsCut(entity)
                    && other.BoundingBox.Intersects(near))
                .SelectMany(other => Along(entity, other, tolerance))
                .OrderBy(span => span.From)
                .ToList();

            // Walks along the entity, from one end to the other.
            var (length, gap) = Round(entity) is { } round
                ? (round.Sweep, tolerance / System.Math.Max(round.Radius, tolerance))
                : (size, tolerance);
            var reached = 0.0;
            foreach (var (from, to) in spans)
            {
                if (from > reached + gap)
                    return false;
                reached = System.Math.Max(reached, to);
                if (reached >= length - gap)
                    return true;
            }
            return false;
        }

        // The stretches of an entity that another runs along: distances from the start of a
        // line, angles from the start of an arc or a circle.
        private static IEnumerable<(double From, double To)> Along(
            Entity entity, Entity other, double tolerance)
        {
            if (entity is Line line && other is Line along)
                return Along(line, along, tolerance);
            if (Round(entity) is not { } a || Round(other) is not { } b
                || a.Center.DistanceTo(b.Center) + System.Math.Abs(a.Radius - b.Radius) > tolerance)
                return [];
            var from = Angle.NormalizeRad(b.Start - a.Start);
            return
            [
                (from, from + b.Sweep),
                (from - Angle.TwoPI, from - Angle.TwoPI + b.Sweep),
            ];
        }

        private static IEnumerable<(double From, double To)> Along(
            Line line, Line other, double tolerance)
        {
            var length = line.Length;
            if (length <= 0)
                yield break;
            var x = (line.EndPoint.X - line.StartPoint.X) / length;
            var y = (line.EndPoint.Y - line.StartPoint.Y) / length;
            (double At, double Off) Seen(Vector point)
            {
                var dx = point.X - line.StartPoint.X;
                var dy = point.Y - line.StartPoint.Y;
                return (dx * x + dy * y, dy * x - dx * y);
            }

            var (start, end) = (Seen(other.StartPoint), Seen(other.EndPoint));
            if (start.At > end.At)
                (start, end) = (end, start);
            var (from, to) = (start.At, end.At);
            if (to <= from)
                yield break;

            // Two lines at a slight angle are one cut only as far as they stay close.
            var slope = (end.Off - start.Off) / (to - from);
            if (System.Math.Abs(slope) * (to - from) > Tolerance.Epsilon)
            {
                var first = from + (-tolerance - start.Off) / slope;
                var second = from + (tolerance - start.Off) / slope;
                from = System.Math.Max(from, System.Math.Min(first, second));
                to = System.Math.Min(to, System.Math.Max(first, second));
            }
            else if (System.Math.Abs(start.Off) > tolerance)
            {
                yield break;
            }

            if (to > from)
                yield return (from, to);
        }

        private static (Vector Center, double Radius, double Start, double Sweep)? Round(
            Entity entity) =>
            entity switch
            {
                Circle circle => (circle.Center, circle.Radius, 0, Angle.TwoPI),
                Arc arc => (
                    arc.Center,
                    arc.Radius,
                    arc.IsReversed ? arc.EndAngle : arc.StartAngle,
                    arc.SweepAngle()),
                _ => null,
            };
    }
}
