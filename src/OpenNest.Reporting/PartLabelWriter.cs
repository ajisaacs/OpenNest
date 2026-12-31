using System.Collections.Immutable;
using System.Globalization;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace OpenNest.Reporting;

/// <summary>
/// Renders part labels on stick-on label sheets (<see cref="LabelSheetLayout"/>), and the
/// alignment test page that checks a printer's offset against them. Text that is too long
/// shrinks to a least size, then is cut off with "..."; nothing is drawn outside its label.
/// </summary>
public static class PartLabelWriter
{
    private const double PointsPerInch = 72;
    // The widest a barcode module is drawn; wider only makes the bars harder to aim at.
    private const double MaximumModule = 0.02 * PointsPerInch;
    private static readonly XColor Thumbnail = XColor.FromArgb(0xc8, 0xc8, 0xc8);
    private static readonly XColor Muted = XColor.FromArgb(0x60, 0x60, 0x60);
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
    // The tag that marks a box label beside its name.
    private const string BoxMark = "BOX";
    // The viewer preference that turns a print dialog's page scaling off by default.
    internal const string PrintScalingKey = "/PrintScaling";

    /// <summary>Writes the labels; thread-safe, serialized with the other reports.</summary>
    public static void Write(PartLabelSnapshot snapshot, string destination)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        if (snapshot.Labels.IsDefaultOrEmpty)
            throw new InvalidOperationException("There are no parts to label.");
        ValidateText(snapshot);

        lock (NestPdfWriter.RenderLock)
        {
            ReportFonts.Initialize();
            using var pdf = NewDocument($"{snapshot.NestName} part labels".Trim(), snapshot.GeneratedAt);
            var layout = snapshot.Layout;
            var metrics = Metrics.For(layout);
            var thumbnails = new Dictionary<int, XForm>();
            var position = snapshot.StartPosition;
            XGraphics? gfx = null;
            try
            {
                foreach (var label in snapshot.Labels)
                {
                    if (gfx == null || position == layout.LabelsPerSheet)
                    {
                        gfx?.Dispose();
                        gfx = XGraphics.FromPdfPage(AddPage(pdf, layout));
                        if (position == layout.LabelsPerSheet)
                            position = 0;
                    }
                    var cell = layout.Cell(position++);
                    var box = new XRect((cell.Left + snapshot.OffsetX) * PointsPerInch, (cell.Top + snapshot.OffsetY) * PointsPerInch,
                        cell.Width * PointsPerInch, cell.Height * PointsPerInch);
                    var state = gfx.Save();
                    gfx.IntersectClip(box);
                    gfx.TranslateTransform(box.X, box.Y);
                    DrawLabel(gfx, pdf, snapshot, label, metrics, thumbnails);
                    gfx.Restore(state);
                }
            }
            finally
            {
                gfx?.Dispose();
            }
            AtomicReportFile.Write(destination, stream => pdf.Save(stream, false));
        }
    }

    /// <summary>
    /// One page outlining every label of <paramref name="layout"/>, moved by the print offset
    /// (<paramref name="offsetX"/> right, <paramref name="offsetY"/> down, in inches) as the labels
    /// are. Printed at actual size on plain paper and held against a label sheet, it shows how far
    /// the printer still shifts the page.
    /// </summary>
    public static void WriteAlignmentPage(LabelSheetLayout layout, string destination, DateTimeOffset generatedAt,
        double offsetX = 0, double offsetY = 0)
    {
        ArgumentNullException.ThrowIfNull(layout);
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        ReportFonts.ValidateText(layout.Name, "Label layout name");
        if (!PartLabelBuilder.IsOffset(offsetX) || !PartLabelBuilder.IsOffset(offsetY))
            throw new ArgumentOutOfRangeException(nameof(offsetX),
                $"The print offset must be {PartLabelOptions.MaximumOffset} in or less either way.");
        lock (NestPdfWriter.RenderLock)
        {
            ReportFonts.Initialize();
            using var pdf = NewDocument($"Label alignment test: {layout.Name}", generatedAt);
            using (var gfx = XGraphics.FromPdfPage(AddPage(pdf, layout)))
                DrawAlignment(gfx, layout, offsetX, offsetY);
            AtomicReportFile.Write(destination, stream => pdf.Save(stream, false));
        }
    }

    /// <summary>The width a barcode may take on one of the layout's labels, quiet zones included, in inches.</summary>
    internal static double BarcodeWidth(LabelSheetLayout layout) => Metrics.For(layout).TextWidth / PointsPerInch;

    private static PdfDocument NewDocument(string title, DateTimeOffset generatedAt)
    {
        var pdf = new PdfDocument();
        pdf.Info.Title = title;
        pdf.Info.Creator = "OpenNest";
        pdf.Info.CreationDate = generatedAt.UtcDateTime;
        // Ask the print dialog for actual size: label sheets misprint when fitted to the page.
        // Chromium (WebView2, Edge) and Acrobat open with "Fit to page" off when a PDF says so.
        pdf.ViewerPreferences.Elements.SetName(PrintScalingKey, "/None");
        return pdf;
    }

    private static PdfPage AddPage(PdfDocument pdf, LabelSheetLayout layout)
    {
        var page = pdf.AddPage();
        page.Width = XUnit.FromPoint(layout.PageWidth * PointsPerInch);
        page.Height = XUnit.FromPoint(layout.PageHeight * PointsPerInch);
        return page;
    }

    private static void ValidateText(PartLabelSnapshot snapshot)
    {
        ReportFonts.ValidateText(snapshot.NestName, "Nest name");
        ReportFonts.ValidateText(snapshot.JobNumber, "Job number");
        ReportFonts.ValidateText(snapshot.Material, "Material");
        foreach (var name in snapshot.Labels.Select(label => label.PartName).Distinct())
            ReportFonts.ValidateText(name, $"Drawing '{name}' name");
        foreach (var customer in snapshot.Labels.Select(label => label.Customer).Distinct())
            ReportFonts.ValidateText(customer, "Customer");
        foreach (var material in snapshot.Labels.Select(label => label.Material).OfType<string>().Distinct())
            ReportFonts.ValidateText(material, "Material");
    }

    /// <summary>One label, drawn with its top-left corner at the origin.</summary>
    private static void DrawLabel(XGraphics gfx, PdfDocument pdf, PartLabelSnapshot snapshot, PartLabel label,
        Metrics metrics, Dictionary<int, XForm> thumbnails)
    {
        var box = label.Kind == PartLabelKind.Box;
        var x = metrics.PaddingX;
        var y = metrics.PaddingY;
        var width = metrics.TextWidth;
        var who = string.Join(" · ", new[] { label.Customer, snapshot.JobNumber }.Where(text => text.Length > 0));
        var hasBarcode = !label.Barcode.IsDefaultOrEmpty;
        var stock = label.Material ?? snapshot.Material;
        // The tread side leads the material, in black where the material alone is gray.
        var material = string.Join(" · ", new[] { label.Tread, stock }.Where(text => text.Length > 0));
        var materialBrush = label.Tread.Length > 0 ? XBrushes.Black : new XSolidBrush(Muted);
        var small = metrics.SmallHeight;
        // A small box label gives up some barcode height for its quantity line.
        var barcodeHeight = box ? metrics.BarcodeHeight - small - 1 : metrics.BarcodeHeight;
        if (!metrics.Large)
        {
            // Center the lines a small label has in its height.
            var used = metrics.NameHeight + metrics.SmallHeight + (box ? small + 1 : 0)
                + (hasBarcode ? barcodeHeight + 2 : who.Length > 0 ? metrics.SmallHeight : 0)
                + (material.Length > 0 ? metrics.SmallHeight : 0);
            y += System.Math.Max(0, (metrics.Height - 2 * metrics.PaddingY - used) / 2);
        }

        // Flags right of the name: "BOX" on a box label, then "F" on a formed part.
        var nameWidth = width;
        var flagSize = metrics.NameHeight - 2;
        var flagRight = x + width;
        if (label.Formed)
        {
            var flag = new XRect(flagRight - flagSize, y + 1, flagSize, flagSize);
            gfx.DrawRoundedRectangle(XBrushes.Black, flag, new XSize(2, 2));
            gfx.DrawString(NestReportDiagram.FormedMark, Font(flagSize * 0.75, true), XBrushes.White, flag, XStringFormats.Center);
            flagRight -= flagSize + 3;
            nameWidth -= flagSize + 3;
        }
        if (box)
        {
            var font = Font(flagSize * 0.62, true);
            var tagWidth = gfx.MeasureString(BoxMark, font).Width + flagSize * 0.5;
            var tag = new XRect(flagRight - tagWidth, y + 1, tagWidth, flagSize);
            gfx.DrawRoundedRectangle(XBrushes.Black, tag, new XSize(2, 2));
            gfx.DrawString(BoxMark, font, XBrushes.White, tag, XStringFormats.Center);
            nameWidth -= tagWidth + 3;
        }
        Line(gfx, label.PartName.Trim().Length == 0 ? "(unnamed)" : label.PartName.Trim(), true,
            metrics.NameHeight * 0.85, 8, nameWidth, x, ref y, metrics.NameHeight, XBrushes.Black);

        // A part label names its plate and sheet; a box label names its plate only when it is per plate.
        var plate = label.PlateNumber > 0 ? $"Plate {label.PlateNumber.ToString(Invariant)}" : "";
        if (!box && label.SheetCopies > 1)
            plate += $", sheet {label.SheetCopy.ToString(Invariant)}/{label.SheetCopies.ToString(Invariant)}";
        if (box && label.PlateNumber > 0 && label.SheetCopies > 1)
            plate += $" (x{label.SheetCopies.ToString(Invariant)})";
        var where = string.Join(" · ", new[] { snapshot.NestName, plate }.Where(text => text.Length > 0));
        var count = box
            ? BoxCountText(label)
            : $"{label.Index.ToString(Invariant)} of {label.Total.ToString(Invariant)}";
        if (metrics.Large)
        {
            if (label.Customer.Length > 0)
                Line(gfx, label.Customer, false, 9, 6, width, x, ref y, small, XBrushes.Black);
            if (snapshot.JobNumber.Length > 0)
                Line(gfx, $"Job {snapshot.JobNumber}", false, 9, 6, width, x, ref y, small, XBrushes.Black);
            if (where.Length > 0)
                Line(gfx, where, false, 9, 6, width, x, ref y, small, XBrushes.Black);
            if (box)
                Line(gfx, count, true, 14, 8, width, x, ref y, small + 5, XBrushes.Black);
            else
                Line(gfx, count, true, 10, 6, width, x, ref y, small + 1, XBrushes.Black);
            if (material.Length > 0)
                Line(gfx, material, label.Tread.Length > 0, 9, 6, width, x, ref y, small, materialBrush);
            if (hasBarcode)
            {
                var bottom = metrics.Height - metrics.PaddingY;
                var top = System.Math.Max(y + 2, bottom - 30);
                DrawBarcode(gfx, label.Barcode, new XRect(x, top, width, bottom - top));
            }
            // A label with no plate (a library label) draws the part itself.
            if (box || label.PlateNumber <= 0)
                DrawPart(gfx, snapshot.DrawingOf(label), metrics);
            else
                DrawThumbnail(gfx, pdf, snapshot.PlateOf(label), label.PartIndex, metrics, thumbnails);
            return;
        }

        if (box)
            Line(gfx, count, true, 9, 6, width, x, ref y, small + 1, XBrushes.Black);
        if (hasBarcode)
        {
            // The barcode takes the customer line's place.
            DrawBarcode(gfx, label.Barcode, new XRect(x, y + 1, width, barcodeHeight));
            y += barcodeHeight + 2;
        }
        else if (who.Length > 0)
        {
            Line(gfx, who, false, 8, 5.5, width, x, ref y, small, XBrushes.Black);
        }
        Line(gfx, box ? where : string.Join(" · ", new[] { where, count }.Where(text => text.Length > 0)), false, 8, 5.5,
            width, x, ref y, small, XBrushes.Black);
        if (material.Length > 0)
            Line(gfx, material, label.Tread.Length > 0, 8, 5.5, width, x, ref y, small, materialBrush);
    }

    /// <summary>A box label's count: "Qty 40", or split by weight "1 of 3 · Qty 40".</summary>
    internal static string BoxCountText(PartLabel label) => label.BoxCount > 1
        ? $"{label.BoxIndex.ToString(Invariant)} of {label.BoxCount.ToString(Invariant)} · Qty {label.Total.ToString(Invariant)}"
        : $"Qty {label.Total.ToString(Invariant)}";

    /// <summary>One line of text fitted to <paramref name="width"/>, then <paramref name="y"/> moves past it.</summary>
    private static void Line(XGraphics gfx, string text, bool bold, double size, double least, double width,
        double x, ref double y, double height, XBrush brush)
    {
        var (font, fitted) = FitText(gfx, text, bold, size, least, width);
        gfx.DrawString(fitted, font, brush, new XRect(x, y, width, height), XStringFormats.CenterLeft);
        y += height;
    }

    /// <summary>
    /// The largest size from <paramref name="size"/> down to <paramref name="least"/> at which
    /// <paramref name="text"/> fits <paramref name="width"/>; at the least size, text still too
    /// long is cut off and ends in "...".
    /// </summary>
    internal static (XFont Font, string Text) FitText(XGraphics gfx, string text, bool bold, double size, double least,
        double width)
    {
        for (var current = size; current > least; current -= 0.5)
        {
            var font = Font(current, bold);
            if (gfx.MeasureString(text, font).Width <= width)
                return (font, text);
        }
        var smallest = Font(least, bold);
        if (gfx.MeasureString(text, smallest).Width <= width)
            return (smallest, text);
        var shortened = text;
        while (shortened.Length > 1 && gfx.MeasureString(shortened + "...", smallest).Width > width)
            shortened = shortened[..^1];
        return (smallest, shortened.TrimEnd() + "...");
    }

    /// <summary>Code 128 bars centered in <paramref name="area"/>, with their quiet zones inside it.</summary>
    private static void DrawBarcode(XGraphics gfx, ImmutableArray<int> symbols, XRect area)
    {
        var modules = Code128.Modules(symbols);
        var module = System.Math.Min(area.Width / (modules + 2 * Code128.QuietZone), MaximumModule);
        var left = area.X + (area.Width - modules * module) / 2;
        foreach (var (start, width) in Code128.Bars(symbols))
            gfx.DrawRectangle(XBrushes.Black, left + start * module, area.Y, width * module, area.Height);
    }

    /// <summary>
    /// The plate the part comes off, small: every part light gray, this one black. Each plate is
    /// drawn once as a form the labels share, so the file stays small.
    /// </summary>
    private static void DrawThumbnail(XGraphics gfx, PdfDocument pdf, ReportPlate plate, int partIndex, Metrics metrics,
        Dictionary<int, XForm> thumbnails)
    {
        var area = metrics.Thumbnail;
        var fit = Fit.Create(plate.Bounds, new XRect(1, 1, area.Width - 2, area.Height - 2));
        if (!thumbnails.TryGetValue(plate.Number, out var form))
        {
            form = new XForm(pdf, new XSize(area.Width, area.Height));
            using (var formGfx = XGraphics.FromForm(form))
            {
                formGfx.DrawRectangle(new XPen(XColors.Black, 0.6), XBrushes.White, fit.Rect(plate.Bounds));
                var outline = new XPen(XColors.Gray, 0.25);
                foreach (var part in plate.Parts)
                    NestPdfWriter.DrawGeometry(formGfx, part.Geometry, fit, outline, Thumbnail);
                var cutoff = new XPen(XColors.Gray, 0.4) { DashPattern = [6, 3] };
                foreach (var geometry in plate.Cutoffs)
                    NestPdfWriter.StrokeContours(formGfx, geometry.Contours, fit, cutoff);
            }
            thumbnails.Add(plate.Number, form);
        }
        gfx.DrawImage(form, area.X, area.Y, area.Width, area.Height);
        var state = gfx.Save();
        gfx.TranslateTransform(area.X, area.Y);
        NestPdfWriter.DrawGeometry(gfx, plate.Parts[partIndex].Geometry, fit, new XPen(XColors.Black, 0.4), XColors.Black);
        gfx.Restore(state);
    }

    /// <summary>A box label's picture: the part itself, outlined in black, as large as the area allows.</summary>
    private static void DrawPart(XGraphics gfx, ReportDrawing? drawing, Metrics metrics)
    {
        if (drawing?.Geometry is not { Contours.IsDefaultOrEmpty: false } geometry)
            return;
        var area = metrics.Thumbnail;
        var fit = Fit.Create(geometry.Bounds, new XRect(area.X + 2, area.Y + 2, area.Width - 4, area.Height - 4));
        NestPdfWriter.DrawGeometry(gfx, geometry, fit, new XPen(XColors.Black, 0.5), Thumbnail);
    }

    /// <summary>"Offset: 0.056 in down" or "No offset", as the alignment page states it.</summary>
    internal static string OffsetText(double offsetX, double offsetY)
    {
        var parts = new List<string>();
        if (offsetX != 0)
            parts.Add($"{System.Math.Abs(offsetX).ToString("0.###", Invariant)} in {(offsetX > 0 ? "right" : "left")}");
        if (offsetY != 0)
            parts.Add($"{System.Math.Abs(offsetY).ToString("0.###", Invariant)} in {(offsetY > 0 ? "down" : "up")}");
        return parts.Count == 0 ? "No print offset" : "Print offset: " + string.Join(", ", parts);
    }

    private static void DrawAlignment(XGraphics gfx, LabelSheetLayout layout, double offsetX, double offsetY)
    {
        var heading = Font(9, true);
        var note = Font(7, false);
        var muted = new XSolidBrush(Muted);
        var top = layout.TopMargin * PointsPerInch;
        var pageWidth = layout.PageWidth * PointsPerInch;
        if (top >= 24)
        {
            gfx.DrawString($"Alignment test: {layout.Name}", heading, XBrushes.Black,
                new XRect(0, top / 2 - 11, pageWidth, 11), XStringFormats.Center);
            gfx.DrawString("Print at actual size (100%, no fit to page) on plain paper, then hold it against a label sheet up to a light.",
                note, muted, new XRect(0, top / 2, pageWidth, 10), XStringFormats.Center);
            gfx.DrawString(OffsetText(offsetX, offsetY), note, muted,
                new XRect(0, top / 2 + 9, pageWidth, 10), XStringFormats.Center);
        }
        var outline = new XPen(XColors.Black, 0.5);
        var cross = new XPen(XColors.Black, 0.35);
        var radius = layout.CornerRadius * PointsPerInch * 2;
        for (var row = 0; row < layout.Rows; row++)
        {
            for (var column = 0; column < layout.Columns; column++)
            {
                var cell = layout.Cell(row, column);
                var box = new XRect((cell.Left + offsetX) * PointsPerInch, (cell.Top + offsetY) * PointsPerInch,
                    cell.Width * PointsPerInch, cell.Height * PointsPerInch);
                gfx.DrawRoundedRectangle(outline, box, new XSize(radius, radius));
                var center = new XPoint(box.X + box.Width / 2, box.Y + box.Height / 2);
                gfx.DrawLine(cross, center.X - 6, center.Y, center.X + 6, center.Y);
                gfx.DrawLine(cross, center.X, center.Y - 6, center.X, center.Y + 6);
                gfx.DrawString($"Row {(row + 1).ToString(Invariant)}, column {(column + 1).ToString(Invariant)}", note, muted,
                    new XRect(box.X, center.Y + 7, box.Width, 9), XStringFormats.Center);
            }
        }
    }

    private static XFont Font(double size, bool bold) =>
        new(ReportFonts.Family, size, bold ? XFontStyleEx.Bold : XFontStyleEx.Regular);

    /// <summary>Where things go on one label, in points from its top-left corner.</summary>
    private sealed record Metrics(double Width, double Height, double PaddingX, double PaddingY, double TextWidth,
        double NameHeight, double SmallHeight, double BarcodeHeight, bool Large, XRect Thumbnail)
    {
        public static Metrics For(LabelSheetLayout layout)
        {
            var width = layout.LabelWidth * PointsPerInch;
            var height = layout.LabelHeight * PointsPerInch;
            if (!layout.HasThumbnail)
            {
                // A 1" label: name, then the barcode or customer line, the nest line and the material.
                const double padX = 7, padY = 4;
                var name = System.Math.Min(15, height * 0.22);
                var small = System.Math.Min(10, (height - 2 * padY - name) / 5.5);
                var barcode = height - 2 * padY - name - 2 * small - 3;
                return new Metrics(width, height, padX, padY, width - 2 * padX, name, small, barcode, false, default);
            }
            {
                const double padX = 9, padY = 8;
                var thumbnailWidth = System.Math.Min(width * 0.36, height - 2 * padY);
                var thumbnail = new XRect(width - padX - thumbnailWidth, padY, thumbnailWidth, height - 2 * padY);
                var textWidth = thumbnail.X - 8 - padX;
                return new Metrics(width, height, padX, padY, textWidth, 22, 12, 30, true, thumbnail);
            }
        }
    }
}
