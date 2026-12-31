using System.Collections.Immutable;
using System.Globalization;
using MigraDoc.DocumentObjectModel;
using MigraDoc.DocumentObjectModel.Tables;
using MigraDoc.Rendering;
using PdfSharp.Drawing;
using PdfSharp.Pdf;

namespace OpenNest.Reporting;

/// <summary>
/// Renders a detached <see cref="NestReportSnapshot"/> to PDF: MigraDoc owns text, tables and
/// pagination; PDFsharp draws vector thumbnails and sheet diagrams into reserved layout areas.
/// </summary>
public static class NestPdfWriter
{
    private const double Margin = 36;
    private const double BottomMargin = 50;
    private const double HeaderDistance = 18;
    private const double HeaderFontSize = 7.5;
    private const int MaxHeaderLines = 3;
    private const double BodyFontSize = 9;
    // The material and thickness band: larger than every other fact on the page.
    internal const double StockFontSize = 12;
    private const double CellPadding = 3;
    private const double CardGap = 8;
    private const double CardFontSize = 8;
    // Blank around a card's picture, inside its own area.
    private const double PictureMargin = 2;
    // Between a card's ID and name, and at least this between a label and its value.
    private const double CardTextGap = 5;
    private const double PortraitWidth = 540;
    // Letter, landscape.
    private const double PageHeight = 612;
    private const double LandscapeWidth = 720;
    // The diagram's least height; it grows into whatever a short parts table leaves of its page.
    private const double OverviewHeight = 265;
    // Room kept below a grown diagram's table, so rounding never pushes its last row over.
    private const double FitSlack = 2;

    internal static readonly XColor Fill = XColor.FromArgb(222, 222, 222);

    /// <summary>Etch (scribe) marks, on the nest report and the part printout alike.</summary>
    internal static readonly XColor EtchColor = XColor.FromArgb(0x15, 0x80, 0x3d);

    // Each drawing's fill on the plate diagram, its card thumbnail and its parts-table ID cell, so
    // color identifies a part the ID cannot label. Light tints (ColorBrewer Set3, gray moved out
    // since it is the unknown fill) keep black outlines and IDs legible and print in grayscale;
    // drawings past the palette's end reuse it, the ID still telling them apart.
    private static readonly XColor[] Palette =
    [
        XColor.FromArgb(141, 211, 199), XColor.FromArgb(255, 255, 179), XColor.FromArgb(190, 186, 218),
        XColor.FromArgb(251, 128, 114), XColor.FromArgb(128, 177, 211), XColor.FromArgb(253, 180, 98),
        XColor.FromArgb(179, 222, 105), XColor.FromArgb(252, 205, 229), XColor.FromArgb(188, 128, 189),
        XColor.FromArgb(204, 235, 197), XColor.FromArgb(255, 237, 111), XColor.FromArgb(166, 206, 227),
    ];

    /// <summary>Each report ID's palette color, assigned in drawing (ID) order.</summary>
    internal static IReadOnlyDictionary<string, XColor> DrawingColors(NestReportSnapshot snapshot) =>
        snapshot.Drawings.Select((drawing, index) => (drawing.Id, Color: Palette[index % Palette.Length]))
            .ToDictionary(entry => entry.Id, entry => entry.Color, StringComparer.Ordinal);

    private static XColor ColorOf(IReadOnlyDictionary<string, XColor> colors, string id) =>
        colors.TryGetValue(id, out var color) ? color : Fill;
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    // PDFsharp/MigraDoc layout and font state is process-wide and not safe for concurrent
    // documents: parallel exports laid out text differently. Reports are rare, so serialize them.
    // Shared with PartPrintoutWriter for the same reason.
    internal static readonly object RenderLock = new();

    /// <summary>Thread-safe; concurrent calls are serialized.</summary>
    public static void Write(NestReportSnapshot snapshot, string destination) =>
        Write(snapshot, destination, null);

    /// <param name="wrapOutput">Test seam for injecting late write failures.</param>
    internal static void Write(NestReportSnapshot snapshot, string destination, Func<Stream, Stream>? wrapOutput)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        lock (RenderLock)
            WriteSerialized(snapshot, destination, wrapOutput);
    }

    private static void WriteSerialized(NestReportSnapshot snapshot, string destination, Func<Stream, Stream>? wrapOutput)
    {
        ValidateText(snapshot);
        ReportFonts.Initialize();

        var document = CreateDocument(snapshot);
        var areas = new List<(Table Table, Action<XGraphics, XRect>[] Layers)>();
        // The summary comes first, so text that cannot be laid out is reported in page order.
        AddSummary(document, snapshot, CardsFor(snapshot));
        // Plan every diagram before layout; nothing below touches the destination until Save.
        var plans = snapshot.Plates.Zip(DiagramHeights(snapshot), (plate, height) =>
            NestReportDiagram.Plan(plate, LandscapeWidth, height)).ToList();
        var colors = DrawingColors(snapshot);
        for (var index = 0; index < snapshot.Plates.Length; index++)
        {
            var plate = snapshot.Plates[index];
            var plan = plans[index];
            var (overview, _) = AddPlate(document, snapshot, plate, plan.Size.Height);
            areas.Add((overview, [(gfx, _) => DrawRulers(gfx, plate, plan, snapshot.Units), (gfx, _) => DrawView(gfx, plate, plan, colors)]));
        }

        var renderer = new PdfDocumentRenderer { Document = document };
        renderer.RenderDocument();
        using var pdf = renderer.PdfDocument;
        // PDFsharp 6.2.4 disallows reading the page count after Save.
        var pageCount = pdf.PageCount;
        foreach (var (page, area, layers) in LocateAreas(renderer, pageCount, areas))
        {
            // Each layer is its own content stream, so the diagram's stream holds only the sheet
            // and what is on it, never the rulers around it.
            foreach (var draw in layers)
            {
                using var gfx = XGraphics.FromPdfPage(pdf.Pages[page - 1]);
                var state = gfx.Save();
                gfx.TranslateTransform(area.X, area.Y);
                gfx.IntersectClip(new XRect(0, 0, area.Width, area.Height));
                draw(gfx, area);
                gfx.Restore(state);
            }
        }

        pdf.Info.Title = snapshot.Name;
        pdf.Info.Creator = "OpenNest";
        pdf.Info.CreationDate = snapshot.GeneratedAt.UtcDateTime;
        AtomicReportFile.Write(destination, stream => pdf.Save(wrapOutput?.Invoke(stream) ?? stream, false));
    }

    private static Document CreateDocument(NestReportSnapshot snapshot)
    {
        var document = new Document();
        document.Info.Title = snapshot.Name;
        var normal = document.Styles[StyleNames.Normal]
            ?? throw new InvalidOperationException("MigraDoc normal style is unavailable.");
        normal.Font.Name = ReportFonts.Family;
        normal.Font.Size = BodyFontSize;
        return document;
    }

    /// <summary>
    /// Each plate's diagram height. The plate pages are laid out once at the least height; where
    /// the whole parts table lands on the diagram's page, the diagram takes the room left below
    /// it, which puts the table at the page's foot. A longer table keeps the least height.
    /// </summary>
    internal static double[] DiagramHeights(NestReportSnapshot snapshot)
    {
        var heights = new double[snapshot.Plates.Length];
        Array.Fill(heights, OverviewHeight);
        if (heights.Length == 0)
            return heights;

        var document = CreateDocument(snapshot);
        var tables = snapshot.Plates.Select(plate => AddPlate(document, snapshot, plate, OverviewHeight)).ToList();
        var renderer = new DocumentRenderer(document);
        renderer.PrepareDocument();
        for (var page = 1; page <= renderer.FormattedDocument.PageCount; page++)
        {
            var infos = renderer.GetRenderInfoFromPage(page);
            var index = tables.FindIndex(plate => infos.Any(info => ReferenceEquals(info.DocumentObject, plate.Overview)));
            if (index < 0)
                continue;
            var parts = tables[index].Parts;
            var info = infos.FirstOrDefault(info => ReferenceEquals(info.DocumentObject, parts));
            if (info?.FormatInfo is not TableFormatInfo format || format.EndRow != parts.Rows.Count - 1)
                continue;
            var content = info.LayoutInfo.ContentArea;
            var section = document.Sections[index] ?? throw new InvalidOperationException("Report section is unavailable.");
            var bodyBottom = PageHeight - section.PageSetup.BottomMargin.Point;
            var spare = bodyBottom - content.Y.Point - content.Height.Point - FitSlack;
            heights[index] += System.Math.Max(0, spare);
        }
        return heights;
    }

    private static void ValidateText(NestReportSnapshot snapshot)
    {
        ReportFonts.ValidateText(snapshot.Name, "Nest name");
        ReportFonts.ValidateText(snapshot.Customer, "Customer");
        ReportFonts.ValidateText(snapshot.JobNumber, "Job number");
        ReportFonts.ValidateText(snapshot.Notes, "Notes");
        ReportFonts.ValidateText(snapshot.Material, "Material");
        ReportFonts.ValidateText(snapshot.Grade, "Material grade");
        ReportFonts.ValidateText(snapshot.ThicknessName, "Thickness name");
        foreach (var drawing in snapshot.Drawings)
            ReportFonts.ValidateText(drawing.Name, $"Drawing {drawing.Id} name");
    }

    private static void AddSummary(Document document, NestReportSnapshot snapshot, CardLayout cards)
    {
        var section = AddSection(document, snapshot, Orientation.Portrait, PortraitWidth, $"Nest report: {snapshot.Name}");
        var title = section.AddParagraph("Nest Report");
        title.Format.Font.Size = 14;
        title.Format.Font.Bold = true;
        title.Format.SpaceAfter = Unit.FromPoint(6);
        AddStock(section, snapshot, PortraitWidth);

        // Two key/value columns keep the header short so more part cards fit on the first page:
        // the job on the left, the report's totals on the right. No units row: every size,
        // thickness and weight carries its own unit.
        var left = new List<(string Key, string Value)> { ("Nest:", snapshot.Name) };
        if (snapshot.Customer.Length > 0)
            left.Add(("Customer:", snapshot.Customer));
        if (snapshot.JobNumber.Length > 0)
            left.Add(("Job #:", snapshot.JobNumber));
        var right = new List<(string Key, string Value)>
        {
            ("Distinct layouts:", snapshot.Plates.Length.ToString(Invariant)),
            ("Total physical sheets:", snapshot.TotalSheets.ToString(Invariant)),
        };
        if (snapshot.TotalCutTime is { } total)
            right.Add(("Estimated cut time:", Duration(total) + " (all sheets)"));

        var info = AddTable(section, 72, 182, 136, 150);
        info.Borders.Visible = false;
        for (var index = 0; index < System.Math.Max(left.Count, right.Count); index++)
        {
            var (leftKey, leftValue) = index < left.Count ? left[index] : ("", "");
            string[] cells = index < right.Count
                ? [leftKey, leftValue, right[index].Key, right[index].Value]
                : [leftKey, leftValue];
            AddInfoRow(info, cells);
        }
        if (snapshot.Notes.Length > 0)
        {
            // Free paragraphs split across pages; a table row taller than a page would be clipped.
            AddHeading(section, "Notes");
            AddLines(section.AddParagraph(), ReportText.Wrap(snapshot.Notes, BodyFont(false), PortraitWidth));
        }

        AddHeading(section, "Plates");
        if (snapshot.Plates.Length == 0)
            section.AddParagraph("No plates in this job.");
        else
            AddPlatesTable(section, snapshot);

        AddHeading(section, "Parts");
        if (snapshot.Drawings.Length == 0)
        {
            section.AddParagraph("No parts in this job.");
            return;
        }
        if (snapshot.Drawings.Any(drawing => drawing.Weight == null))
        {
            var note = section.AddParagraph(WeightNote(snapshot));
            note.Format.Font.Size = 7.5;
            note.Format.SpaceAfter = Unit.FromPoint(4);
        }
        AddPartCards(section, snapshot, cards);
    }

    /// <summary>How many part cards share a row, and the tallest a card's picture can be.</summary>
    private sealed record CardLayout(int PerRow, double PictureHeight)
    {
        /// <summary>Five rows of typical cards to a full page.</summary>
        public static readonly CardLayout Standard = new(4, 50);

        public double Width => (PortraitWidth - (PerRow - 1) * CardGap) / PerRow;

        /// <summary>The width inside the card's padding.</summary>
        public double InnerWidth => Width - 2 * CellPadding;
    }

    /// <summary>
    /// The summary's card size: larger for a few drawings, whose page would be mostly blank,
    /// with the tallest pictures that need no more pages than the standard cards. A long plates
    /// table can push the cards to a later page; they then fill the room there.
    /// </summary>
    private static CardLayout CardsFor(NestReportSnapshot snapshot)
    {
        const double leastHeight = 60;
        const double step = 10;
        if (snapshot.Drawings.Length is 0 or > 6)
            return CardLayout.Standard;
        // Which names are too long to print must not depend on the card size chosen here.
        foreach (var drawing in snapshot.Drawings)
            CardName(drawing, CardLayout.Standard);

        var pages = SummaryPages(snapshot, CardLayout.Standard);
        var tallest = snapshot.Drawings.Length <= 2 ? 200 : 120;
        for (double height = tallest; height >= leastHeight; height -= step)
        {
            var larger = new CardLayout(2, height);
            if (SummaryPages(snapshot, larger) <= pages)
                return larger;
        }
        return CardLayout.Standard;
    }

    private static int SummaryPages(NestReportSnapshot snapshot, CardLayout cards)
    {
        var document = CreateDocument(snapshot);
        AddSummary(document, snapshot, cards);
        var renderer = new DocumentRenderer(document);
        renderer.PrepareDocument();
        return renderer.FormattedDocument.PageCount;
    }

    /// <summary>
    /// Sheet weight and cut time columns appear only when the report has them; the stock size
    /// column takes whatever width they leave.
    /// </summary>
    private static void AddPlatesTable(Section section, NestReportSnapshot snapshot)
    {
        var hasWeights = snapshot.Plates.Any(plate => plate.Weight != null);
        var widths = new List<double> { 40, 0, 56, 92, 68 };
        var headings = new List<string> { "Plate", "Stock size", "Quantity", "Parts per plate", "Utilization" };
        if (hasWeights)
        {
            widths.Add(92);
            headings.Add("Sheet weight");
        }
        if (snapshot.HasCutTimes)
        {
            widths.Add(92);
            headings.Add("Est. cut time");
        }
        widths[1] = PortraitWidth - widths.Sum();

        var plates = AddTable(section, widths.ToArray());
        AddHeader(plates, headings.ToArray());
        foreach (var plate in snapshot.Plates)
        {
            var cells = new List<string>
            {
                plate.Number.ToString(Invariant), SheetSize(snapshot, plate), plate.Copies.ToString(Invariant),
                plate.Parts.Length.ToString(Invariant), Percent(plate.Utilization),
            };
            if (hasWeights)
                cells.Add(SheetWeight(snapshot, plate));
            if (snapshot.HasCutTimes)
                cells.Add(PlateCutTime(plate));
            AddRow(plates, $"Plate {plate.Number}", false, cells.ToArray());
        }
    }

    /// <summary>One sheet, then all its copies on a second line.</summary>
    private static string SheetWeight(NestReportSnapshot snapshot, ReportPlate plate) =>
        plate.Weight is not { } each ? "-"
        : plate.Copies == 1 ? $"{Weight(each)} {snapshot.WeightUnits}"
        : $"{Weight(each)} {snapshot.WeightUnits} each\n{Weight(each * plate.Copies)} {snapshot.WeightUnits} total";

    /// <summary>
    /// One card per drawing, <see cref="CardLayout.PerRow"/> to a row. Cards are table cells with
    /// unbordered spacer columns between them; MigraDoc never splits a row across pages. Each
    /// row is its own table: rows of one table share borders across a page break, which drew the
    /// next cards' top edges under the last row on a page.
    /// </summary>
    private static void AddPartCards(Section section, NestReportSnapshot snapshot,
        CardLayout layout)
    {
        var columns = new List<double>();
        for (var index = 0; index < layout.PerRow; index++)
        {
            if (index > 0)
                columns.Add(CardGap);
            columns.Add(layout.Width);
        }

        Row? row = null;
        var nameLines = 1;
        var pictureHeight = layout.PictureHeight;
        for (var index = 0; index < snapshot.Drawings.Length; index++)
        {
            if (index % layout.PerRow == 0)
            {
                if (index > 0)
                {
                    // An empty line exactly the gap tall; at a page's foot it is just blank.
                    var gap = section.AddParagraph();
                    gap.Format.LineSpacingRule = LineSpacingRule.Exactly;
                    gap.Format.LineSpacing = Unit.FromPoint(CardGap);
                }
                var table = AddTable(section, columns.ToArray());
                table.Borders.Visible = false;
                table.LeftPadding = table.RightPadding = Unit.FromPoint(CellPadding);
                table.TopPadding = table.BottomPadding = Unit.FromPoint(CellPadding);
                table.Format.Font.Size = CardFontSize;
                row = table.AddRow();
                row.VerticalAlignment = VerticalAlignment.Top;
                // Every card in the row leaves room for its longest name and tallest picture, so
                // the pictures and the details line up.
                var rowDrawings = snapshot.Drawings.Skip(index).Take(layout.PerRow).ToList();
                nameLines = rowDrawings.Max(drawing => CardName(drawing, layout).Count);
                pictureHeight = rowDrawings.Max(drawing => PictureHeight(drawing, layout));
            }
            AddPartCard(row!.Cells[index % layout.PerRow * 2], snapshot, snapshot.Drawings[index],
                layout, nameLines, pictureHeight);
        }
    }

    private static void AddPartCard(Cell cell, NestReportSnapshot snapshot, ReportDrawing drawing,
        CardLayout layout, int nameLines, double pictureHeight)
    {
        var context = $"Drawing {drawing.Id}";
        cell.Borders.Visible = true;
        cell.Borders.Width = 0.5;
        cell.Borders.Color = Colors.Gray;

        // The ID, then the name beside it; a wrapped name stays clear of the ID.
        var title = cell.AddParagraph();
        title.Format.Font.Bold = true;
        title.Format.TabStops.AddTabStop(Unit.FromPoint(CardNameLeft(drawing)));
        title.AddFormattedText(drawing.Id).Font.Size = BodyFontSize;
        var name = CardName(drawing, layout);
        for (var line = 0; line < nameLines; line++)
        {
            if (line > 0)
                title.AddLineBreak();
            title.AddTab();
            // MigraDoc drops an empty last line, so a shorter name is padded with a blank that prints.
            title.AddText(line < name.Count ? name[line] : "\u00a0");
        }

        var picture = cell.AddParagraph();
        picture.Format.Alignment = ParagraphAlignment.Center;
        picture.Format.SpaceBefore = picture.Format.SpaceAfter = Unit.FromPoint(2);
        var image = picture.AddImage(Thumbnail(drawing.Geometry, drawing.Marks, layout.InnerWidth,
            pictureHeight, ColorOf(DrawingColors(snapshot), drawing.Id)));
        image.Width = Unit.FromPoint(layout.InnerWidth);
        image.Height = Unit.FromPoint(pictureHeight);

        AddCardQuantity(cell, layout, drawing, context);
        AddCardFact(cell, layout, "Size", PartSize(snapshot, drawing.Geometry.Bounds), context);
        AddCardFact(cell, layout, "Weight (each)", PartWeight(snapshot, drawing.Weight), context);
        // All nested copies; omitted when it would repeat the single-part weight.
        if (drawing.Weight is { } each && drawing.Nested > 1)
            AddCardFact(cell, layout, "Weight (total)",
                PartWeight(snapshot, each * drawing.Nested), context);
        // With one plate the line would say the same on every card.
        if (snapshot.Plates.Length > 1)
            AddCardFact(cell, layout, "Plates", ReportText.Ranges(drawing.Plates), context);
    }

    /// <summary>
    /// The room a drawing's picture needs at the card's full width, so a long, low part leaves no
    /// blank above and below it; between the standard height and the layout's own.
    /// </summary>
    private static double PictureHeight(ReportDrawing drawing, CardLayout layout)
    {
        var bounds = NestReportGeometry.WithMarks(drawing.Geometry.Bounds, drawing.Marks);
        if (bounds.Length <= 0)
            return layout.PictureHeight;
        var drawnWidth = layout.InnerWidth - 2 * PictureMargin;
        var needed = drawnWidth * bounds.Width / bounds.Length + 2 * PictureMargin;
        return System.Math.Clamp(needed, CardLayout.Standard.PictureHeight, layout.PictureHeight);
    }

    private static double CardNameLeft(ReportDrawing drawing) =>
        ReportText.Size(drawing.Id, BodyFont(true)).Width + CardTextGap;

    private static List<string> CardName(ReportDrawing drawing, CardLayout layout) =>
        ReportText.Cell(drawing.Name, CardFont(true), layout.InnerWidth - CardNameLeft(drawing),
            $"Drawing {drawing.Id}");

    /// <summary>
    /// Nested over required, the one bold value. A shortage or extra is named on its own line below,
    /// so its count is not read as part of the others; complete parts show no status.
    /// </summary>
    private static void AddCardQuantity(Cell cell, CardLayout layout, ReportDrawing drawing,
        string context)
    {
        var value = $"{drawing.Nested.ToString(Invariant)} / {drawing.Required.ToString(Invariant)}";
        if (drawing.Shortage > 0)
            value += $"\nSHORT {drawing.Shortage.ToString(Invariant)}";
        else if (drawing.Extra > 0)
            value += $"\nEXTRA {drawing.Extra.ToString(Invariant)}";
        AddCardFact(cell, layout, "Nested", value, context, true,
            drawing.Shortage > 0 ? Colors.DarkRed : Colors.Black);
    }

    /// <summary>One card line: a gray label on the left, its value against the right edge.</summary>
    private static void AddCardFact(Cell cell, CardLayout layout, string label, string value,
        string context, bool bold = false, Color? color = null)
    {
        var lines = ReportText.Cell(value, CardFont(bold), CardValueWidth(layout, label), context);
        for (var line = 0; line < lines.Count; line++)
        {
            // A paragraph per line: MigraDoc ignores a right tab after a line break.
            var paragraph = cell.AddParagraph();
            paragraph.Format.TabStops.AddTabStop(Unit.FromPoint(layout.InnerWidth - 1),
                TabAlignment.Right);
            if (line == 0)
                paragraph.AddFormattedText(label).Color = Colors.DimGray;
            paragraph.AddTab();
            var text = paragraph.AddFormattedText(lines[line]);
            text.Bold = bold;
            text.Color = color ?? Colors.Black;
        }
    }

    private static double CardValueWidth(CardLayout layout, string label) =>
        layout.InnerWidth - ReportText.Size(label, CardFont(false)).Width - CardTextGap;

    private static string PartSize(NestReportSnapshot snapshot, ReportBounds bounds) =>
        $"{Dimension(bounds.Width)} x {Dimension(bounds.Length)} {snapshot.Units}";

    /// <summary>Bounding-box sizes to shop precision; sheet sizes keep <see cref="Number"/>.</summary>
    private static string Dimension(double value) => value.ToString("0.###", Invariant);

    private static string PartWeight(NestReportSnapshot snapshot, double? weight) =>
        weight is { } value ? $"{Weight(value)} {snapshot.WeightUnits}" : "-";

    private static string WeightNote(NestReportSnapshot snapshot) => snapshot.Thickness > 0
        ? "Weights need a material density; parts without one show \"-\"."
        : "Weights need the nest thickness and a material density; parts without them show \"-\".";

    /// <summary>Three significant figures for light parts, whole units from 1000 up.</summary>
    private static string Weight(double value) => value switch
    {
        < 10 => value.ToString("0.00", Invariant),
        < 1000 => value.ToString("0.0", Invariant),
        _ => value.ToString("#,0", Invariant),
    };

    /// <summary>Returns the table reserving the diagram's area and the plate's parts table.</summary>
    private static (Table Overview, Table Parts) AddPlate(Document document, NestReportSnapshot snapshot,
        ReportPlate plate, double diagramHeight)
    {
        var colors = DrawingColors(snapshot);
        var heading = $"Plate {plate.Number} of {snapshot.Plates.Length}";
        var header = new List<string> { $"Nest report: {snapshot.Name}", heading, SheetSize(snapshot, plate) };
        // Unset material/thickness are stated in the page body, not repeated in every header.
        if (snapshot.Material.Length + snapshot.Grade.Length > 0)
            header.Add(Material(snapshot));
        if (snapshot.Thickness > 0)
            header.Add(Thickness(snapshot));
        var section = AddSection(document, snapshot, Orientation.Landscape, LandscapeWidth, string.Join("  |  ", header));
        var title = section.AddParagraph(heading);
        title.Format.Font.Size = 13;
        title.Format.Font.Bold = true;
        title.Format.SpaceAfter = Unit.FromPoint(3);
        AddStock(section, snapshot, LandscapeWidth, plate.Tread);

        // Part spacing sits away from the thickness band: it was read as the thickness.
        var info = AddTable(section, 100, 260, 90, 270);
        info.Borders.Visible = false;
        AddInfoRow(info, "Nest:", snapshot.Name, "Sheet size:", SheetSize(snapshot, plate));
        AddInfoRow(info, "Quantity:", plate.Copies.ToString(Invariant), "Parts per plate:",
            plate.Parts.Length.ToString(Invariant));
        AddInfoRow(info, "Part spacing:", $"{Number(plate.PartSpacing)} {snapshot.Units}", "Utilization:",
            Percent(plate.Utilization) + " (net part area / full sheet)");
        if (plate.CutTime is { } cutTime)
            AddInfoRow(info, "Est. cut time:", Duration(cutTime) + " per plate", "Total cut time:",
                Duration(cutTime * plate.Copies) + (plate.Copies == 1 ? " (1 plate)" : $" ({plate.Copies} plates)"));

        var overview = AddReservedArea(section, diagramHeight);

        // Only a removed clamp needs words: it is an action before cutting. Hatched clamps and the
        // rulers (their unit sits in the corner) explain themselves, and the room goes to parts rows.
        // Tabbed parts are marked too: the tabs must be broken to free them. Formed parts are
        // marked so the operator sorts them onto the forming skid. Etch is named so its green
        // lines are not read as cuts. The lines share one paragraph.
        var tabbed = plate.Parts.Where(part => part.Geometry.StrokeOnly).Select(part => part.ReportId)
            .ToHashSet(StringComparer.Ordinal);
        var notes = new List<string>();
        if (plate.Parts.Any(part => part.Formed))
            notes.Add($"{NestReportDiagram.FormedMark} Formed: goes to forming.");
        if (tabbed.Count > 0)
            notes.Add($"{NestReportDiagram.TabbedMark} Tabbed: held in the sheet by tabs.");
        if (plate.Parts.Any(part => !part.Marks.IsDefaultOrEmpty))
            notes.Add("Green lines are etched, not cut.");
        if (plate.Clamps.Any(clamp => clamp.Removed))
            notes.Add("A dashed rectangle crossed out is a clamp to remove before cutting.");
        if (notes.Count > 0)
        {
            var note = section.AddParagraph(string.Join("   ", notes));
            note.Format.Font.Size = 7.5;
            note.Format.SpaceBefore = Unit.FromPoint(4);
        }
        var gap = section.AddParagraph();
        gap.Format.Font.Size = 1;
        gap.Format.SpaceAfter = Unit.FromPoint(4);

        return (overview, AddPlatePartsTable(section, snapshot, plate, colors, tabbed));
    }

    /// <summary>
    /// The plate's drawings as two side-by-side tables sharing one MigraDoc table, so twice as
    /// many fit on the diagram's page. Entries run left to right, then down, which keeps ID order
    /// intact when the table continues on later pages; an unbordered column separates the halves.
    /// A job with formed parts adds a Formed column to every plate's table.
    /// </summary>
    private static Table AddPlatePartsTable(Section section, NestReportSnapshot snapshot, ReportPlate plate,
        IReadOnlyDictionary<string, XColor> colors, HashSet<string> tabbed)
    {
        const int Halves = 2;
        const double Gap = 16;
        var formedColumn = snapshot.HasFormedParts;
        double[] half = formedColumn ? [40, 0, 48, 86, 92] : [40, 0, 86, 92];
        half[1] = (LandscapeWidth - Gap) / Halves - half.Sum();
        var widths = new List<double>(half);
        widths.Add(Gap);
        widths.AddRange(half);
        var stride = half.Length + 1;

        var names = snapshot.Drawings.ToDictionary(drawing => drawing.Id, drawing => drawing.Name, StringComparer.Ordinal);
        var perSheet = plate.Parts.GroupBy(part => part.ReportId, StringComparer.Ordinal)
            .ToDictionary(group => group.Key, group => (long)group.Count(), StringComparer.Ordinal);
        var drawings = snapshot.Drawings.Where(drawing => perSheet.ContainsKey(drawing.Id)).ToList();

        var parts = AddTable(section, widths.ToArray());
        string?[] heading = formedColumn
            ? ["ID", "Drawing", "Formed", "Parts per plate", $"Total ({plate.Copies} plates)"]
            : ["ID", "Drawing", "Parts per plate", $"Total ({plate.Copies} plates)"];
        var header = AddRow(parts, "Table heading", true, [.. heading, null, .. heading]);
        header.HeadingFormat = true;
        header.Format.Font.Bold = true;
        for (var index = 0; index < widths.Count; index++)
        {
            if (index != half.Length)
                header.Cells[index].Shading.Color = Colors.LightGray;
        }
        ClearGap(header, half.Length);

        for (var first = 0; first < drawings.Count; first += Halves)
        {
            var cells = new string?[widths.Count];
            var entries = drawings.Skip(first).Take(Halves).ToList();
            for (var side = 0; side < entries.Count; side++)
            {
                var drawing = entries[side];
                var count = perSheet[drawing.Id];
                var column = side * stride;
                cells[column++] = NestReportDiagram.MarkedId(drawing.Id, drawing.Formed,
                    tabbed.Contains(drawing.Id));
                cells[column++] = names[drawing.Id];
                if (formedColumn)
                    cells[column++] = drawing.Formed ? "Yes" : "";
                cells[column++] = count.ToString(Invariant);
                cells[column] = checked(count * plate.Copies).ToString(Invariant);
            }
            var row = AddRow(parts, $"Plate {plate.Number}, drawing {entries[0].Id}", false, cells);
            for (var side = 0; side < entries.Count; side++)
            {
                // The ID cell carries the part's diagram color: the key when an ID could not be placed.
                var color = ColorOf(colors, entries[side].Id);
                row.Cells[side * stride].Shading.Color = new Color(color.R, color.G, color.B);
            }
            ClearGap(row, half.Length);
            // An odd count leaves the last right half empty: no grid where there is no entry.
            if (entries.Count < Halves)
            {
                row.Cells[half.Length].Borders.Right.Visible = false;
                for (var index = half.Length + 1; index < widths.Count; index++)
                    ClearBorders(row.Cells[index]);
            }
        }
        return parts;
    }

    /// <summary>The separating column draws only the halves' outer edges beside it.</summary>
    private static void ClearGap(Row row, int index)
    {
        var cell = row.Cells[index];
        cell.Borders.Top.Visible = false;
        cell.Borders.Bottom.Visible = false;
    }

    private static void ClearBorders(Cell cell)
    {
        cell.Borders.Top.Visible = false;
        cell.Borders.Bottom.Visible = false;
        cell.Borders.Right.Visible = false;
        cell.Borders.Left.Visible = false;
    }

    /// <summary>A fixed-height, never-split table row reserves a vector drawing area in MigraDoc's flow.</summary>
    private static Table AddReservedArea(Section section, double height)
    {
        var table = AddTable(section, LandscapeWidth);
        table.Borders.Visible = false;
        table.LeftPadding = table.RightPadding = Unit.Zero;
        table.TopPadding = table.BottomPadding = Unit.Zero;
        table.Format.SpaceBefore = Unit.FromPoint(4);
        var reserved = table.AddRow();
        reserved.HeightRule = RowHeightRule.Exactly;
        reserved.Height = Unit.FromPoint(height);
        return table;
    }

    private static IEnumerable<(int Page, XRect Area, Action<XGraphics, XRect>[] Layers)> LocateAreas(
        PdfDocumentRenderer renderer, int pageCount, List<(Table Table, Action<XGraphics, XRect>[] Layers)> areas)
    {
        var found = new (int Page, XRect Area)?[areas.Count];
        for (var page = 1; page <= pageCount; page++)
        {
            var renderInfos = renderer.DocumentRenderer?.GetRenderInfoFromPage(page)
                ?? throw new InvalidOperationException("MigraDoc render information is unavailable.");
            foreach (var info in renderInfos)
            {
                var index = areas.FindIndex(area => ReferenceEquals(area.Table, info.DocumentObject));
                if (index < 0)
                    continue;
                var table = areas[index].Table;
                // Only the page holding the reserved (last) row receives the drawing.
                if (info.FormatInfo is not TableFormatInfo format || format.EndRow != table.Rows.Count - 1)
                    continue;
                if (found[index] != null)
                    throw new InvalidOperationException($"Report drawing area {index + 1} was laid out twice.");
                var content = info.LayoutInfo.ContentArea;
                var height = table.Rows[table.Rows.Count - 1].Height.Point;
                found[index] = (page, new XRect(content.X.Point, content.Y.Point + content.Height.Point - height,
                    content.Width.Point, height));
            }
        }
        for (var index = 0; index < areas.Count; index++)
        {
            var (page, area) = found[index]
                ?? throw new InvalidOperationException($"Report drawing area {index + 1} was not laid out.");
            yield return (page, area, areas[index].Layers);
        }
    }

    private static void DrawView(XGraphics gfx, ReportPlate plate, DiagramView view,
        IReadOnlyDictionary<string, XColor> colors)
    {
        var fit = view.Fit;
        gfx.DrawRectangle(new XPen(XColors.Black, 1), fit.Rect(plate.Bounds));
        // Active clamps lie under the parts; a removed clamp's area may hold parts, so its
        // cross goes on top where the operator sees it.
        foreach (var clamp in plate.Clamps.Where(clamp => !clamp.Removed))
            DrawClamp(gfx, fit.Rect(clamp.Bounds));
        var outline = new XPen(XColors.Black, 0.6);
        foreach (var part in plate.Parts)
            DrawGeometry(gfx, part.Geometry, fit, outline, ColorOf(colors, part.ReportId));
        // Etch goes over every part's fill, so no neighbor's fill covers a mark drawn off its part.
        // It is a little heavier than the outlines: thin green is hard to see on a colored fill.
        foreach (var part in plate.Parts)
            StrokeMarks(gfx, part.Marks, fit, 0.9);
        var removed = new XPen(XColors.Black, 0.6) { DashPattern = [5, 3] };
        var cross = new XPen(XColors.Black, 0.4);
        foreach (var clamp in plate.Clamps.Where(clamp => clamp.Removed))
        {
            var box = fit.Rect(clamp.Bounds);
            gfx.DrawRectangle(removed, box);
            gfx.DrawLine(cross, box.TopLeft, box.BottomRight);
            gfx.DrawLine(cross, box.TopRight, box.BottomLeft);
        }
        // PDFsharp multiplies dash patterns by the pen width; the preset styles are so short at
        // these thin widths that they print as solid lines.
        var cutoff = new XPen(XColors.Black, 0.75) { DashPattern = [9, 3] };
        foreach (var geometry in plate.Cutoffs)
            StrokeContours(gfx, geometry.Contours, fit, cutoff);
        var groupPen = new XPen(XColors.Black, 0.6) { DashPattern = [1, 3] };
        foreach (var group in view.Groups)
            gfx.DrawRectangle(groupPen, group.Boundary);
        // Leaders first, so each label's white box covers the end that runs to its center.
        var leader = new XPen(XColors.Black, 0.5);
        foreach (var label in view.Labels)
        {
            if (label.Anchor is not { } anchor)
                continue;
            gfx.DrawLine(leader, anchor, new XPoint(label.Box.X + label.Box.Width / 2, label.Box.Y + label.Box.Height / 2));
            const double dot = 1.2;
            gfx.DrawEllipse(XBrushes.Black, anchor.X - dot, anchor.Y - dot, 2 * dot, 2 * dot);
        }
        var font = NestReportDiagram.LabelFont();
        foreach (var label in view.Labels.Concat(view.Groups.Select(group => group.Label)))
        {
            if (label.Backed)
                gfx.DrawRectangle(XBrushes.White, label.Box);
            gfx.DrawString(label.Id, font, XBrushes.Black, label.Box, XStringFormats.Center);
        }
    }

    /// <summary>A machine clamp: white, hatched with diagonal lines, outlined.</summary>
    private static void DrawClamp(XGraphics gfx, XRect box)
    {
        const double spacing = 2.5;
        gfx.DrawRectangle(XBrushes.White, box);
        var state = gfx.Save();
        gfx.IntersectClip(box);
        var hatch = new XPen(XColors.Black, 0.35);
        for (var offset = -box.Height; offset < box.Width; offset += spacing)
            gfx.DrawLine(hatch, box.X + offset, box.Bottom, box.X + offset + box.Height, box.Y);
        gfx.Restore(state);
        gfx.DrawRectangle(new XPen(XColors.Black, 0.75), box);
    }

    /// <summary>
    /// A horizontal ruler under the drawing and a vertical one left of it, each spanning the
    /// sheet and reading its plate coordinates, with the units in the corner between them.
    /// </summary>
    private static void DrawRulers(XGraphics gfx, ReportPlate plate, DiagramView view, string units)
    {
        var fit = view.Fit;
        var rulers = view.Rulers;
        var sheet = plate.Bounds;
        var pen = new XPen(XColors.Black, 0.5);
        var font = NestReportDiagram.RulerFont();
        var textHeight = font.GetHeight();
        var low = fit.Point(sheet.Left, sheet.Top);
        var high = fit.Point(sheet.Right, sheet.Bottom);
        const double textBox = 100;

        var baseY = rulers.Horizontal.Top;
        var textY = baseY + NestReportDiagram.MajorTick + NestReportDiagram.RulerTextGap;
        gfx.DrawLine(pen, low.X, baseY, high.X, baseY);
        foreach (var value in rulers.Minors(sheet.Left, sheet.Right))
        {
            var x = fit.Point(value, 0).X;
            gfx.DrawLine(pen, x, baseY, x, baseY + NestReportDiagram.MinorTick);
        }
        foreach (var value in rulers.Majors(sheet.Left, sheet.Right))
        {
            var x = fit.Point(value, 0).X;
            gfx.DrawLine(pen, x, baseY, x, baseY + NestReportDiagram.MajorTick);
            gfx.DrawString(rulers.Format(value), font, XBrushes.Black,
                new XRect(x - textBox / 2, textY, textBox, textHeight), XStringFormats.TopCenter);
        }

        var baseX = rulers.Vertical.Right;
        var textRight = baseX - NestReportDiagram.MajorTick - NestReportDiagram.RulerTextGap;
        gfx.DrawLine(pen, baseX, low.Y, baseX, high.Y);
        foreach (var value in rulers.Minors(sheet.Bottom, sheet.Top))
        {
            var y = fit.Point(0, value).Y;
            gfx.DrawLine(pen, baseX, y, baseX - NestReportDiagram.MinorTick, y);
        }
        foreach (var value in rulers.Majors(sheet.Bottom, sheet.Top))
        {
            var y = fit.Point(0, value).Y;
            gfx.DrawLine(pen, baseX, y, baseX - NestReportDiagram.MajorTick, y);
            gfx.DrawString(rulers.Format(value), font, XBrushes.Black,
                new XRect(textRight - textBox, y - textHeight / 2, textBox, textHeight), XStringFormats.CenterRight);
        }
        gfx.DrawString(units, font, XBrushes.Black, new XRect(textRight - textBox, textY, textBox, textHeight),
            XStringFormats.TopRight);
    }

    /// <summary>
    /// A part's card picture. It is fitted to the outline and its etch marks together, so a mark
    /// drawn off the part stays in view; without marks that is the outline's own bounds.
    /// </summary>
    private static string Thumbnail(ReportGeometry geometry, ImmutableArray<ReportContour> marks, double width,
        double height, XColor fill)
    {
        using var document = new PdfDocument();
        var page = document.AddPage();
        page.Width = XUnit.FromPoint(width);
        page.Height = XUnit.FromPoint(height);
        using (var gfx = XGraphics.FromPdfPage(page))
        {
            var fit = Fit.Create(NestReportGeometry.WithMarks(geometry.Bounds, marks),
                new XRect(PictureMargin, PictureMargin, width - 2 * PictureMargin,
                    height - 2 * PictureMargin));
            DrawGeometry(gfx, geometry, fit, new XPen(XColors.Black, 0.5), fill);
            StrokeMarks(gfx, marks, fit, 0.7);
        }
        using var stream = new MemoryStream();
        document.Save(stream, false);
        // MigraDoc embeds a PDF image source as a vector form XObject, not a raster image.
        return "base64:" + Convert.ToBase64String(stream.ToArray());
    }

    internal static void DrawGeometry(XGraphics gfx, ReportGeometry geometry, Fit fit, XPen pen, XColor fill)
    {
        if (geometry.StrokeOnly)
        {
            // A tabbed part's outline is open at each tab. It is still filled, across the gaps,
            // so its color identifies it; the outline keeps its gaps on top.
            var region = new XGraphicsPath { FillMode = XFillMode.Alternate };
            foreach (var loop in FillLoops(geometry.Contours))
            {
                foreach (var contour in loop)
                    AddContour(region, contour, fit);
                region.CloseFigure();
            }
            gfx.DrawPath(new XSolidBrush(fill), region);
            StrokeContours(gfx, geometry.Contours, fit, pen);
            return;
        }
        // Every contour is closed here, so CloseFigure separates the subpaths.
        var path = new XGraphicsPath();
        foreach (var contour in geometry.Contours)
        {
            AddContour(path, contour, fit);
            path.CloseFigure();
        }
        path.FillMode = XFillMode.Alternate; // Even-odd: holes stay unfilled.
        gfx.DrawPath(pen, new XSolidBrush(fill), path);
    }

    /// <summary>
    /// The contours of a part with open ones, chained into loops for filling: each closed
    /// contour is its own loop, and the open pieces of a tabbed outline or cutout are joined end
    /// to nearest start until the next piece's start is farther than the loop's own start, which
    /// bridges each tab gap with a straight line.
    /// </summary>
    internal static List<List<ReportContour>> FillLoops(IEnumerable<ReportContour> contours)
    {
        static double Distance(ReportPoint a, ReportPoint b) => System.Math.Sqrt(
            System.Math.Pow(a.X - b.X, 2) + System.Math.Pow(a.Y - b.Y, 2));

        var loops = new List<List<ReportContour>>();
        var open = new List<ReportContour>();
        foreach (var contour in contours)
        {
            if (contour.Closed)
                loops.Add([contour]);
            else
                open.Add(contour);
        }
        while (open.Count > 0)
        {
            var loop = new List<ReportContour> { open[0] };
            open.RemoveAt(0);
            var first = loop[0].Segments[0].Start;
            while (open.Count > 0)
            {
                var end = loop[^1].Segments[^1].End;
                var next = open.MinBy(contour => Distance(end, contour.Segments[0].Start))!;
                if (Distance(end, next.Segments[0].Start) > Distance(end, first))
                    break;
                loop.Add(next);
                open.Remove(next);
            }
            loops.Add(loop);
        }
        return loops;
    }

    /// <summary>
    /// PDFsharp's StartFigure does not emit a move-to after an open figure, which would draw a
    /// false segment across a tab gap to the next contour. Stroke each contour as its own path.
    /// </summary>
    internal static void StrokeContours(XGraphics gfx, IEnumerable<ReportContour> contours, Fit fit, XPen pen)
    {
        foreach (var contour in contours)
        {
            var path = new XGraphicsPath();
            AddContour(path, contour, fit);
            if (contour.Closed)
                path.CloseFigure();
            gfx.DrawPath(pen, path);
        }
    }

    /// <summary>A part's etch marks in <see cref="EtchColor"/>, stroked over its fill and never filled.</summary>
    private static void StrokeMarks(XGraphics gfx, ImmutableArray<ReportContour> marks, Fit fit, double width)
    {
        if (marks.IsDefaultOrEmpty)
            return;
        StrokeContours(gfx, marks, fit,
            new XPen(EtchColor, width) { LineCap = XLineCap.Round, LineJoin = XLineJoin.Round });
    }

    internal static void AddContour(XGraphicsPath path, ReportContour contour, Fit fit)
    {
        foreach (var segment in contour.Segments)
        {
            if (segment.Center == null)
            {
                path.AddLine(fit.Point(segment.Start), fit.Point(segment.End));
                continue;
            }
            // Page Y points down, so model angles and sweeps change sign.
            AddArc(path, fit.Point(segment.Center), segment.Radius * fit.Scale,
                -segment.StartAngle, -segment.SweepAngle);
        }
    }

    /// <summary>
    /// Adds an arc as Bezier curves of at most a quarter turn each. Never use PDFsharp's AddArc:
    /// in 6.2.4 some arcs ending on a quadrant boundary, within rounding, loop until memory
    /// runs out. Angles are in page radians.
    /// </summary>
    private static void AddArc(XGraphicsPath path, XPoint center, double radius, double start, double sweep)
    {
        // The margin keeps a quarter turn that is a hair long from becoming two curves.
        var count = System.Math.Max(1, (int)System.Math.Ceiling(System.Math.Abs(sweep) / (System.Math.PI / 2) - 1e-9));
        var step = sweep / count;
        var handle = 4.0 / 3 * System.Math.Tan(step / 4) * radius;
        for (var index = 0; index < count; index++)
        {
            var (sin0, cos0) = System.Math.SinCos(start + index * step);
            var (sin1, cos1) = System.Math.SinCos(start + (index + 1) * step);
            var from = new XPoint(center.X + radius * cos0, center.Y + radius * sin0);
            var to = new XPoint(center.X + radius * cos1, center.Y + radius * sin1);
            path.AddBezier(from,
                new XPoint(from.X - handle * sin0, from.Y + handle * cos0),
                new XPoint(to.X + handle * sin1, to.Y - handle * cos1),
                to);
        }
    }

    private static XFont BodyFont(bool bold) =>
        new(ReportFonts.Family, BodyFontSize, bold ? XFontStyleEx.Bold : XFontStyleEx.Regular);

    private static XFont CardFont(bool bold) =>
        new(ReportFonts.Family, CardFontSize, bold ? XFontStyleEx.Bold : XFontStyleEx.Regular);

    private static Section AddSection(Document document, NestReportSnapshot snapshot, Orientation orientation,
        double width, string header)
    {
        var section = document.AddSection();
        var setup = section.PageSetup;
        setup.PageFormat = PageFormat.Letter;
        setup.Orientation = orientation;
        setup.LeftMargin = setup.RightMargin = Unit.FromPoint(Margin);
        setup.BottomMargin = Unit.FromPoint(BottomMargin);
        setup.FooterDistance = Unit.FromPoint(20);

        // Every page, including continuations, identifies its job and plate. MigraDoc does not
        // push the body below a tall header, so size the top margin from the wrapped header.
        var headerFont = new XFont(ReportFonts.Family, HeaderFontSize);
        var lines = ReportText.Wrap(header, headerFont, width);
        if (lines.Count > MaxHeaderLines)
            throw new NotSupportedException($"Page header (nest name): text needs {lines.Count} lines; this report supports at most {MaxHeaderLines}.");
        setup.HeaderDistance = Unit.FromPoint(HeaderDistance);
        setup.TopMargin = Unit.FromPoint(HeaderDistance + lines.Count * headerFont.GetHeight() + 8);
        var top = section.Headers.Primary.AddParagraph();
        top.Format.Font.Size = HeaderFontSize;
        top.Format.Font.Color = Colors.DimGray;
        AddLines(top, lines);

        // When it was generated on the left, in this computer's time zone; the page on the right.
        var footer = section.Footers.Primary.AddParagraph();
        footer.Format.TabStops.AddTabStop(Unit.FromPoint(width), TabAlignment.Right);
        footer.AddText("Generated " + snapshot.GeneratedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm", Invariant));
        footer.AddTab();
        footer.AddText("Page ");
        footer.AddPageField();
        footer.AddText(" of ");
        footer.AddNumPagesField();
        footer.Format.Font.Size = 7.5;
        return section;
    }

    private static void AddHeading(Section section, string text)
    {
        var heading = section.AddParagraph(text);
        heading.Format.Font.Bold = true;
        heading.Format.Font.Size = 11;
        heading.Format.SpaceBefore = Unit.FromPoint(10);
        heading.Format.SpaceAfter = Unit.FromPoint(4);
        heading.Format.KeepWithNext = true;
    }

    private static Table AddTable(Section section, params double[] widths)
    {
        var table = section.AddTable();
        table.Borders.Width = 0.5;
        table.Borders.Color = Colors.Gray;
        table.LeftPadding = table.RightPadding = Unit.FromPoint(CellPadding);
        table.TopPadding = table.BottomPadding = Unit.FromPoint(1.5);
        foreach (var width in widths)
            table.AddColumn(Unit.FromPoint(width));
        return table;
    }

    /// <summary>Heading rows repeat at the top of every continuation page.</summary>
    private static void AddHeader(Table table, params string[] cells)
    {
        var row = AddRow(table, "Table heading", true, cells);
        row.HeadingFormat = true;
        row.Format.Font.Bold = true;
        row.Shading.Color = Colors.LightGray;
    }

    private static void AddInfoRow(Table table, params string[] cells)
    {
        var row = table.AddRow();
        row.VerticalAlignment = VerticalAlignment.Top;
        for (var index = 0; index < cells.Length; index++)
        {
            var bold = index % 2 == 0;
            FillCell(table, row, index, cells[index], bold, $"{cells[index - index % 2].TrimEnd(':')} field");
            if (bold)
                row.Cells[index].Format.Font.Bold = true;
        }
    }

    /// <summary>Adds wrapped text cells; a null cell is left empty for non-text content.</summary>
    private static Row AddRow(Table table, string context, bool bold, params string?[] cells)
    {
        var row = table.AddRow();
        row.VerticalAlignment = VerticalAlignment.Center;
        for (var index = 0; index < cells.Length; index++)
        {
            if (cells[index] != null)
                FillCell(table, row, index, cells[index]!, bold, context);
        }
        return row;
    }

    private static void FillCell(Table table, Row row, int index, string text, bool bold, string context)
    {
        var width = table.Columns[index].Width.Point - table.LeftPadding.Point - table.RightPadding.Point;
        AddLines(row.Cells[index].AddParagraph(), ReportText.Cell(text, BodyFont(bold), width, context));
    }

    /// <summary>
    /// The material and thickness in a bordered, shaded band across the page, in a larger bold
    /// font than the other facts, so neither is mistaken for another number on the page. A tread
    /// plate's side, when given, has a cell of its own beside them.
    /// </summary>
    private static void AddStock(Section section, NestReportSnapshot snapshot, double width, string? tread = null)
    {
        var table = tread == null
            ? AddTable(section, width / 2, width / 2)
            : AddTable(section, width / 3, width / 3, width / 3);
        table.Borders.Width = 1;
        table.Borders.Color = Colors.Black;
        table.TopPadding = table.BottomPadding = Unit.FromPoint(3);
        var row = table.AddRow();
        row.VerticalAlignment = VerticalAlignment.Center;
        row.Shading.Color = new Color(Fill.R, Fill.G, Fill.B);
        AddStockCell(table, row, 0, $"Material: {Material(snapshot)}", "Material");
        AddStockCell(table, row, 1, $"Thickness: {Thickness(snapshot)}", "Thickness");
        if (tread != null)
            AddStockCell(table, row, 2, tread, "Tread side");
        var gap = section.AddParagraph();
        gap.Format.Font.Size = 1;
        gap.Format.SpaceAfter = Unit.FromPoint(4);
    }

    private static void AddStockCell(Table table, Row row, int index, string text, string field)
    {
        var width = table.Columns[index].Width.Point - table.LeftPadding.Point - table.RightPadding.Point;
        var paragraph = row.Cells[index].AddParagraph();
        paragraph.Format.Font.Size = StockFontSize;
        paragraph.Format.Font.Bold = true;
        var font = new XFont(ReportFonts.Family, StockFontSize, XFontStyleEx.Bold);
        AddLines(paragraph, ReportText.Cell(text, font, width, $"{field} field"));
    }

    private static void AddLines(Paragraph paragraph, IReadOnlyList<string> lines)
    {
        for (var line = 0; line < lines.Count; line++)
        {
            if (line > 0)
                paragraph.AddLineBreak();
            paragraph.AddText(lines[line]);
        }
    }

    private static string Material(NestReportSnapshot snapshot)
    {
        var material = $"{snapshot.Material} {snapshot.Grade}".Trim();
        return material.Length == 0 ? "Not specified" : material;
    }

    // Zero thickness means "unset" in a new nest; never present it as a genuine value.
    // The thickness's name leads, its decimal in parentheses: "16 ga (0.0598 in)".
    private static string Thickness(NestReportSnapshot snapshot) =>
        snapshot.Thickness <= 0 ? "Not specified"
        : snapshot.ThicknessName.Length > 0 ? $"{snapshot.ThicknessName} ({Number(snapshot.Thickness)} {snapshot.Units})"
        : $"{Number(snapshot.Thickness)} {snapshot.Units}";

    private static string SheetSize(NestReportSnapshot snapshot, ReportPlate plate) =>
        $"{Number(plate.Bounds.Width)} x {Number(plate.Bounds.Length)} {snapshot.Units}";

    private static string Number(double value) => value.ToString("0.####", Invariant);

    private static string PlateCutTime(ReportPlate plate) =>
        plate.CutTime is not { } time ? ""
        : plate.Copies == 1 ? Duration(time)
        : $"{Duration(time)} each\n{Duration(time * plate.Copies)} total";

    /// <summary>Whole seconds as "1h 02m 03s", "4m 05s" or "45s".</summary>
    private static string Duration(TimeSpan time)
    {
        var seconds = (long)System.Math.Round(time.TotalSeconds);
        var hours = seconds / 3600;
        var minutes = seconds / 60 % 60;
        var rest = seconds % 60;
        return hours > 0 ? $"{hours}h {minutes:00}m {rest:00}s"
            : minutes > 0 ? $"{minutes}m {rest:00}s"
            : $"{rest}s";
    }

    private static string Percent(double value) => (value * 100).ToString("0.0", Invariant) + "%";
}
