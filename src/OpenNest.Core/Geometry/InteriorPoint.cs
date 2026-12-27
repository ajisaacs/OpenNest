using System.Collections.Generic;
using System.Linq;

namespace OpenNest.Geometry
{
    /// <summary>
    /// A point inside a part's material, clear of every boundary, found with a few passes over the
    /// edges: the middle of the widest stretch of material on a horizontal line. A thin ring needs
    /// no more work than a solid part, where a search for the deepest point slows down with the
    /// length of the web.
    /// </summary>
    internal static class InteriorPoint
    {
        /// <summary>Heights of the lines tried, as fractions of the part's height.</summary>
        private static readonly double[] Heights = { 0.5, 0.37, 0.63, 0.21, 0.79, 0.08, 0.92 };

        /// <summary>The first point found in the material of <paramref name="edges"/> (a perimeter
        /// and its cutouts) farther than <paramref name="depth"/> from all of them; null when no
        /// line has one.</summary>
        public static Vector? Find(List<Line> edges, Box bounds, double depth)
        {
            foreach (var height in Heights)
            {
                var point = MiddleOfWidestStretch(edges, bounds.Bottom + bounds.Width * height);
                if (point is { } found && IsClear(found, edges, depth))
                    return found;
            }
            return null;
        }

        private static Vector? MiddleOfWidestStretch(List<Line> edges, double y)
        {
            var crossings = edges
                .Where(edge => edge.StartPoint.Y > y != edge.EndPoint.Y > y)
                .Select(edge => CrossingAt(edge, y))
                .OrderBy(x => x)
                .ToList();
            Vector? middle = null;
            var widest = 0.0;
            // Material lies between each odd crossing and the next.
            for (var i = 0; i + 1 < crossings.Count; i += 2)
            {
                var width = crossings[i + 1] - crossings[i];
                if (width <= widest)
                    continue;
                widest = width;
                middle = new Vector((crossings[i] + crossings[i + 1]) / 2, y);
            }
            return middle;
        }

        private static double CrossingAt(Line edge, double y)
        {
            var run = edge.EndPoint - edge.StartPoint;
            return edge.StartPoint.X + run.X * (y - edge.StartPoint.Y) / run.Y;
        }

        private static bool IsClear(Vector point, List<Line> edges, double depth) =>
            edges.All(edge => edge.ClosestPointTo(point).DistanceTo(point) > depth);
    }
}
