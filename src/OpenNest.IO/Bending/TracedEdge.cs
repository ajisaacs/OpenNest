using System.Collections.Generic;
using System.Linq;
using OpenNest.Geometry;

namespace OpenNest.IO.Bending
{
    /// <summary>
    /// Finds center lines and arcs drawn over a cut edge, such as a sketch left on the outline.
    /// They are not bends, since a bend crosses material and never runs along an edge, and not
    /// cuts, since the edge under them already is one.
    /// </summary>
    internal static class TracedEdge
    {
        // How far an edge may sit from the line and still be under it.
        private const double OffsetTolerance = 0.001;

        // The most of the line that may run past the edges under it: a sketch corner and the
        // edge's own end differ by a few thousandths where the outline is filleted.
        private const double MaxUncovered = 0.01;

        /// <summary>
        /// Whether <paramref name="edges"/>, together, lie under the whole line from
        /// <paramref name="start"/> to <paramref name="end"/>.
        /// </summary>
        public static bool Covers(IReadOnlyList<Line> edges, Vector start, Vector end)
        {
            var length = start.DistanceTo(end);
            if (length <= MaxUncovered)
                return false;

            var direction = (end - start) / length;
            var spans = edges
                .Where(edge => IsUnder(edge, start, direction))
                .Select(edge => SpanAlong(edge, start, direction))
                .OrderBy(span => span.From);

            var uncovered = 0.0;
            var reached = 0.0;
            foreach (var (from, to) in spans)
            {
                uncovered += System.Math.Max(0, System.Math.Min(from, length) - reached);
                reached = System.Math.Clamp(to, reached, length);
            }

            return uncovered + length - reached <= MaxUncovered;
        }

        /// <summary>
        /// Whether one of <paramref name="edges"/> lies under the whole of
        /// <paramref name="arc"/>.
        /// </summary>
        public static bool Covers(IReadOnlyList<Arc> edges, Arc arc) =>
            edges.Any(edge =>
                IsOn(edge, arc.StartPoint())
                && IsOn(edge, arc.MidPoint())
                && IsOn(edge, arc.EndPoint()));

        private static bool IsOn(Arc edge, Vector point) =>
            edge.ClosestPointTo(point).DistanceTo(point) <= OffsetTolerance;

        private static bool IsUnder(Line edge, Vector start, Vector direction) =>
            Offset(edge.StartPoint - start, direction) <= OffsetTolerance
            && Offset(edge.EndPoint - start, direction) <= OffsetTolerance;

        // The distance of a point from the line through the origin along direction.
        private static double Offset(Vector point, Vector direction) =>
            System.Math.Abs(point.X * direction.Y - point.Y * direction.X);

        private static (double From, double To) SpanAlong(Line edge, Vector start, Vector direction)
        {
            var first = (edge.StartPoint - start).DotProduct(direction);
            var second = (edge.EndPoint - start).DotProduct(direction);
            return first < second ? (first, second) : (second, first);
        }
    }
}
