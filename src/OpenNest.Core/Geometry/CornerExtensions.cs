using System.Collections.Generic;
using System.Linq;
using OpenNest.Math;

namespace OpenNest.Geometry
{
    /// <summary>
    /// A rounded corner whose edges a drawing also extends to the sharp corner they would meet
    /// in, as CAD does to have a point to dimension from: from each end of the arc, a short line
    /// carries the edge on.
    /// </summary>
    /// <param name="Sharp">Where the two extensions meet.</param>
    /// <param name="ArcStart">Where the arc starts and one extension does.</param>
    /// <param name="ArcEnd">Where the arc ends and the other extension starts.</param>
    public readonly record struct ExtendedCorner(Vector Sharp, Vector ArcStart, Vector ArcEnd);

    /// <summary>
    /// Takes the extensions of rounded corners off the edges they continue. Joined to an edge, an
    /// extension carries it past the arc, and the part's outline runs through the sharp corner.
    /// </summary>
    public static class CornerExtensions
    {
        /// <summary>
        /// The corners that <paramref name="arcs"/> round and <paramref name="lines"/> extend.
        /// The lines must be as the file draws them: once joined, an extension cannot be told
        /// from an edge that really ends in the sharp corner.
        /// </summary>
        public static List<ExtendedCorner> Find(IEnumerable<Line> lines, IEnumerable<Arc> arcs)
        {
            var ends = new LineEnds(lines);
            return arcs
                .Select(arc => FindAt(arc, ends))
                .OfType<ExtendedCorner>()
                .ToList();
        }

        /// <summary>
        /// Shortens each of <paramref name="lines"/> that runs past an arc to one of the sharp
        /// <paramref name="corners"/>, so that it ends at the arc. Returns the lines that are
        /// extensions and nothing else, as those of another layer than their edge stay.
        /// </summary>
        public static List<Line> Trim(
            IReadOnlyCollection<Line> lines, IEnumerable<ExtendedCorner> corners)
        {
            var extensions = new List<Line>();
            foreach (var corner in corners)
            {
                foreach (var arcEnd in new[] { corner.ArcStart, corner.ArcEnd })
                {
                    foreach (var line in lines.Where(line => EndsAt(line, corner.Sharp)))
                    {
                        if (EndsAt(line, arcEnd))
                            extensions.Add(line);
                        else if (IsSame(line.ClosestPointTo(arcEnd), arcEnd))
                            MoveEnd(line, corner.Sharp, arcEnd);
                    }
                }
            }
            return extensions;
        }

        private static ExtendedCorner? FindAt(Arc arc, LineEnds ends)
        {
            var (start, end) = (arc.StartPoint(), arc.EndPoint());
            foreach (var extension in ends.At(start).Where(line => IsExtension(line, arc, ends)))
            {
                var sharp = extension.To;
                var meets = ends.At(end).Any(line =>
                    IsSame(line.To, sharp) && IsExtension(line, arc, ends));

                // A third line there makes the sharp corner part of what is drawn.
                var isOnlyExtended = ends.At(sharp).All(line =>
                    IsSame(line.To, start) || IsSame(line.To, end));
                if (meets && isOnlyExtended)
                    return new ExtendedCorner(sharp, start, end);
            }
            return null;
        }

        // Tangent to the arc where it ends, and carrying on an edge that comes the other way. The
        // arc rounds edges of its own layer: one on another may only show something.
        private static bool IsExtension(LineEnd extension, Arc arc, LineEnds ends)
        {
            var (from, to) = (extension.From, extension.To);
            return System.Math.Abs(Dot(to - from, from - arc.Center))
                    <= Tolerance.ChainTolerance * arc.Radius
                && ends.At(from).Any(edge => edge.Layer == arc.Layer?.Name && Continues(edge, to));
        }

        // Whether the edge, followed from its far end, goes on to the point in a straight line.
        private static bool Continues(LineEnd edge, Vector point)
        {
            var (back, on) = (edge.To - edge.From, point - edge.From);
            return Dot(back, on) < 0
                && System.Math.Abs(back.X * on.Y - back.Y * on.X)
                    <= Tolerance.ChainTolerance * edge.From.DistanceTo(edge.To);
        }

        private static void MoveEnd(Line line, Vector from, Vector to)
        {
            if (IsSame(line.StartPoint, from))
                line.StartPoint = to;
            else
                line.EndPoint = to;
        }

        private static bool EndsAt(Line line, Vector point) =>
            IsSame(line.StartPoint, point) || IsSame(line.EndPoint, point);

        private static bool IsSame(Vector a, Vector b) =>
            a.DistanceTo(b) <= Tolerance.ChainTolerance;

        private static double Dot(Vector a, Vector b) => a.X * b.X + a.Y * b.Y;

        /// <summary>A line seen from one of its ends.</summary>
        private readonly record struct LineEnd(Vector From, Vector To, string Layer);

        private sealed class LineEnds
        {
            private readonly List<LineEnd> byX;
            private readonly List<double> xs;

            public LineEnds(IEnumerable<Line> lines)
            {
                // A line of no size, left where a sketch had a point, leads nowhere.
                byX = lines
                    .Where(line => !IsSame(line.StartPoint, line.EndPoint))
                    .SelectMany(line => new[]
                    {
                        new LineEnd(line.StartPoint, line.EndPoint, line.Layer?.Name),
                        new LineEnd(line.EndPoint, line.StartPoint, line.Layer?.Name),
                    })
                    .OrderBy(end => end.From.X)
                    .ToList();
                xs = byX.Select(end => end.From.X).ToList();
            }

            /// <summary>The lines with an end at the point, each seen from there.</summary>
            public IEnumerable<LineEnd> At(Vector point)
            {
                for (var i = FirstFrom(point.X - Tolerance.ChainTolerance);
                    i < byX.Count && xs[i] <= point.X + Tolerance.ChainTolerance; i++)
                    if (IsSame(byX[i].From, point))
                        yield return byX[i];
            }

            private int FirstFrom(double x)
            {
                var i = xs.BinarySearch(x);
                if (i < 0)
                    return ~i;
                while (i > 0 && xs[i - 1] == x)
                    i--;
                return i;
            }
        }
    }
}
