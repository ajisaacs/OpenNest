using System.Collections.Generic;
using Clipper2Lib;
using OpenNest.Geometry;

namespace OpenNest.Engine.BestFit
{
    /// <summary>
    /// Finds where a pair is tightest among the positions part 2 can touch part 1 in, whatever
    /// direction it has to arrive from. Straight pushes along the axes miss a pair whose parts
    /// hook into each other at an angle (two crescents, say). The no-fit polygon of the two
    /// spacing outlines traces every position part 2 can reach; the positions along it where
    /// the pair's bounding rectangle is locally smallest are the seeds. Seeds are approximate
    /// and sit just clear of contact: the caller closes each one with an exact slide along
    /// its direction.
    /// </summary>
    internal static class ContactLoop
    {
        /// <summary>
        /// Most vertices an outline may have. The no-fit polygon costs the product of the two
        /// counts, and the outlines only have to find the seeds, so they are simplified until
        /// they fit.
        /// </summary>
        private const int MaxVertices = 48;

        /// <summary>Chord tolerance of the outline before it is simplified, and the first
        /// simplification tolerance, as fractions of the part's longer side.</summary>
        private const double RelativeChordTolerance = 0.0005;

        private const double RelativeSimplifyTolerance = 0.002;

        /// <summary>
        /// Growth of both outlines past what flattening and simplifying can cut off, so
        /// Clipper's rounding cannot put a seed inside the spacing, where a slide has no
        /// defined answer.
        /// </summary>
        private const double Margin = 0.001;

        /// <summary>Seeds are the tightest position within this many steps along the loop.</summary>
        private const double WindowSteps = 4;

        /// <summary>
        /// Seeds as offsets of part 2, each with the unit direction that closes it onto part 1.
        /// </summary>
        public static List<SlideOffset> Seeds(
            List<Entity> part1Entities,
            List<Entity> part2Entities,
            double stepSize
        )
        {
            var seeds = new List<SlideOffset>();
            var window = stepSize * WindowSteps;
            var stationary = Outline(part1Entities);
            var moving = Outline(part2Entities);

            if (stationary == null || moving == null || window <= 0)
                return seeds;

            var loops = NoFitPolygon.Compute(stationary, moving);
            var stationaryHull = Hull(stationary);
            var movingHull = Hull(moving);

            // Only the outer loop: positions part 2 can reach from outside. Clipper returns it
            // positive, so the forbidden region is on the left of every edge. Holes are left
            // out because rounding leaves hairline ones that are not positions at all.
            PathD outer = null;
            var outerArea = 0.0;

            foreach (var loop in loops)
            {
                var area = Clipper.Area(loop);

                if (area > outerArea)
                {
                    outer = loop;
                    outerArea = area;
                }
            }

            if (outer != null)
                AddSeeds(seeds, outer, stationaryHull, movingHull, window);

            return seeds;
        }

        private static void AddSeeds(
            List<SlideOffset> seeds,
            PathD loop,
            List<Vector> stationaryHull,
            List<Vector> movingHull,
            double window
        )
        {
            var n = loop.Count;

            if (n < 3)
                return;

            var areas = new double[n];
            // Distance along the loop from vertex 0 to vertex i; lengths[n] closes the loop.
            var lengths = new double[n + 1];
            var points = new List<Vector>(stationaryHull.Count + movingHull.Count);

            for (var i = 0; i < n; i++)
            {
                points.Clear();
                points.AddRange(stationaryHull);

                foreach (var v in movingHull)
                    points.Add(new Vector(v.X + loop[i].x, v.Y + loop[i].y));

                areas[i] = RotatingCalipers.MinimumBoundingRectangle(ConvexHull.Compute(points)).Area;

                var next = loop[(i + 1) % n];
                var dx = next.x - loop[i].x;
                var dy = next.y - loop[i].y;
                lengths[i + 1] = lengths[i] + System.Math.Sqrt(dx * dx + dy * dy);
            }

            for (var i = 0; i < n; i++)
            {
                if (!IsTightestWithin(areas, lengths, i, window))
                    continue;

                if (TryInward(loop, i, out var dirX, out var dirY))
                    seeds.Add(new SlideOffset(loop[i].x, loop[i].y, dirX, dirY));
            }
        }

        /// <summary>
        /// True when no vertex within <paramref name="window"/> along the loop, either way, gives
        /// a smaller pair. An exact tie goes to the earlier vertex, so a flat stretch gives one seed.
        /// </summary>
        private static bool IsTightestWithin(double[] areas, double[] lengths, int index, double window)
        {
            var n = areas.Length;
            var total = lengths[n];

            for (var step = 1; step < n; step++)
            {
                var j = (index + step) % n;
                var along = lengths[j] - lengths[index];

                if (along < 0)
                    along += total;

                if (along > window)
                    break;

                if (areas[j] < areas[index] || (areas[j] == areas[index] && j < index))
                    return false;
            }

            for (var step = 1; step < n; step++)
            {
                var j = (index - step + n) % n;
                var along = lengths[index] - lengths[j];

                if (along < 0)
                    along += total;

                if (along > window)
                    break;

                if (areas[j] < areas[index] || (areas[j] == areas[index] && j < index))
                    return false;
            }

            return true;
        }

        /// <summary>
        /// The direction into the forbidden region at a vertex: between the left normals of its
        /// two edges, so a seed in a notch heads for the notch's tip.
        /// </summary>
        private static bool TryInward(PathD loop, int index, out double dirX, out double dirY)
        {
            var n = loop.Count;
            var previous = loop[(index - 1 + n) % n];
            var current = loop[index];
            var next = loop[(index + 1) % n];

            dirX = 0;
            dirY = 0;

            if (!TryLeftNormal(previous, current, out var ax, out var ay)
                || !TryLeftNormal(current, next, out var bx, out var by))
                return false;

            var x = ax + bx;
            var y = ay + by;
            var length = System.Math.Sqrt(x * x + y * y);

            // Edges that double back have no direction between them; either normal will do.
            if (length < 1e-9)
            {
                dirX = ax;
                dirY = ay;
                return true;
            }

            dirX = x / length;
            dirY = y / length;
            return true;
        }

        private static bool TryLeftNormal(PointD from, PointD to, out double x, out double y)
        {
            var dx = to.x - from.x;
            var dy = to.y - from.y;
            var length = System.Math.Sqrt(dx * dx + dy * dy);

            x = 0;
            y = 0;

            if (length < 1e-12)
                return false;

            x = -dy / length;
            y = dx / length;
            return true;
        }

        /// <summary>
        /// A polygon of at most <see cref="MaxVertices"/> vertices that contains the shape.
        /// The flattened shape is grown by more than flattening and simplifying can cut off,
        /// then simplified, with a coarser tolerance each time it still has too many vertices.
        /// </summary>
        private static Polygon Outline(List<Entity> entities)
        {
            if (entities == null || entities.Count == 0)
                return null;

            var shape = new Shape();
            shape.Entities.AddRange(entities);
            shape.UpdateBounds();

            var box = shape.BoundingBox;
            var size = System.Math.Max(box.Width, box.Length);

            if (size <= 0)
                return null;

            var chord = RelativeChordTolerance * size;
            var flat = shape.ToPolygonWithTolerance(chord);

            if (flat == null || flat.Vertices.Count < 3)
                return null;

            for (var simplify = RelativeSimplifyTolerance * size; ; simplify *= 2)
            {
                var grown = ClipperBridge.OffsetMiter(flat, chord + simplify + Margin);

                if (grown == null)
                    return null;

                var path = Clipper.SimplifyPath(
                    ClipperBridge.ToPath(grown, positive: true),
                    simplify,
                    true
                );

                if (path.Count < 3)
                    return null;

                if (path.Count <= MaxVertices)
                    return ClipperBridge.ToPolygon(path);
            }
        }

        private static List<Vector> Hull(Polygon polygon)
        {
            var hull = ConvexHull.Compute(polygon.Vertices).Vertices;
            var count = hull.Count;

            if (count > 1 && hull[0].X == hull[count - 1].X && hull[0].Y == hull[count - 1].Y)
                count--;

            return hull.GetRange(0, count);
        }
    }
}
