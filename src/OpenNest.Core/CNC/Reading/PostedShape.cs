using System.Collections.Generic;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.CNC.Reading;

/// <summary>An axis-aligned box that starts empty and grows to hold points.</summary>
internal struct PostedBounds
{
    public double MinX, MinY, MaxX, MaxY;

    public static PostedBounds Empty => new()
    {
        MinX = double.MaxValue,
        MinY = double.MaxValue,
        MaxX = double.MinValue,
        MaxY = double.MinValue,
    };

    public readonly bool IsEmpty => MinX > MaxX;

    public readonly double Width => IsEmpty ? 0 : MaxX - MinX;

    public readonly double Height => IsEmpty ? 0 : MaxY - MinY;

    public readonly double Area => Width * Height;

    public void Include(Vector point)
    {
        MinX = System.Math.Min(MinX, point.X);
        MinY = System.Math.Min(MinY, point.Y);
        MaxX = System.Math.Max(MaxX, point.X);
        MaxY = System.Math.Max(MaxY, point.Y);
    }

    public void Include(PostedBounds other)
    {
        if (other.IsEmpty)
            return;
        Include(new Vector(other.MinX, other.MinY));
        Include(new Vector(other.MaxX, other.MaxY));
    }

    /// <summary>The box holding this one turned <paramref name="quarterTurns"/> counterclockwise about the origin.</summary>
    public readonly PostedBounds Turned(int quarterTurns)
    {
        var turned = Empty;
        if (IsEmpty)
            return turned;
        turned.Include(PostedShape.Turn(new Vector(MinX, MinY), quarterTurns));
        turned.Include(PostedShape.Turn(new Vector(MaxX, MaxY), quarterTurns));
        return turned;
    }

    public readonly bool Near(PostedBounds other, double tolerance) =>
        System.Math.Abs(MinX - other.MinX) <= tolerance
        && System.Math.Abs(MinY - other.MinY) <= tolerance
        && System.Math.Abs(MaxX - other.MaxX) <= tolerance
        && System.Math.Abs(MaxY - other.MaxY) <= tolerance;
}

/// <summary>One move of a clean contour: a line, or an arc about <see cref="Center"/>.</summary>
internal readonly struct PostedSegment
{
    // An arc whose ends lie this close together is a full circle.
    private const double FullCircleGap = 1e-7;

    public PostedSegment(Vector start, Vector end)
    {
        Start = start;
        End = end;
        IsArc = false;
        Center = Vector.Zero;
        Clockwise = false;
    }

    public PostedSegment(Vector start, Vector end, Vector center, bool clockwise)
    {
        Start = start;
        End = end;
        IsArc = true;
        Center = center;
        Clockwise = clockwise;
    }

    public Vector Start { get; }

    public Vector End { get; }

    public bool IsArc { get; }

    public Vector Center { get; }

    public bool Clockwise { get; }

    public double Radius => Center.DistanceTo(Start);

    private double StartAngle => PortableMath.Atan2(Start.Y - Center.Y, Start.X - Center.X);

    /// <summary>The arc's signed sweep, counterclockwise positive; a full circle is ±2π. 0 for a line.</summary>
    public double Sweep
    {
        get
        {
            if (!IsArc)
                return 0;
            if (Start.DistanceTo(End) <= FullCircleGap)
                return Clockwise ? -Angle.TwoPI : Angle.TwoPI;
            var a0 = StartAngle;
            var a1 = PortableMath.Atan2(End.Y - Center.Y, End.X - Center.X);
            var sweep = Clockwise ? a0 - a1 : a1 - a0;
            while (sweep <= 0)
                sweep += Angle.TwoPI;
            while (sweep > Angle.TwoPI)
                sweep -= Angle.TwoPI;
            return Clockwise ? -sweep : sweep;
        }
    }

    public PostedSegment Reversed() =>
        IsArc ? new PostedSegment(End, Start, Center, !Clockwise) : new PostedSegment(End, Start);

    /// <summary>This segment turned <paramref name="quarterTurns"/> counterclockwise about the origin, then moved by <paramref name="offset"/>.</summary>
    public PostedSegment Moved(int quarterTurns, Vector offset)
    {
        var start = PostedShape.Turn(Start, quarterTurns) + offset;
        var end = PostedShape.Turn(End, quarterTurns) + offset;
        return IsArc
            ? new PostedSegment(start, end, PostedShape.Turn(Center, quarterTurns) + offset, Clockwise)
            : new PostedSegment(start, end);
    }

    public Motion ToMotion(LayerType layer) =>
        IsArc
            ? new ArcMove(End, Center, Clockwise ? RotationType.CW : RotationType.CCW) { Layer = layer }
            : new LinearMove(End) { Layer = layer };

    /// <summary>Twice the signed area this segment adds to a closed path's shoelace sum.</summary>
    public double DoubleArea()
    {
        var chord = Start.X * End.Y - End.X * Start.Y;
        if (!IsArc)
            return chord;
        var sweep = Sweep;
        var radius = Radius;
        return chord + radius * radius * (sweep - PortableMath.Sin(sweep));
    }

    public PostedBounds Bounds()
    {
        var bounds = PostedBounds.Empty;
        bounds.Include(Start);
        bounds.Include(End);
        if (!IsArc)
            return bounds;

        var radius = Radius;
        for (var quadrant = 0; quadrant < 4; quadrant++)
        {
            var angle = quadrant * Angle.HalfPI;
            if (Covers(angle))
                bounds.Include(Center + PostedShape.Turn(new Vector(radius, 0), quadrant));
        }
        return bounds;
    }

    /// <summary>Points along the segment for shape comparison: its ends and a few between.</summary>
    public void AddSamples(List<Vector> samples)
    {
        samples.Add(Start);
        if (!IsArc)
        {
            samples.Add(new Vector((Start.X + End.X) / 2, (Start.Y + End.Y) / 2));
        }
        else
        {
            var a0 = StartAngle;
            var sweep = Sweep;
            var radius = Radius;
            for (var k = 1; k <= 3; k++)
            {
                var angle = a0 + sweep * k / 4;
                samples.Add(new Vector(Center.X + radius * PortableMath.Cos(angle), Center.Y + radius * PortableMath.Sin(angle)));
            }
        }
        samples.Add(End);
    }

    public double DistanceTo(Vector point)
    {
        if (!IsArc)
        {
            var dx = End.X - Start.X;
            var dy = End.Y - Start.Y;
            var lengthSquared = dx * dx + dy * dy;
            if (lengthSquared <= 0)
                return point.DistanceTo(Start);
            var t = ((point.X - Start.X) * dx + (point.Y - Start.Y) * dy) / lengthSquared;
            t = System.Math.Clamp(t, 0, 1);
            return point.DistanceTo(new Vector(Start.X + t * dx, Start.Y + t * dy));
        }

        var radius = Radius;
        var fromCenter = point.DistanceTo(Center);
        if (radius <= 0 || fromCenter <= 0)
            return System.Math.Min(point.DistanceTo(Start), System.Math.Abs(fromCenter - radius));

        var angle = PortableMath.Atan2(point.Y - Center.Y, point.X - Center.X);
        return Covers(angle)
            ? System.Math.Abs(fromCenter - radius)
            : System.Math.Min(point.DistanceTo(Start), point.DistanceTo(End));
    }

    /// <summary>Whether the arc passes through <paramref name="angle"/> (radians about the center).</summary>
    private bool Covers(double angle)
    {
        var sweep = System.Math.Abs(Sweep);
        var along = Clockwise ? StartAngle - angle : angle - StartAngle;
        along %= Angle.TwoPI;
        if (along < 0)
            along += Angle.TwoPI;
        return along <= sweep + 1e-12;
    }
}

/// <summary>One cut's clean path: its cut (or etch) moves without lead-in or lead-out.</summary>
internal sealed class PostedContour
{
    public PostedContour(List<PostedSegment> segments, bool isMark, double tolerance)
    {
        Segments = segments;
        IsMark = isMark;
        Bounds = PostedBounds.Empty;
        foreach (var segment in segments)
            Bounds.Include(segment.Bounds());
        Closed = segments.Count > 0
            && segments[0].Start.DistanceTo(segments[^1].End) <= tolerance
            && System.Math.Abs(SignedArea()) > 1e-12;
        Tolerance = tolerance;
    }

    public List<PostedSegment> Segments { get; }

    public bool IsMark { get; }

    /// <summary>True when the path ends where it starts and encloses area.</summary>
    public bool Closed { get; }

    public PostedBounds Bounds;

    /// <summary>The cut it came from; null in a drawing's own frame.</summary>
    public PostedCut Cut { get; init; }

    private double Tolerance { get; }

    /// <summary>Signed enclosed area, counterclockwise positive, closing the path with a chord.</summary>
    public double SignedArea()
    {
        var sum = 0.0;
        foreach (var segment in Segments)
            sum += segment.DoubleArea();
        if (Segments.Count > 0)
            sum += new PostedSegment(Segments[^1].End, Segments[0].Start).DoubleArea();
        return sum / 2;
    }

    public PostedContour Reversed()
    {
        var reversed = new List<PostedSegment>(Segments.Count);
        for (var i = Segments.Count - 1; i >= 0; i--)
            reversed.Add(Segments[i].Reversed());
        return new PostedContour(reversed, IsMark, Tolerance) { Cut = Cut };
    }

    /// <summary>A closed path whose last move ends exactly where the first starts, closing any posted rounding gap.</summary>
    public PostedContour Snapped()
    {
        if (!Closed || Segments[^1].End == Segments[0].Start)
            return this;
        var last = Segments[^1];
        var snapped = new List<PostedSegment>(Segments);
        snapped[^1] = last.IsArc
            ? new PostedSegment(last.Start, Segments[0].Start, last.Center, last.Clockwise)
            : new PostedSegment(last.Start, Segments[0].Start);
        return new PostedContour(snapped, IsMark, Tolerance) { Cut = Cut };
    }

    public PostedContour Moved(int quarterTurns, Vector offset)
    {
        var moved = new List<PostedSegment>(Segments.Count);
        foreach (var segment in Segments)
            moved.Add(segment.Moved(quarterTurns, offset));
        return new PostedContour(moved, IsMark, Tolerance) { Cut = Cut };
    }

    /// <summary>
    /// Whether the two paths lie on each other within <paramref name="tolerance"/>, whatever
    /// their direction, start point or how their moves are split.
    /// </summary>
    public bool SameGeometry(PostedContour other, double tolerance) =>
        Covers(this, other, tolerance) && Covers(other, this, tolerance);

    // Every sample of a lies within tolerance of b.
    private static bool Covers(PostedContour a, PostedContour b, double tolerance)
    {
        var samples = new List<Vector>();
        foreach (var segment in a.Segments)
            segment.AddSamples(samples);

        if ((long)samples.Count * b.Segments.Count > 20000)
        {
            var grid = new SegmentGrid(b, tolerance);
            foreach (var sample in samples)
                if (!grid.Near(sample, tolerance))
                    return false;
            return true;
        }

        foreach (var sample in samples)
        {
            var near = false;
            foreach (var segment in b.Segments)
            {
                if (segment.DistanceTo(sample) <= tolerance)
                {
                    near = true;
                    break;
                }
            }
            if (!near)
                return false;
        }
        return true;
    }

    /// <summary>A uniform grid of a contour's segments, for paths of many small moves.</summary>
    private sealed class SegmentGrid
    {
        private readonly Dictionary<(int, int), List<int>> cells = new();
        private readonly List<PostedSegment> segments;
        private readonly double originX, originY, size;

        public SegmentGrid(PostedContour contour, double tolerance)
        {
            segments = contour.Segments;
            var bounds = contour.Bounds;
            var extent = System.Math.Max(bounds.Width, bounds.Height);
            size = System.Math.Max(System.Math.Max(extent / System.Math.Sqrt(segments.Count), extent / 256), System.Math.Max(4 * tolerance, 1e-6));
            originX = bounds.MinX;
            originY = bounds.MinY;

            for (var i = 0; i < segments.Count; i++)
            {
                var box = segments[i].Bounds();
                var (x0, y0) = Cell(new Vector(box.MinX - tolerance, box.MinY - tolerance));
                var (x1, y1) = Cell(new Vector(box.MaxX + tolerance, box.MaxY + tolerance));
                for (var x = x0; x <= x1; x++)
                {
                    for (var y = y0; y <= y1; y++)
                    {
                        if (!cells.TryGetValue((x, y), out var list))
                            cells[(x, y)] = list = new List<int>();
                        list.Add(i);
                    }
                }
            }
        }

        private (int, int) Cell(Vector point) =>
            ((int)System.Math.Floor((point.X - originX) / size), (int)System.Math.Floor((point.Y - originY) / size));

        public bool Near(Vector point, double tolerance)
        {
            if (!cells.TryGetValue(Cell(point), out var list))
                return false;
            foreach (var index in list)
                if (segments[index].DistanceTo(point) <= tolerance)
                    return true;
            return false;
        }
    }
}

/// <summary>
/// A part's clean geometry: one contour per cut or mark, in the order the program makes them.
/// Matching ignores order, direction and start points, so two copies of a part pierced in
/// different places are still one shape.
/// </summary>
internal sealed class PostedShape
{
    public PostedShape(List<PostedContour> contours)
    {
        Contours = contours;
        Bounds = PostedBounds.Empty;
        foreach (var contour in contours)
            Bounds.Include(contour.Bounds);

        PerimeterIndex = -1;
        var best = 0.0;
        for (var i = 0; i < contours.Count; i++)
        {
            var contour = contours[i];
            if (contour.IsMark || !contour.Closed)
                continue;
            if (PerimeterIndex < 0 || contour.Bounds.Area > best)
            {
                PerimeterIndex = i;
                best = contour.Bounds.Area;
            }
        }
    }

    public List<PostedContour> Contours { get; }

    public PostedBounds Bounds;

    /// <summary>The closed cut with the largest bounding box, as posts pick it; -1 when none.</summary>
    public int PerimeterIndex { get; }

    /// <summary><paramref name="point"/> turned <paramref name="quarterTurns"/> counterclockwise about the origin, exactly.</summary>
    public static Vector Turn(Vector point, int quarterTurns) =>
        (((quarterTurns % 4) + 4) % 4) switch
        {
            1 => new Vector(-point.Y, point.X),
            2 => new Vector(-point.X, -point.Y),
            3 => new Vector(point.Y, -point.X),
            _ => point,
        };

    /// <summary>
    /// Finds the pose that puts this shape (a drawing's frame) on <paramref name="placed"/>: a
    /// turn of 0, 90, 180 or 270 degrees counterclockwise, then <paramref name="offset"/>.
    /// Mirror images do not match.
    /// </summary>
    public bool TryMatch(PostedShape placed, double tolerance, out int quarterTurns, out Vector offset)
    {
        for (quarterTurns = 0; quarterTurns < 4; quarterTurns++)
        {
            var turned = Bounds.Turned(quarterTurns);
            if (System.Math.Abs(turned.Width - placed.Bounds.Width) > tolerance
                || System.Math.Abs(turned.Height - placed.Bounds.Height) > tolerance
                || Contours.Count != placed.Contours.Count)
                continue;

            offset = new Vector(placed.Bounds.MinX - turned.MinX, placed.Bounds.MinY - turned.MinY);
            if (Matches(placed, quarterTurns, offset, tolerance))
                return true;
        }

        quarterTurns = 0;
        offset = Vector.Zero;
        return false;
    }

    private bool Matches(PostedShape placed, int quarterTurns, Vector offset, double tolerance)
    {
        var used = new bool[placed.Contours.Count];
        foreach (var contour in Contours)
        {
            var moved = contour.Moved(quarterTurns, offset);
            var found = false;
            for (var j = 0; j < placed.Contours.Count; j++)
            {
                var candidate = placed.Contours[j];
                if (used[j] || candidate.IsMark != moved.IsMark || candidate.Closed != moved.Closed
                    || !candidate.Bounds.Near(moved.Bounds, tolerance) || !moved.SameGeometry(candidate, tolerance))
                    continue;
                used[j] = true;
                found = true;
                break;
            }
            if (!found)
                return false;
        }
        return true;
    }
}
