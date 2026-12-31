using System.Collections.Generic;
using System.Linq;
using OpenNest.Geometry;

namespace OpenNest.Symmetry
{
    /// <summary>
    /// A part's cut geometry, ready to be compared with its mirror image. The entities are filed
    /// by grid cell so that a part with thousands of holes is compared quickly.
    /// </summary>
    internal sealed class MirrorOutline
    {
        private readonly List<Vector> points;
        private readonly Dictionary<(long, long), HashSet<Entity>> cells = new();
        private readonly double cellSize;
        private readonly double repeatDistance;

        /// <param name="detail">How many cells fit in the part's radius.</param>
        /// <param name="repeatDistance">Edges this close along each other are one edge.</param>
        public MirrorOutline(List<Entity> entities, int detail, double repeatDistance)
        {
            this.repeatDistance = repeatDistance;
            var bounds = entities.GetBoundingBox();
            var halfDiagonal = new Vector(bounds.Length, bounds.Width).DistanceTo(Vector.Zero) / 2;
            cellSize = halfDiagonal / detail;

            var samples = CurveSampler.Sample(entities, cellSize);
            foreach (var sample in samples)
                File(sample);
            Center = Centroid(CountOnce(samples));

            // Corners first: they are the quickest to show that a line does not mirror the part.
            points = entities
                .SelectMany(entity => new[]
                {
                    CurveSampler.PointAt(entity, 0), CurveSampler.PointAt(entity, 1),
                })
                .Concat(samples.Select(sample => sample.Point))
                .ToList();
            Radius = points.Max(point => point.DistanceTo(Center));
        }

        /// <summary>The middle of the cut length, which every line of symmetry crosses.</summary>
        public Vector Center { get; }

        /// <summary>The distance from the center to the farthest point.</summary>
        public double Radius { get; }

        /// <summary>
        /// Whether every edge has its mirror image across the line through the center at the angle.
        /// Mirroring twice changes nothing, so checking one way checks both.
        /// </summary>
        public bool MirrorsAcross(double angle, double tolerance)
        {
            var mirror = new Mirror(Center, angle);
            return points.TrueForAll(point => IsOnEdge(mirror.Map(point), tolerance));
        }

        /// <summary>The line at the angle, across the part and past it by the overhang.</summary>
        public Line LineAcross(double angle, double overhang)
        {
            var mirror = new Mirror(Center, angle);
            var along = points.Select(mirror.Along).ToList();
            return new Line(
                mirror.PointAlong(along.Min() - overhang),
                mirror.PointAlong(along.Max() + overhang));
        }

        /// <summary>
        /// The samples with their length shared among the edges lying there. An edge drawn twice,
        /// even in part or a hair off, would otherwise pull the center to its side.
        /// </summary>
        public List<CurveSample> CountOnce(List<CurveSample> samples) =>
            samples
                .Select(sample => sample with { Length = sample.Length / EdgesAlong(sample) })
                .ToList();

        private int EdgesAlong(CurveSample sample) =>
            1 + EdgesNear(sample.Point)
                .Where(edge => !ReferenceEquals(edge, sample.Entity))
                .Distinct()
                .Count(edge =>
                    RunsPast(edge, sample.Point) && IsNear(edge, sample.Beside, repeatDistance));

        // The next edge of an outline is close too, but only at its end. One that crosses is close
        // only at the crossing, which the point beside tells.
        private bool RunsPast(Entity edge, Vector point)
        {
            var closest = edge.ClosestPointTo(point);
            if (closest.DistanceTo(point) > repeatDistance)
                return false;
            return edge is Circle
                || (closest != CurveSampler.PointAt(edge, 0)
                    && closest != CurveSampler.PointAt(edge, 1));
        }

        private static Vector Centroid(List<CurveSample> samples)
        {
            var sum = Vector.Zero;
            foreach (var sample in samples)
                sum += sample.Point * sample.Length;
            return sum / samples.Sum(sample => sample.Length);
        }

        private void File(CurveSample sample)
        {
            var cell = CellOf(sample.Point);
            if (!cells.TryGetValue(cell, out var entities))
                cells[cell] = entities = new HashSet<Entity>(ReferenceEqualityComparer.Instance);
            entities.Add(sample.Entity);
        }

        private bool IsOnEdge(Vector point, double tolerance) =>
            EdgesNear(point).Any(edge => IsNear(edge, point, tolerance));

        // Samples are less than a cell apart, so an edge this close is filed here or next door.
        // An edge can come up more than once.
        private IEnumerable<Entity> EdgesNear(Vector point)
        {
            var (column, row) = CellOf(point);
            for (var x = column - 1; x <= column + 1; x++)
            {
                for (var y = row - 1; y <= row + 1; y++)
                {
                    if (!cells.TryGetValue((x, y), out var entities))
                        continue;
                    foreach (var entity in entities)
                        yield return entity;
                }
            }
        }

        private static bool IsNear(Entity edge, Vector point, double tolerance) =>
            edge.ClosestPointTo(point).DistanceTo(point) <= tolerance;

        private (long, long) CellOf(Vector point) => (
            (long)System.Math.Floor(point.X / cellSize),
            (long)System.Math.Floor(point.Y / cellSize));
    }
}
