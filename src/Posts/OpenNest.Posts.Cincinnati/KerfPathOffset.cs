using System;
using System.Collections.Generic;
using OpenNest.CNC;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Posts.Cincinnati;

/// <summary>
/// Offsets one feature's cutting path for <see cref="KerfMode.PreApplied"/>: the motions after
/// the pierce rapid (lead-in, contour, overcut, lead-out) move as one open chain by a distance
/// to the side the kerf compensation names, as G41/G42 would on the control. Lines shift along
/// their side normal; arcs keep their center and change radius. Outside corners get an arc of
/// that distance around the original corner; inside corners trim both neighbors to where they
/// meet. The pierce stays where it was planned. Paths that cannot be offset safely are refused
/// rather than posted nominal.
/// </summary>
public static class KerfPathOffset
{
    /// <summary>Shortest segment, corner chord or offset radius the offset path may keep.</summary>
    public const double MinLength = 0.0001;

    private const double TangentSine = 1e-6;
    private const double FullTurn = 2 * System.Math.PI;

    private const string Remedy =
        "Move the lead-in or change the contour, or set the post's Kerf compensation to "
        + "ControllerSide.";

    /// <summary>
    /// The feature's codes with every cutting move offset by <paramref name="distance"/> to
    /// <paramref name="side"/> of travel (<see cref="KerfType.Left"/> = G41's side).
    /// </summary>
    /// <exception cref="InvalidOperationException">The path cannot be offset safely.</exception>
    public static List<ICode> Offset(
        IReadOnlyList<ICode> codes, KerfType side, double distance, string partName)
    {
        if (side == KerfType.None || distance <= 0)
            return new List<ICode>(codes);

        var output = new List<ICode>();
        var first = CopyPrefix(codes, output, partName, out var pierce);
        var segments = ReadSegments(codes, first, pierce, partName);
        if (segments.Count == 0)
            return new List<ICode>(codes);

        var sign = side == KerfType.Left ? 1.0 : -1.0;
        foreach (var segment in segments)
            OffsetSegment(segment, sign * distance, partName);
        segments[0].Start = segments[0].IsArc ? segments[0].Start : pierce;

        var corners = new Segment[segments.Count];
        for (var i = 0; i + 1 < segments.Count; i++)
            corners[i] = Join(segments[i], segments[i + 1], sign, distance, partName);
        CloseContour(segments, corners, sign, partName);

        foreach (var segment in segments)
            Validate(segment, partName);

        if (segments[0].IsArc && pierce.DistanceTo(segments[0].Start) > MinLength)
            output.Add(new LinearMove(segments[0].Start) { Layer = LayerType.Leadin });
        for (var i = 0; i < segments.Count; i++)
        {
            output.Add(segments[i].ToMotion());
            if (corners[i] != null)
                output.Add(corners[i].ToMotion());
        }

        return output;
    }

    private sealed class Segment
    {
        public bool IsArc;
        public bool IsCorner;
        public LayerType Layer;
        public RotationType Rotation;
        public Vector OriginalStart;
        public Vector OriginalEnd;
        public Vector Center;
        public double OriginalSweep;

        /// <summary>Line direction (unit) or nothing for arcs.</summary>
        public Vector Direction;

        /// <summary>A point on the offset line, for intersections.</summary>
        public Vector Anchor;
        public double Radius;
        public Vector Start;
        public Vector End;

        public Vector StartTangent => IsArc ? ArcTangent(OriginalStart) : Direction;

        public Vector EndTangent => IsArc ? ArcTangent(OriginalEnd) : Direction;

        private Vector ArcTangent(Vector point)
        {
            var radial = (point - Center).Normalize();
            return Rotation == RotationType.CCW
                ? new Vector(-radial.Y, radial.X)
                : new Vector(radial.Y, -radial.X);
        }

        public Motion ToMotion() => IsArc
            ? new ArcMove(End, Center, Rotation) { Layer = Layer }
            : new LinearMove(End) { Layer = Layer };
    }

    /// <summary>Copies the codes before the first cutting move; returns its index.</summary>
    private static int CopyPrefix(
        IReadOnlyList<ICode> codes, List<ICode> output, string partName, out Vector pierce)
    {
        Vector? found = null;
        var i = 0;
        for (; i < codes.Count && codes[i] is not (LinearMove or ArcMove); i++)
        {
            RefuseLockMarker(codes[i], partName);
            if (codes[i] is RapidMove rapid && found == null)
                found = rapid.EndPoint;
            output.Add(codes[i]);
        }

        if (found == null && i < codes.Count)
            throw Refuse(partName, "a contour has no pierce rapid before its first cut");
        pierce = found ?? Vector.Zero;
        return i;
    }

    private static List<Segment> ReadSegments(
        IReadOnlyList<ICode> codes, int first, Vector pierce, string partName)
    {
        var segments = new List<Segment>();
        var current = pierce;
        for (var i = first; i < codes.Count; i++)
        {
            RefuseLockMarker(codes[i], partName);
            if (codes[i] is RapidMove)
                throw Refuse(partName,
                    "a contour has a rapid inside its cut (a tab or gap), so it is not one path");
            if (codes[i] is Motion { VariableRefs.Count: > 0 })
                throw Refuse(partName,
                    "its path uses program variables, which the post cannot offset");

            if (codes[i] is LinearMove line && line.EndPoint.DistanceTo(current) >= MinLength)
            {
                segments.Add(LineSegment(current, line.EndPoint, line.Layer));
                current = line.EndPoint;
            }
            else if (codes[i] is ArcMove arc)
            {
                segments.Add(ArcSegment(current, arc));
                current = arc.EndPoint;
            }
        }

        return segments;
    }

    private static void RefuseLockMarker(ICode code, string partName)
    {
        if (HeadHeightLock.IsLock(code) || HeadHeightLock.IsUnlock(code))
            throw Refuse(partName, "it holds a head-height lock");
    }

    private static Segment LineSegment(Vector start, Vector end, LayerType layer) => new()
    {
        Layer = layer,
        OriginalStart = start,
        OriginalEnd = end,
        Direction = (end - start).Normalize(),
    };

    private static Segment ArcSegment(Vector start, ArcMove arc)
    {
        var segment = new Segment
        {
            IsArc = true,
            Layer = arc.Layer,
            Rotation = arc.Rotation,
            OriginalStart = start,
            OriginalEnd = arc.EndPoint,
            Center = arc.CenterPoint,
        };
        segment.OriginalSweep = IsFullCircle(start, arc.EndPoint)
            ? FullTurn
            : Sweep(start, arc.EndPoint, arc.CenterPoint, arc.Rotation);
        return segment;
    }

    /// <param name="offset">Signed distance: positive to the left of travel.</param>
    private static void OffsetSegment(Segment segment, double offset, string partName)
    {
        if (!segment.IsArc)
        {
            var normal = new Vector(-segment.Direction.Y, segment.Direction.X) * offset;
            segment.Start = segment.OriginalStart + normal;
            segment.End = segment.OriginalEnd + normal;
            segment.Anchor = segment.End;
            return;
        }

        var radius = segment.OriginalStart.DistanceTo(segment.Center);
        // Left of a CCW arc's travel is toward its center.
        var leftShrinks = segment.Rotation == RotationType.CCW ? 1.0 : -1.0;
        segment.Radius = radius - leftShrinks * offset;
        if (radius < MinLength || segment.Radius <= MinLength)
            throw Refuse(partName,
                $"an arc of radius {radius:0.####} is not larger than half the kerf "
                + $"({System.Math.Abs(offset):0.####})");

        segment.Start = PointAtRadius(segment.OriginalStart, segment.Center, segment.Radius);
        segment.End = PointAtRadius(segment.OriginalEnd, segment.Center, segment.Radius);
    }

    private static Vector PointAtRadius(Vector point, Vector center, double radius) =>
        center + (point - center).Normalize() * radius;

    /// <summary>
    /// Joins two offset neighbors at their original shared vertex; returns the corner arc an
    /// outside corner needs, or null.
    /// </summary>
    private static Segment Join(Segment a, Segment b, double sign, double distance, string partName)
    {
        var (cross, dot) = Turn(a.EndTangent, b.StartTangent);
        if (System.Math.Abs(cross) < TangentSine && dot < 0)
            throw Refuse(partName, "its path turns straight back on itself");

        if (a.End.DistanceTo(b.Start) < MinLength)
        {
            b.Start = a.End;
            return null;
        }

        var vertex = a.OriginalEnd;
        if (sign * cross < 0)
            return Corner(a.End, b.Start, vertex, distance, sign, b.Layer);

        var meet = Intersection(a, b, vertex, partName);
        a.End = meet;
        b.Start = meet;
        return null;
    }

    private static Segment Corner(
        Vector start, Vector end, Vector vertex, double distance, double sign, LayerType layer)
    {
        var rotation = sign > 0 ? RotationType.CW : RotationType.CCW;
        return new Segment
        {
            IsArc = true,
            IsCorner = true,
            Layer = layer,
            Rotation = rotation,
            OriginalStart = start,
            OriginalEnd = end,
            Center = vertex,
            Radius = distance,
            Start = start,
            End = end,
        };
    }

    /// <summary>
    /// Where the contour closes on its own first segment with no overcut, an inside corner
    /// there would gouge the part: trim the last contour segment back to the first one.
    /// </summary>
    private static void CloseContour(
        List<Segment> segments, Segment[] corners, double sign, string partName)
    {
        var first = segments.FindIndex(s => s.Layer != LayerType.Leadin);
        if (first < 0)
            return;

        var start = segments[first];
        var last = -1;
        for (var i = first + 1; i < segments.Count && last < 0; i++)
            if (segments[i].OriginalEnd.DistanceTo(start.OriginalStart) < MinLength)
                last = i;
        if (last < 0 || ContinuesInto(segments, last, start))
            return;

        var closing = segments[last];
        var (cross, dot) = Turn(closing.EndTangent, start.StartTangent);
        var tangent = System.Math.Abs(cross) < TangentSine && dot > 0;
        if (tangent || sign * cross < 0)
            return;

        if (last + 1 < segments.Count && segments[last + 1].IsArc)
            throw Refuse(partName,
                "its arc lead-out starts at an inside corner of the contour");

        closing.End = Intersection(closing, start, start.OriginalStart, partName);
        corners[last] = null;
        if (last + 1 < segments.Count)
            segments[last + 1].Start = closing.End;
    }

    /// <summary>True when the segment after <paramref name="last"/> repeats the first.</summary>
    private static bool ContinuesInto(List<Segment> segments, int last, Segment start)
    {
        if (last + 1 >= segments.Count)
            return false;
        var next = segments[last + 1];
        return next.IsArc == start.IsArc
            && next.OriginalStart.DistanceTo(start.OriginalStart) < MinLength
            && next.StartTangent.DotProduct(start.StartTangent) > 1 - TangentSine;
    }

    private static (double cross, double dot) Turn(Vector from, Vector to) =>
        (from.X * to.Y - from.Y * to.X, from.DotProduct(to));

    private static Vector Intersection(Segment a, Segment b, Vector vertex, string partName)
    {
        var candidates = (a.IsArc, b.IsArc) switch
        {
            (false, false) => LineLine(a.Anchor, a.Direction, b.Anchor, b.Direction),
            (false, true) => LineCircle(a.Anchor, a.Direction, b.Center, b.Radius),
            (true, false) => LineCircle(b.Anchor, b.Direction, a.Center, a.Radius),
            _ => CircleCircle(a.Center, a.Radius, b.Center, b.Radius),
        };

        Vector? nearest = null;
        foreach (var point in candidates)
            if (nearest == null || point.DistanceTo(vertex) < nearest.Value.DistanceTo(vertex))
                nearest = point;
        return nearest
            ?? throw Refuse(partName, "two neighboring segments no longer meet once offset");
    }

    private static List<Vector> LineLine(Vector p1, Vector d1, Vector p2, Vector d2)
    {
        var denominator = d1.X * d2.Y - d1.Y * d2.X;
        if (System.Math.Abs(denominator) < 1e-12)
            return new List<Vector>();
        var between = p2 - p1;
        var t = (between.X * d2.Y - between.Y * d2.X) / denominator;
        return new List<Vector> { p1 + d1 * t };
    }

    private static List<Vector> LineCircle(Vector point, Vector direction, Vector center, double r)
    {
        var fromCenter = point - center;
        var b = fromCenter.DotProduct(direction);
        var discriminant = b * b - (fromCenter.DotProduct(fromCenter) - r * r);
        if (discriminant < 0)
            return new List<Vector>();
        var root = System.Math.Sqrt(discriminant);
        return new List<Vector>
        {
            point + direction * (-b - root),
            point + direction * (-b + root),
        };
    }

    private static List<Vector> CircleCircle(Vector c1, double r1, Vector c2, double r2)
    {
        var between = c2 - c1;
        var d = between.DistanceTo(Vector.Zero);
        if (d < 1e-12 || d > r1 + r2 || d < System.Math.Abs(r1 - r2))
            return new List<Vector>();
        var along = (r1 * r1 - r2 * r2 + d * d) / (2 * d);
        var height = System.Math.Sqrt(System.Math.Max(0, r1 * r1 - along * along));
        var middle = c1 + between * (along / d);
        var across = new Vector(-between.Y, between.X) * (height / d);
        return new List<Vector> { middle + across, middle - across };
    }

    /// <summary>Refuses a segment an inside corner trimmed to nothing or past its start.</summary>
    private static void Validate(Segment segment, string partName)
    {
        if (segment.IsCorner)
            return;

        if (!segment.IsArc)
        {
            if ((segment.End - segment.Start).DotProduct(segment.Direction) < MinLength)
                throw Refuse(partName, NarrowerThanKerf);
            return;
        }

        var sweep = Sweep(segment.Start, segment.End, segment.Center, segment.Rotation);
        if (sweep * segment.Radius < MinLength && segment.OriginalSweep == FullTurn
            && segment.Start.DistanceTo(segment.End) < MinLength)
            sweep = FullTurn;
        if (sweep * segment.Radius < MinLength || sweep > segment.OriginalSweep + 1e-9)
            throw Refuse(partName, NarrowerThanKerf);
    }

    private const string NarrowerThanKerf =
        "a feature is narrower than the kerf, so offsetting it leaves no path";

    private static double Sweep(Vector from, Vector to, Vector center, RotationType rotation)
    {
        var start = PortableMath.Atan2(from.Y - center.Y, from.X - center.X);
        var end = PortableMath.Atan2(to.Y - center.Y, to.X - center.X);
        var sweep = rotation == RotationType.CCW ? end - start : start - end;
        while (sweep < 0)
            sweep += FullTurn;
        while (sweep >= FullTurn)
            sweep -= FullTurn;
        return sweep;
    }

    private static bool IsFullCircle(Vector start, Vector end) =>
        Tolerance.IsEqualTo(start.X, end.X) && Tolerance.IsEqualTo(start.Y, end.Y);

    private static InvalidOperationException Refuse(string partName, string cause) =>
        new($"Kerf compensation PreApplied cannot offset the path of part '{partName}': "
            + $"{cause}. {Remedy}");
}
