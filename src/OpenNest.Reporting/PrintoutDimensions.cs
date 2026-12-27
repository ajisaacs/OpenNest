using PdfSharp.Drawing;

namespace OpenNest.Reporting;

/// <summary>A dimension label: its box on the page and its text.</summary>
internal sealed record DimensionLabel(XRect Box, string Text);

/// <summary>Where a printout draws its part and the dimensions around it, in page points.</summary>
internal sealed record PrintoutDrawingLayout(Fit Fit, IReadOnlyList<(XPoint A, XPoint B)> Lines,
    IReadOnlyList<(XPoint Tip, XPoint From)> Arrows, IReadOnlyList<DimensionLabel> Labels);

/// <summary>A saved radius or diameter dimension to draw, with its label text.</summary>
internal sealed record RadialLabel(PrintoutRadialDimension Dimension, string Text);

/// <summary>A saved length or distance dimension to draw, with its label text.</summary>
internal sealed record LinearLabel(PrintoutLinearDimension Dimension, string Text);

/// <summary>
/// Lays out a part with its overall dimensions as the Shape Library draws them: the X extent
/// below the part and the Y extent to its right, each with arrows at both ends and a boxed label
/// centered on its line. The line sits at least <see cref="Gap"/> out from the part's bounds, and
/// far enough that its label box stays <see cref="LabelClearance"/> clear of them. Extension lines
/// start <see cref="ExtensionClearance"/> short of the part's outline (not its bounding box) and
/// run <see cref="ExtensionOverrun"/> past the dimension line. The part and its dimensions are
/// scaled and centered together in the area. Saved radius and diameter dimensions are drawn as the
/// CAD Converter draws them: a leader at the saved angle, arrows on the curve and the label past the
/// leader's end, all where the CAD Converter put them. Saved lengths and distances keep their line
/// where the CAD Converter put it, with a level label; one too short on the page for its label and
/// arrows has them outside instead. Saved lines too close to tell apart are drawn in rows, and
/// labels that would still overlap, or that another's leader runs into, are moved apart, each along
/// its own line or leader. The overall dimensions sit outside every saved one.
/// </summary>
internal static partial class PrintoutDimensions
{
    // Page points; the Shape Library's screen sizes in pixels.
    internal const double Gap = 18;
    internal const double LabelClearance = 14;
    internal const double ExtensionOverrun = 5;
    internal const double ExtensionClearance = 6;
    internal const double ArrowLength = 8;
    internal const double ArrowHalfWidth = 3;
    internal const double LabelPadding = 3;
    internal const double CenterMark = 3;
    // How far a saved dimension's line runs past its ends when its arrows are outside them.
    internal const double OutsideRun = 2 * ArrowLength;
    // How far past a radial leader's end its label box starts.
    private const double RadialLabelGap = 2;
    private const double ExtensionPrecision = 0.25;
    private const int MaxExtensionSteps = 64;

    /// <param name="measure">The size of a label's text in the label font.</param>
    internal static PrintoutDrawingLayout Layout(ReportGeometry geometry, XRect area, string lengthText,
        string widthText, Func<string, XSize> measure, IReadOnlyList<RadialLabel>? radials = null,
        IReadOnlyList<LinearLabel>? linears = null)
    {
        radials ??= [];
        linears ??= [];
        var bounds = geometry.Bounds;
        // The part, every radial leader's end and every saved dimension line, where the CAD Converter
        // put them; labels may hang past it.
        var content = radials.Aggregate(bounds, (box, radial) => Include(box, LeaderEnd(radial.Dimension)));
        content = linears.SelectMany(linear => ModelPoints(linear.Dimension)).Aggregate(content, Include);
        var radialSizes = radials.Select(radial => LabelSize(radial.Text, measure)).ToList();
        var linearSizes = linears.Select(linear => LabelSize(linear.Text, measure)).ToList();
        var middle = new ReportPoint((bounds.Left + bounds.Right) / 2, (bounds.Bottom + bounds.Top) / 2);
        var hasLength = bounds.Length > 0;
        var hasWidth = bounds.Width > 0;
        var lengthLabel = hasLength ? LabelSize(lengthText, measure) : new XSize();
        var widthLabel = hasWidth ? LabelSize(widthText, measure) : new XSize();

        // How far each dimension reaches past the part, independent of scale: the line's gap,
        // then the overrun or half the label straddling the line, whichever is farther.
        var lengthGap = LineGap(lengthLabel.Height);
        var widthGap = LineGap(widthLabel.Width);
        var below = hasLength ? lengthGap + System.Math.Max(ExtensionOverrun, lengthLabel.Height / 2) : 0;
        var right = hasWidth ? widthGap + System.Math.Max(ExtensionOverrun, widthLabel.Width / 2) : 0;
        // A label wider than the part it measures sticks out past the part's ends.
        var lengthSpill = 0.0;
        var widthSpill = 0.0;

        // How far saved dimensions' labels, arrows and overruns hang past the content on each side. A
        // smaller scale only brings a leader's end nearer the content's edge, so each pass can only
        // grow these; if they have not settled, every label is assumed to sit on the edge it points
        // past.
        var overhang = new Overhang();

        Fit Place()
        {
            var scale = Scale(content, area.Width - right - 2 * lengthSpill - overhang.Left - overhang.Right,
                area.Height - below - 2 * widthSpill - overhang.Top - overhang.Bottom);
            var groupWidth = content.Length * scale + overhang.Left + overhang.Right + right;
            var groupHeight = content.Width * scale + overhang.Top + overhang.Bottom + below;
            return new Fit(content, scale,
                area.X + (area.Width - groupWidth) / 2 + overhang.Left,
                area.Y + (area.Height - groupHeight) / 2 + overhang.Top);
        }

        List<ISavedDimension> Saved(Fit at)
        {
            var rows = Rows(at, linears, linearSizes, middle);
            return
            [
                .. radials.Select((radial, i) => new SavedRadial(at, radial, radialSizes[i])),
                .. linears.Select((linear, i) => new SavedLinear(at, linear, linearSizes[i], middle, rows[i])),
            ];
        }

        bool HasRoom() =>
            area.Width - right - 2 * lengthSpill - overhang.Left - overhang.Right > 0
            && area.Height - below - 2 * widthSpill - overhang.Top - overhang.Bottom > 0;

        var fit = default(Fit);
        var settled = false;
        for (var pass = 0; pass < 8 && !settled; pass++)
        {
            fit = Place();
            var nextLengthSpill = hasLength ? System.Math.Max(0, (lengthLabel.Width - bounds.Length * fit.Scale) / 2) : 0;
            var nextWidthSpill = hasWidth ? System.Math.Max(0, (widthLabel.Height - bounds.Width * fit.Scale) / 2) : 0;
            var rect = fit.Rect(content);
            var next = overhang;
            for (var i = 0; i < radials.Count; i++)
                next = next.Include(rect, RadialLabelBox(fit, radials[i].Dimension, radialSizes[i]));
            foreach (var linear in Saved(fit).OfType<SavedLinear>())
                next = next.Include(rect, linear.Drawn.Bounds);
            settled = nextLengthSpill <= lengthSpill && nextWidthSpill <= widthSpill && next == overhang;
            lengthSpill = System.Math.Max(lengthSpill, nextLengthSpill);
            widthSpill = System.Math.Max(widthSpill, nextWidthSpill);
            overhang = next;
        }
        if (!settled)
        {
            foreach (var (radial, size) in radials.Zip(radialSizes))
            {
                var box = RadialLabelBox(fit, radial.Dimension, size);
                var end = fit.Point(LeaderEnd(radial.Dimension));
                overhang = overhang.Include(new XRect(end, end), box);
            }
            // A saved dimension reaches farthest past its own points with its label centered, with it
            // outside, or shrunk to nothing, where only its fixed page sizes are left.
            var shrunk = fit with { Scale = fit.Scale * 1e-6 };
            // Shrunk, its line is also moved the most rows out.
            var rows = Rows(shrunk, linears, linearSizes, middle);
            for (var i = 0; i < linears.Count; i++)
            {
                var (linear, size) = (linears[i], linearSizes[i]);
                foreach (var (at, outside) in new[] { (fit, false), (fit, true), (shrunk, true) })
                {
                    overhang = overhang.Include(Enclose(ModelPoints(linear.Dimension).Select(at.Point)),
                        DrawLinear(at, linear, size, SavedSpot(at, linear, size, middle, outside), rows[i]).Bounds);
                }
            }
            fit = Place();
        }

        // What Place left for the content and its overhang; the overall dimensions go outside it.
        XRect Reserved(Fit at)
        {
            var rect = at.Rect(content);
            return new XRect(rect.X - overhang.Left, rect.Y - overhang.Top,
                rect.Width + overhang.Left + overhang.Right, rect.Height + overhang.Top + overhang.Bottom);
        }

        var (saved, overlaps) = Separate(Saved(fit), geometry, fit, Reserved(fit));
        // Labels with nowhere to go get a wider margin, at the cost of a smaller part.
        var (settledFit, settledOverhang) = (fit, overhang);
        for (var step = 1; overlaps > 0 && step <= MaxMarginSteps; step++)
        {
            var margin = step * MarginStep;
            overhang = new Overhang(settledOverhang.Left + margin, settledOverhang.Top + margin,
                settledOverhang.Right + margin, settledOverhang.Bottom + margin);
            if (!HasRoom())
                break;
            var smaller = Place();
            if (smaller.Scale < settledFit.Scale * SmallestShrink)
                break;
            var (moved, left) = Separate(Saved(smaller), geometry, smaller, Reserved(smaller));
            var fits = moved.All(drawn => Holds(Reserved(smaller), drawn.Bounds));
            if (fits && left < overlaps)
                (fit, saved, overlaps) = (smaller, moved, left);
        }

        var lines = new List<(XPoint, XPoint)>();
        var arrows = new List<(XPoint, XPoint)>();
        var labels = new List<DimensionLabel>();
        // Overall dimensions sit outside the saved ones too.
        var part = fit.Rect(bounds);
        foreach (var drawn in saved)
        {
            lines.AddRange(drawn.Lines);
            arrows.AddRange(drawn.Arrows);
            labels.Add(drawn.Label);
            part = XRect.Union(part, drawn.Bounds);
        }
        if (hasLength)
            AddLinear(geometry, fit, part, new ReportPoint(bounds.Left, bounds.Bottom),
                new ReportPoint(bounds.Right, bounds.Bottom), new XVector(0, 1), lengthGap, lengthText, lengthLabel,
                lines, arrows, labels);
        if (hasWidth)
            AddLinear(geometry, fit, part, new ReportPoint(bounds.Right, bounds.Bottom),
                new ReportPoint(bounds.Right, bounds.Top), new XVector(1, 0), widthGap, widthText, widthLabel,
                lines, arrows, labels);
        return new PrintoutDrawingLayout(fit, lines, arrows, labels);
    }

    /// <summary>Where a radial leader ends: the saved angle and reach from the curve's center.</summary>
    private static ReportPoint LeaderEnd(PrintoutRadialDimension dimension) =>
        new(dimension.Center.X + System.Math.Cos(dimension.Angle) * dimension.Reach,
            dimension.Center.Y + System.Math.Sin(dimension.Angle) * dimension.Reach);

    private static ReportBounds Include(ReportBounds box, ReportPoint point) =>
        new(System.Math.Min(box.Left, point.X), System.Math.Min(box.Bottom, point.Y),
            System.Math.Max(box.Right, point.X), System.Math.Max(box.Top, point.Y));

    /// <summary>How far past a radial leader's end its label's center sits, in points.</summary>
    private static double LabelReach(XSize size, double angle) =>
        System.Math.Abs(System.Math.Cos(angle)) * size.Width / 2
        + System.Math.Abs(System.Math.Sin(angle)) * size.Height / 2 + RadialLabelGap;

    /// <summary>
    /// A leader from the center (radius) or the far side of the curve (diameter) to the label,
    /// with arrows on the curve. A diameter's tails cross the circle; a radius's runs toward the
    /// label when it is outside the curve and toward the center otherwise, and its center is marked.
    /// </summary>
    /// <param name="extra">How far past its saved end the leader runs, in points.</param>
    private static DrawnDimension DrawRadial(Fit fit, RadialLabel radial, XSize labelSize, double extra)
    {
        var lines = new List<(XPoint, XPoint)>();
        var arrows = new List<(XPoint, XPoint)>();
        var dimension = radial.Dimension;
        var cos = System.Math.Cos(dimension.Angle);
        var sin = System.Math.Sin(dimension.Angle);
        var center = fit.Point(dimension.Center);
        var arrow = fit.Point(dimension.Center.X + cos * dimension.Radius, dimension.Center.Y + sin * dimension.Radius);
        var far = fit.Point(dimension.Center.X - cos * dimension.Radius, dimension.Center.Y - sin * dimension.Radius);
        var box = RadialLabelBox(fit, dimension, labelSize, extra);
        // Along the leader, the box's edge can be farther out than the leader's saved end.
        var middle = new XPoint(box.X + box.Width / 2, box.Y + box.Height / 2);
        var inBox = System.Math.Min(cos == 0 ? double.MaxValue : box.Width / 2 / System.Math.Abs(cos),
            sin == 0 ? double.MaxValue : box.Height / 2 / System.Math.Abs(sin));
        var end = new XPoint(middle.X - cos * inBox, middle.Y + sin * inBox); // Page Y runs down.
        lines.Add((dimension.Diameter ? far : center, end));
        if (dimension.Diameter)
        {
            arrows.Add((arrow, center));
            arrows.Add((far, center));
        }
        else
        {
            arrows.Add((arrow, dimension.Reach >= dimension.Radius ? end : center));
            lines.Add((new XPoint(center.X - CenterMark, center.Y), new XPoint(center.X + CenterMark, center.Y)));
            lines.Add((new XPoint(center.X, center.Y - CenterMark), new XPoint(center.X, center.Y + CenterMark)));
        }

        return new DrawnDimension(lines, arrows, new DimensionLabel(box, radial.Text), box, IsLeader: true);
    }

    private static XPoint LeaderEnd(Fit fit, PrintoutRadialDimension dimension, double extra)
    {
        var end = fit.Point(LeaderEnd(dimension));
        return new XPoint(end.X + System.Math.Cos(dimension.Angle) * extra,
            end.Y - System.Math.Sin(dimension.Angle) * extra); // Page Y runs down.
    }

    /// <summary>A radial label's box: its center past the leader's end, its near side <see cref="RadialLabelGap"/> away.</summary>
    private static XRect RadialLabelBox(Fit fit, PrintoutRadialDimension dimension, XSize size, double extra = 0)
    {
        var cos = System.Math.Cos(dimension.Angle);
        var sin = System.Math.Sin(dimension.Angle);
        var end = LeaderEnd(fit, dimension, extra);
        var reach = LabelReach(size, dimension.Angle);
        var center = new XPoint(end.X + cos * reach, end.Y - sin * reach); // Page Y runs down.
        return new XRect(center.X - size.Width / 2, center.Y - size.Height / 2, size.Width, size.Height);
    }

    /// <summary>
    /// A saved dimension as drawn, the box around it that the overall ones stay outside, and whether
    /// its lines are a radius or diameter's leader.
    /// </summary>
    private sealed record DrawnDimension(IReadOnlyList<(XPoint A, XPoint B)> Lines,
        IReadOnlyList<(XPoint Tip, XPoint From)> Arrows, DimensionLabel Label, XRect Bounds,
        bool IsLeader = false);

    private static IEnumerable<ReportPoint> ModelPoints(PrintoutLinearDimension dimension)
    {
        yield return dimension.MeasuredStart;
        yield return dimension.MeasuredEnd;
        yield return dimension.LineStart;
        yield return dimension.LineEnd;
        if (dimension.OutsideLabel is { } outside)
            yield return outside;
    }

    private static XRect Enclose(IEnumerable<XPoint> points)
    {
        var all = points.ToList();
        return new XRect(new XPoint(all.Min(p => p.X), all.Min(p => p.Y)),
            new XPoint(all.Max(p => p.X), all.Max(p => p.Y)));
    }

    /// <summary>
    /// A saved length's line on the page: its start, its direction, its length, and how much of it
    /// a label covers.
    /// </summary>
    private readonly record struct PageLine(XPoint Start, XVector Along, double Length, double Covered)
    {
        public static PageLine Of(Fit fit, PrintoutLinearDimension dimension, XSize size)
        {
            var start = fit.Point(dimension.LineStart);
            // From the model, so the direction holds at any scale.
            var along = new XVector(dimension.LineEnd.X - dimension.LineStart.X,
                dimension.LineStart.Y - dimension.LineEnd.Y); // Page Y runs down.
            along.Normalize();
            var covered = System.Math.Min(
                along.X == 0 ? double.MaxValue : size.Width / System.Math.Abs(along.X),
                along.Y == 0 ? double.MaxValue : size.Height / System.Math.Abs(along.Y));
            return new PageLine(start, along, (fit.Point(dimension.LineEnd) - start).Length, covered);
        }

        /// <summary>The nearest a label's center comes to an end between the arrows.</summary>
        public double Inset => Covered / 2 + ArrowLength;

        /// <summary>The nearest a label's center comes to an end past it, clear of the arrow there.</summary>
        public double Outset => Covered / 2 + OutsideRun;

        public bool FitsLabel => Length >= 2 * Inset;
    }

    /// <summary>
    /// Where a saved length's label belongs, as its center's distance along the line from its start:
    /// in the middle, or past an end when it was moved there in the CAD Converter or is too long to
    /// fit between the arrows on the page. One that did not fit goes past the end farther from
    /// <paramref name="middle"/>, the part's middle.
    /// </summary>
    private static double SavedSpot(Fit fit, LinearLabel linear, XSize size, ReportPoint middle, bool outside = false)
    {
        var dimension = linear.Dimension;
        var line = PageLine.Of(fit, dimension, size);
        if (!outside && dimension.OutsideLabel == null && line.FitsLabel)
            return line.Length / 2;

        // Chosen from the model, so rounding cannot change the side with the scale.
        var (start, end) = (dimension.LineStart, dimension.LineEnd);
        var from = dimension.OutsideLabel;
        var pastEnd = from != null
            ? PointDistance(from, end) < PointDistance(from, start)
            : PointDistance(middle, end) >= PointDistance(middle, start);
        var reach = System.Math.Max(line.Outset,
            from == null ? 0 : PointDistance(from, pastEnd ? end : start) * fit.Scale);
        return pastEnd ? line.Length + reach : -reach;
    }

    /// <summary>
    /// A saved length or distance: its line, extension lines from near the measured points, and a
    /// level label centered on the line <paramref name="spot"/> from its start. The arrows are
    /// inside the ends when the label is between them, and outside pointing in otherwise.
    /// <paramref name="row"/> is how far the line is moved from its saved place (<see cref="Rows"/>).
    /// </summary>
    private static DrawnDimension DrawLinear(Fit fit, LinearLabel linear, XSize size, double spot, XVector row)
    {
        var dimension = linear.Dimension;
        var line = PageLine.Of(fit, dimension, size);
        var a = line.Start + row;
        var b = fit.Point(dimension.LineEnd) + row;

        var lines = new List<(XPoint A, XPoint B)>();
        AddExtension(lines, fit.Point(dimension.MeasuredStart), a);
        AddExtension(lines, fit.Point(dimension.MeasuredEnd), b);
        List<(XPoint, XPoint)> arrows;
        if (spot >= 0 && spot <= line.Length)
        {
            lines.Add((a, b));
            arrows = [(a, b), (b, a)];
        }
        else
        {
            lines.Add((a + line.Along * System.Math.Min(spot, -OutsideRun),
                a + line.Along * System.Math.Max(spot, line.Length + OutsideRun)));
            arrows = [(a, a - line.Along * OutsideRun), (b, b + line.Along * OutsideRun)];
        }

        var center = a + line.Along * spot;
        var box = new XRect(center.X - size.Width / 2, center.Y - size.Height / 2, size.Width, size.Height);
        // The arrows lie along the lines, so only their half width is added.
        var bounds = Enclose(lines.SelectMany(drawn => new[] { drawn.A, drawn.B })
            .SelectMany(p => new[]
            {
                new XPoint(p.X - ArrowHalfWidth, p.Y - ArrowHalfWidth),
                new XPoint(p.X + ArrowHalfWidth, p.Y + ArrowHalfWidth),
            })
            .Concat([box.TopLeft, box.BottomRight]));
        return new DrawnDimension(lines, arrows, new DimensionLabel(box, linear.Text), bounds);
    }

    /// <summary>
    /// An extension line from <see cref="ExtensionClearance"/> short of the measured point to
    /// <see cref="ExtensionOverrun"/> past the dimension line; none when the two are that close.
    /// </summary>
    private static void AddExtension(List<(XPoint, XPoint)> lines, XPoint measured, XPoint foot)
    {
        var side = foot - measured;
        if (side.Length <= ExtensionClearance)
            return;
        side.Normalize();
        lines.Add((measured + side * ExtensionClearance, foot + side * ExtensionOverrun));
    }

    /// <summary>How far labels hang past a rectangle on each side, in points.</summary>
    private readonly record struct Overhang(double Left, double Top, double Right, double Bottom)
    {
        public Overhang Include(XRect rect, XRect box) => new(
            System.Math.Max(Left, rect.Left - box.Left), System.Math.Max(Top, rect.Top - box.Top),
            System.Math.Max(Right, box.Right - rect.Right), System.Math.Max(Bottom, box.Bottom - rect.Bottom));
    }

    /// <summary>How far out a dimension line sits for a label <paramref name="across"/> points across it.</summary>
    private static double LineGap(double across) => System.Math.Max(Gap, across / 2 + LabelClearance);

    private static double Scale(ReportBounds bounds, double width, double height)
    {
        var scales = new List<double>(2);
        if (bounds.Length > 0)
            scales.Add(width / bounds.Length);
        if (bounds.Width > 0)
            scales.Add(height / bounds.Width);
        var scale = scales.Count == 0 ? 1 : scales.Min();
        if (!double.IsFinite(scale) || scale <= 0)
            throw new InvalidOperationException("The part and its dimensions cannot be fitted to the page.");
        return scale;
    }

    private static XSize LabelSize(string text, Func<string, XSize> measure)
    {
        var size = measure(text);
        return new XSize(size.Width + 2 * LabelPadding, size.Height + LabelPadding);
    }

    /// <param name="side">Page-space unit vector from the part toward the dimension line.</param>
    private static void AddLinear(ReportGeometry geometry, Fit fit, XRect part, ReportPoint start, ReportPoint end,
        XVector side, double gap, string text, XSize labelSize, List<(XPoint, XPoint)> lines,
        List<(XPoint, XPoint)> arrows, List<DimensionLabel> labels)
    {
        var a = fit.Point(start);
        var b = fit.Point(end);
        var extreme = new[] { part.TopLeft, part.TopRight, part.BottomLeft, part.BottomRight }.Max(c => Dot(c, side));
        var reachA = extreme - Dot(a, side) + gap;
        var reachB = extreme - Dot(b, side) + gap;
        var lineA = a + side * reachA;
        var lineB = b + side * reachB;
        var extent = System.Math.Abs(side.X) > System.Math.Abs(side.Y) ? part.Width : part.Height;
        lines.Add((a + side * ExtensionStart(geometry, fit, start, side, reachA, extent), lineA + side * ExtensionOverrun));
        lines.Add((b + side * ExtensionStart(geometry, fit, end, side, reachB, extent), lineB + side * ExtensionOverrun));
        lines.Add((lineA, lineB));
        arrows.Add((lineA, lineB));
        arrows.Add((lineB, lineA));
        var center = new XPoint((lineA.X + lineB.X) / 2, (lineA.Y + lineB.Y) / 2);
        labels.Add(new DimensionLabel(new XRect(center.X - labelSize.Width / 2, center.Y - labelSize.Height / 2,
            labelSize.Width, labelSize.Height), text));
    }

    /// <summary>
    /// How far from the measured point (in points along <paramref name="side"/>; negative past
    /// it, toward the part) its extension line starts: walking in from the dimension line,
    /// <paramref name="reach"/> points out, by the distance known to be free at each step until
    /// it comes <see cref="ExtensionClearance"/> from the outline. A measured point off the
    /// outline, such as a bounding-box corner beside a round part, is passed; the walk ends at
    /// the part's far side at the latest.
    /// </summary>
    private static double ExtensionStart(ReportGeometry geometry, Fit fit, ReportPoint point, XVector side,
        double reach, double extent)
    {
        // Page Y points down; the model's points up.
        var modelSide = new XVector(side.X, -side.Y);
        var limit = reach + extent;
        var travelled = 0.0;
        for (var i = 0; i < MaxExtensionSteps && travelled < limit; i++)
        {
            var along = (reach - travelled) / fit.Scale;
            var at = new ReportPoint(point.X + modelSide.X * along, point.Y + modelSide.Y * along);
            var free = Distance(geometry, at) * fit.Scale - ExtensionClearance;
            if (free <= ExtensionPrecision)
                break;
            travelled += free;
        }
        return reach - System.Math.Min(travelled, limit);
    }

    /// <summary>Distance from <paramref name="point"/> to the nearest line or arc of the part.</summary>
    internal static double Distance(ReportGeometry geometry, ReportPoint point)
    {
        var nearest = double.MaxValue;
        foreach (var contour in geometry.Contours)
        {
            foreach (var segment in contour.Segments)
                nearest = System.Math.Min(nearest, Distance(segment, point));
        }
        return nearest;
    }

    private static double Distance(ReportSegment segment, ReportPoint p)
    {
        if (segment.Center is not { } c)
            return SegmentDistance(segment.Start, segment.End, p);

        var dx = p.X - c.X;
        var dy = p.Y - c.Y;
        var fromCenter = System.Math.Sqrt(dx * dx + dy * dy);
        if (System.Math.Abs(segment.SweepAngle) >= 2 * System.Math.PI - 1e-9 || fromCenter == 0)
            return System.Math.Abs(fromCenter - segment.Radius);

        // Within the swept angles the nearest point is on the arc; otherwise it is an end.
        var turn = segment.SweepAngle > 0
            ? Normalize(System.Math.Atan2(dy, dx) - segment.StartAngle)
            : Normalize(segment.StartAngle - System.Math.Atan2(dy, dx));
        return turn <= System.Math.Abs(segment.SweepAngle)
            ? System.Math.Abs(fromCenter - segment.Radius)
            : System.Math.Min(PointDistance(segment.Start, p), PointDistance(segment.End, p));
    }

    private static double Normalize(double angle)
    {
        var turn = angle % (2 * System.Math.PI);
        return turn < 0 ? turn + 2 * System.Math.PI : turn;
    }

    private static double SegmentDistance(ReportPoint a, ReportPoint b, ReportPoint p)
    {
        var abx = b.X - a.X;
        var aby = b.Y - a.Y;
        var lengthSquared = abx * abx + aby * aby;
        var t = lengthSquared == 0 ? 0 : System.Math.Clamp(((p.X - a.X) * abx + (p.Y - a.Y) * aby) / lengthSquared, 0, 1);
        return PointDistance(new ReportPoint(a.X + abx * t, a.Y + aby * t), p);
    }

    private static double PointDistance(ReportPoint a, ReportPoint b) =>
        System.Math.Sqrt((a.X - b.X) * (a.X - b.X) + (a.Y - b.Y) * (a.Y - b.Y));

    private static double Dot(XPoint p, XVector d) => p.X * d.X + p.Y * d.Y;
}
