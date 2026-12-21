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
/// meet. Leads never trim the contour: they meet it where its offset starts and ends, and a
/// contour that closes on its start vertex comes back to that same offset point. The pierce
/// stays where it was planned; head-height lock markers stay at their joins. Paths that cannot
/// be offset safely are refused rather than posted nominal.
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
        var segments = ReadSegments(codes, first, pierce, partName, out var markers);
        if (segments.Count == 0)
            return new List<ICode>(codes);

        var sign = side == KerfType.Left ? 1.0 : -1.0;
        foreach (var segment in segments)
            OffsetSegment(segment, sign * distance, partName);

        // The contour runs from the first segment after the lead-in to the lead-out; leads
        // meet it where its own offset starts and ends and never trim it.
        var contour = segments.FindIndex(s => s.Layer != LayerType.Leadin);
        var leadOut = contour < 0 ? -1 : segments.FindIndex(contour, IsLeadOut);
        if (leadOut < 0)
            leadOut = segments.Count;
        if (contour < 0 || contour >= leadOut)
            (contour, leadOut) = (0, segments.Count);

        // Only a line lead-in starts at the pierce; anything else keeps its offset start
        // and is reached by a short move from the pierce.
        var piercesLeadIn = contour > 0 && !segments[0].IsArc;
        if (piercesLeadIn)
            Retarget(segments[0], pierce, segments[0].End);

        var corners = new Segment[segments.Count];
        for (var i = 0; i + 1 < segments.Count; i++)
            if (i + 1 != contour && i + 1 != leadOut)
                corners[i] = Join(segments[i], segments[i + 1], sign, distance, partName);
        CloseContour(segments, corners, contour, leadOut, sign, distance, partName);

        if (contour > 0)
            corners[contour - 1] = JoinLeadIn(
                segments[contour - 1], segments[contour], sign, distance, partName);
        Segment leadOutBridge = null;
        if (leadOut < segments.Count)
            leadOutBridge = JoinLeadOut(corners[leadOut - 1]?.End ?? segments[leadOut - 1].End,
                segments[leadOut - 1], segments[leadOut], sign, distance, partName);

        foreach (var segment in segments)
            Validate(segment, partName);

        if (!piercesLeadIn && pierce.DistanceTo(segments[0].Start) > MinLength)
            output.Add(new LinearMove(segments[0].Start) { Layer = LayerType.Leadin });
        foreach (var (position, marker) in markers)
            if (position == 0)
                output.Add(marker);
        for (var i = 0; i < segments.Count; i++)
        {
            output.Add(segments[i].ToMotion());
            var bridge = i + 1 == leadOut ? leadOutBridge : null;
            if (corners[i] != null)
                output.Add(corners[i].ToMotion());
            if (bridge != null)
                output.Add(bridge.ToMotion());

            // A head-height lock or unlock between two segments stays at their join; one
            // where an arc now rounds that join has no single place left.
            var rounded = i + 1 < segments.Count && (corners[i] != null || bridge != null);
            foreach (var (position, marker) in markers)
                if (position == i + 1)
                {
                    if (rounded)
                        throw Refuse(partName,
                            "a head-height lock sits at a corner the offset rounds");
                    output.Add(marker);
                }
        }

        return output;
    }

    private static bool IsLeadOut(Segment segment) => segment.Layer == LayerType.Leadout;

    /// <summary>Moves a line's ends; its direction follows.</summary>
    private static void Retarget(Segment line, Vector start, Vector end)
    {
        line.Start = start;
        line.End = end;
        line.Anchor = end;
        if (start.DistanceTo(end) >= MinLength)
            line.Direction = (end - start).Normalize();
    }

    /// <summary>
    /// Ends the lead-in where the contour's offset starts: a line lead-in is retargeted there;
    /// an arc lead-in that does not already meet it gets an outside-corner arc to it.
    /// </summary>
    private static Segment JoinLeadIn(
        Segment lead, Segment contour, double sign, double distance, string partName)
    {
        if (!lead.IsArc)
        {
            Retarget(lead, lead.Start, contour.Start);
            return null;
        }

        if (lead.End.DistanceTo(contour.Start) < MinLength)
        {
            lead.End = contour.Start;
            return null;
        }

        return BridgeArcLead(lead.End, contour.Start, lead.EndTangent, contour.StartTangent,
            contour.OriginalStart, sign, distance, lead.Layer, partName);
    }

    /// <summary>
    /// Starts the lead-out where the contour's offset ends (<paramref name="contourEnd"/>): a
    /// line lead-out is retargeted from there; an arc lead-out that does not already meet it is
    /// reached by an outside-corner arc.
    /// </summary>
    private static Segment JoinLeadOut(Vector contourEnd, Segment contour, Segment lead,
        double sign, double distance, string partName)
    {
        if (!lead.IsArc)
        {
            Retarget(lead, contourEnd, lead.End);
            return null;
        }

        if (contourEnd.DistanceTo(lead.Start) < MinLength)
        {
            lead.Start = contourEnd;
            return null;
        }

        return BridgeArcLead(contourEnd, lead.Start, contour.EndTangent, lead.StartTangent,
            contour.OriginalEnd, sign, distance, lead.Layer, partName);
    }

    /// <summary>
    /// An arc lead that turns off the contour at an outside corner is joined to it the way two
    /// contour segments are: an arc of the offset distance around the original vertex. Any other
    /// gap would have to cut through the part or skip some of its edge, so it is refused.
    /// </summary>
    private static Segment BridgeArcLead(Vector from, Vector to, Vector inTangent,
        Vector outTangent, Vector vertex, double sign, double distance, LayerType layer,
        string partName)
    {
        var (cross, _) = Turn(inTangent, outTangent);
        var onCorner = System.Math.Abs(from.DistanceTo(vertex) - distance) < MinLength
            && System.Math.Abs(to.DistanceTo(vertex) - distance) < MinLength;
        if (sign * cross >= 0 || !onCorner)
            throw Refuse(partName,
                "an arc lead-in or lead-out meets the contour at an inside corner");
        return Corner(from, to, vertex, distance, sign, layer);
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
            ? IsCorner
                ? new KerfCornerArc(End, Center, Rotation) { Layer = Layer }
                : new ArcMove(End, Center, Rotation) { Layer = Layer }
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
            if (codes[i] is RapidMove rapid && found == null)
                found = rapid.EndPoint;
            output.Add(codes[i]);
        }

        if (found == null && i < codes.Count)
            throw Refuse(partName, "a contour has no pierce rapid before its first cut");
        pierce = found ?? Vector.Zero;
        return i;
    }

    /// <summary>
    /// The cutting segments from <paramref name="first"/> on; head-height lock and unlock
    /// markers are kept in <paramref name="markers"/> with the count of segments before them.
    /// </summary>
    private static List<Segment> ReadSegments(IReadOnlyList<ICode> codes, int first,
        Vector pierce, string partName, out List<(int position, ICode marker)> markers)
    {
        var segments = new List<Segment>();
        markers = new List<(int, ICode)>();
        var current = pierce;
        for (var i = first; i < codes.Count; i++)
        {
            if (HeadHeightLock.IsLock(codes[i]) || HeadHeightLock.IsUnlock(codes[i]))
            {
                markers.Add((segments.Count, codes[i]));
                continue;
            }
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
    /// Closes the contour on its own offset start when it comes back to its start vertex: an
    /// outside corner there gets its arc and an inside corner trims both the closing and the
    /// first segment, so the lead-in (joined afterwards) and the closing segment meet at one
    /// point and no edge is left uncut or gouged. With an overcut after the closure the main
    /// joins have already trimmed the closing segment against the overcut, which retraces the
    /// first segment, so at an inside corner the first segment starts at that same meet.
    /// </summary>
    private static void CloseContour(List<Segment> segments, Segment[] corners, int contour,
        int leadOut, double sign, double distance, string partName)
    {
        var start = segments[contour];
        var last = -1;
        for (var k = leadOut - 1; k > contour; k--)
        {
            if (segments[k].OriginalEnd.DistanceTo(start.OriginalStart) < MinLength)
            {
                last = k;
                break;
            }
        }
        if (last < 0)
            return;

        var closing = segments[last];
        if (last < leadOut - 1)
        {
            // An overcut follows: an inside corner leaves no corner arc at the closure. The meet
            // the main joins left lies on the first segment's offset only when the overcut
            // retraces that segment; any other follower would skew the first edge, and leaving
            // it untrimmed would enter on the wall, so neither is posted.
            var (turn, _) = Turn(closing.EndTangent, start.StartTangent);
            if (corners[last] != null || sign * turn < 0)
                return;
            if (!Retraces(segments[last + 1], start, closing))
                throw Refuse(partName,
                    "the cut runs on past its start without retracing its first edge");
            start.Start = closing.End;
            return;
        }

        if (closing.End.DistanceTo(start.Start) < MinLength)
        {
            closing.End = start.Start;
            return;
        }

        var (cross, dot) = Turn(closing.EndTangent, start.StartTangent);
        if (System.Math.Abs(cross) < TangentSine && dot < 0)
            throw Refuse(partName, "its path turns straight back on itself");
        if (sign * cross < 0)
        {
            corners[last] = Corner(
                closing.End, start.Start, start.OriginalStart, distance, sign, start.Layer);
            return;
        }

        var meet = Intersection(closing, start, start.OriginalStart, partName);
        closing.End = meet;
        start.Start = meet;
    }

    /// <summary>
    /// True when <paramref name="next"/> runs along <paramref name="first"/>'s offset, judged by
    /// position: the closing segment's trimmed end (the start the first segment will take) and
    /// <paramref name="next"/>'s end both lie on the first segment's offset within
    /// <see cref="MinLength"/>, so the skew the shared start can add stays below it even when an
    /// imported overcut's endpoint was rounded.
    /// </summary>
    private static bool Retraces(Segment next, Segment first, Segment closing)
    {
        if (next.IsArc != first.IsArc)
            return false;
        if (next.IsArc)
            return next.Rotation == first.Rotation
                && System.Math.Abs(closing.End.DistanceTo(first.Center) - first.Radius) < MinLength
                && System.Math.Abs(next.End.DistanceTo(first.Center) - first.Radius) < MinLength
                && System.Math.Abs(ArcMidpoint(closing.End, next).DistanceTo(first.Center)
                    - first.Radius) < MinLength;

        var (_, dot) = Turn(next.Direction, first.Direction);
        var (meetOff, _) = Turn(closing.End - first.Start, first.Direction);
        var (endOff, _) = Turn(next.End - first.Start, first.Direction);
        return dot > 0 && System.Math.Abs(meetOff) < MinLength
            && System.Math.Abs(endOff) < MinLength;
    }

    /// <summary>
    /// The point halfway along <paramref name="arc"/>'s offset circle from
    /// <paramref name="from"/> to its end, in its rotation: a bulge check between two points
    /// that already lie on another circle.
    /// </summary>
    private static Vector ArcMidpoint(Vector from, Segment arc)
    {
        var start = PortableMath.Atan2(from.Y - arc.Center.Y, from.X - arc.Center.X);
        var end = PortableMath.Atan2(arc.End.Y - arc.Center.Y, arc.End.X - arc.Center.X);
        var sweep = end - start;
        if (arc.Rotation == RotationType.CCW)
        {
            while (sweep <= 0)
                sweep += 2 * System.Math.PI;
        }
        else
        {
            while (sweep >= 0)
                sweep -= 2 * System.Math.PI;
        }
        var mid = start + sweep / 2;
        return new Vector(arc.Center.X + arc.Radius * PortableMath.Cos(mid),
            arc.Center.Y + arc.Radius * PortableMath.Sin(mid));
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

/// <summary>
/// An arc <see cref="KerfPathOffset"/> inserts to round an outside corner. It stands for the
/// sharp corner of the programmed path, so it is cut at the linear feed of its neighbors, as
/// the control cuts that corner under G41/G42, not at a small-radius arc feed.
/// </summary>
internal sealed class KerfCornerArc : ArcMove
{
    public KerfCornerArc(Vector endPoint, Vector centerPoint, RotationType rotation)
        : base(endPoint, centerPoint, rotation)
    {
    }
}
