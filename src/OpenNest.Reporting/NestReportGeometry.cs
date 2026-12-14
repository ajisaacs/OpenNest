using System.Collections.Immutable;
using OpenNest.CNC;
using OpenNest.Converters;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Reporting;

internal static class NestReportGeometry
{
    internal static ReportGeometry Capture(Program? program, Vector location, string context)
    {
        ValidatePoint(location, context);
        var current = new Vector();
        // ConvertProgram recurses without cycle/null guards and silently skips unknown codes.
        // Validate first; never clone through SubProgramCall's rotating setters.
        ValidateProgram(program, ref current, new HashSet<Program>(ReferenceEqualityComparer.Instance), context);
        var entities = ConvertProgram.ToGeometry(program!);
        var contours = ImmutableArray.CreateBuilder<ReportContour>();
        var segments = ImmutableArray.CreateBuilder<ReportSegment>();
        var left = double.PositiveInfinity;
        var bottom = double.PositiveInfinity;
        var right = double.NegativeInfinity;
        var top = double.NegativeInfinity;

        void Flush()
        {
            if (segments.Count == 0)
                return;
            var closed = SamePoint(segments[0].Start, segments[^1].End);
            contours.Add(new ReportContour(segments.ToImmutable(), closed));
            segments.Clear();
        }

        foreach (var entity in entities)
        {
            if (!SpecialLayers.IsMaterial(entity.Layer)
                || entity.Layer == SpecialLayers.Leadin || entity.Layer == SpecialLayers.Leadout)
            {
                Flush();
                continue;
            }

            if (Segment(entity, location, context) is not { } segment)
                continue;
            if (entity is Circle || segments.Count > 0 && !SamePoint(segments[^1].End, segment.Start))
                Flush();
            segments.Add(segment);
            if (SamePoint(segments[0].Start, segment.End))
                Flush();

            var box = entity.BoundingBox;
            var low = Point(new Vector(box.Left, box.Bottom), location, context);
            var high = Point(new Vector(box.Right, box.Top), location, context);
            left = System.Math.Min(left, low.X);
            bottom = System.Math.Min(bottom, low.Y);
            right = System.Math.Max(right, high.X);
            top = System.Math.Max(top, high.Y);
        }
        Flush();
        if (contours.Count == 0)
            throw Error(context, "missing drawable material geometry.");
        if (!double.IsFinite(right - left) || !double.IsFinite(top - bottom))
            throw Error(context, "geometry bounds are not finite.");
        return new ReportGeometry(contours.ToImmutable(), new ReportBounds(left, bottom, right, top));
    }

    /// <summary>
    /// The program's etch (scribe) marks as strokes, joined where one move starts at the last
    /// one's end. Call after <see cref="Capture"/>, which validates the program. Marks add
    /// nothing to the part's bounds.
    /// </summary>
    internal static ImmutableArray<ReportContour> CaptureMarks(Program program, Vector location, string context)
    {
        var contours = ImmutableArray.CreateBuilder<ReportContour>();
        var segments = ImmutableArray.CreateBuilder<ReportSegment>();

        void Flush()
        {
            if (segments.Count == 0)
                return;
            contours.Add(new ReportContour(segments.ToImmutable(), SamePoint(segments[0].Start, segments[^1].End)));
            segments.Clear();
        }

        foreach (var entity in ConvertProgram.ToGeometry(program))
        {
            if (!SpecialLayers.IsMark(entity.Layer))
            {
                Flush();
                continue;
            }
            if (Segment(entity, location, context) is not { } segment)
                continue;
            if (entity is Circle || segments.Count > 0 && !SamePoint(segments[^1].End, segment.Start))
                Flush();
            segments.Add(segment);
        }
        Flush();
        return contours.ToImmutable();
    }

    /// <summary>
    /// Marks captured in a drawing's frame, turned by <paramref name="rotation"/> (radians,
    /// counterclockwise about the origin) and moved to <paramref name="location"/>, as a part
    /// places its drawing. Values only: no program is cloned or turned.
    /// </summary>
    internal static ImmutableArray<ReportContour> PlaceMarks(ImmutableArray<ReportContour> marks, double rotation,
        Vector location, string context)
    {
        if (!double.IsFinite(rotation))
            throw Error(context, "invalid part rotation.");
        ValidatePoint(location, context);
        var (sin, cos) = System.Math.SinCos(rotation);
        ReportPoint Place(ReportPoint point) =>
            Point(new Vector(point.X * cos - point.Y * sin, point.X * sin + point.Y * cos), location, context);
        return [.. marks.Select(mark => new ReportContour([.. mark.Segments.Select(segment => segment with
        {
            Start = Place(segment.Start),
            End = Place(segment.End),
            Center = segment.Center == null ? null : Place(segment.Center),
            StartAngle = segment.Center == null ? segment.StartAngle : segment.StartAngle + rotation,
        })], mark.Closed))];
    }

    /// <summary>
    /// <paramref name="bounds"/> grown to take in <paramref name="marks"/>, arcs by their true
    /// extents. Only for fitting a picture that shows both: a part's own bounds never include
    /// its marks.
    /// </summary>
    internal static ReportBounds WithMarks(ReportBounds bounds, ImmutableArray<ReportContour> marks)
    {
        var left = bounds.Left;
        var bottom = bounds.Bottom;
        var right = bounds.Right;
        var top = bounds.Top;

        void Include(double x, double y)
        {
            left = System.Math.Min(left, x);
            bottom = System.Math.Min(bottom, y);
            right = System.Math.Max(right, x);
            top = System.Math.Max(top, y);
        }

        foreach (var segment in marks.SelectMany(mark => mark.Segments))
        {
            Include(segment.Start.X, segment.Start.Y);
            Include(segment.End.X, segment.End.Y);
            if (segment.Center == null)
                continue;
            // An arc reaches past its ends wherever it crosses a quadrant direction.
            for (var quadrant = 0; quadrant < 4; quadrant++)
            {
                var angle = quadrant * System.Math.PI / 2;
                var turn = (angle - segment.StartAngle) * System.Math.Sign(segment.SweepAngle) % (2 * System.Math.PI);
                if (turn < 0)
                    turn += 2 * System.Math.PI;
                if (turn > System.Math.Abs(segment.SweepAngle))
                    continue;
                var (sin, cos) = System.Math.SinCos(angle);
                Include(segment.Center.X + segment.Radius * cos, segment.Center.Y + segment.Radius * sin);
            }
        }
        return new ReportBounds(left, bottom, right, top);
    }

    /// <summary>The entity as a report segment; null for a zero-length line.</summary>
    private static ReportSegment? Segment(Entity entity, Vector location, string context)
    {
        ReportSegment segment;
        switch (entity)
        {
            case Line line:
                if (line.StartPoint.X == line.EndPoint.X && line.StartPoint.Y == line.EndPoint.Y)
                    return null;
                segment = new ReportSegment(Point(line.StartPoint, location, context),
                    Point(line.EndPoint, location, context), null, 0, 0, 0);
                break;
            case Arc arc:
                segment = new ReportSegment(Point(arc.StartPoint(), location, context),
                    Point(arc.EndPoint(), location, context), Point(arc.Center, location, context),
                    arc.Radius, arc.StartAngle, arc.SweepAngle() * (arc.IsReversed ? -1 : 1));
                break;
            case Circle circle:
                var start = Point(new Vector(circle.Center.X + circle.Radius, circle.Center.Y), location, context);
                segment = new ReportSegment(start, start, Point(circle.Center, location, context),
                    circle.Radius, 0, circle.Rotation == RotationType.CW ? -2 * System.Math.PI : 2 * System.Math.PI);
                break;
            default:
                throw Error(context, $"unsupported geometry '{entity.GetType().Name}'.");
        }

        if (segment.Center != null && (!double.IsFinite(segment.Radius) || segment.Radius <= 0
            || !double.IsFinite(segment.StartAngle) || !double.IsFinite(segment.SweepAngle)
            || segment.SweepAngle == 0 || System.Math.Abs(segment.SweepAngle) > 2 * System.Math.PI))
            throw Error(context, "invalid arc/circle data.");
        return segment;
    }

    private static void ValidateProgram(Program? program, ref Vector current,
        HashSet<Program> active, string context)
    {
        if (program?.Codes == null)
            throw Error(context, "missing program or subprogram reference.");
        if (!active.Add(program))
            throw Error(context, "cyclic subprogram reference.");
        if (active.Count > 256)
            throw Error(context, "unsupported subprogram nesting depth (maximum 256).");
        if (!double.IsFinite(program.Rotation) || !Enum.IsDefined(program.Mode))
            throw Error(context, "invalid program transform or coordinate mode.");
        var origin = current;
        for (var index = 0; index < program.Codes.Count; index++)
        {
            var code = program.Codes[index];
            var codeContext = $"{context}, code {index + 1}";
            switch (code)
            {
                case SubProgramCall call when code.Type == CodeType.SubProgramCall:
                    ValidatePoint(call.Offset, codeContext);
                    if (!double.IsFinite(call.Rotation))
                        throw Error(codeContext, "invalid subprogram rotation.");
                    current = origin + call.Offset;
                    ValidatePoint(current, codeContext);
                    ValidateProgram(call.Program, ref current, active, $"{codeContext}, subprogram {call.Id}");
                    break;
                case Motion motion when code is LinearMove && code.Type == CodeType.LinearMove
                    || code is RapidMove && code.Type == CodeType.RapidMove
                    || code is ArcMove && code.Type == CodeType.ArcMove:
                    ValidatePoint(motion.EndPoint, codeContext);
                    var end = program.Mode == Mode.Incremental ? current + motion.EndPoint : motion.EndPoint;
                    ValidatePoint(end, codeContext);
                    if (motion is LinearMove linear && !Enum.IsDefined(linear.Layer))
                        throw Error(codeContext, "unsupported material layer.");
                    if (motion is ArcMove arc)
                    {
                        ValidatePoint(arc.CenterPoint, codeContext);
                        if (!Enum.IsDefined(arc.Rotation) || !Enum.IsDefined(arc.Layer))
                            throw Error(codeContext, "invalid arc rotation or layer.");
                        var center = program.Mode == Mode.Incremental ? current + arc.CenterPoint : arc.CenterPoint;
                        ValidatePoint(center, codeContext);
                        var startRadius = current.DistanceTo(center);
                        var endRadius = end.DistanceTo(center);
                        if (!double.IsFinite(startRadius) || !double.IsFinite(endRadius)
                            || startRadius <= 0 || endRadius <= 0
                            || System.Math.Abs(startRadius - endRadius) > Tolerance.Epsilon)
                            throw Error(codeContext, "invalid arc/circle radius or inconsistent endpoints.");
                    }
                    current = end;
                    break;
                case Comment when code.Type == CodeType.Comment:
                case Feedrate when code.Type == CodeType.SetFeedrate:
                case Kerf when code.Type == CodeType.SetKerf:
                    break;
                default:
                    throw Error(codeContext, code == null ? "missing code." : $"unsupported code '{code.GetType().Name}'.");
            }
        }
        active.Remove(program);
    }

    private static ReportPoint Point(Vector point, Vector location, string context)
    {
        var translated = point + location;
        ValidatePoint(translated, context);
        return new ReportPoint(translated.X, translated.Y);
    }

    private static void ValidatePoint(Vector point, string context)
    {
        if (!double.IsFinite(point.X) || !double.IsFinite(point.Y))
            throw Error(context, "nonfinite geometry coordinate.");
    }

    // Converted arcs rebuild their end from center, start radius and end angle, so a program
    // arc whose end radius differs from its start radius (rounded or incremental posts; the
    // validator accepts up to Tolerance.Epsilon) misses the next move's exact start by that
    // much. Absorb only that, never ShapeBuilder's larger welding tolerance: a deliberate
    // tab/rapid interruption is never joined by contour construction.
    private static bool SamePoint(ReportPoint first, ReportPoint second) =>
        System.Math.Abs(first.X - second.X) <= Tolerance.Epsilon
        && System.Math.Abs(first.Y - second.Y) <= Tolerance.Epsilon;

    private static InvalidOperationException Error(string context, string message) => new($"{context}: {message}");
}
