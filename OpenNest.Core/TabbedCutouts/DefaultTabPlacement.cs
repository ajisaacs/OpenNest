using System.Collections.Generic;
using System.Linq;
using OpenNest.Breakoffs;
using OpenNest.Geometry;

namespace OpenNest.TabbedCutouts
{
    /// <summary>
    /// Where a new cutout's tabs start: on straight sides clear of their ends, mirrored across the
    /// hole's long mirror axis, and placed so the slug cannot tip about them. A hole with no
    /// mirror axis is balanced about its long axis instead. Distances are along the contour.
    /// </summary>
    internal sealed class DefaultTabPlacement
    {
        private const double AreaTolerance = 0.0005;
        private const double MirrorTolerance = 5 * TabbedCutoutBuilder.JoinTolerance;
        private const double LevelTolerance = 0.005;
        private const double IsotropyTolerance = 0.001;

        // A straight stretch of the contour, collinear lines joined.
        private readonly record struct Run(double Distance, Vector Start, Vector Direction, double Length);

        private readonly record struct Spot(double Distance, double Along, double Across);

        private readonly TabbedCutoutLayout layout;
        private readonly double tabWidth;
        private readonly List<Run> runs;
        private readonly Vector centroid;
        private readonly double xx, yy, xy;
        private readonly List<Vector> outline;

        private DefaultTabPlacement(TabbedCutoutLayout layout, double tabWidth)
        {
            this.layout = layout;
            this.tabWidth = tabWidth;
            runs = Runs(layout.Loop);
            outline = BreakoffPath.ToPoints(layout.Loop, AreaTolerance);
            (centroid, xx, yy, xy) = Moments(outline);
        }

        // Gap between a tab's center and the end of its straight: a tab width clear of the corner.
        private double EndMargin => 1.5 * tabWidth;

        private double Spacing => tabWidth + System.Math.Max(tabWidth / 2, 2 * TabbedCutoutBuilder.JoinTolerance);

        private bool IsIsotropic =>
            System.Math.Sqrt((xx - yy) * (xx - yy) + 4 * xy * xy) <= IsotropyTolerance * (xx + yy);

        /// <summary>Tab centers, ascending, or null when no placement meets the rules.</summary>
        public static List<double> Find(TabbedCutoutLayout layout, int count, double tabWidth)
        {
            var placement = new DefaultTabPlacement(layout, tabWidth);
            if (!placement.runs.Any(r => r.Length >= 2 * placement.EndMargin))
                return null;

            // A square or hexagon has no long axis; its even spacing is already symmetric.
            if (placement.IsIsotropic)
            {
                var even = layout.EvenTabCenters(count);
                if (even.All(placement.IsClearOfCorners))
                    return even;
            }

            var axes = placement.MirrorAxes();
            if (axes.Count == 0)
                axes.Add(placement.LongAxis());
            return axes.Select(axis => placement.Place(axis, count)).FirstOrDefault(centers => centers != null);
        }

        private bool IsClearOfCorners(double distance) => runs.Any(r =>
        {
            var t = layout.Wrap(distance - r.Distance);
            return t >= EndMargin && t <= r.Length - EndMargin;
        });

        // Tabs for the axis through the centroid in direction `along`: pairs on opposite sides of
        // it, and for an odd count one more on the axis itself.
        private List<double> Place(Vector along, int count)
        {
            var across = new Vector(along.Y, -along.X);
            var low = outline.Min(p => Dot(p - centroid, along));
            var high = outline.Max(p => Dot(p - centroid, along));
            var pairs = count / 2;
            var odd = count % 2 == 1;
            var centers = new List<double>();
            var mean = 0.0;

            if (odd)
            {
                // The end of the axis farthest from the centroid; the lower one on a tie.
                var ends = AxisSpots(along, across);
                if (ends.Count == 0)
                    return null;
                var farthest = ends.Max(s => System.Math.Abs(s.Along));
                var single = ends.Where(s => System.Math.Abs(s.Along) >= farthest - LevelTolerance)
                    .OrderBy(s => s.Along).First();
                centers.Add(single.Distance);
                if (pairs > 0)
                    mean = -single.Along / (2 * pairs);
            }

            var step = (high - low) / (odd ? pairs + 0.5 : System.Math.Max(pairs, 1));
            for (var j = 0; j < pairs; j++)
            {
                var level = mean + (j - (pairs - 1) / 2.0) * step;
                foreach (var side in new[] { 1, -1 })
                {
                    var spot = SideSpot(along, across, side, level);
                    if (spot == null || System.Math.Abs(spot.Value.Along - level) > (high - low) / (4 * pairs))
                        return null;
                    centers.Add(spot.Value.Distance);
                }
            }

            centers = centers.Select(layout.Wrap).OrderBy(c => c).ToList();
            for (var i = 0; i < centers.Count && centers.Count > 1; i++)
            {
                var next = i + 1 < centers.Count ? centers[i + 1] : centers[0] + layout.Length;
                if (next - centers[i] < Spacing)
                    return null;
            }
            return centers;
        }

        // The straight spot on one side of the axis closest to `level` along it, the outermost
        // when several are as close.
        private Spot? SideSpot(Vector along, Vector across, int side, double level)
        {
            Spot? best = null;
            foreach (var run in runs)
            {
                var from = EndMargin;
                var to = run.Length - EndMargin;
                // Keep half a spacing off the axis, so a pair's tabs cannot overlap.
                var offset = side * Dot(run.Start - centroid, across);
                var slope = side * Dot(run.Direction, across);
                if (System.Math.Abs(slope) > 1e-9)
                {
                    var limit = (Spacing / 2 - offset) / slope;
                    if (slope > 0)
                        from = System.Math.Max(from, limit);
                    else
                        to = System.Math.Min(to, limit);
                }
                else if (offset < Spacing / 2)
                    continue;
                if (to < from)
                    continue;

                var rise = Dot(run.Direction, along);
                var t = System.Math.Abs(rise) > 1e-9
                    ? System.Math.Clamp((level - Dot(run.Start - centroid, along)) / rise, from, to)
                    : (from + to) / 2;
                var spot = SpotAt(run, t, along, across);
                if (best == null)
                {
                    best = spot;
                    continue;
                }
                var gap = System.Math.Abs(spot.Along - level) - System.Math.Abs(best.Value.Along - level);
                if (gap < -LevelTolerance
                    || (gap <= LevelTolerance && System.Math.Abs(spot.Across) > System.Math.Abs(best.Value.Across)))
                    best = spot;
            }
            return best;
        }

        // Straight spots where the axis crosses the contour.
        private List<Spot> AxisSpots(Vector along, Vector across)
        {
            var spots = new List<Spot>();
            foreach (var run in runs)
            {
                var slope = Dot(run.Direction, across);
                if (System.Math.Abs(slope) <= 1e-9)
                    continue;
                var t = -Dot(run.Start - centroid, across) / slope;
                if (t >= EndMargin && t <= run.Length - EndMargin)
                    spots.Add(SpotAt(run, t, along, across));
            }
            return spots;
        }

        private Spot SpotAt(Run run, double t, Vector along, Vector across)
        {
            var point = run.Start + run.Direction * t - centroid;
            return new Spot(run.Distance + t, Dot(point, along), Dot(point, across));
        }

        // The hole's mirror axes, longest first and then the most nearly vertical. A mirror axis
        // leaves the contour at a joint or at the middle of an entity, or is a principal axis.
        private List<Vector> MirrorAxes()
        {
            var samples = new List<Vector>();
            var through = new List<Vector> { LongAxis(), new Vector(0, 1), new Vector(1, 0) };
            var walked = 0.0;
            foreach (var e in layout.Loop)
            {
                foreach (var fraction in new[] { 0.0, 0.25, 0.5, 0.75 })
                    samples.Add(layout.PointAt(walked + e.Length * fraction));
                through.Add(layout.PointAt(walked) - centroid);
                through.Add(layout.PointAt(walked + e.Length / 2) - centroid);
                walked += e.Length;
            }

            var axes = new List<Vector>();
            foreach (var direction in through)
            {
                var length = System.Math.Sqrt(Dot(direction, direction));
                if (length <= MirrorTolerance)
                    continue;
                var axis = Upward(new Vector(direction.X / length, direction.Y / length));
                if (axes.All(a => System.Math.Abs(Dot(a, axis)) < 1 - 1e-6) && IsMirrorAxis(axis, samples))
                    axes.Add(axis);
            }

            var tie = IsotropyTolerance * (xx + yy);
            return axes
                .OrderByDescending(a => System.Math.Round(
                    (a.X * a.X * xx + 2 * a.X * a.Y * xy + a.Y * a.Y * yy) / tie))
                .ThenByDescending(a => a.Y)
                .ToList();
        }

        private bool IsMirrorAxis(Vector axis, List<Vector> samples) => samples.All(p =>
        {
            var offset = p - centroid;
            var mirrored = centroid + axis * (2 * Dot(offset, axis)) - offset;
            return layout.PointAt(layout.DistanceOf(mirrored)).DistanceTo(mirrored) <= MirrorTolerance;
        });

        // The direction the hole's area spreads farthest in; vertical when none does.
        private Vector LongAxis()
        {
            if (IsIsotropic)
                return new Vector(0, 1);
            var spread = System.Math.Sqrt((xx - yy) * (xx - yy) + 4 * xy * xy);
            // Both are eigenvectors of the larger moment; take the better conditioned one.
            var axis = xx >= yy
                ? new Vector((xx - yy + spread) / 2, xy)
                : new Vector(xy, (yy - xx + spread) / 2);
            var length = System.Math.Sqrt(Dot(axis, axis));
            return Upward(new Vector(axis.X / length, axis.Y / length));
        }

        private static Vector Upward(Vector v) =>
            v.Y < -1e-9 || (System.Math.Abs(v.Y) <= 1e-9 && v.X < 0) ? new Vector(-v.X, -v.Y) : v;

        private static double Dot(Vector a, Vector b) => a.X * b.X + a.Y * b.Y;

        private static List<Run> Runs(IReadOnlyList<Entity> loop)
        {
            var runs = new List<Run>();
            var walked = 0.0;
            var joined = false;
            foreach (var e in loop)
            {
                if (e is Line line && line.Length > 0)
                {
                    var d = line.EndPoint - line.StartPoint;
                    var direction = new Vector(d.X / line.Length, d.Y / line.Length);
                    if (joined && Collinear(runs[^1].Direction, direction))
                        runs[^1] = runs[^1] with { Length = runs[^1].Length + line.Length };
                    else
                        runs.Add(new Run(walked, line.StartPoint, direction, line.Length));
                    joined = true;
                }
                else
                    joined = false;
                walked += e.Length;
            }

            // A straight side through the contour's start runs from the last entity into the first.
            if (runs.Count > 1 && joined && loop[0] is Line && Collinear(runs[^1].Direction, runs[0].Direction))
            {
                runs[^1] = runs[^1] with { Length = runs[^1].Length + runs[0].Length };
                runs.RemoveAt(0);
            }
            return runs;
        }

        private static bool Collinear(Vector a, Vector b) =>
            Dot(a, b) > 0 && System.Math.Abs(a.X * b.Y - a.Y * b.X) <= 1e-6;

        // Area centroid and second moments about it, per unit area.
        private static (Vector Centroid, double Xx, double Yy, double Xy) Moments(List<Vector> ring)
        {
            var origin = ring[0];
            double area = 0, x = 0, y = 0, xx = 0, yy = 0, xy = 0;
            for (var i = 0; i < ring.Count; i++)
            {
                var a = ring[i] - origin;
                var b = ring[(i + 1) % ring.Count] - origin;
                var cross = a.X * b.Y - b.X * a.Y;
                area += cross / 2;
                x += (a.X + b.X) * cross / 6;
                y += (a.Y + b.Y) * cross / 6;
                xx += (a.X * a.X + a.X * b.X + b.X * b.X) * cross / 12;
                yy += (a.Y * a.Y + a.Y * b.Y + b.Y * b.Y) * cross / 12;
                xy += (a.X * b.Y + 2 * a.X * a.Y + 2 * b.X * b.Y + b.X * a.Y) * cross / 24;
            }

            var cx = x / area;
            var cy = y / area;
            return (new Vector(origin.X + cx, origin.Y + cy),
                xx / area - cx * cx, yy / area - cy * cy, xy / area - cx * cy);
        }
    }
}
