using System.Collections.Generic;
using System.Runtime.CompilerServices;
using OpenNest.Geometry;

[assembly: InternalsVisibleTo("OpenNest.Tests")]

namespace OpenNest.Posts.HyperthermPhoenix
{
    /// <summary>
    /// One posted cut as the retract planner sees it: where it pierces and ends, and the path it
    /// cuts as a polyline (a closed contour's path is closed back to its first point).
    /// </summary>
    internal sealed class PhoenixCutPath
    {
        public PhoenixCutPath(Vector pierce, Vector end, IReadOnlyList<Vector> path,
            bool isCutOff = false, bool isOpen = false)
        {
            Pierce = pierce;
            End = end;
            Path = path ?? new List<Vector>();
            IsCutOff = isCutOff;
            IsOpen = isOpen;
        }

        public Vector Pierce { get; }

        public Vector End { get; }

        public IReadOnlyList<Vector> Path { get; }

        public bool IsCutOff { get; }

        public bool IsOpen { get; }
    }

    /// <summary>
    /// Decides after which cuts <c>M08 RT</c> (retract only to the transfer height) may be
    /// written: not after the last cut, not when this cut or the next is a cut-off, and not when
    /// the straight rapid to the next pierce crosses a contour already cut. The cut's own path
    /// does not count, since the rapid starts on it.
    /// </summary>
    internal static class PhoenixRetractPlanner
    {
        /// <summary>For each cut in posting order, whether <c>M08 RT</c> may end it.</summary>
        public static IReadOnlyList<bool> Plan(IReadOnlyList<PhoenixCutPath> cuts)
        {
            var result = new bool[cuts.Count];
            for (var i = 0; i + 1 < cuts.Count; i++)
            {
                var cut = cuts[i];
                var next = cuts[i + 1];
                if (cut.IsCutOff || next.IsCutOff)
                    continue;

                var rapid = new Line(cut.End, next.Pierce);
                result[i] = !CrossesAny(rapid, cuts, i);
            }
            return result;
        }

        private static bool CrossesAny(Line rapid, IReadOnlyList<PhoenixCutPath> cuts, int count)
        {
            if (rapid.StartPoint.DistanceTo(rapid.EndPoint) <= OpenNest.Math.Tolerance.Epsilon)
                return false;
            for (var k = 0; k < count; k++)
            {
                foreach (var segment in Segments(cuts[k]))
                {
                    if (rapid.Intersects(segment))
                        return true;
                }
            }
            return false;
        }

        private static IEnumerable<Line> Segments(PhoenixCutPath cut)
        {
            var path = cut.Path;
            for (var i = 0; i + 1 < path.Count; i++)
                yield return new Line(path[i], path[i + 1]);
            if (!cut.IsOpen && path.Count > 2
                && path[0].DistanceTo(path[path.Count - 1]) > OpenNest.Math.Tolerance.Epsilon)
                yield return new Line(path[path.Count - 1], path[0]);
        }
    }
}
