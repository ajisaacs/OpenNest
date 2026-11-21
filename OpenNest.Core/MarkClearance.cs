using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;
using OpenNest.Geometry;

namespace OpenNest
{
    /// <summary>
    /// The room a part's etch marks claim outside its material. A label etched on the sheet beside
    /// a part (pointing at it) is ruined if another part is cut through it, so nesting treats it as
    /// part of that part's footprint: each mark stroke lying wholly off the part, thickened by
    /// <see cref="HalfWidth"/>, is joined to the perimeter by a bridge as narrow as a stroke, giving
    /// one outline. A stroke that touches or crosses the part is a mark on its surface and claims
    /// nothing, even where it runs past the edge: a bend tick may end a hair past the material
    /// (PEP drawings) and must still let the part sit flush to the sheet edge. The marks stay
    /// marks: they are never material for area, cutting, support or posts.
    /// </summary>
    public static class MarkClearance
    {
        /// <summary>Half the width a mark claims; part spacing is kept from its edge.</summary>
        public const double HalfWidth = 0.01;

        private const double FlattenTolerance = 0.001;

        // The perimeter is flattened inside its arcs, so the footprint never reaches past the
        // part; it falls short by at most this, under the spacing slack.
        private const double PerimeterTolerance = 0.0001;

        // Finer than ClipperBridge's: a footprint computed in a part's rotated frame and one
        // computed in its drawing frame and turned must agree well inside the spacing slack.
        private const int Precision = 6;

        // A stroke this close to the perimeter touches the part.
        private const double EdgeSlack = 0.001;

        private const int MaxBridgePasses = 8;

        /// <summary>
        /// The perimeter grown over the mark strokes lying wholly off the part, or null when there
        /// are none.
        /// </summary>
        public static Polygon Outline(Shape perimeter, IEnumerable<Entity> marks)
        {
            var markList = marks as IReadOnlyCollection<Entity> ?? marks.ToList();
            var strokes = new PathsD();
            foreach (var mark in markList)
            {
                var path = StrokeOf(mark);
                if (path != null && path.Count >= 2)
                    strokes.Add(path);
            }
            if (strokes.Count == 0)
                return null;

            var flattened = ClipperBridge.Flatten(perimeter, PerimeterTolerance, circumscribe: false);
            if (flattened.Vertices.Count < 4)
                return null;
            var perimeterPath = ClipperBridge.ToPath(flattened, positive: true);

            // Most marks (bend dashes, numbers on the part) touch it: settled without Clipper.
            var outside = new PathsD(strokes.Where(stroke => Detached(stroke, perimeterPath)));
            if (outside.Count == 0)
                return null;

            var thick = Clipper.InflatePaths(outside, HalfWidth, JoinType.Round, EndType.Round,
                2.0, Precision, FlattenTolerance);
            var outers = Outers(Clipper.Union(new PathsD { perimeterPath }, thick, FillRule.NonZero,
                Precision));

            for (var pass = 0; outers.Count > 1 && pass < MaxBridgePasses; pass++)
            {
                var main = Main(outers, perimeterPath[0]);
                var bridges = new PathsD();
                foreach (var island in outers)
                {
                    if (!ReferenceEquals(island, main))
                        bridges.Add(Bridge(island, main));
                }
                var thickBridges = Clipper.InflatePaths(bridges, HalfWidth, JoinType.Round, EndType.Round,
                    2.0, Precision, FlattenTolerance);
                outers = Outers(Clipper.Union(outers, thickBridges, FillRule.NonZero, Precision));
            }

            // Bridges always join in practice; the hull keeps the result one outline if they do not.
            var outline = outers.Count == 1 ? outers[0] : Hull(outers.SelectMany(p => p));
            var polygon = ClipperBridge.ToPolygon(WithinHull(outline, perimeterPath, outside));
            ClampTo(polygon, Bounds(perimeter, markList));
            return polygon;
        }

        /// <summary>The program's own box: the perimeter and every mark, arcs at their extremes.</summary>
        private static Box Bounds(Shape perimeter, IEnumerable<Entity> marks)
        {
            var box = perimeter.BoundingBox;
            double left = box.Left, right = box.Right, bottom = box.Bottom, top = box.Top;
            foreach (var mark in marks)
            {
                var markBox = mark.BoundingBox;
                left = System.Math.Min(left, markBox.Left);
                right = System.Math.Max(right, markBox.Right);
                bottom = System.Math.Min(bottom, markBox.Bottom);
                top = System.Math.Max(top, markBox.Top);
            }
            return new Box(left, bottom, right - left, top - bottom);
        }

        // Rounding may leave a vertex a hair past the program's box, which engines place by and
        // the work-area check holds to 1e-7.
        private static void ClampTo(Polygon polygon, Box box)
        {
            for (var i = 0; i < polygon.Vertices.Count; i++)
            {
                var v = polygon.Vertices[i];
                polygon.Vertices[i] = new Vector(
                    System.Math.Clamp(v.X, box.Left, box.Right),
                    System.Math.Clamp(v.Y, box.Bottom, box.Top));
            }
            polygon.UpdateBounds();
        }

        /// <summary>
        /// The outline cut back to the convex hull of the perimeter and the marks. Engines keep a
        /// part on the sheet by its program's bounds, which end at the marks' own ends and edges;
        /// a footprint inside that hull stays inside those bounds at every rotation, and the hull
        /// turns with the part, so the footprint is the same whichever frame it is computed in.
        /// </summary>
        private static PathD WithinHull(PathD outline, PathD perimeterPath, PathsD marks)
        {
            var hull = Hull(perimeterPath.Concat(marks.SelectMany(p => p)));
            if (hull.Count < 3)
                return outline;
            var clipped = Outers(Clipper.Intersect(new PathsD { outline }, new PathsD { hull },
                FillRule.NonZero, Precision));
            return clipped.Count == 1 ? clipped[0] : outline;
        }

        private static PathD StrokeOf(Entity mark)
        {
            List<Vector> points;
            switch (mark)
            {
                case Line line:
                    points = new List<Vector> { line.StartPoint, line.EndPoint };
                    break;
                case Arc arc:
                    points = arc.ToPoints(System.Math.Max(2, arc.SegmentsForTolerance(FlattenTolerance)));
                    break;
                case Circle circle:
                    points = circle.ToPoints(System.Math.Max(8, circle.SegmentsForTolerance(FlattenTolerance)));
                    if (points.Count > 0 && points[0].DistanceTo(points[^1]) > 0)
                        points.Add(points[0]);
                    break;
                case Polygon polygon:
                    points = polygon.Vertices;
                    break;
                default:
                    return null;
            }

            var path = new PathD(points.Count);
            foreach (var point in points)
            {
                if (!double.IsFinite(point.X) || !double.IsFinite(point.Y))
                    return null;
                path.Add(new PointD(point.X, point.Y));
            }
            return path;
        }

        /// <summary>
        /// True when no point of <paramref name="stroke"/> is inside the perimeter or within
        /// <see cref="EdgeSlack"/> of it, and no segment crosses it.
        /// </summary>
        private static bool Detached(PathD stroke, PathD perimeter)
        {
            foreach (var point in stroke)
            {
                if (Clipper.PointInPolygon(point, perimeter, Precision) != PointInPolygonResult.IsOutside
                    || DistanceTo(perimeter, point) <= EdgeSlack)
                    return false;
            }

            for (var i = 1; i < stroke.Count; i++)
            {
                for (var j = 0; j < perimeter.Count; j++)
                {
                    if (Crosses(stroke[i - 1], stroke[i], perimeter[j], perimeter[(j + 1) % perimeter.Count]))
                        return false;
                }
            }
            return true;
        }

        private static double DistanceTo(PathD ring, PointD point)
        {
            var best = double.MaxValue;
            for (var i = 0; i < ring.Count; i++)
                best = System.Math.Min(best, Distance(point, ClosestOnSegment(point, ring[i], ring[(i + 1) % ring.Count])));
            return best;
        }

        private static bool Crosses(PointD a, PointD b, PointD c, PointD d)
        {
            var d1 = Cross(c, d, a);
            var d2 = Cross(c, d, b);
            var d3 = Cross(a, b, c);
            var d4 = Cross(a, b, d);
            return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0)) && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0));
        }


        // Holes are dropped: a ring of label strokes encloses no room another part could use.
        private static PathsD Outers(PathsD region) =>
            new PathsD(region.Where(p => p.Count >= 3 && Clipper.IsPositive(p)));

        private static PathD Main(PathsD outers, PointD perimeterPoint)
        {
            foreach (var outer in outers)
            {
                if (Clipper.PointInPolygon(perimeterPoint, outer, Precision) != PointInPolygonResult.IsOutside)
                    return outer;
            }
            return outers.OrderByDescending(p => System.Math.Abs(Clipper.Area(p))).First();
        }

        /// <summary>The shortest segment from <paramref name="island"/> to <paramref name="main"/>.</summary>
        private static PathD Bridge(PathD island, PathD main)
        {
            var best = double.MaxValue;
            PointD from = default, to = default;
            Closest(island, main, ref best, ref from, ref to);
            Closest(main, island, ref best, ref to, ref from);
            return new PathD { from, to };
        }

        private static void Closest(PathD points, PathD edges, ref double best, ref PointD from, ref PointD to)
        {
            foreach (var point in points)
            {
                for (var i = 0; i < edges.Count; i++)
                {
                    var onEdge = ClosestOnSegment(point, edges[i], edges[(i + 1) % edges.Count]);
                    var distance = Distance(point, onEdge);
                    if (distance < best)
                    {
                        best = distance;
                        from = point;
                        to = onEdge;
                    }
                }
            }
        }

        private static PointD ClosestOnSegment(PointD p, PointD a, PointD b)
        {
            var dx = b.x - a.x;
            var dy = b.y - a.y;
            var lengthSquared = dx * dx + dy * dy;
            if (lengthSquared <= 0)
                return a;
            var t = ((p.x - a.x) * dx + (p.y - a.y) * dy) / lengthSquared;
            t = System.Math.Clamp(t, 0, 1);
            return new PointD(a.x + t * dx, a.y + t * dy);
        }

        private static double Distance(PointD a, PointD b)
        {
            var dx = b.x - a.x;
            var dy = b.y - a.y;
            return System.Math.Sqrt(dx * dx + dy * dy);
        }

        /// <summary>Convex hull (monotone chain), counterclockwise.</summary>
        private static PathD Hull(IEnumerable<PointD> source)
        {
            var points = source.Distinct().OrderBy(p => p.x).ThenBy(p => p.y).ToList();
            if (points.Count < 3)
                return new PathD(points);

            var hull = new PathD();
            for (var pass = 0; pass < 2; pass++)
            {
                var start = hull.Count;
                foreach (var point in points)
                {
                    while (hull.Count >= start + 2 && Cross(hull[^2], hull[^1], point) <= 0)
                        hull.RemoveAt(hull.Count - 1);
                    hull.Add(point);
                }
                hull.RemoveAt(hull.Count - 1);
                points.Reverse();
            }
            return hull;
        }

        private static double Cross(PointD o, PointD a, PointD b) =>
            (a.x - o.x) * (b.y - o.y) - (a.y - o.y) * (b.x - o.x);
    }
}
