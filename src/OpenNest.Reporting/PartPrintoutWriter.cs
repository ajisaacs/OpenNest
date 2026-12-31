using System.Globalization;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace OpenNest.Reporting;

/// <summary>
/// Renders part printouts: one Letter portrait page per part, bookmarked by part name, with a
/// part name header, customer subtitle, the part drawn to fit with its dimensions, the nest report's
/// shaded material and thickness band, a details table and the generated date.
/// </summary>
public static class PartPrintoutWriter
{
    private const double PageWidth = 612; // Letter, points
    private const double PageHeight = 792;
    private const double Margin = 36;
    private const double ContentWidth = PageWidth - 2 * Margin;
    private const double RowHeight = 22;
    private const double StockHeight = 24;
    private const double StockGap = 6;
    private const double LabelWidth = 100;
    private const double ValueWidth = ContentWidth / 2 - LabelWidth;
    private const double DrawingPadding = 28;
    private const double FooterTop = PageHeight - Margin - 10;
    private const double NoteHeight = 24;

    private static readonly XColor Ink = XColor.FromArgb(0x1a, 0x1a, 0x1a);
    private static readonly XColor Muted = XColor.FromArgb(0x64, 0x74, 0x8b);
    private static readonly XColor Line = XColor.FromArgb(0xcb, 0xd5, 0xe1);
    private static readonly XColor LabelFill = XColor.FromArgb(0xf8, 0xfa, 0xfc);
    // The Shape Library's dimension color.
    private static readonly XColor Dimension = XColor.FromArgb(230, 120, 20);
    // Dark enough to read on a black-and-white printer: bends blue and dashed, etch green.
    private static readonly XColor BendColor = XColor.FromArgb(0x1d, 0x4e, 0xd8);
    private static readonly XColor EtchColor = NestPdfWriter.EtchColor;
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    /// <summary>Thread-safe; renders are serialized with nest reports.</summary>
    public static void Write(PartPrintoutSnapshot snapshot, string destination)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        if (snapshot.Parts.IsDefaultOrEmpty)
            throw new InvalidOperationException("A printout needs at least one part.");
        ValidateText(snapshot);

        lock (NestPdfWriter.RenderLock)
        {
            ReportFonts.Initialize();
            using var pdf = new PdfDocument();
            pdf.Info.Title = snapshot.Title;
            pdf.Info.Creator = "OpenNest";
            pdf.Info.CreationDate = snapshot.GeneratedAt.UtcDateTime;
            var stamp = snapshot.GeneratedAt.ToString("M/d/yyyy h:mm tt", Invariant);

            foreach (var part in snapshot.Parts)
            {
                var page = pdf.AddPage();
                page.Width = XUnit.FromPoint(PageWidth);
                page.Height = XUnit.FromPoint(PageHeight);
                using (var gfx = XGraphics.FromPdfPage(page))
                    DrawPage(gfx, snapshot, part, stamp);
                pdf.Outlines.Add(part.Name.Length == 0 ? "(unnamed)" : part.Name, page, true);
            }

            AtomicReportFile.Write(destination, stream => pdf.Save(stream, false));
        }
    }

    private static void ValidateText(PartPrintoutSnapshot snapshot)
    {
        ReportFonts.ValidateText(snapshot.Title, "Printout title");
        ReportFonts.ValidateText(snapshot.Material, "Material");
        ReportFonts.ValidateText(snapshot.ThicknessName, "Thickness name");
        foreach (var part in snapshot.Parts)
        {
            ReportFonts.ValidateText(part.Name, $"Drawing '{part.Name}' name");
            ReportFonts.ValidateText(part.Customer, $"Drawing '{part.Name}' customer");
        }
    }

    private static void DrawPage(XGraphics gfx, PartPrintoutSnapshot snapshot, PrintoutPart part, string stamp)
    {
        var title = Font(16, true);
        var subtitle = Font(10, false);
        var label = Font(8, true);
        var value = Font(10, true);
        var small = Font(8, false);
        var ink = new XSolidBrush(Ink);
        var muted = new XSolidBrush(Muted);
        var linePen = new XPen(Line, 0.75);

        // Header: part name, then the customer.
        var y = Margin;
        gfx.DrawString(Elide(gfx, Dash(part.Name), title, ContentWidth), title, ink,
            new XRect(Margin, y, ContentWidth, 20), XStringFormats.TopLeft);
        y += 21;
        if (part.Customer.Length > 0)
        {
            gfx.DrawString(Elide(gfx, part.Customer, subtitle, ContentWidth), subtitle, muted,
                new XRect(Margin, y, ContentWidth, 13), XStringFormats.TopLeft);
            y += 14;
        }
        y += 4;
        gfx.DrawLine(linePen, Margin, y, PageWidth - Margin, y);
        y += 8;

        var units = snapshot.Units;
        var rows = new (string, string, string, string)[]
        {
            ("DIMENSIONS", $"{Length(part.Width, units)} x {Length(part.Length, units)}", "CUT LENGTH", Length(part.CutLength, units)),
            ("PIERCE COUNT", part.PierceCount.ToString(Invariant), "WEIGHT",
                part.Weight is { } weight ? $"{Number(weight)} {snapshot.WeightUnits}" : "-"),
            ("AREA", $"{Number(part.Area)} sq {units}", "QUANTITY",
                part.Quantity > 0 ? part.Quantity.ToString(Invariant) : "-"),
        };
        var tableTop = FooterTop - 12 - rows.Length * RowHeight;
        var stockTop = tableTop - StockGap - StockHeight;
        var drawingBottom = stockTop - 14;
        if (part.Formed)
        {
            var note = new XRect(Margin, stockTop - 8 - NoteHeight, ContentWidth, NoteHeight);
            DrawNote(gfx, "Goes to forming.", FormingDetail(part, units), note);
            drawingBottom = note.Top - 8;
        }
        // The tread already says which way up; "bottom side up" beside it could read as the opposite.
        var treadSaysWhichWayUp = part.Tread != null && part.Tread != TreadPlate.Label(TreadSide.NotSet);
        if (part.Flipped && !treadSaysWhichWayUp)
        {
            var note = new XRect(Margin, drawingBottom - NoteHeight, ContentWidth, NoteHeight);
            DrawNote(gfx, FlippedLead, FlippedDetail, note);
            drawingBottom = note.Top - 8;
        }
        if (part.Tread is { } tread)
        {
            var note = new XRect(Margin, drawingBottom - NoteHeight, ContentWidth, NoteHeight);
            DrawNote(gfx, tread, TreadDetail(part), note);
            drawingBottom = note.Top - 8;
        }
        var drawing = new XRect(Margin, y, ContentWidth, drawingBottom - y);

        gfx.DrawRoundedRectangle(new XPen(Line, 1.5), drawing, new XSize(10, 10));
        DrawPart(gfx, part, units, snapshot.BendAngle, Inset(drawing, DrawingPadding), LabelBounds(drawing));
        DrawLegend(gfx, part, snapshot.BendAngle, drawing);

        DrawStock(gfx, snapshot, stockTop);
        var rowTop = tableTop;
        foreach (var (l1, v1, l2, v2) in rows)
        {
            DrawCell(gfx, Margin, rowTop, LabelWidth, l1, label, muted, linePen, labelCell: true);
            DrawCell(gfx, Margin + LabelWidth, rowTop, ValueWidth, v1, value, ink, linePen, labelCell: false);
            DrawCell(gfx, Margin + LabelWidth + ValueWidth, rowTop, LabelWidth, l2, label, muted, linePen, labelCell: true);
            DrawCell(gfx, Margin + 2 * LabelWidth + ValueWidth, rowTop, ValueWidth, v2, value, ink, linePen, labelCell: false);
            rowTop += RowHeight;
        }

        gfx.DrawString($"Generated {stamp}", small, muted,
            new XRect(Margin, FooterTop, ContentWidth, 10), XStringFormats.TopRight);
    }

    /// <summary>
    /// The material and thickness in the nest report's bordered, shaded band, in a larger bold font
    /// than the table, so neither is mistaken for another number on the page.
    /// </summary>
    private static void DrawStock(XGraphics gfx, PartPrintoutSnapshot snapshot, double y)
    {
        var font = Font(NestPdfWriter.StockFontSize, true);
        var pen = new XPen(XColors.Black, 1);
        var fill = new XSolidBrush(NestPdfWriter.Fill);
        const double width = ContentWidth / 2;
        string[] cells = [$"Material: {Material(snapshot)}", $"Thickness: {Thickness(snapshot)}"];
        for (var i = 0; i < cells.Length; i++)
        {
            var rect = new XRect(Margin + i * width, y, width, StockHeight);
            gfx.DrawRectangle(pen, fill, rect);
            var inner = new XRect(rect.X + 8, y, width - 16, StockHeight);
            gfx.DrawString(Elide(gfx, cells[i], font, inner.Width), font, XBrushes.Black, inner, XStringFormats.CenterLeft);
        }
    }

    private static void DrawCell(XGraphics gfx, double x, double y, double width, string text,
        XFont font, XBrush brush, XPen pen, bool labelCell)
    {
        var rect = new XRect(x, y, width, RowHeight);
        if (labelCell)
            gfx.DrawRectangle(pen, new XSolidBrush(LabelFill), rect);
        else
            gfx.DrawRectangle(pen, rect);
        var inner = new XRect(x + 8, y, width - 16, RowHeight);
        gfx.DrawString(Elide(gfx, text, font, inner.Width), font, brush, inner, XStringFormats.CenterLeft);
    }

    /// <summary>
    /// Strokes every contour, the drawing's saved dimensions and the overall dimensions around
    /// them, scaled uniformly and centered in the area together. Each contour is its own path so a
    /// tab gap never gets a false joining segment.
    /// </summary>
    private static void DrawPart(XGraphics gfx, PrintoutPart part, string units, PrintoutBendAngle bendAngle, XRect area,
        XRect labelBounds)
    {
        var labelFont = Font(8, false);
        var radials = part.RadialDimensions
            .Select(dimension => new RadialLabel(dimension,
                (dimension.Diameter ? "Ø" : "R") + Length(dimension.Value, units, "0.000")))
            .ToList();
        var linears = part.LinearDimensions
            .Select(dimension => new LinearLabel(dimension, Length(dimension.Value, units, "0.000")))
            .ToList();
        var layout = PrintoutDimensions.Layout(part.Geometry, area, Length(part.Length, units),
            Length(part.Width, units), text => ReportText.Size(text, labelFont), radials, linears);
        var fit = layout.Fit;
        var pen = new XPen(Ink, 0.75) { LineCap = XLineCap.Round, LineJoin = XLineJoin.Round };
        foreach (var contour in part.Geometry.Contours)
        {
            var path = new XGraphicsPath();
            NestPdfWriter.AddContour(path, contour, fit);
            if (contour.Closed)
                path.CloseFigure();
            gfx.DrawPath(pen, path);
        }

        var etchPen = new XPen(EtchColor, 0.6) { LineCap = XLineCap.Round, LineJoin = XLineJoin.Round };
        foreach (var mark in part.Marks)
        {
            var path = new XGraphicsPath();
            NestPdfWriter.AddContour(path, mark, fit);
            if (mark.Closed)
                path.CloseFigure();
            gfx.DrawPath(etchPen, path);
        }

        var bendPen = BendPen();
        foreach (var bend in part.Bends)
            gfx.DrawLine(bendPen, fit.Point(bend.Start), fit.Point(bend.End));

        var dimensionPen = new XPen(Dimension, 0.75);
        var dimensionBrush = new XSolidBrush(Dimension);
        foreach (var (a, b) in layout.Lines)
            gfx.DrawLine(dimensionPen, a, b);
        foreach (var (tip, from) in layout.Arrows)
            DrawArrow(gfx, dimensionBrush, tip, from);
        var ink = new XSolidBrush(Ink);
        foreach (var label in layout.Labels)
        {
            gfx.DrawRectangle(dimensionPen, XBrushes.White, label.Box);
            gfx.DrawString(label.Text, labelFont, ink, label.Box, XStringFormats.Center);
        }

        DrawBendLabels(gfx, part, units, bendAngle, layout, labelBounds);
    }

    /// <summary>
    /// Each bend's label, on its line when it fits there clear of the part, otherwise level beside
    /// the bend with a leader to it (<see cref="BendLabelPlacement"/>).
    /// </summary>
    private static void DrawBendLabels(XGraphics gfx, PrintoutPart part, string units, PrintoutBendAngle bendAngle,
        PrintoutDrawingLayout layout, XRect bounds)
    {
        var fit = layout.Fit;
        var bendFont = Font(7, true);
        var bendBrush = new XSolidBrush(BendColor);
        var texts = part.Bends.Select(bend => BendText(bend, units, bendAngle)).ToList();
        var bends = part.Bends.Select((bend, i) =>
        {
            if (texts[i].Length == 0)
                return (fit.Point(bend.Start), fit.Point(bend.End), new XSize());
            var size = ReportText.Size(texts[i], bendFont);
            return (fit.Point(bend.Start), fit.Point(bend.End), new XSize(size.Width + 4, size.Height + 2));
        }).ToList();
        var lines = part.Geometry.Contours.Concat(part.Marks)
            .Select(contour => BendLabelPlacement.Polyline(contour, fit))
            .Concat(layout.Lines.Select(line => (IReadOnlyList<XPoint>)[line.A, line.B]))
            .ToList();
        var spots = BendLabelPlacement.Place(bends, lines, [.. layout.Labels.Select(label => label.Box)], bounds);

        var leaderPen = new XPen(BendColor, 0.6);
        // Leaders first, so a label's box is never painted over by another's leader.
        foreach (var leader in spots.Select(spot => spot?.Leader).OfType<(XPoint From, XPoint To)>())
        {
            gfx.DrawLine(leaderPen, leader.From, leader.To);
            gfx.DrawEllipse(bendBrush, leader.From.X - 1.2, leader.From.Y - 1.2, 2.4, 2.4);
        }
        for (var i = 0; i < spots.Count; i++)
        {
            if (spots[i] is not { } spot)
                continue;
            var state = gfx.Save();
            gfx.RotateAtTransform(spot.Angle, spot.Center);
            gfx.DrawRectangle(XBrushes.White, spot.Box);
            gfx.DrawString(texts[i], bendFont, bendBrush, spot.Box, XStringFormats.Center);
            gfx.Restore(state);
        }
    }

    /// <summary>Where a bend label moved off its line may go: the drawing's frame, above the legend.</summary>
    private static XRect LabelBounds(XRect drawing)
    {
        const double inset = 6;
        const double legend = 22;
        return new XRect(drawing.X + inset, drawing.Y + inset, drawing.Width - 2 * inset,
            System.Math.Max(0, drawing.Height - inset - legend));
    }

    private static XPen BendPen() => new(BendColor, 0.9) { DashStyle = XDashStyle.Dash };

    /// <summary>
    /// "UP 45° / 135° incl. R0.03"": the direction, the angle in <paramref name="style"/> and the
    /// inside radius the drawing gives.
    /// </summary>
    internal static string BendText(PrintoutBend bend, string units, PrintoutBendAngle style)
    {
        var parts = new List<string>(3);
        if (bend.Direction != null)
            parts.Add(bend.Direction);
        if (bend.Angle is { } angle)
        {
            var bent = Degrees(angle);
            var included = Degrees(180 - angle) + " incl.";
            parts.Add(style switch
            {
                PrintoutBendAngle.Bend => bent,
                PrintoutBendAngle.Included => included,
                _ => $"{bent} / {included}",
            });
        }
        if (bend.Radius is { } radius)
            parts.Add("R" + Length(radius, units, "0.0##"));
        return string.Join(" ", parts);
    }

    private static string Degrees(double angle) => angle.ToString("0.#", Invariant) + "°";

    internal const string FlippedLead = "Cut bottom side up.";
    internal const string FlippedDetail =
        "Shown as it is cut; bend directions are as seen from this side.";

    internal const string TreadFlippedDetail = "Turned over from its file, and shown as it is cut.";

    private static string TreadDetail(PrintoutPart part)
    {
        if (part.Tread == TreadPlate.Label(TreadSide.NotSet))
            return "Find out which side the tread is on before cutting.";
        return part.Flipped ? TreadFlippedDetail : "Lay the sheet this way; the part is shown as it is cut.";
    }

    /// <summary>A shaded band across the page: a bold lead, then any detail.</summary>
    private static void DrawNote(XGraphics gfx, string lead, string detail, XRect note)
    {
        gfx.DrawRectangle(new XPen(Ink, 1.5), new XSolidBrush(LabelFill), note);
        var bold = Font(10, true);
        var regular = Font(10, false);
        var ink = new XSolidBrush(Ink);
        var leadWidth = gfx.MeasureString(lead, bold).Width;
        var inner = new XRect(note.X + 10, note.Y, note.Width - 20, note.Height);
        gfx.DrawString(lead, bold, ink, inner, XStringFormats.CenterLeft);
        if (detail.Length > 0)
        {
            var rest = new XRect(inner.X + leadWidth + 8, inner.Y, inner.Width - leadWidth - 8, inner.Height);
            gfx.DrawString(Elide(gfx, detail, regular, rest.Width), regular, ink, rest, XStringFormats.CenterLeft);
        }
    }

    /// <summary>
    /// "3 bends: 2 up, 1 down; bend lengths 40.62" (51.25" span), 40.62" (51.25" span), 7.50"", or
    /// "2 bends: 2 up; bend lengths 7.50" each" when they match; empty without bend
    /// lines (a rolled part). Bend lines on one line with the same direction, angle and radius are
    /// one bend. A bend's length is the material on it, with its span from end to end beside it
    /// when a notch or hole makes the two differ.
    /// </summary>
    internal static string FormingDetail(PrintoutPart part, string units)
    {
        var groups = part.BendGroups;
        var count = groups.Length;
        if (count == 0)
            return "";
        var text = count == 1 ? "1 bend" : $"{count.ToString(Invariant)} bends";
        var up = groups.Count(bend => bend.Direction == "UP");
        var down = groups.Count(bend => bend.Direction == "DOWN");
        var directions = new List<string>(2);
        if (up > 0)
            directions.Add($"{up.ToString(Invariant)} up");
        if (down > 0)
            directions.Add($"{down.ToString(Invariant)} down");
        if (directions.Count > 0)
            text = $"{text}: {string.Join(", ", directions)}";

        // Bends all of one length say it once.
        var lengths = groups.Select(bend => BendLength(bend, units)).ToList();
        if (count == 1)
            return $"{text}; bend length {lengths[0]}";
        return lengths.Distinct().Count() == 1
            ? $"{text}; bend lengths {lengths[0]} each"
            : $"{text}; bend lengths {string.Join(", ", lengths)}";
    }

    private static string BendLength(PrintoutBendGroup bend, string units)
    {
        var span = Length(bend.Span, units);
        if (bend.BentLength is not { } bent)
            return span;
        var length = Length(bent, units);
        return length == span ? length : $"{length} ({span} span)";
    }

    /// <summary>The legend's bend key, naming the angle the labels give.</summary>
    internal static string LegendText(PrintoutBendAngle bendAngle) => bendAngle switch
    {
        PrintoutBendAngle.Bend => "Bend line (bend angle)",
        PrintoutBendAngle.Included => "Bend line (included angle)",
        _ => "Bend line (bend angle / included angle)",
    };

    /// <summary>A key in the drawing's lower-left corner for the bend and etch lines it shows.</summary>
    private static void DrawLegend(XGraphics gfx, PrintoutPart part, PrintoutBendAngle bendAngle, XRect drawing)
    {
        var keys = new List<(XPen Pen, string Text)>(2);
        if (!part.Bends.IsDefaultOrEmpty)
            keys.Add((BendPen(), LegendText(bendAngle)));
        if (!part.Marks.IsDefaultOrEmpty)
            keys.Add((new XPen(EtchColor, 0.6), "Etch"));
        if (keys.Count == 0)
            return;
        var font = Font(7, false);
        var muted = new XSolidBrush(Muted);
        var x = drawing.X + 12;
        var y = drawing.Bottom - 12;
        foreach (var (pen, text) in keys)
        {
            gfx.DrawLine(pen, x, y, x + 18, y);
            x += 22;
            gfx.DrawString(text, font, muted, new XRect(x, y - 5, 100, 10), XStringFormats.CenterLeft);
            x += ReportText.Size(text, font).Width + 14;
        }
    }

    private static void DrawArrow(XGraphics gfx, XBrush brush, XPoint tip, XPoint from)
    {
        var direction = from - tip;
        if (direction.Length < 1)
            return;
        direction.Normalize();
        var back = tip + direction * PrintoutDimensions.ArrowLength;
        var across = new XVector(-direction.Y, direction.X) * PrintoutDimensions.ArrowHalfWidth;
        gfx.DrawPolygon(brush, [tip, back + across, back - across], XFillMode.Winding);
    }

    private static XFont Font(double size, bool bold) =>
        new(ReportFonts.Family, size, bold ? XFontStyleEx.Bold : XFontStyleEx.Regular);

    /// <summary>Overlong text is elided visibly rather than overflowing its box.</summary>
    private static string Elide(XGraphics gfx, string text, XFont font, double width)
    {
        if (gfx.MeasureString(text, font).Width <= width)
            return text;
        var shortened = text;
        while (shortened.Length > 1 && gfx.MeasureString(shortened + "...", font).Width > width)
            shortened = shortened[..^1];
        return shortened + "...";
    }

    private static XRect Inset(XRect rect, double by) =>
        new(rect.X + by, rect.Y + by, rect.Width - 2 * by, rect.Height - 2 * by);

    /// <summary>Inches get an inch mark, as on CutSend's printout; millimeters spell the unit.</summary>
    private static string Length(double value, string units, string format = "0.00") =>
        units == "mm" ? $"{value.ToString(format, Invariant)} mm" : $"{value.ToString(format, Invariant)}\"";

    private static string Material(PartPrintoutSnapshot snapshot) =>
        string.IsNullOrWhiteSpace(snapshot.Material) ? "Not specified" : snapshot.Material.Trim();

    /// <summary>The thickness's name leads, its decimal in parentheses: 16 ga (0.0598").</summary>
    private static string Thickness(PartPrintoutSnapshot snapshot)
    {
        if (snapshot.Thickness <= 0)
            return "Not specified";
        var value = Length(snapshot.Thickness, snapshot.Units, "0.####");
        return snapshot.ThicknessName.Length > 0 ? $"{snapshot.ThicknessName} ({value})" : value;
    }

    private static string Number(double value) => value.ToString("0.00", Invariant);

    private static string Dash(string text) => string.IsNullOrWhiteSpace(text) ? "-" : text.Trim();
}
