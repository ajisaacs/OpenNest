using System.Collections.Generic;
using OpenNest.Geometry;

namespace OpenNest.CNC.Posting;

/// <summary>
/// One cut path as <see cref="SeparateOutlines"/> reads it: its points without lead moves, arcs
/// in steps of <see cref="SeparateOutlines.ArcStep"/> or less, and whether it returns to its start.
/// </summary>
public sealed record OutlinePath(List<Vector> Points, bool Closed);

/// <summary>
/// Finds the outlines a part has besides its largest: a drawing of two separate pieces has two
/// outsides, and only an outline inside another one is a hole.
/// </summary>
public static class SeparateOutlines
{
    /// <summary>The largest arc step, in radians, that keeps a hole near a round edge inside it.</summary>
    public const double ArcStep = System.Math.PI / 180;

    /// <summary>
    /// For each path, whether it is a closed outline that neither the <paramref name="largest"/>
    /// path nor any other closed one holds. Open paths may be pieces of one tabbed outline, so
    /// whatever lies within their joint bounds counts as held. The largest itself is never marked.
    /// </summary>
    public static bool[] Find(IReadOnlyList<OutlinePath> paths, int largest)
    {
        var separate = new bool[paths.Count];
        if (largest < 0)
            return separate;

        var outlines = new Outline[paths.Count];
        for (var i = 0; i < paths.Count; i++)
            outlines[i] = new Outline(paths[i]);

        var openBounds = OpenBounds(outlines);
        for (var i = 0; i < outlines.Length; i++)
            separate[i] = i != largest && outlines[i].Closed && !outlines[largest].Holds(outlines[i])
                && !(openBounds?.Contains(outlines[i].Bounds) ?? false) && !HeldByAny(outlines, i);
        return separate;
    }

    private static bool HeldByAny(Outline[] outlines, int index)
    {
        for (var i = 0; i < outlines.Length; i++)
        {
            if (i != index && outlines[i].Closed && outlines[i].Holds(outlines[index]))
                return true;
        }
        return false;
    }

    // The joint bounds of the open paths; null with fewer than two, since one is no set of pieces.
    private static Box OpenBounds(Outline[] outlines)
    {
        var points = new List<Vector>();
        var open = 0;
        foreach (var outline in outlines)
        {
            if (outline.Closed || outline.Points.Count == 0)
                continue;
            points.AddRange(outline.Points);
            open++;
        }
        return open < 2 ? null : points.GetBoundingBox();
    }

    private sealed class Outline
    {
        // Enough points to tell inside from outside without testing every arc step.
        private const int TestedPoints = 16;

        private readonly Polygon polygon = new();

        public Outline(OutlinePath path)
        {
            Points = path.Points;
            Closed = path.Closed && path.Points.Count > 2;
            Bounds = path.Points.GetBoundingBox();
            polygon.Vertices.AddRange(path.Points);
        }

        public List<Vector> Points { get; }
        public bool Closed { get; }
        public Box Bounds { get; }

        /// <summary>
        /// Whether the other outline lies inside: most of its points do, so one on a shared edge
        /// cannot decide alone, and it is the smaller of the two.
        /// </summary>
        public bool Holds(Outline other)
        {
            if (Bounds.Area() <= other.Bounds.Area() || !Bounds.Intersects(other.Bounds))
                return false;

            var step = System.Math.Max(1, other.Points.Count / TestedPoints);
            var tested = 0;
            var inside = 0;
            for (var i = 0; i < other.Points.Count; i += step)
            {
                tested++;
                if (Bounds.Contains(other.Points[i]) && polygon.ContainsPoint(other.Points[i]))
                    inside++;
            }
            return inside * 2 > tested;
        }
    }
}
