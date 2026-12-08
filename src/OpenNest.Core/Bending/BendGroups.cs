using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;
using OpenNest.Converters;
using OpenNest.Geometry;
using OpenNest.Labels;
using OpenNest.Math;

namespace OpenNest.Bending
{
    /// <summary>
    /// One bend as the press brake forms it: the bend lines (<paramref name="Members"/>, indices in
    /// the list the group was found in) lying on one line with the same direction, angle and
    /// radius, such as a bend line a notch splits in two. <paramref name="Start"/> and
    /// <paramref name="End"/> are the outermost ends of its lines; <paramref name="BentLength"/> is
    /// how much material lies on the line between them, null when the part's material is unknown.
    /// </summary>
    public sealed record BendGroup(IReadOnlyList<int> Members, BendDirection Direction, Vector Start, Vector End,
        double? BentLength)
    {
        /// <summary>The overall length of the bend, from its first line's far end to its last's.</summary>
        public double Span => Start.DistanceTo(End);
    }

    /// <summary>
    /// Groups a part's bend lines into the bends the press brake forms. Lines on one line with the
    /// same direction, angle and radius are one bend, whatever the gap between them or the way each
    /// is drawn: the brake forms them in one hit.
    /// </summary>
    public static class BendGroups
    {
        // Lines this close to parallel, and angles this close, are the same.
        private static readonly double ParallelTolerance = Angle.ToRadians(0.05);
        private const double AngleTolerance = 0.01;

        /// <summary>
        /// How far a line's ends may stray from another's line, and how close two radii must be,
        /// for the two to be one bend: a thousandth of an inch, or 0.025 mm.
        /// </summary>
        public static double LinearTolerance(Units units) => units == Units.Millimeters ? 0.025 : 0.001;

        /// <summary>
        /// The bends <paramref name="bends"/> form, in the order of each group's first line, with
        /// the material of <paramref name="entities"/> (the part's geometry in the bends' frame;
        /// null when unknown) measured along each. Degenerate lines are left out.
        /// </summary>
        public static List<BendGroup> Find(IReadOnlyList<Bend> bends, IEnumerable<Entity> entities, Units units = Units.Inches)
        {
            var groups = new List<BendGroup>();
            if (bends == null || bends.Count == 0)
                return groups;

            var tolerance = LinearTolerance(units);
            var valid = Enumerable.Range(0, bends.Count).Where(i => IsBend(bends[i])).ToList();
            var owner = valid.ToDictionary(i => i, i => i);
            int Root(int i)
            {
                while (owner[i] != i)
                    i = owner[i] = owner[owner[i]];
                return i;
            }

            for (var a = 0; a < valid.Count; a++)
            {
                for (var b = a + 1; b < valid.Count; b++)
                {
                    if (!Same(bends[valid[a]], bends[valid[b]], tolerance))
                        continue;
                    var (ra, rb) = (Root(valid[a]), Root(valid[b]));
                    if (ra != rb)
                        owner[System.Math.Max(ra, rb)] = System.Math.Min(ra, rb);
                }
            }

            var material = Material(entities, tolerance);
            foreach (var members in valid.GroupBy(Root).Select(group => group.ToList()))
            {
                var first = bends[members[0]];
                var length = first.Length;
                var along = new Vector((first.EndPoint.X - first.StartPoint.X) / length,
                    (first.EndPoint.Y - first.StartPoint.Y) / length);
                var ends = members.SelectMany(i => new[] { bends[i].StartPoint, bends[i].EndPoint }).ToList();
                double Station(Vector point) =>
                    (point.X - first.StartPoint.X) * along.X + (point.Y - first.StartPoint.Y) * along.Y;
                var start = ends.MinBy(Station);
                var end = ends.MaxBy(Station);
                groups.Add(new BendGroup(members, first.Direction, start, end, BentLength(material, start, end)));
            }
            return groups;
        }

        /// <summary>
        /// The bends of <paramref name="drawing"/>, in its program frame, with the material its
        /// program cuts measured along each.
        /// </summary>
        public static List<BendGroup> Find(Drawing drawing, Units units = Units.Inches)
        {
            if (drawing?.Bends == null || drawing.Bends.Count == 0)
                return new List<BendGroup>();
            var entities = drawing.Program == null ? null : ConvertProgram.ToGeometry(drawing.Program);
            return Find(drawing.BendsInProgramFrame(), entities, units);
        }

        private static bool IsBend(Bend bend) =>
            bend != null && double.IsFinite(bend.StartPoint.X) && double.IsFinite(bend.StartPoint.Y)
            && double.IsFinite(bend.EndPoint.X) && double.IsFinite(bend.EndPoint.Y)
            && bend.Length > Tolerance.Epsilon;

        // One bend: the same direction, angle and radius, and each line's ends on the other's line.
        private static bool Same(Bend a, Bend b, double tolerance)
        {
            if (a.Direction != b.Direction || !Close(a.Angle, b.Angle, AngleTolerance) || !Close(a.Radius, b.Radius, tolerance))
                return false;
            var between = System.Math.Abs(System.Math.IEEERemainder(a.LineAngle - b.LineAngle, System.Math.PI));
            return between <= ParallelTolerance
                && OffLine(a, b.StartPoint) <= tolerance && OffLine(a, b.EndPoint) <= tolerance;
        }

        private static bool Close(double? a, double? b, double tolerance) =>
            a.HasValue == b.HasValue && (!a.HasValue || System.Math.Abs(a.Value - b.Value) <= tolerance);

        // How far a point lies from the infinite line through a bend.
        private static double OffLine(Bend bend, Vector point)
        {
            var dx = bend.EndPoint.X - bend.StartPoint.X;
            var dy = bend.EndPoint.Y - bend.StartPoint.Y;
            return System.Math.Abs(dx * (point.Y - bend.StartPoint.Y) - dy * (point.X - bend.StartPoint.X)) / bend.Length;
        }

        private static PathsD Material(IEnumerable<Entity> entities, double tolerance)
        {
            if (entities == null)
                return null;
            var region = LabelBoxFinder.Material(entities, 0, tolerance / 10, out _);
            return region == null || region.Count == 0 ? null : region;
        }

        // The length of the segment from start to end lying on material: across a notch or a hole
        // nothing is bent.
        private static double? BentLength(PathsD material, Vector start, Vector end)
        {
            if (material == null)
                return null;
            var clipper = new ClipperD(ClipperBridge.Precision);
            clipper.AddOpenSubject(new PathsD { new PathD { new PointD(start.X, start.Y), new PointD(end.X, end.Y) } });
            clipper.AddClip(material);
            var closed = new PathsD();
            var open = new PathsD();
            clipper.Execute(ClipType.Intersection, FillRule.NonZero, closed, open);
            var length = 0.0;
            foreach (var path in open)
            {
                for (var i = 1; i < path.Count; i++)
                {
                    var dx = path[i].x - path[i - 1].x;
                    var dy = path[i].y - path[i - 1].y;
                    length += System.Math.Sqrt(dx * dx + dy * dy);
                }
            }
            return length;
        }
    }
}
