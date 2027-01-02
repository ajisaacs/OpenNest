using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Math;

namespace OpenNest.Geometry
{
    public static class GeometryOptimizer
    {
        public static void Optimize(IList<Arc> arcs) =>
            MergePass(
                arcs,
                arc => arc.Center.X,
                (a, b) => a.IsCoradialTo(b),
                (Arc a, Arc b, out Arc joined) => TryJoinArcs(a, b, out joined)
            );

        public static void Optimize(IList<Line> lines) =>
            MergePass(
                lines,
                line => line.IsVertical() ? line.StartPoint.X : line.YIntercept(),
                (a, b) => a.IsCollinearTo(b),
                (Line a, Line b, out Line joined) => TryJoinLines(a, b, out joined)
            );

        public static void Deduplicate(IList<Circle> circles)
        {
            for (var i = circles.Count - 1; i >= 1; i--)
            {
                for (var j = i - 1; j >= 0; j--)
                {
                    if (
                        IsSameColor(circles[i], circles[j])
                        && circles[i].Center.DistanceTo(circles[j].Center) <= Tolerance.Epsilon
                        && circles[i].Radius.IsEqualTo(circles[j].Radius)
                    )
                    {
                        circles.RemoveAt(i);
                        break;
                    }
                }
            }
        }

        public static void Deduplicate(IList<Circle> circles, IList<Arc> arcs)
        {
            for (var i = circles.Count - 1; i >= 0; i--)
            {
                for (var j = arcs.Count - 1; j >= 0; j--)
                {
                    if (
                        IsSameColor(arcs[j], circles[i])
                        && arcs[j].Center.DistanceTo(circles[i].Center) <= Tolerance.Epsilon
                        && arcs[j].Radius.IsEqualTo(circles[i].Radius)
                        && arcs[j].IsFullCircle()
                    )
                    {
                        arcs.RemoveAt(j);
                    }
                }
            }
        }

        /// <summary>
        /// Removes every arc that repeats another of its layer and color from end to end, whichever
        /// way each runs. CAD draws a chamfered corner once for each face. Cut as well, the second
        /// one would cut the corner twice and leave the outline unable to close.
        /// </summary>
        public static void RemoveRepeatedArcs(List<Entity> entities)
        {
            // In order of their centers, an arc's repeats are among the few right after it.
            var arcs = entities
                .OfType<Arc>()
                .Where(arc => SpecialLayers.IsMaterial(arc.Layer))
                .OrderBy(arc => arc.Center.X)
                .ToList();
            var repeats = new HashSet<Entity>(ReferenceEqualityComparer.Instance);

            for (var i = 0; i < arcs.Count; i++)
            {
                if (repeats.Contains(arcs[i]))
                    continue;

                for (var j = i + 1; j < arcs.Count && IsNearInX(arcs[i], arcs[j]); j++)
                    if (IsSameStyle(arcs[i], arcs[j]) && IsSameArc(arcs[i], arcs[j]))
                        repeats.Add(arcs[j]);
            }

            entities.RemoveAll(repeats.Contains);
        }

        private static bool IsNearInX(Arc a, Arc b) =>
            System.Math.Abs(a.Center.X - b.Center.X) <= Tolerance.Epsilon;

        // Two arcs of one circle can share both ends and still be its two halves, so their
        // middles are compared, and how far each reaches from there. One center and one middle
        // leave one radius.
        private static bool IsSameArc(Arc a, Arc b) =>
            a.Center.DistanceTo(b.Center) <= Tolerance.Epsilon
            && a.MidPoint().DistanceTo(b.MidPoint()) <= Tolerance.Epsilon
            && (a.SweepAngle() * a.Radius).IsEqualTo(b.SweepAngle() * b.Radius);

        /// <summary>
        /// Replaces arcs of one center, radius, layer and color that together cover the whole circle with
        /// a <see cref="Circle"/>. CAM exports often overshoot the seam of a hole and return along
        /// a short chord; such a line, lying wholly on the overlap, goes with the arcs. Arcs that
        /// leave a gap, or overlap by more than <see cref="MaxSeamOverlap"/>, are left alone.
        /// </summary>
        public static void JoinFullCircles(List<Entity> entities)
        {
            var lines = entities.OfType<Line>().ToList();
            var starts = new SortedPositions(lines.Select(line => line.StartPoint.X));
            var circles = new Dictionary<Entity, Circle>(ReferenceEqualityComparer.Instance);
            var joined = new HashSet<Entity>(ReferenceEqualityComparer.Instance);

            foreach (var group in GroupByCircle(entities.OfType<Arc>()))
            {
                var longest = group.OrderByDescending(a => a.SweepAngle()).First();
                var tolerance = Tolerance.ChainTolerance / longest.Radius;
                var spans = group.Select(ToSpan).OrderBy(s => s.Start).ToList();
                var overlap = spans.Sum(s => s.Sweep) - Angle.TwoPI;

                if (group.Count < 2 || overlap > MaxSeamOverlap || !CoversCircle(spans, tolerance))
                    continue;

                circles[group[0]] = new Circle(longest.Center, longest.Radius)
                {
                    Layer = longest.Layer,
                    Color = longest.Color,
                };
                joined.UnionWith(group);
                joined.UnionWith(starts
                    .Near(longest.Center.X, longest.Radius + 2 * Tolerance.ChainTolerance)
                    .Select(start => lines[start])
                    .Where(line => IsSeamChord(line, longest, spans, tolerance)));
            }

            // Each circle takes the place of the first of its arcs.
            for (var i = 0; i < entities.Count; i++)
                if (circles.TryGetValue(entities[i], out var circle))
                    entities[i] = circle;
            entities.RemoveAll(joined.Contains);
        }

        // The cut arcs of each circle, in the order of the list. An arc goes with the first circle
        // it is near enough to, as measured to that circle's first arc.
        private static List<List<Arc>> GroupByCircle(IEnumerable<Arc> arcs)
        {
            // Twice the tolerance, so that the centers of one circle are never two columns apart.
            const double columnWidth = 2 * Tolerance.ChainTolerance;
            var groups = new List<List<Arc>>();
            var columns = new Dictionary<double, List<int>>();

            foreach (var arc in arcs.Where(arc => SpecialLayers.IsMaterial(arc.Layer)))
            {
                var column = System.Math.Floor(arc.Center.X / columnWidth);
                var found = new[] { column - 1, column, column + 1 }
                    .SelectMany(near => columns.GetValueOrDefault(near) ?? [])
                    .Where(group => IsSameCircle(groups[group][0], arc))
                    .DefaultIfEmpty(groups.Count)
                    .Min();

                if (found < groups.Count)
                {
                    groups[found].Add(arc);
                    continue;
                }

                groups.Add([arc]);
                if (!columns.TryGetValue(column, out var inColumn))
                    columns[column] = inColumn = [];
                inColumn.Add(found);
            }
            return groups;
        }

        /// <summary>The most the arcs of a joined circle may overlap, in radians: 30 degrees.</summary>
        public const double MaxSeamOverlap = System.Math.PI / 6;

        /// <summary>
        /// Whether two entities share a layer and a color, so one may merge into or replace the
        /// other. Colors compare by ARGB value: a known color and the same value made with
        /// <see cref="System.Drawing.Color.FromArgb(int, int, int)"/> are unequal under ==.
        /// </summary>
        public static bool IsSameStyle(Entity a, Entity b) =>
            a.Layer?.Name == b.Layer?.Name && IsSameColor(a, b);

        // Duplicate circles on different layers have always collapsed to one; only a color
        // difference, which the Colors filter can hide, keeps both.
        private static bool IsSameColor(Entity a, Entity b) => a.Color.ToArgb() == b.Color.ToArgb();

        private static bool IsSameCircle(Arc a, Arc b) =>
            IsSameStyle(a, b)
            && a.Center.DistanceTo(b.Center) <= Tolerance.ChainTolerance
            && System.Math.Abs(a.Radius - b.Radius) <= Tolerance.ChainTolerance;

        private static (double Start, double Sweep) ToSpan(Arc arc) =>
            (Angle.NormalizeRad(arc.IsReversed ? arc.EndAngle : arc.StartAngle), arc.SweepAngle());

        // Walks the spans from angle zero, first crediting whatever part of them wraps past it.
        private static bool CoversCircle(List<(double Start, double Sweep)> spans, double tolerance)
        {
            var reach = spans.Max(s => s.Start + s.Sweep - Angle.TwoPI);
            foreach (var (start, sweep) in spans)
            {
                if (start > reach + tolerance)
                    return false;
                reach = System.Math.Max(reach, start + sweep);
            }

            return reach >= Angle.TwoPI - tolerance;
        }

        private static bool IsSeamChord(
            Line line,
            Arc circle,
            List<(double Start, double Sweep)> spans,
            double tolerance
        )
        {
            if (!IsSameStyle(line, circle))
                return false;

            var center = circle.Center;
            bool OnCircle(Vector point) =>
                System.Math.Abs(point.DistanceTo(center) - circle.Radius) <= Tolerance.ChainTolerance;
            bool OnOverlap(Vector point)
            {
                var angle = PortableMath.Atan2(point.Y - center.Y, point.X - center.X);
                return spans.Count(s =>
                    {
                        var offset = Angle.NormalizeRad(angle - s.Start);
                        return offset <= s.Sweep + tolerance || offset >= Angle.TwoPI - tolerance;
                    }) >= 2;
            }

            var middle = new Vector(
                (line.StartPoint.X + line.EndPoint.X) / 2,
                (line.StartPoint.Y + line.EndPoint.Y) / 2
            );
            return OnCircle(line.StartPoint)
                && OnCircle(line.EndPoint)
                && OnOverlap(line.StartPoint)
                && OnOverlap(line.EndPoint)
                && OnOverlap(middle);
        }

        private delegate bool TryJoin<T>(T a, T b, out T joined);

        // Joins each item to the ones after it that it is related to, in the order of the list:
        // which ones join can depend on that order. Related items have positions within the
        // tolerance of each other, so only those are compared.
        private static void MergePass<T>(
            IList<T> items,
            Func<T, double> position,
            Func<T, T, bool> related,
            TryJoin<T> tryJoin
        )
            where T : class
        {
            // Twice the tolerance, so that rounding never leaves out one that is just within it.
            const double reach = 2 * Tolerance.Epsilon;
            var positions = new SortedPositions(items.Select(position));
            var isJoined = new bool[items.Count];

            for (var i = 0; i < items.Count; ++i)
            {
                if (isJoined[i])
                    continue;

                var item = items[i];
                var candidates = positions
                    .Near(position(item), reach)
                    .Where(other => other > i && !isJoined[other] && related(item, items[other]))
                    .Order()
                    .ToList();
                var next = 0;

                while (next < candidates.Count)
                {
                    if (!tryJoin(item, items[candidates[next]], out var joined))
                    {
                        next++;
                        continue;
                    }

                    isJoined[candidates[next]] = true;
                    candidates.RemoveAt(next);

                    item = joined;
                    next = 0;
                }

                items[i] = item;
            }

            RemoveWhere(items, isJoined);
        }

        private static void RemoveWhere<T>(IList<T> items, bool[] isRemoved)
        {
            var kept = 0;
            for (var i = 0; i < isRemoved.Length; i++)
                if (!isRemoved[i])
                    items[kept++] = items[i];

            while (items.Count > kept)
                items.RemoveAt(items.Count - 1);
        }

        public static bool TryJoinLines(Line line1, Line line2, out Line lineOut)
        {
            lineOut = null;

            if (line1 == line2)
                return false;

            if (!IsSameStyle(line1, line2))
                return false;

            if (!line1.IsCollinearTo(line2))
                return false;

            bool onPoint = false;

            if (line1.StartPoint == line2.StartPoint)
                onPoint = true;
            else if (line1.StartPoint == line2.EndPoint)
                onPoint = true;
            else if (line1.EndPoint == line2.StartPoint)
                onPoint = true;
            else if (line1.EndPoint == line2.EndPoint)
                onPoint = true;

            var t1 = line1.StartPoint.Y > line1.EndPoint.Y ? line1.StartPoint.Y : line1.EndPoint.Y;
            var t2 = line2.StartPoint.Y > line2.EndPoint.Y ? line2.StartPoint.Y : line2.EndPoint.Y;
            var b1 = line1.StartPoint.Y < line1.EndPoint.Y ? line1.StartPoint.Y : line1.EndPoint.Y;
            var b2 = line2.StartPoint.Y < line2.EndPoint.Y ? line2.StartPoint.Y : line2.EndPoint.Y;
            var l1 = line1.StartPoint.X < line1.EndPoint.X ? line1.StartPoint.X : line1.EndPoint.X;
            var l2 = line2.StartPoint.X < line2.EndPoint.X ? line2.StartPoint.X : line2.EndPoint.X;
            var r1 = line1.StartPoint.X > line1.EndPoint.X ? line1.StartPoint.X : line1.EndPoint.X;
            var r2 = line2.StartPoint.X > line2.EndPoint.X ? line2.StartPoint.X : line2.EndPoint.X;

            if (!onPoint)
            {
                if (t1 < b2 - Tolerance.Epsilon)
                    return false;
                if (b1 > t2 + Tolerance.Epsilon)
                    return false;
                if (l1 > r2 + Tolerance.Epsilon)
                    return false;
                if (r1 < l2 - Tolerance.Epsilon)
                    return false;
            }

            var l = l1 < l2 ? l1 : l2;
            var r = r1 > r2 ? r1 : r2;
            var t = t1 > t2 ? t1 : t2;
            var b = b1 < b2 ? b1 : b2;

            if (!line1.IsVertical() && line1.Slope() < 0)
                lineOut = new Line(new Vector(l, t), new Vector(r, b))
                {
                    Layer = line1.Layer,
                    Color = line1.Color,
                };
            else
                lineOut = new Line(new Vector(l, b), new Vector(r, t))
                {
                    Layer = line1.Layer,
                    Color = line1.Color,
                };

            return true;
        }

        public static bool TryJoinArcs(Arc arc1, Arc arc2, out Arc arcOut)
        {
            arcOut = null;

            if (arc1 == arc2)
                return false;

            if (!IsSameStyle(arc1, arc2))
                return false;

            if (arc1.Center != arc2.Center)
                return false;

            if (!arc1.Radius.IsEqualTo(arc2.Radius))
                return false;

            var start1 = arc1.StartAngle;
            var end1 = arc1.EndAngle;
            var start2 = arc2.StartAngle;
            var end2 = arc2.EndAngle;

            if (start1 > end1)
                start1 -= Angle.TwoPI;

            if (start2 > end2)
                start2 -= Angle.TwoPI;

            // Check that arcs are adjacent (endpoints touch), not overlapping
            var touch1 = end1.IsEqualTo(start2) || (end1 + Angle.TwoPI).IsEqualTo(start2);
            var touch2 = end2.IsEqualTo(start1) || (end2 + Angle.TwoPI).IsEqualTo(start1);
            if (!touch1 && !touch2)
                return false;

            var startAngle = start1 < start2 ? start1 : start2;
            var endAngle = end1 > end2 ? end1 : end2;

            // Don't merge if the result would be a full circle (start == end)
            var sweep = endAngle - startAngle;
            if (sweep >= Angle.TwoPI - Tolerance.Epsilon)
                return false;

            if (startAngle < 0)
                startAngle += Angle.TwoPI;
            if (endAngle < 0)
                endAngle += Angle.TwoPI;

            arcOut = new Arc(arc1.Center, arc1.Radius, startAngle, endAngle)
            {
                Layer = arc1.Layer,
                Color = arc1.Color,
            };

            return true;
        }

        /// <summary>Finds which of many positions are close to a given one.</summary>
        private sealed class SortedPositions
        {
            private readonly double[] sorted;
            private readonly int[] indexes;

            public SortedPositions(IEnumerable<double> positions)
            {
                sorted = positions.ToArray();
                indexes = Enumerable.Range(0, sorted.Length).ToArray();
                Array.Sort(sorted, indexes);
            }

            /// <summary>
            /// The indexes of the positions no further than <paramref name="reach"/> from the
            /// given one, in no order.
            /// </summary>
            public IEnumerable<int> Near(double position, double reach)
            {
                for (var i = FirstFrom(position - reach);
                    i < sorted.Length && sorted[i] <= position + reach; i++)
                    yield return indexes[i];
            }

            private int FirstFrom(double position)
            {
                var (low, high) = (0, sorted.Length);
                while (low < high)
                {
                    var middle = (low + high) / 2;
                    // CompareTo sorts a position that is not a number first, as the sort did.
                    if (sorted[middle].CompareTo(position) < 0)
                        low = middle + 1;
                    else
                        high = middle;
                }
                return low;
            }
        }
    }
}
