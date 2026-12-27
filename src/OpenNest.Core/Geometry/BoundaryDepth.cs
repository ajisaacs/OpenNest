using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenNest.Geometry
{
    /// <summary>
    /// Whether an edge runs deeper than a given depth into a material region, measured to the
    /// region's nearest boundary. The points of a line within that depth of one boundary segment
    /// form a single stretch, so what is left of the edge between those stretches is deeper than
    /// the depth over its whole length: one point of each remainder decides it. Nothing is
    /// sampled or rounded.
    /// </summary>
    internal static class BoundaryDepth
    {
        /// <summary>A stretch of an edge, as fractions of its length.</summary>
        private readonly record struct Stretch(double Start, double End)
        {
            public bool IsEmpty => !(Start <= End);

            public Stretch And(Stretch other) =>
                new(System.Math.Max(Start, other.Start), System.Math.Min(End, other.End));

            public Stretch Joined(Stretch other)
            {
                if (IsEmpty)
                    return other;
                return other.IsEmpty
                    ? this
                    : new(System.Math.Min(Start, other.Start), System.Math.Max(End, other.End));
            }
        }

        private static readonly Stretch Whole = new(0, 1);
        private static readonly Stretch None = new(1, 0);

        /// <summary>True when a point of <paramref name="edge"/> lies in the material farther than
        /// <paramref name="depth"/> from every line of its <paramref name="boundary"/>.</summary>
        public static bool Exceeds(Line edge, List<Line> boundary, double depth,
            Func<Vector, bool> inMaterial)
        {
            var start = edge.StartPoint;
            var run = edge.EndPoint - start;
            if (run.DotProduct(run) == 0)
                return false;

            var near = boundary
                .Where(line => BoundsMeet(edge, line, depth))
                .Select(line => Within(start, run, line, depth))
                .Where(stretch => !stretch.IsEmpty)
                .OrderBy(stretch => stretch.Start);
            var reached = 0.0;
            foreach (var stretch in near)
            {
                if (stretch.Start > reached && IsInside(reached, stretch.Start))
                    return true;
                reached = System.Math.Max(reached, stretch.End);
            }
            return reached < 1 && IsInside(reached, 1);

            bool IsInside(double from, double to) => inMaterial(start + run * ((from + to) / 2));
        }

        private static bool BoundsMeet(Line a, Line b, double margin) =>
            RangesMeet(a.StartPoint.X, a.EndPoint.X, b.StartPoint.X, b.EndPoint.X, margin)
            && RangesMeet(a.StartPoint.Y, a.EndPoint.Y, b.StartPoint.Y, b.EndPoint.Y, margin);

        private static bool RangesMeet(double a1, double a2, double b1, double b2, double margin) =>
            System.Math.Min(a1, a2) <= System.Math.Max(b1, b2) + margin
            && System.Math.Min(b1, b2) <= System.Math.Max(a1, a2) + margin;

        /// <summary>The stretch of the edge within <paramref name="depth"/> of a segment: that
        /// near either end point, joined with that beside the segment.</summary>
        private static Stretch Within(Vector start, Vector run, Line segment, double depth)
        {
            var near = NearPoint(start, run, segment.StartPoint, depth)
                .Joined(NearPoint(start, run, segment.EndPoint, depth));
            var along = segment.EndPoint - segment.StartPoint;
            var length = System.Math.Sqrt(along.DotProduct(along));
            if (length == 0)
                return near;

            var direction = along / length;
            var normal = new Vector(-direction.Y, direction.X);
            var offset = start - segment.StartPoint;
            var beside = Whole
                .And(Between(offset.DotProduct(direction), run.DotProduct(direction), 0, length))
                .And(Between(offset.DotProduct(normal), run.DotProduct(normal), -depth, depth));
            return near.Joined(beside);
        }

        /// <summary>Where <c>value + t * rate</c> lies from low to high.</summary>
        private static Stretch Between(double value, double rate, double low, double high)
        {
            if (rate == 0)
                return value >= low && value <= high ? Whole : None;
            var first = (low - value) / rate;
            var second = (high - value) / rate;
            return new(System.Math.Min(first, second), System.Math.Max(first, second));
        }

        private static Stretch NearPoint(Vector start, Vector run, Vector point, double depth)
        {
            var offset = start - point;
            var a = run.DotProduct(run);
            var b = offset.DotProduct(run);
            var c = offset.DotProduct(offset) - depth * depth;
            var discriminant = b * b - a * c;
            if (discriminant < 0)
                return None;
            var root = System.Math.Sqrt(discriminant);
            return Whole.And(new((-b - root) / a, (-b + root) / a));
        }
    }
}
