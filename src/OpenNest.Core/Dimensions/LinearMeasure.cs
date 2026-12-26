using System.Collections.Generic;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Dimensions
{
    /// <summary>
    /// A straight distance measured between two witness points: <see cref="Value"/> is the
    /// distance from <see cref="From"/> to <see cref="To"/>, along <see cref="Direction"/>.
    /// Only <see cref="LinearMeasure"/> builds one.
    /// </summary>
    public sealed class LinearMeasurement
    {
        internal LinearMeasurement() { }

        /// <summary>Why nothing could be measured; null when it was.</summary>
        public string Error { get; internal init; }

        public bool IsValid => Error == null;

        public double Value { get; internal init; }

        /// <summary>The witness point the measurement starts at.</summary>
        public Vector From { get; internal init; }

        /// <summary>The witness point the measurement ends at.</summary>
        public Vector To { get; internal init; }

        /// <summary>The unit direction from <see cref="From"/> toward <see cref="To"/>.</summary>
        public Vector Direction { get; internal init; }

        /// <summary>
        /// The edge <see cref="From"/> may slide along, extended, without changing the value
        /// (the line a perpendicular distance is measured from); null when it is a fixed point.
        /// </summary>
        public Line FromEdge { get; internal init; }

        /// <summary>As <see cref="FromEdge"/>, for <see cref="To"/>.</summary>
        public Line ToEdge { get; internal init; }

        // The direction a positive offset moves the dimension line.
        private Vector Across => new(-Direction.Y, Direction.X);

        /// <summary>
        /// The placement that puts the dimension at <paramref name="point"/>: its line's distance
        /// from the witness points and, when the point lies past either of them, where along the
        /// line the value sits (null when it is centered).
        /// </summary>
        public (double Offset, double? Along) PlacementAt(Vector point)
        {
            var along = (point - From).DotProduct(Direction);
            var isOutside = along < 0 || along > Value;
            return ((point - From).DotProduct(Across), isOutside ? along : null);
        }

        /// <summary>The point <see cref="PlacementAt"/> reads that placement from.</summary>
        public Vector PointAt(double offset, double? along) =>
            From + Across * offset + Direction * (along ?? Value / 2);
    }

    /// <summary>
    /// The distances the Dimension tools measure: a line's length, the distance between two
    /// lines and the distance from a line to a point.
    /// </summary>
    public static class LinearMeasure
    {
        public const string NoLength = "the line has no length";
        public const string OnTheLine = "the point is on the line";
        public const string NoSuchPoint = "the point it measured to is gone";
        public const string Collinear = "the lines are collinear";
        public const string Crossing = "the lines cross";
        public const string Touching =
            "the lines meet: click a line that does not touch it, or empty space for its length";

        /// <summary>The true length of <paramref name="line"/>, at any angle.</summary>
        public static LinearMeasurement Length(Line line)
        {
            if (!HasLength(line))
                return Refused(NoLength);
            return Measured(line.StartPoint, line.EndPoint, null, null);
        }

        /// <summary>
        /// The perpendicular distance from <paramref name="point"/> to <paramref name="line"/>
        /// extended: the foot may lie past either end of the line.
        /// </summary>
        public static LinearMeasurement ToPoint(Line line, Vector point)
        {
            if (!HasLength(line))
                return Refused(NoLength);
            var foot = FootOnExtended(line, point);
            if (foot.DistanceTo(point) <= Tolerance.Epsilon)
                return Refused(OnTheLine);
            return Measured(foot, point, line, null);
        }

        /// <summary>
        /// Where <paramref name="curve"/> (a circle or arc) runs parallel to
        /// <paramref name="line"/>: the points nearest to and farthest from the line extended. An
        /// arc has only those on its sweep; anything else has none.
        /// </summary>
        public static IReadOnlyList<Vector> TangentPoints(Line line, Entity curve)
        {
            var tangents = new List<Vector>();
            foreach (var isLeft in new[] { true, false })
            {
                if (TangentPoint(line, curve, isLeft) is { } point)
                    tangents.Add(point);
            }
            return tangents;
        }

        /// <summary>
        /// The one of <see cref="TangentPoints"/> on the left or right of the curve's center,
        /// looking from the line's start to its end; null when there is none.
        /// </summary>
        private static Vector? TangentPoint(Line line, Entity curve, bool isLeft)
        {
            if (!HasLength(line) || !DimensionBuilder.TryCurve(curve, out var center,
                out var radius, out var arc))
                return null;

            var along = (line.EndPoint - line.StartPoint) / line.StartPoint.DistanceTo(line.EndPoint);
            var left = new Vector(-along.Y, along.X);
            var direction = isLeft ? left : left * -1;
            return arc == null || IsOnSweep(arc, direction) ? center + direction * radius : null;
        }

        /// <summary>
        /// The point <paramref name="anchor"/> names on <paramref name="entity"/>, or null when
        /// the entity has no such point.
        /// </summary>
        public static Vector? PointOf(Line first, Entity entity, DimensionAnchor anchor) =>
            (anchor, entity) switch
            {
                (DimensionAnchor.Start, Line line) => line.StartPoint,
                (DimensionAnchor.End, Line line) => line.EndPoint,
                (DimensionAnchor.Middle, Line line) => line.MidPoint,
                (DimensionAnchor.Start, Arc arc) => arc.StartPoint(),
                (DimensionAnchor.End, Arc arc) => arc.EndPoint(),
                (DimensionAnchor.Center, Arc arc) => arc.Center,
                (DimensionAnchor.Center, Circle circle) => circle.Center,
                (DimensionAnchor.TangentLeft, _) => TangentPoint(first, entity, true),
                (DimensionAnchor.TangentRight, _) => TangentPoint(first, entity, false),
                _ => null,
            };

        /// <summary>
        /// The anchor naming the point of <paramref name="entity"/> nearest
        /// <paramref name="point"/>. An arc's end that is also its tangent point is named as the
        /// end.
        /// </summary>
        public static DimensionAnchor AnchorAt(Line first, Entity entity, Vector point)
        {
            var nearest = DimensionAnchor.Center;
            var best = double.MaxValue;
            foreach (var anchor in System.Enum.GetValues<DimensionAnchor>())
            {
                if (PointOf(first, entity, anchor) is not { } at
                    || at.DistanceTo(point) >= best - Tolerance.Epsilon)
                    continue;
                best = at.DistanceTo(point);
                nearest = anchor;
            }
            return nearest;
        }

        /// <summary>
        /// Measures from <paramref name="first"/> to what <paramref name="anchor"/> names on
        /// <paramref name="second"/> (unused for a length).
        /// </summary>
        public static LinearMeasurement Measure(Line first, Entity second, DimensionAnchor anchor)
        {
            if (anchor == DimensionAnchor.Length)
                return Length(first);
            if (anchor == DimensionAnchor.Line)
                return second is Line line ? Between(first, line) : Refused(NoSuchPoint);
            return PointOf(first, second, anchor) is { } point
                ? ToPoint(first, point)
                : Refused(NoSuchPoint);
        }

        private static bool IsOnSweep(Arc arc, Vector direction) =>
            Angle.IsBetweenRad(PortableMath.Atan2(direction.Y, direction.X), arc.StartAngle,
                arc.EndAngle, arc.IsReversed);

        /// <summary>
        /// The distance between two lines: for parallel lines their perpendicular separation
        /// (extended), otherwise the shortest gap between the two segments. Collinear, crossing
        /// and touching lines are refused, each with its own reason.
        /// </summary>
        public static LinearMeasurement Between(Line first, Line second)
        {
            if (!HasLength(first) || !HasLength(second))
                return Refused(NoLength);
            return first.IsParallelTo(second) ? Parallel(first, second) : Gap(first, second);
        }

        private static LinearMeasurement Parallel(Line first, Line second)
        {
            var from = first.MidPoint;
            var to = FootOnExtended(second, from);
            if (from.DistanceTo(to) <= Tolerance.Epsilon)
                return Refused(Collinear);
            return Measured(from, to, first, second);
        }

        private static LinearMeasurement Gap(Line first, Line second)
        {
            if (Cross(first, second))
                return Refused(Crossing);

            // Segments that do not cross are closest at an end of one of them.
            var best = Nearer(Pair(first.StartPoint, second, false),
                Pair(first.EndPoint, second, false));
            best = Nearer(best, Pair(second.StartPoint, first, true));
            best = Nearer(best, Pair(second.EndPoint, first, true));
            if (best.From.DistanceTo(best.To) <= Tolerance.Epsilon)
                return Refused(Touching);
            return Measured(best.From, best.To, null, null);
        }

        private static (Vector From, Vector To) Pair(Vector end, Line other, bool endOnSecond) =>
            endOnSecond ? (ClosestOnSegment(other, end), end) : (end, ClosestOnSegment(other, end));

        private static (Vector From, Vector To) Nearer((Vector From, Vector To) a,
            (Vector From, Vector To) b) =>
            b.From.DistanceTo(b.To) < a.From.DistanceTo(a.To) ? b : a;

        private static bool Cross(Line first, Line second)
        {
            var a = first.StartPoint;
            var b = first.EndPoint;
            var c = second.StartPoint;
            var d = second.EndPoint;
            var d1 = CrossProduct(b - a, c - a);
            var d2 = CrossProduct(b - a, d - a);
            var d3 = CrossProduct(d - c, a - c);
            var d4 = CrossProduct(d - c, b - c);
            return d1 * d2 < 0 && d3 * d4 < 0;
        }

        private static double CrossProduct(Vector u, Vector v) => u.X * v.Y - u.Y * v.X;

        private static bool HasLength(Line line) =>
            line != null && line.StartPoint.DistanceTo(line.EndPoint) > Tolerance.Epsilon;

        private static Vector FootOnExtended(Line line, Vector point)
        {
            var along = line.EndPoint - line.StartPoint;
            var t = (point - line.StartPoint).DotProduct(along) / along.DotProduct(along);
            return line.StartPoint + along * t;
        }

        private static Vector ClosestOnSegment(Line line, Vector point)
        {
            var along = line.EndPoint - line.StartPoint;
            var t = (point - line.StartPoint).DotProduct(along) / along.DotProduct(along);
            return line.StartPoint + along * System.Math.Clamp(t, 0, 1);
        }

        private static LinearMeasurement Measured(Vector from, Vector to, Line fromEdge,
            Line toEdge)
        {
            var value = from.DistanceTo(to);
            return new LinearMeasurement
            {
                Value = value,
                From = from,
                To = to,
                Direction = (to - from) / value,
                FromEdge = fromEdge,
                ToEdge = toEdge,
            };
        }

        private static LinearMeasurement Refused(string error) => new() { Error = error };
    }
}
