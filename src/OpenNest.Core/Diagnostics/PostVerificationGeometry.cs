using System;
using System.Collections.Generic;
using System.Threading;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Diagnostics;

/// <summary>Local native line/arc queries, without changing the engine's geometry semantics.</summary>
internal static class PostVerificationGeometry
{
    internal const double Epsilon = 1e-8;
    // Matches NominalContourClosure.Tolerance: the largest gap capture admits as a closed ring.
    // Ray parity snaps vertex Y comparisons within this band so an admitted seam cannot flip an
    // exterior point to interior (see Curve.CrossesRay).
    internal const double RaySeamTolerance = 1e-6;
    private const double TwoPi = 2 * System.Math.PI;

    /// <summary>An axis-aligned extent used only to skip queries that cannot meet.</summary>
    internal readonly record struct Extent(double MinX, double MinY, double MaxX, double MaxY)
    {
        /// <summary>No extent: unions with anything give the other extent.</summary>
        internal static Extent None => new(double.PositiveInfinity, double.PositiveInfinity,
            double.NegativeInfinity, double.NegativeInfinity);

        internal Extent Union(Extent other) => new(System.Math.Min(MinX, other.MinX),
            System.Math.Min(MinY, other.MinY), System.Math.Max(MaxX, other.MaxX), System.Math.Max(MaxY, other.MaxY));

        /// <summary>
        /// The gap two extents need before their checks may be skipped: ten times the widest
        /// absolute band any native contact query allows beyond an extent (the 0.00001 bounding-box
        /// allowance of native intersections, the 0.0001 contact reach of tiny arcs).
        /// </summary>
        internal const double ClearMargin = 1e-3;

        /// <summary>
        /// Coordinates up to which extents may be skipped at all. Within it rounding stays far below
        /// <see cref="ClearMargin"/>; beyond it, where rounding of large supports can exceed any fixed
        /// margin, every check runs.
        /// </summary>
        internal const double WellConditionedLimit = 1e6;

        /// <summary>
        /// True only when both extents are finite, lie within <see cref="WellConditionedLimit"/> and
        /// are more than <see cref="ClearMargin"/> apart on some axis, so no native query can count
        /// anything in one as touching or entering the other. Everything else must be checked.
        /// </summary>
        internal bool IsClearOf(Extent other) => IsClearOf(other, ClearMargin);

        /// <summary>
        /// The relative rounding allowance of native line/circle intersections. Their discriminant
        /// b^2 - 4ac cancels: its absolute error stays below about 30 units of roundoff times
        /// |d1|^2 (|d2|^2 + r^2) (d1 the line, d2 from the circle's center to the line's start), so a
        /// spurious root can lie at most about 1e-7 times the span of both extents beyond the true
        /// distance between line and circle (about 2e-9 is seen in practice). A long lead beside a
        /// small circle needs the full check; a short lead beside a nearby part does not.
        /// </summary>
        internal const double SpanRounding = 1e-6;

        /// <summary>
        /// As <see cref="IsClearOf(Extent)"/>, with a gap that also covers the rounding of native
        /// line/circle queries over the span of both extents (<see cref="SpanRounding"/>), plus
        /// <paramref name="reach"/>. Lead checks skip a material only on this test.
        /// </summary>
        internal bool IsClearOfQueriesFrom(Extent other, double reach = 0)
        {
            var union = Union(other);
            var span = System.Math.Max(union.MaxX - union.MinX, union.MaxY - union.MinY);
            return IsClearOf(other, ClearMargin + reach + SpanRounding * span);
        }

        /// <summary>True when <paramref name="point"/> lies within the extent, its edges included.</summary>
        internal bool Contains(Vector point) =>
            point.X >= MinX && point.X <= MaxX && point.Y >= MinY && point.Y <= MaxY;

        /// <summary>True when <paramref name="y"/> lies more than <see cref="ClearMargin"/> outside the Y range.</summary>
        internal bool IsClearOfRow(double y) => IsWellConditioned && System.Math.Abs(y) <= WellConditionedLimit
            && (y > MaxY + ClearMargin || y < MinY - ClearMargin);

        private bool IsClearOf(Extent other, double margin) => IsWellConditioned && other.IsWellConditioned
            && (MaxX + margin < other.MinX || other.MaxX + margin < MinX
                || MaxY + margin < other.MinY || other.MaxY + margin < MinY);

        // Math.Max propagates NaN and no comparison with NaN holds, so NaN and infinite bounds
        // (including the empty extent's) fail this test too.
        internal bool IsWellConditioned =>
            System.Math.Max(System.Math.Max(System.Math.Abs(MinX), System.Math.Abs(MaxX)),
                System.Math.Max(System.Math.Abs(MinY), System.Math.Abs(MaxY))) <= WellConditionedLimit;
    }

    internal static void Validate(Vector point)
    {
        if (!double.IsFinite(point.X) || !double.IsFinite(point.Y)
            || System.Math.Abs(point.X) > 1e12 || System.Math.Abs(point.Y) > 1e12)
            throw new ArgumentException("Nonfinite or numerically unsupported program coordinates.");
    }

    internal static bool Closed(IReadOnlyList<Curve> curves) => curves.Count > 0
        && curves[0].Start.DistanceTo(curves[^1].End) <= Epsilon;

    internal static bool Crosses(Vector start, Vector end, IReadOnlyList<Curve> curves,
        CancellationToken token)
    {
        var delta = end - start;
        var length = start.DistanceTo(end);
        if (length <= Epsilon)
            return false;
        var direction = delta * (1 / length);
        foreach (var curve in curves)
        {
            token.ThrowIfCancellationRequested();
            if (curve.ContactAfterStart(start, direction, length))
                return true;
        }
        // If there are no contacts except possibly departure, all open-segment points
        // have the same inside/outside status. A midpoint catches travel entirely inside
        // and departure into the interior, without flagging start-only outward contact.
        return Inside(start + delta * 0.5, curves, token);
    }

    /// <summary>
    /// Ray parity of <paramref name="point"/> against closed <paramref name="curves"/>, cast at
    /// <see cref="RayY"/> so no vertex of them lies on the ray.
    /// </summary>
    internal static bool Inside(Vector point, IReadOnlyList<Curve> curves, CancellationToken token)
    {
        var rayY = RayY(point, curves, token);
        var inside = false;
        foreach (var curve in curves)
        {
            token.ThrowIfCancellationRequested();
            if (curve.CrossesRay(point, rayY))
                inside = !inside;
        }
        return inside;
    }

    /// <summary>
    /// The height a parity ray from <paramref name="point"/> runs at: just above it, by about
    /// <see cref="RaySeamTolerance"/>, and clear of every vertex height of <paramref name="curves"/>.
    /// The two copies of a seam vertex can differ in the last bits; a ray running between them
    /// counts one edge and not the other, so a point that happens to sit a tolerance below another
    /// contour's vertex (text baselines a micro-inch apart) would read as inside it.
    /// </summary>
    internal static double RayY(Vector point, IReadOnlyList<Curve> curves, CancellationToken token)
    {
        const int steps = 8;
        const double band = RaySeamTolerance / (4 * steps);
        for (var step = 0; step < steps; step++)
        {
            var rayY = point.Y + RaySeamTolerance * (1 + (double)step / steps);
            var clear = true;
            foreach (var curve in curves)
            {
                token.ThrowIfCancellationRequested();
                if (curve.HasVertexNear(rayY, band))
                {
                    clear = false;
                    break;
                }
            }
            if (clear)
                return rayY;
        }
        return point.Y + RaySeamTolerance;
    }

    /// <summary>
    /// Whether the rapid from <paramref name="start"/> inside the closed <paramref name="curves"/>
    /// to <paramref name="end"/> outside them meets them just once, on the way out: a rapid that
    /// leaves a re-entrant cutout and passes back over it crosses the cut where the slug may lie.
    /// </summary>
    internal static bool LeavesOnce(Vector start, Vector end, IReadOnlyList<Curve> curves, CancellationToken token) =>
        Inside(start, curves, token) && !Inside(end, curves, token)
        && ContactPoints(start, end, curves, token).Count == 1;

    internal static IReadOnlyList<Vector> ContactPoints(Vector start, Vector end,
        IReadOnlyList<Curve> curves, CancellationToken token)
    {
        var length = start.DistanceTo(end);
        if (length <= Epsilon)
            return Array.Empty<Vector>();
        var direction = (end - start) * (1 / length);
        var distances = new List<double>();
        foreach (var curve in curves)
        {
            token.ThrowIfCancellationRequested();
            curve.ContactAfterStart(start, direction, length, distances);
        }
        distances.Sort();
        var points = new List<Vector>();
        foreach (var distance in distances)
        {
            var point = start + direction * distance;
            if (points.Count == 0 || points[^1].DistanceTo(point) > Epsilon)
                points.Add(point);
        }
        return points.AsReadOnly();
    }

    private static double Dot(Vector a, Vector b) => a.X * b.X + a.Y * b.Y;
    private static double Cross(Vector a, Vector b) => a.X * b.Y - a.Y * b.X;
    private static double Normalize(double angle)
    {
        angle %= TwoPi;
        return angle < 0 ? angle + TwoPi : angle;
    }

    /// <summary>Exact identity of a <see cref="Curve"/>'s defining values (see <see cref="Curve.Key"/>).</summary>
    internal readonly record struct CurveKey(long StartX, long StartY, long EndX, long EndY,
        bool HasCenter, long CenterX, long CenterY, long Radius, long Sweep);

    internal sealed class Curve
    {
        private Curve(Vector start, Vector end, Vector? center, double radius, double sweep)
        {
            Start = start;
            End = end;
            Center = center;
            Radius = radius;
            Sweep = sweep;
            nativeEntity = new Lazy<Entity>(ToEntity);
        }

        // Never expose this mutable native wrapper; its geometry is read-only after creation.
        // Lazy preserves the old conversion point for unsupported curves and is safe for concurrent checks.
        private readonly Lazy<Entity> nativeEntity;

        internal Vector Start { get; }
        internal Vector End { get; }
        private Vector? Center { get; }
        private double Radius { get; }
        private double Sweep { get; }
        internal double Length => Center.HasValue ? Radius * System.Math.Abs(Sweep) : Start.DistanceTo(End);
        internal bool IsLine => !Center.HasValue;

        // Native entities are freshly allocated; the immutable curve never exposes state.
        internal Entity ToEntity() => Center is { } center
            ? System.Math.Abs(Sweep) >= TwoPi
                ? new Circle(center, Radius)
                : new Arc(center, Radius, Normalize(StartAngle), Normalize(StartAngle + Sweep), Sweep < 0)
            : new Line(Start, End);

        /// <summary>
        /// A conservative axis-aligned extent of everything a native query may count as touching
        /// this curve: for an arc, its whole supporting circle widened by the contact band of
        /// <see cref="ContactAfterStart"/>; for a line, its endpoints. Nonfinite geometry yields NaN
        /// bounds, which no separation test can pass.
        /// </summary>
        internal Extent Extent => Center is { } center
            ? new(center.X - ContactReach, center.Y - ContactReach, center.X + ContactReach, center.Y + ContactReach)
            : new(System.Math.Min(Start.X, End.X), System.Math.Min(Start.Y, End.Y),
                System.Math.Max(Start.X, End.X), System.Math.Max(Start.Y, End.Y));

        internal Vector Midpoint => Center is { } center
            ? new Vector(center.X + Radius * PortableMath.Cos(StartAngle + Sweep / 2),
                center.Y + Radius * PortableMath.Sin(StartAngle + Sweep / 2))
            : (Start + End) * 0.5;

        /// <summary>
        /// The exact bits of every value a native query reads, so two curves with equal keys
        /// give identical query results. Not a geometric tolerance: equal shapes built from
        /// different roundoff get different keys.
        /// </summary>
        internal CurveKey Key => new(Bits(Start.X), Bits(Start.Y), Bits(End.X), Bits(End.Y),
            Center.HasValue, Bits(Center?.X ?? 0), Bits(Center?.Y ?? 0), Bits(Radius), Bits(Sweep));

        private static long Bits(double value) => BitConverter.DoubleToInt64Bits(value);

        internal bool SameSupport(Curve other) => SameSupport(other, Epsilon);

        /// <summary>
        /// Support agreement with an explicit positional allowance. Used only where an upstream
        /// stage has already admitted a larger nominal discrepancy — currently the inclusive
        /// <see cref="NominalContourClosure.Tolerance"/> joint that a replayed ring bridges. It is
        /// never a collision tolerance: safety queries keep the exact epsilon.
        /// </summary>
        internal bool SameSupport(Curve other, double positionTolerance)
        {
            if (Center is { } center)
                return other.Center is { } c && center.DistanceTo(c) <= positionTolerance
                    && System.Math.Abs(Radius - other.Radius) <= positionTolerance;
            if (other.Center.HasValue || Length <= positionTolerance || other.Length <= positionTolerance)
                return false;
            var direction = (End - Start) * (1 / Length);
            return System.Math.Abs(Cross(other.Start - Start, direction)) <= positionTolerance
                && System.Math.Abs(Cross(other.End - Start, direction)) <= positionTolerance;
        }

        // Directed native arc-length coordinates for contour replay, not collision queries.
        internal bool SameDirection(Curve other) => SameDirection(other, Epsilon);

        /// <summary>Directed coverage check with an admitted positional allowance; direction sign stays exact.</summary>
        internal bool SameDirection(Curve other, double positionTolerance) => SameSupport(other, positionTolerance)
            && (Center.HasValue ? System.Math.Sign(Sweep) == System.Math.Sign(other.Sweep)
                : Dot(End - Start, other.End - other.Start) > 0);

        internal double DistanceAlong(Vector point) => Center is { } center
            ? point.DistanceTo(Start) <= Epsilon ? 0
                : Travel(PortableMath.Atan2(point.Y - center.Y, point.X - center.X)) * Radius
            : Dot(point - Start, (End - Start) * (1 / Length));

        /// <summary>Unit direction of travel at the curve's start or end.</summary>
        internal Vector Tangent(bool atEnd)
        {
            if (Center is not { } center)
                return (End - Start) * (1 / Length);
            var radial = (atEnd ? End : Start) - center;
            var turn = System.Math.Sign(Sweep);
            return new Vector(-radial.Y * turn, radial.X * turn) * (1 / Radius);
        }

        /// <summary>How far the curve reaches from <paramref name="origin"/> along unit <paramref name="direction"/>.</summary>
        internal double Reach(Vector origin, Vector direction)
        {
            var reach = System.Math.Max(Dot(Start - origin, direction), Dot(End - origin, direction));
            if (Center is { } center && OnArc(center + direction * Radius))
                reach = System.Math.Max(reach, Dot(center - origin, direction) + Radius);
            return reach;
        }

        internal Vector PointAtLength(double distance)
        {
            if (distance <= 0) return Start;
            if (distance >= Length) return End;
            return Center is { } center
                ? center + new Vector(PortableMath.Cos(StartAngle + System.Math.Sign(Sweep) * distance / Radius),
                    PortableMath.Sin(StartAngle + System.Math.Sign(Sweep) * distance / Radius)) * Radius
                : Start + (End - Start) * (distance / Length);
        }

        /// <summary>Exact native distance from <paramref name="point"/> to this finite curve.</summary>
        internal double DistanceTo(Vector point) => nativeEntity.Value.ClosestPointTo(point).DistanceTo(point);

        /// <summary>The native point of this finite curve closest to <paramref name="point"/>.</summary>
        internal Vector ClosestPoint(Vector point) => nativeEntity.Value.ClosestPointTo(point);

        /// <summary>
        /// This curve from its start up to <paramref name="point"/>, which must be one of its own
        /// interior points (see <see cref="ClosestPoint"/>); an arc keeps its center and radius.
        /// </summary>
        internal Curve Until(Vector point) => Center is { } center
            ? new Curve(Start, point, center, Radius,
                System.Math.Sign(Sweep) * Travel(PortableMath.Atan2(point.Y - center.Y, point.X - center.X)))
            : new Curve(Start, point, null, 0, 0);

        internal bool Contains(Vector point) => Contains(point, Epsilon);

        /// <summary>On-support test with an admitted positional allowance (see <see cref="SameSupport(Curve, double)"/>).</summary>
        internal bool Contains(Vector point, double positionTolerance)
            => nativeEntity.Value.ClosestPointTo(point).DistanceTo(point) <= positionTolerance;

        /// <summary>
        /// Filters supporting-circle contacts against the actual finite arc span. The
        /// native angular padding is larger and must not turn an arc extension into a
        /// self-intersection at an adjacent nominal joint. This is not a radial test.
        /// </summary>
        internal bool IsOutsideArcSpan(Vector point) => Center.HasValue && !OnArc(point);

        internal bool IsFiniteArc => Center.HasValue && System.Math.Abs(Sweep) < TwoPi;

        internal IReadOnlyList<Vector> Contacts(Curve other, out bool overlap)
        {
            var same = SameSupport(other);
            // Two curves that meet end to end share that vertex, and the native query is
            // ill-conditioned there: circles meeting at a shallow angle, or a line meeting its own
            // fillet, put their root up to 1e-5 off the joint, which no joint tolerance can tell
            // from a cut that touches beside it, and a fillet's circle tangent inside the arc it
            // continues gives the supporting-circle query no root at all. Both shapes are known,
            // so their other intersection, if there is one, follows from the shared vertex
            // exactly instead, and no native query runs for the pair.
            var joint = same ? null : SharedVertex(other);
            List<Vector> points;
            if (joint is { } vertex)
            {
                points = [vertex];
                if (SecondIntersection(other, vertex) is { } second && second.DistanceTo(vertex) > Epsilon
                    && Contains(second) && other.Contains(second)
                    && !IsOutsideArcSpan(second) && !other.IsOutsideArcSpan(second))
                    points.Add(second);
            }
            else
            {
                var entity = nativeEntity.Value;
                var candidate = other.nativeEntity.Value;
                // Native arc filters discard NaN supporting-circle intersections. Inspect
                // both unfiltered queries first: roundoff can differ by operand direction.
                // Coincident supports have separate overlap handling below.
                if (Center is { } center && other.Center is { } otherCenter && !same)
                {
                    var support = new Circle(center, Radius);
                    var otherSupport = new Circle(otherCenter, other.Radius);
                    support.Intersects(otherSupport, out var forward);
                    otherSupport.Intersects(support, out var reverse);
                    foreach (var point in forward)
                        Validate(point);
                    foreach (var point in reverse)
                        Validate(point);
                }
                bool intersects;
                switch (candidate)
                {
                    case Line line: intersects = entity.Intersects(line, out points); break;
                    case Arc arc: intersects = entity.Intersects(arc, out points); break;
                    case Circle circle: intersects = entity.Intersects(circle, out points); break;
                    default: throw new NotSupportedException("Unsupported native boundary.");
                }
                if (!intersects)
                    points.Clear();
            }
            // Coincident circles produce NaNs in the native discrete-contact query.
            // Their support overlap is handled separately, without inventing crossings.
            // Supports that agree only within Epsilon (arcs of one circle whose centers were
            // each derived from their own endpoints) put a witness up to that far off the other
            // support. Test those spans at the admitted seam tolerance instead: shared spans
            // still refuse, while arcs that only meet at a joint or lie apart are not overlap.
            var witness = Center is { } c && other.Center is { } oc
                && (c.X != oc.X || c.Y != oc.Y || Radius != other.Radius) ? RaySeamTolerance : Epsilon;
            overlap = same && (InteriorWitness(Midpoint, other, witness)
                || InteriorWitness(other.Midpoint, this, witness)
                || InteriorWitness(Start, other, witness) || InteriorWitness(End, other, witness)
                || InteriorWitness(other.Start, this, witness) || InteriorWitness(other.End, this, witness));
            if (same)
                points.Clear();
            foreach (var point in points)
                Validate(point);
            // Analytic contacts of adjacent curves are certain; the ray guard below is for native queries.
            var nativeContactCount = joint.HasValue ? int.MaxValue : points.Count;
            foreach (var point in new[] { Start, End, other.Start, other.End })
                if (Contains(point) && other.Contains(point)
                    && !points.Exists(p => p.DistanceTo(point) <= Epsilon))
                    points.Add(point);
            // Existing exact line/ray contact semantics guard native queries which
            // suppress very short or nearly parallel intersections. Uncertainty refuses.
            if (Center is null && !SameSupport(other) && nativeContactCount == 0 && ExactLineContact(this, other, points))
                throw new NotSupportedException("Native contact query is numerically uncertain.");
            if (other.Center is null && Center.HasValue && nativeContactCount == 0 && ExactLineContact(other, this, points))
                throw new NotSupportedException("Native contact query is numerically uncertain.");
            return points;

            static bool InteriorWitness(Vector point, Curve curve, double tolerance) => curve.Contains(point, tolerance)
                && (curve.Start.DistanceTo(curve.End) <= Epsilon
                    || (point.DistanceTo(curve.Start) > tolerance && point.DistanceTo(curve.End) > tolerance));
        }

        /// <summary>
        /// The end this curve and <paramref name="other"/> share, within <see cref="Epsilon"/>, as
        /// this curve has it; null when they share none or either is a full circle.
        /// </summary>
        private Vector? SharedVertex(Curve other)
        {
            if (Center.HasValue && !IsFiniteArc || other.Center.HasValue && !other.IsFiniteArc)
                return null;
            foreach (var end in new[] { End, Start })
                if (end.DistanceTo(other.Start) <= Epsilon || end.DistanceTo(other.End) <= Epsilon)
                    return end;
            return null;
        }

        /// <summary>
        /// Where the supports of this curve and <paramref name="other"/> meet again, given that
        /// they meet at <paramref name="vertex"/>: two circles meet again at the vertex's mirror
        /// image across the line through their centers, and a line meets a circle again at the
        /// far end of its chord through the vertex. Two lines meet only once. The result is on
        /// both supports; it may be the vertex itself (tangency) or off either finite span.
        /// </summary>
        private Vector? SecondIntersection(Curve other, Vector vertex)
        {
            if (Center is { } center && other.Center is { } otherCenter)
            {
                var axis = otherCenter - center;
                var distance = otherCenter.DistanceTo(center);
                if (distance <= Epsilon)
                    return null;
                var unit = axis * (1 / distance);
                var foot = center + unit * Dot(vertex - center, unit);
                return foot * 2 - vertex;
            }
            if (Center is null && other.Center is null)
                return null;
            var line = Center is null ? this : other;
            var circle = Center is null ? other.Center!.Value : Center!.Value;
            if (line.Length <= Epsilon)
                return null;
            var direction = (line.End - line.Start) * (1 / line.Length);
            return vertex + direction * (2 * Dot(circle - vertex, direction));
        }

        /// <summary>
        /// Whether exact ray semantics find <paramref name="curve"/> touching <paramref name="line"/>
        /// anywhere except at a line endpoint the curve contains, which is already a recorded contact.
        /// Rays from both ends together cover the whole line. A ray stops short of a contained
        /// endpoint (both stop half-way when both endpoints are contained): a line meeting a
        /// tangent arc at their shared vertex is otherwise rediscovered there as a contact the
        /// native query missed, because rounding can drop the tangent root of its quadratic.
        /// For the same reason a ray hit within <see cref="RaySeamTolerance"/> of a
        /// <paramref name="recorded"/> contact is that contact: an arc lead ending tangent on a
        /// straight edge, mid-edge, has its end recorded and its double root dropped.
        /// </summary>
        private static bool ExactLineContact(Curve line, Curve curve, IReadOnlyList<Vector> recorded)
        {
            var direction = (line.End - line.Start) * (1 / line.Length);
            var startRecorded = curve.Contains(line.Start);
            var endRecorded = curve.Contains(line.End);
            var forward = endRecorded ? startRecorded ? line.Length / 2 : 0 : line.Length;
            var backward = startRecorded ? endRecorded ? line.Length / 2 : 0 : line.Length;
            return (forward > 0 && Unrecorded(line.Start, direction, forward))
                || (backward > 0 && Unrecorded(line.End, direction * -1, backward));

            bool Unrecorded(Vector origin, Vector ray, double length)
            {
                var hits = new List<double>();
                curve.ContactAfterStart(origin, ray, length, hits);
                foreach (var distance in hits)
                {
                    var hit = origin + ray * distance;
                    var known = false;
                    foreach (var point in recorded)
                        known |= point.DistanceTo(hit) <= RaySeamTolerance;
                    if (!known)
                        return true;
                }
                return false;
            }
        }


        internal static Curve Create(Vector start, Vector end, Vector? center, bool clockwise)
        {
            if (center is not { } c)
                return new Curve(start, end, null, 0, 0);
            Validate(c);
            var radius = start.DistanceTo(c);
            if (radius <= Epsilon || !double.IsFinite(radius)
                || System.Math.Abs(radius - end.DistanceTo(c)) > Epsilon * System.Math.Max(1, radius))
                throw new ArgumentException("Arc has zero or inconsistent radius.");
            var a = PortableMath.Atan2(start.Y - c.Y, start.X - c.X);
            var b = PortableMath.Atan2(end.Y - c.Y, end.X - c.X);
            var sweep = start.DistanceTo(end) <= Epsilon ? TwoPi
                : Normalize(clockwise ? a - b : b - a);
            return new Curve(start, end, c, radius, clockwise ? -sweep : sweep);
        }

        private double StartAngle => PortableMath.Atan2(Start.Y - Center.Value.Y, Start.X - Center.Value.X);
        private double Travel(double angle) => Normalize(Sweep < 0 ? StartAngle - angle : angle - StartAngle);
        private bool OnArc(Vector point) => Travel(PortableMath.Atan2(point.Y - Center.Value.Y,
            point.X - Center.Value.X)) <= System.Math.Abs(Sweep) + Epsilon / Radius
            || point.DistanceTo(Start) <= Epsilon || point.DistanceTo(End) <= Epsilon;

        // How far past r^2 a squared distance from the center still counts as touching the arc.
        // For small arcs this band reaches well beyond the radius (sqrt(1e-8) = 1e-4 as r -> 0).
        private double ContactSlack => Epsilon * System.Math.Max(1, Radius * 2);

        // The largest distance from the center that ContactAfterStart can count as contact.
        private double ContactReach => System.Math.Sqrt(Radius * Radius + ContactSlack);

        internal bool ContactAfterStart(Vector origin, Vector direction, double length,
            List<double> contacts = null)
        {
            if (Center is { } center)
            {
                // Intersect the actual circle, not an inscribed chord polygon: tangencies
                // and short arcs must not vanish between tessellation vertices.
                var relative = center - origin;
                var projection = Dot(relative, direction);
                var perpendicular = Cross(relative, direction);
                var square = Radius * Radius - perpendicular * perpendicular;
                if (square < -ContactSlack)
                    return false;
                var offset = System.Math.Sqrt(System.Math.Max(0, square));
                return contacts == null
                    ? Hit(projection - offset) || Hit(projection + offset)
                    : Hit(projection - offset) | Hit(projection + offset);

                bool Hit(double distance) => distance > Epsilon && distance <= length + Epsilon
                    && OnArc(origin + direction * System.Math.Clamp(distance, 0, length))
                    && Record(distance);
            }
            var edge = End - Start;
            var relativeStart = Start - origin;
            var denominator = Cross(direction, edge);
            if (System.Math.Abs(denominator) <= 1e-12 * System.Math.Max(1, Length))
            {
                if (System.Math.Abs(Cross(relativeStart, direction)) > Epsilon)
                    return false;
                var a = Dot(relativeStart, direction);
                var b = Dot(End - origin, direction);
                var low = System.Math.Max(0, System.Math.Min(a, b));
                var high = System.Math.Min(length, System.Math.Max(a, b));
                return high > Epsilon && low <= high + Epsilon && Record(low) && Record(high);
            }
            var distanceAlongRapid = Cross(relativeStart, edge) / denominator;
            var fractionAlongEdge = Cross(relativeStart, direction) / denominator;
            return distanceAlongRapid > Epsilon && distanceAlongRapid <= length + Epsilon
                && fractionAlongEdge >= -Epsilon / System.Math.Max(Length, Epsilon)
                && fractionAlongEdge <= 1 + Epsilon / System.Math.Max(Length, Epsilon)
                && Record(distanceAlongRapid);

            bool Record(double distance)
            {
                contacts?.Add(System.Math.Clamp(distance, 0, length));
                return true;
            }
        }

        /// <summary>
        /// Whether an endpoint, or the top or bottom of an arc's circle, lies within
        /// <paramref name="band"/> of height <paramref name="y"/>.
        /// </summary>
        internal bool HasVertexNear(double y, double band) =>
            System.Math.Abs(Start.Y - y) <= band || System.Math.Abs(End.Y - y) <= band
            || Center is { } center && (System.Math.Abs(center.Y + Radius - y) <= band
                || System.Math.Abs(center.Y - Radius - y) <= band);

        /// <summary>
        /// Whether a ray running in +X from <paramref name="point"/>, at height
        /// <paramref name="rayY"/> (see <see cref="RayY"/>), crosses this curve.
        /// </summary>
        internal bool CrossesRay(Vector point, double rayY)
        {
            // Ray parity needs both edges meeting at a shared vertex to agree which side of the ray
            // that vertex is on. Rings are only nominally closed: capture admits closure seams and
            // PEP-converted or rotated geometry carries sub-micro-inch vertex jogs, so an exact
            // comparison can split one vertex across the ray and report far-away exterior points as
            // interior — which made LeadPathValidator refuse leads that could touch nothing.
            // Snapping within the admitted seam tolerance keeps the decision consistent on both
            // edges; real features (notches, tabs, arc spans) are far larger than the tolerance and
            // still count. Containment of a point that itself lies within the tolerance of a
            // boundary edge stays ambiguous by design, exactly as it was before.
            if (Center is not { } center)
                return (Start.Y > rayY) != (End.Y > rayY)
                    && Start.X + (point.Y - Start.Y) * (End.X - Start.X) / (End.Y - Start.Y) > point.X;

            // Split arcs at vertical extrema, giving monotone-Y pieces. Apply the same
            // half-open endpoint rule as a polygon ray test, solving X on the native
            // circle. This handles full circles, reversed arcs and shared vertices.
            var breaks = new List<double> { 0, System.Math.Abs(Sweep) };
            foreach (var angle in new[] { System.Math.PI / 2, 3 * System.Math.PI / 2 })
            {
                var travel = Travel(angle);
                if (travel > 0 && travel < System.Math.Abs(Sweep))
                    breaks.Add(travel);
            }
            breaks.Sort();
            var inside = false;
            for (var i = 1; i < breaks.Count; i++)
            {
                var a = StartAngle + System.Math.Sign(Sweep) * breaks[i - 1];
                var b = StartAngle + System.Math.Sign(Sweep) * breaks[i];
                var ya = i == 1 ? Start.Y : center.Y + Radius * PortableMath.Sin(a);
                var yb = i == breaks.Count - 1 ? End.Y : center.Y + Radius * PortableMath.Sin(b);
                if ((ya > rayY) == (yb > rayY))
                    continue;
                var dy = point.Y - center.Y;
                var dx = System.Math.Sqrt(System.Math.Max(0, Radius * Radius - dy * dy));
                var x = center.X + (PortableMath.Cos((a + b) / 2) >= 0 ? dx : -dx);
                if (x > point.X)
                    inside = !inside;
            }
            return inside;
        }
    }
}
