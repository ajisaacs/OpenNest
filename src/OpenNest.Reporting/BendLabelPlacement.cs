using PdfSharp.Drawing;

namespace OpenNest.Reporting;

/// <summary>
/// Where a printout draws one bend's label: on the bend line, turned along it
/// (<see cref="Leader"/> null), or level and off the line with a leader from
/// <see cref="Leader"/>'s first point on the bend to its second on the label's box.
/// </summary>
internal sealed record BendLabelSpot(XPoint Center, double Angle, XRect Box, (XPoint From, XPoint To)? Leader);

/// <summary>
/// Places bend labels so they hide none of the part. A label stays centered on its bend line,
/// read along it, when the line is long enough for it and its box keeps clear of the part's
/// contours, its marks, the other bend lines and the labels already placed. Otherwise it is set
/// level beside the bend, clear of all of those and of the dimensions, inside the drawing area,
/// clear of the leaders placed before it, with a leader back to the middle of the bend; the spot
/// wins whose leader is short, leaves the bend nearly square and crosses or runs along the fewest
/// lines and labels. A label with no clear spot stays on its line, as before, and is placed before
/// any label moves, so none moves under it.
/// </summary>
internal static class BendLabelPlacement
{
    // Page points.
    internal const double Clearance = 1.5;
    private const double Step = 6;
    private const int Rings = 24;
    // How far a leader crossing or running along a line counts against a spot, in points of extra reach.
    private const double CrossingCost = 60;
    private const double ArcChord = 1.5;
    // How far a spot's leader leaving the bend at a slant counts against it, per sixteenth of a turn.
    private const double SlantCost = 4;
    // Lines within this of the bend's middle may meet its leader without counting against it.
    private const double LeaderStart = 3;

    /// <param name="bends">Each bend line on the page with its label's padded box size.</param>
    /// <param name="lines">Part contours, marks and dimension lines, as page-space polylines.</param>
    /// <param name="boxes">Dimension label boxes.</param>
    /// <param name="bounds">Where an off-line label may go.</param>
    internal static IReadOnlyList<BendLabelSpot?> Place(IReadOnlyList<(XPoint A, XPoint B, XSize Size)> bends,
        IReadOnlyList<IReadOnlyList<XPoint>> lines, IReadOnlyList<XRect> boxes, XRect bounds)
    {
        var obstacles = lines.Where(line => line.Count > 1).Select(line => new Path(line)).ToList();
        var bendPaths = bends.Select(bend => new Path([bend.A, bend.B])).ToList();
        var onLine = new BendLabelSpot?[bends.Count];
        var deferred = new List<int>();
        var placed = new List<Label>();

        // First every label that fits on its line, so labels moved off later avoid them.
        for (var i = 0; i < bends.Count; i++)
        {
            var (a, b, size) = bends[i];
            if (size.Width <= 0)
                continue;
            var middle = Middle(a, b);
            var angle = ReadingAngle(a, b);
            var others = bendPaths.Where((_, index) => index != i);
            if (size.Width <= (b - a).Length && Clear(new Label(middle, angle, size), obstacles.Concat(others), boxes, placed))
            {
                onLine[i] = OnLine(middle, angle, size);
                placed.Add(new Label(middle, angle, size));
            }
            else
            {
                deferred.Add(i);
            }
        }

        // A label with no clear spot stays on its line. Those are found first and placed before
        // the others move, so no moved label sits under one; a label that then finds no spot
        // joins them and the search runs again.
        var stuck = new HashSet<int>();
        while (true)
        {
            var spots = (BendLabelSpot?[])onLine.Clone();
            var taken = new List<Label>(placed);
            var paths = new List<Path>(obstacles.Concat(bendPaths));
            foreach (var i in stuck)
            {
                var (a, b, size) = bends[i];
                spots[i] = OnLine(Middle(a, b), ReadingAngle(a, b), size);
                taken.Add(new Label(Middle(a, b), ReadingAngle(a, b), size));
            }
            var settled = true;
            foreach (var i in deferred.Where(index => !stuck.Contains(index)))
            {
                var (a, b, size) = bends[i];
                var spot = OffLine(a, b, size, paths, boxes, taken, bounds);
                if (spot?.Leader is not { } leader)
                {
                    stuck.Add(i);
                    settled = false;
                    break;
                }
                spots[i] = spot;
                taken.Add(new Label(spot.Center, 0, size));
                // Later labels keep off this leader.
                paths.Add(new Path([leader.From, leader.To]));
            }
            if (settled)
                return spots;
        }
    }

    /// <summary>The bend line's angle in degrees, turned so text never reads upside down; vertical reads upward.</summary>
    internal static double ReadingAngle(XPoint a, XPoint b)
    {
        var angle = System.Math.Atan2(b.Y - a.Y, b.X - a.X) * 180 / System.Math.PI;
        if (angle >= 90)
            angle -= 180;
        else if (angle < -90)
            angle += 180;
        return angle;
    }

    private static XPoint Middle(XPoint a, XPoint b) => new((a.X + b.X) / 2, (a.Y + b.Y) / 2);

    private static BendLabelSpot OnLine(XPoint center, double angle, XSize size) =>
        new(center, angle, Box(center, size), null);

    private static XRect Box(XPoint center, XSize size) =>
        new(center.X - size.Width / 2, center.Y - size.Height / 2, size.Width, size.Height);

    /// <summary>A label's box: its center, its turn in page degrees and its size.</summary>
    private readonly record struct Label(XPoint Center, double Angle, XSize Size);

    /// <summary>A page-space polyline with its bounding box, to skip it cheaply.</summary>
    private sealed class Path
    {
        public Path(IReadOnlyList<XPoint> points)
        {
            Points = points;
            var left = points.Min(point => point.X);
            var top = points.Min(point => point.Y);
            Bounds = new XRect(left, top, points.Max(point => point.X) - left, points.Max(point => point.Y) - top);
        }

        public IReadOnlyList<XPoint> Points { get; }

        public XRect Bounds { get; }
    }

    /// <summary>
    /// The cheapest level spot beside the bend, searched on rings of growing reach around its
    /// middle in sixteen directions.
    /// </summary>
    private static BendLabelSpot? OffLine(XPoint a, XPoint b, XSize size, IReadOnlyList<Path> paths,
        IReadOnlyList<XRect> boxes, IReadOnlyList<Label> placed, XRect bounds)
    {
        var middle = Middle(a, b);
        var along = b - a;
        if (!(along.Length > 0) || !double.IsFinite(along.Length))
            return null;
        along.Normalize();
        var across = new XVector(-along.Y, along.X);
        var directions = new List<XVector>(16);
        for (var k = 0; k < 16; k++)
        {
            var turn = k * System.Math.PI / 8;
            var (sin, cos) = System.Math.SinCos(turn);
            directions.Add(across * cos + along * sin);
        }

        BendLabelSpot? best = null;
        var bestCost = double.MaxValue;
        for (var ring = 1; ring <= Rings; ring++)
        {
            var reach = ring * Step;
            if (reach >= bestCost)
                break;
            for (var k = 0; k < directions.Count; k++)
            {
                // Sixteenths of a turn away from straight across the bend.
                var slant = System.Math.Min(k % 8, 8 - k % 8);
                if (reach + slant * SlantCost >= bestCost)
                    continue;
                var direction = directions[k];
                // The box's near side sits `reach` past the bend's middle along `direction`.
                var center = middle + direction * (reach + Extent(size, direction));
                var box = Box(center, size);
                if (!bounds.Contains(box) || !Clear(new Label(center, 0, size), paths, boxes, placed))
                    continue;
                var to = NearestOnBox(box, middle);
                var lead = to - middle;
                // The bend's own line, and the outline it may lie on, meet the leader where it starts.
                var start = lead.Length > LeaderStart ? middle + lead * (LeaderStart / lead.Length) : to;
                var hits = paths.Count(path => Near(path, start, to))
                    + boxes.Count(other => SegmentTouches(other, start, to))
                    + placed.Count(label => Crosses(label, start, to));
                var cost = reach + hits * CrossingCost + slant * SlantCost;
                if (cost < bestCost)
                {
                    bestCost = cost;
                    best = new BendLabelSpot(center, 0, box, (middle, to));
                }
            }
        }
        return best;
    }

    /// <summary>Half the box's reach along a unit direction from its center.</summary>
    private static double Extent(XSize size, XVector direction) =>
        System.Math.Abs(direction.X) * size.Width / 2 + System.Math.Abs(direction.Y) * size.Height / 2;

    private static XPoint NearestOnBox(XRect box, XPoint point) =>
        new(System.Math.Clamp(point.X, box.Left, box.Right), System.Math.Clamp(point.Y, box.Top, box.Bottom));

    /// <summary>
    /// Whether a label keeps <see cref="Clearance"/> from every path and touches no box or
    /// placed label.
    /// </summary>
    private static bool Clear(Label label, IEnumerable<Path> paths, IReadOnlyList<XRect> boxes, IReadOnlyList<Label> placed)
    {
        var corners = Corners(label.Center, label.Angle, label.Size);
        var reach = Inflate(Envelope(corners), Clearance);
        var frame = new Frame(label.Center, label.Angle);
        var local = new XRect(-label.Size.Width / 2 - Clearance, -label.Size.Height / 2 - Clearance,
            label.Size.Width + 2 * Clearance, label.Size.Height + 2 * Clearance);
        foreach (var path in paths)
        {
            if (!Meets(reach, path.Bounds))
                continue;
            var line = path.Points;
            for (var k = 1; k < line.Count; k++)
            {
                if (SegmentTouches(local, frame.ToLocal(line[k - 1]), frame.ToLocal(line[k])))
                    return false;
            }
        }
        foreach (var box in boxes)
        {
            if (Overlap(corners, Corners(new XPoint(box.X + box.Width / 2, box.Y + box.Height / 2), 0, box.Size)))
                return false;
        }
        foreach (var other in placed)
        {
            if (Overlap(corners, Corners(other.Center, other.Angle, other.Size)))
                return false;
        }
        return true;
    }

    /// <summary>Whether segment pq passes through a placed label's box.</summary>
    private static bool Crosses(Label label, XPoint p, XPoint q)
    {
        var frame = new Frame(label.Center, label.Angle);
        var local = new XRect(-label.Size.Width / 2, -label.Size.Height / 2, label.Size.Width, label.Size.Height);
        return SegmentTouches(local, frame.ToLocal(p), frame.ToLocal(q));
    }

    private static XRect Envelope(XPoint[] corners)
    {
        var left = corners.Min(point => point.X);
        var top = corners.Min(point => point.Y);
        return new XRect(left, top, corners.Max(point => point.X) - left, corners.Max(point => point.Y) - top);
    }

    private static XRect Inflate(XRect rect, double by) =>
        new(rect.X - by, rect.Y - by, rect.Width + 2 * by, rect.Height + 2 * by);

    /// <summary>Whether two rectangles meet, edges and zero-width rectangles included.</summary>
    private static bool Meets(XRect a, XRect b) =>
        a.Left <= b.Right && b.Left <= a.Right && a.Top <= b.Bottom && b.Top <= a.Bottom;

    /// <summary>Rotation about a label's center, in page degrees.</summary>
    private readonly record struct Frame(XPoint Center, double Angle)
    {
        public XPoint ToLocal(XPoint point)
        {
            var (sin, cos) = System.Math.SinCos(-Angle * System.Math.PI / 180);
            var dx = point.X - Center.X;
            var dy = point.Y - Center.Y;
            return new XPoint(dx * cos - dy * sin, dx * sin + dy * cos);
        }
    }

    private static XPoint[] Corners(XPoint center, double angle, XSize size)
    {
        var (sin, cos) = System.Math.SinCos(angle * System.Math.PI / 180);
        var w = size.Width / 2;
        var h = size.Height / 2;
        return [.. new[] { (-w, -h), (w, -h), (w, h), (-w, h) }
            .Select(c => new XPoint(center.X + c.Item1 * cos - c.Item2 * sin, center.Y + c.Item1 * sin + c.Item2 * cos))];
    }

    /// <summary>Separating-axis test for two convex quadrilaterals.</summary>
    private static bool Overlap(XPoint[] p, XPoint[] q)
    {
        foreach (var poly in new[] { p, q })
        {
            for (var k = 0; k < poly.Length; k++)
            {
                var edge = poly[(k + 1) % poly.Length] - poly[k];
                var axis = new XVector(-edge.Y, edge.X);
                var (pMin, pMax) = Project(p, axis);
                var (qMin, qMax) = Project(q, axis);
                if (pMax <= qMin || qMax <= pMin)
                    return false;
            }
        }
        return true;
    }

    private static (double Min, double Max) Project(XPoint[] poly, XVector axis)
    {
        var min = double.MaxValue;
        var max = double.MinValue;
        foreach (var point in poly)
        {
            var d = point.X * axis.X + point.Y * axis.Y;
            min = System.Math.Min(min, d);
            max = System.Math.Max(max, d);
        }
        return (min, max);
    }

    /// <summary>Whether segment pq meets the rectangle (Liang–Barsky clip).</summary>
    internal static bool SegmentTouches(XRect rect, XPoint p, XPoint q)
    {
        var t0 = 0.0;
        var t1 = 1.0;
        var dx = q.X - p.X;
        var dy = q.Y - p.Y;
        return Clip(p.X - rect.Left, -dx, ref t0, ref t1) && Clip(rect.Right - p.X, dx, ref t0, ref t1)
            && Clip(p.Y - rect.Top, -dy, ref t0, ref t1) && Clip(rect.Bottom - p.Y, dy, ref t0, ref t1);
    }

    private static bool Clip(double num, double den, ref double t0, ref double t1)
    {
        if (den == 0)
            return num >= 0;
        var t = num / den;
        if (den < 0)
            t0 = System.Math.Max(t0, t);
        else
            t1 = System.Math.Min(t1, t);
        return t0 <= t1;
    }

    /// <summary>Whether the leader pq crosses the polyline or runs within <see cref="Clearance"/> of it.</summary>
    private static bool Near(Path path, XPoint p, XPoint q)
    {
        var reach = Inflate(new XRect(System.Math.Min(p.X, q.X), System.Math.Min(p.Y, q.Y),
            System.Math.Abs(q.X - p.X), System.Math.Abs(q.Y - p.Y)), Clearance);
        if (!Meets(reach, path.Bounds))
            return false;
        var line = path.Points;
        for (var k = 1; k < line.Count; k++)
        {
            if (SegmentsCross(p, q, line[k - 1], line[k])
                || PointToSegment(p, line[k - 1], line[k]) < Clearance || PointToSegment(q, line[k - 1], line[k]) < Clearance
                || PointToSegment(line[k - 1], p, q) < Clearance || PointToSegment(line[k], p, q) < Clearance)
                return true;
        }
        return false;
    }

    private static double PointToSegment(XPoint point, XPoint a, XPoint b)
    {
        var ab = b - a;
        var lengthSquared = ab.X * ab.X + ab.Y * ab.Y;
        var t = lengthSquared == 0 ? 0
            : System.Math.Clamp(((point.X - a.X) * ab.X + (point.Y - a.Y) * ab.Y) / lengthSquared, 0, 1);
        return (point - (a + ab * t)).Length;
    }

    private static bool SegmentsCross(XPoint a, XPoint b, XPoint c, XPoint d)
    {
        static double Side(XPoint o, XPoint p, XPoint q) => (p.X - o.X) * (q.Y - o.Y) - (p.Y - o.Y) * (q.X - o.X);
        var d1 = Side(c, d, a);
        var d2 = Side(c, d, b);
        var d3 = Side(a, b, c);
        var d4 = Side(a, b, d);
        return d1 * d2 < 0 && d3 * d4 < 0;
    }

    /// <summary>A contour as a page-space polyline, its arcs cut into short chords.</summary>
    internal static IReadOnlyList<XPoint> Polyline(ReportContour contour, Fit fit)
    {
        var points = new List<XPoint>();
        foreach (var segment in contour.Segments)
        {
            if (segment.Center is not { } center)
            {
                if (points.Count == 0)
                    points.Add(fit.Point(segment.Start));
                points.Add(fit.Point(segment.End));
                continue;
            }
            var radius = segment.Radius * fit.Scale;
            var count = System.Math.Clamp((int)System.Math.Ceiling(System.Math.Abs(segment.SweepAngle) * radius / ArcChord), 4, 256);
            var from = points.Count == 0 ? 0 : 1;
            for (var k = from; k <= count; k++)
            {
                var turn = segment.StartAngle + segment.SweepAngle * k / count;
                points.Add(fit.Point(center.X + System.Math.Cos(turn) * segment.Radius,
                    center.Y + System.Math.Sin(turn) * segment.Radius));
            }
        }
        if (contour.Closed && points.Count > 1)
            points.Add(points[0]);
        return points;
    }
}
