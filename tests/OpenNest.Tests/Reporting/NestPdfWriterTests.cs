using System.Text;
using System.Text.RegularExpressions;
using OpenNest.Geometry;
using OpenNest.Reporting;
using PdfSharp.Pdf.IO;

namespace OpenNest.Tests.Reporting;

public sealed class NestPdfWriterTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "opennest-pdf-" + Guid.NewGuid().ToString("N"));

    public NestPdfWriterTests() => Directory.CreateDirectory(directory);

    [Fact]
    public void Write_OnePlateJobProducesPortraitSummaryAndLandscapeVectorPlatePage()
    {
        var path = WriteReport(NestReportTestData.CreateNest());

        using (var pdf = PdfReader.Open(path, PdfDocumentOpenMode.Import))
        {
            Assert.Equal(2, pdf.PageCount);
            Assert.Equal((612, 792), ReportPdf.EffectiveSize(pdf.Pages[0]));
            Assert.Equal((792, 612), ReportPdf.EffectiveSize(pdf.Pages[1]));
        }
        var bytes = Encoding.Latin1.GetString(File.ReadAllBytes(path));
        // Subset-embedded faces; PDF names escape the space as #20.
        Assert.Matches(@"/BaseFont\s*/[A-Z]{6}\+DejaVu#20Sans(?![,\w])", bytes);
        Assert.Matches(@"/BaseFont\s*/[A-Z]{6}\+DejaVu#20Sans,Bold\b", bytes);
        Assert.Contains("/FontFile2", bytes);
        // Thumbnails and diagrams are vectors, never raster screenshots.
        Assert.DoesNotMatch(@"/Subtype\s*/Image", bytes);
        Assert.Matches(@"/Subtype\s*/Form", bytes);
    }

    [SkippableFact]
    public void Write_PdfTextCarriesDocumentLocalIdsQuantitiesAndPageNumbers()
    {
        var path = WriteReport(NestReportTestData.CreateNest());
        var summary = ReportPdf.Text(path, 1);
        var plate = ReportPdf.Text(path, 2);

        Assert.Contains("Report test job", summary);
        Assert.Contains("Test customer", summary);
        Assert.Contains("Steel A36", summary);
        Assert.Contains("0.125 in", summary);
        // The generation time is in every page's footer, in this computer's time zone, no offset.
        var generated = "Generated " + NestReportTestData.GeneratedAt.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
        Assert.Contains(generated, summary);
        Assert.Contains(generated, plate);
        Assert.DoesNotContain("Generated:", summary);
        Assert.DoesNotContain("+00:00", summary + plate);
        Assert.Matches(@"Distinct layouts:\s+1", summary);
        Assert.Matches(@"Total physical sheets:\s+2", summary);
        Assert.Matches(@"1\s+24 x 48 in\s+2\s+4\s+\d+\.\d%", summary);
        Assert.Contains("40.8 lb each", summary);
        Assert.Contains("Sheet weight", summary);
        Assert.Contains("81.7 lb total", summary);
        Assert.Equal(new[]
        {
            "1 SHORT 1\nBracket\nSize: 10 x 10 in\nWeight: 3.43 lb ea\nTotal weight: 13.7 lb\nRequired 5, nested 4\nPlates: 1",
            "2 EXTRA 1\nRotated\nSize: 2 x 4 in\nWeight: 0.28 lb ea\nTotal weight: 0.57 lb\nRequired 1, nested 2\nPlates: 1",
            "3 SHORT 5\nBracket\nSize: 2 x 3 in\nWeight: 0.21 lb ea\nTotal weight: 0.43 lb\nRequired 7, nested 2\nPlates: 1",
            "4 SHORT 3\nUnplaced\nSize: 1 x 2 in\nWeight: 0.07 lb ea\nRequired 3, nested 0\nPlates: -",
        }, ReportPdf.PartCards(path));
        Assert.Contains("Page 1 of 2", summary);
        Assert.Matches(@"Stock size\s+Quantity\s+Parts per plate", summary);
        Assert.DoesNotMatch(@"\bR\d+\b", summary + plate);
        Assert.DoesNotContain("Copies", summary + plate);
        Assert.DoesNotContain("Parts/sheet", summary + plate);

        Assert.Contains("Plate 1", plate);
        Assert.Contains("Report test job", plate);
        Assert.Matches(@"Quantity:\s+2", plate);
        Assert.Matches(@"1\s+Bracket\s+2\s+4", plate);
        Assert.Matches(@"2\s+Rotated\s+1\s+2", plate);
        Assert.Matches(@"3\s+Bracket\s+1\s+2", plate);
        Assert.DoesNotMatch(@"(?m)^4\s+Unplaced", plate);
        Assert.DoesNotContain("Cutoff test", plate + summary);
        Assert.DoesNotContain("Verify geometry and CNC output separately", plate);
        Assert.DoesNotContain("Filled outlines are closed parts", plate);
        Assert.DoesNotContain("Part IDs are shown where space permits", plate);
        Assert.Contains("Page 2 of 2", plate);

        // Repeated export of the same snapshot is textually identical.
        Assert.Equal(summary + plate, ReportPdf.Text(WriteReport(NestReportTestData.CreateNest(), "again.pdf"), 1)
            + ReportPdf.Text(Path.Combine(directory, "again.pdf"), 2));
    }

    [SkippableFact]
    public void Write_NamedThicknessLeadsTheDecimalOnSummaryAndPlatePages()
    {
        var path = Path.Combine(directory, "named-thickness.pdf");
        var snapshot = NestReportBuilder.Capture(NestReportTestData.CreateNest(), NestReportTestData.GeneratedAt)
            with
        { ThicknessName = "1/8\"" };
        NestPdfWriter.Write(snapshot, path);

        Assert.Contains("1/8\" (0.125 in)", ReportPdf.Text(path, 1));
        Assert.Contains("1/8\" (0.125 in)", ReportPdf.Text(path, 2));
    }

    [SkippableFact]
    public void Write_EmptyAndDemandOnlyJobsProduceExplicitSummaryOnlyReports()
    {
        var nest = new Nest("Empty test") { Units = Units.Millimeters };
        nest.Plates.Add(new Plate(24, 48) { Quantity = 1 });
        var empty = ReportPdf.Text(WriteReport(nest, "empty.pdf"), 1);
        Assert.Contains("No plates in this job.", empty);
        Assert.Contains("No parts in this job.", empty);
        Assert.Contains("Page 1 of 1", empty);

        nest.Drawings.Add(NestReportTestData.Rectangle("Alpha", 20, 10, 2));
        var demand = ReportPdf.Text(WriteReport(nest, "demand.pdf"), 1);
        Assert.Contains("No plates in this job.", demand);
        // No thickness or density: the card shows no weight and the note says what is missing.
        Assert.Equal(new[] { "1 SHORT 2\nAlpha\nSize: 10 x 20 mm\nWeight: -\nRequired 2, nested 0\nPlates: -" },
            ReportPdf.PartCards(Path.Combine(directory, "demand.pdf")));
        Assert.Contains("Weights need the nest thickness and a material density", demand);
        Assert.Contains("Page 1 of 1", demand);
    }

    [SkippableFact]
    public void Write_TrailingEmptyStockDoesNotAddPagesOrCountTowardTotals()
    {
        var nest = NestReportTestData.CreateMultiPlateNest();
        var expected = ReportPdf.Pages(WriteReport(nest, "without-empty-stock.pdf"));
        nest.Plates.Add(new Plate(24, 48) { Quantity = 5 });
        nest.Plates.Add(new Plate(30, 60) { Quantity = 2 });
        var before = NestReportBuilderTests.Fingerprint(nest);

        var actual = ReportPdf.Pages(WriteReport(nest));

        Assert.Equal(expected, actual);
        Assert.Equal(before, NestReportBuilderTests.Fingerprint(nest));
    }

    [SkippableFact]
    public void Write_TabbedLeadInPartStrokesEachOpenContourSeparately()
    {
        var nest = NestReportTestData.CreateTabbedNest();
        var geometry = NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt).Plates[0].Parts[0].Geometry;
        Assert.True(geometry.StrokeOnly);
        var path = WriteReport(nest);
        using var pdf = PdfReader.Open(path, PdfDocumentOpenMode.Import);
        Assert.Equal(2, pdf.PageCount);
        var (fill, stroke) = TabbedPaths(pdf);
        // The fill closes the outline across its tab gap (one subpath per loop: outline and hole).
        Assert.Equal(NestPdfWriter.FillLoops(geometry.Contours).Count, Regex.Matches(fill, @"(?m)^[-\d. ]+ m$").Count);
        // Each stroke-only contour must begin its own subpath; a missing move-to draws a false
        // connecting line across the tab gap.
        Assert.Equal(geometry.Contours.Length, Regex.Matches(stroke, @"(?m)^[-\d. ]+ m$").Count);
        Assert.Contains("1*", ReportPdf.Pages(path)[1]);
    }

    [SkippableFact]
    public void Write_OutlineInTwoTabbedPiecesFillsAsOneShape()
    {
        // A 5 x 1 in bar cut in two pieces around two 0.1 in tabs.
        var program = new OpenNest.CNC.Program();
        program.Codes.Add(new OpenNest.CNC.RapidMove(0, 0));
        program.Codes.Add(new OpenNest.CNC.LinearMove(0, 1));
        program.Codes.Add(new OpenNest.CNC.LinearMove(4.9, 1));
        program.Codes.Add(new OpenNest.CNC.RapidMove(5, 0.9));
        program.Codes.Add(new OpenNest.CNC.LinearMove(5, 0));
        program.Codes.Add(new OpenNest.CNC.LinearMove(0.1, 0));
        var drawing = new Drawing("Two pieces", program);
        var nest = new Nest("Two pieces") { Units = Units.Inches };
        nest.Drawings.Add(drawing);
        var plate = new Plate(24, 48) { Quantity = 1 };
        plate.Parts.Add(new Part(drawing, new Vector(2, 2)));
        nest.Plates.Add(plate);
        var geometry = NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt).Plates[0].Parts[0].Geometry;
        Assert.Equal(2, geometry.Contours.Length);
        Assert.All(geometry.Contours, contour => Assert.False(contour.Closed));

        var path = WriteReport(nest);
        using var pdf = PdfReader.Open(path, PdfDocumentOpenMode.Import);
        var (fill, stroke) = TabbedPaths(pdf);

        Assert.Single(Regex.Matches(fill, @"(?m)^[-\d. ]+ m$"));
        Assert.Equal(2, Regex.Matches(stroke, @"(?m)^[-\d. ]+ m$").Count);
        var page = ReportPdf.Pages(path)[1];
        Assert.Matches(@"(?m)^1\*\s+Two pieces\s+1\s+1$", page);
        Assert.Contains("* Tabbed: held in the sheet by tabs.", page);
    }

    [Fact]
    public void FillLoops_ChainsOpenPiecesNearestEndToStartAndKeepsClosedContoursApart()
    {
        static ReportContour Line(double x1, double y1, double x2, double y2, bool closed = false) =>
            new([new ReportSegment(new ReportPoint(x1, y1), new ReportPoint(x2, y2), null, 0, 0, 0)], closed);
        var hole = new ReportContour([new ReportSegment(new ReportPoint(3, 2), new ReportPoint(3, 2),
            new ReportPoint(2, 2), 1, 0, 2 * System.Math.PI)], true);
        // An outline in three pieces listed out of order, a closed hole and a separate open slot.
        var top = Line(9.9, 10, 0.1, 10);
        var left = Line(0, 9.9, 0, 0.1);
        var rest = new ReportContour([
            new ReportSegment(new ReportPoint(0.1, 0), new ReportPoint(10, 0), null, 0, 0, 0),
            new ReportSegment(new ReportPoint(10, 0), new ReportPoint(10, 9.9), null, 0, 0, 0)], false);
        var slot = Line(20, 20, 25, 20);

        var loops = NestPdfWriter.FillLoops([rest, hole, top, slot, left]);

        Assert.Equal(3, loops.Count);
        Assert.Equal([hole], loops[0]);
        Assert.Equal([rest, top, left], loops[1]);
        Assert.Equal([slot], loops[2]);
    }

    // NestPdfWriter.EtchColor as PDFsharp writes a stroke color.
    private const string EtchStroke = "0.082 0.502 0.239 RG";

    [Fact]
    public void Write_StrokesEtchMarksInGreenOverThePartsOnThePlateDiagram()
    {
        var path = WriteReport(NestReportTestData.CreateEtchedNest());
        using var pdf = PdfReader.Open(path, PdfDocumentOpenMode.Import);
        var diagram = ReportPdf.ContentStreams(pdf.Pages[1]).Last();

        // One color change, then each placement's mark as its own unfilled, unclosed stroke.
        Assert.Single(Regex.Matches(diagram, Regex.Escape(EtchStroke)));
        var strokes = Regex.Match(diagram, Regex.Escape(EtchStroke) + @"\n((?:[-\d.]+ [-\d.]+ m\n[-\d.]+ [-\d.]+ l\nS\n)+)");
        Assert.True(strokes.Success, "The etch marks are not stroked as lines.");
        var lines = Regex.Matches(strokes.Groups[1].Value, @"([-\d.]+) ([-\d.]+) m\n([-\d.]+) ([-\d.]+) l")
            .Select(match => Enumerable.Range(1, 4).Select(group => double.Parse(match.Groups[group].Value,
                System.Globalization.CultureInfo.InvariantCulture)).ToArray())
            .ToList();
        Assert.Equal(2, lines.Count);
        // The level part's mark runs along X, the turned part's along Y, both the same 4.5 long.
        Assert.Equal(lines[0][1], lines[0][3], 3);
        Assert.Equal(lines[1][0], lines[1][2], 3);
        var length = System.Math.Abs(lines[0][2] - lines[0][0]);
        Assert.True(length > 10, "The mark is too short to see.");
        Assert.Equal(length, System.Math.Abs(lines[1][3] - lines[1][1]), 2);
        // The marks go over the parts' fills (each closed part is one "B*") and under the labels.
        var lastFill = diagram.LastIndexOf("\nB*", StringComparison.Ordinal);
        Assert.InRange(lastFill, 0, strokes.Index);
        Assert.True(diagram.IndexOf("BT", StringComparison.Ordinal) > strokes.Index);
    }

    [Fact]
    public void Write_StrokesEtchMarksOnTheEtchedDrawingsThumbnailOnly()
    {
        using var etched = PdfReader.Open(WriteReport(NestReportTestData.CreateEtchedNest()), PdfDocumentOpenMode.Import);
        var thumbnails = FormStreams(etched);

        // "Etched plate" and "Plain" each have a card thumbnail; only the first has a mark.
        Assert.Equal(2, thumbnails.Count);
        Assert.Single(thumbnails, stream => stream.Contains(EtchStroke, StringComparison.Ordinal));
    }

    [Fact]
    public void Write_ReportWithoutEtchMarksHasNoEtchStrokeAnywhere()
    {
        using var bare = PdfReader.Open(WriteReport(NestReportTestData.CreateEtchedNest(etch: false)), PdfDocumentOpenMode.Import);

        Assert.Equal(2, FormStreams(bare).Count);
        Assert.DoesNotContain(FormStreams(bare), stream => stream.Contains(EtchStroke, StringComparison.Ordinal));
        Assert.All(Enumerable.Range(0, bare.PageCount).SelectMany(page => ReportPdf.ContentStreams(bare.Pages[page])),
            stream => Assert.DoesNotContain(EtchStroke, stream));
    }

    [SkippableFact]
    public void Write_NamesEtchUnderThePlateDiagramOnlyWhenAPartHasMarks()
    {
        const string note = "Green lines are etched, not cut.";
        var etched = ReportPdf.Pages(WriteReport(NestReportTestData.CreateEtchedNest()));
        var bare = ReportPdf.Pages(WriteReport(NestReportTestData.CreateEtchedNest(etch: false), "bare.pdf"));

        Assert.Contains(note, etched[1]);
        Assert.DoesNotContain(note, etched[0]);
        Assert.All(bare, page => Assert.DoesNotContain(note, page));
        // Marks change no number: with the note gone, the pages read the same.
        Assert.Equal(bare, etched.Select(page => page.Replace(note + "\n", "")));
    }

    /// <summary>Every form XObject's content: the summary's card thumbnails.</summary>
    private static List<string> FormStreams(PdfSharp.Pdf.PdfDocument pdf) =>
        pdf.Internals.GetAllObjects().OfType<PdfSharp.Pdf.PdfDictionary>()
            .Where(item => item.Stream != null && item.Elements.GetName("/Subtype") == "/Form")
            .Select(item => Encoding.Latin1.GetString(item.Stream.UnfilteredValue))
            .ToList();

    /// <summary>
    /// The plate diagram's fill and stroke operators for its one tabbed part: the vector diagram
    /// is the last content stream on the plate page, after the drawing area's clip ("W* n").
    /// </summary>
    private static (string Fill, string Stroke) TabbedPaths(PdfSharp.Pdf.PdfDocument pdf)
    {
        var diagram = ReportPdf.ContentStreams(pdf.Pages[1]).Last();
        diagram = diagram[(diagram.IndexOf("W* n", StringComparison.Ordinal) + 4)..];
        var fillEnd = diagram.IndexOf("\nf*", StringComparison.Ordinal);
        Assert.True(fillEnd > 0, "The tabbed part is not filled.");
        return (diagram[..fillEnd], diagram[fillEnd..]);
    }

    [Fact]
    public void Write_LateFailureLeavesExistingReportUnchangedAndNoTemporaryFile()
    {
        var path = Path.Combine(directory, "existing.report.pdf");
        var original = "%PDF previous report"u8.ToArray();
        File.WriteAllBytes(path, original);
        var snapshot = NestReportBuilder.Capture(NestReportTestData.CreateNest(), NestReportTestData.GeneratedAt);

        Assert.Throws<IOException>(() => NestPdfWriter.Write(snapshot, path, stream => new FailingStream(stream, 512)));

        Assert.Equal(original, File.ReadAllBytes(path));
        Assert.Equal(new[] { path }, Directory.GetFiles(directory));
    }

    [Fact]
    public void Write_SuccessfulExportReplacesExistingReport()
    {
        var path = Path.Combine(directory, "existing.report.pdf");
        File.WriteAllText(path, "old");
        WriteReport(NestReportTestData.CreateNest(), "existing.report.pdf");
        Assert.StartsWith("%PDF-", Encoding.ASCII.GetString(File.ReadAllBytes(path), 0, 5));
        Assert.Equal(new[] { path }, Directory.GetFiles(directory));
    }

    [SkippableFact]
    public void Write_UnlabelableTinyPartKeepsItsTableRowWithoutAddingPages()
    {
        var nest = NestReportTestData.CreateMultiPlateNest();
        nest.Plates[3].Parts.Add(new Part(NestReportTestData.Rectangle("Tiny", 0.01, 0.01), new Vector(44, 20)));
        var pages = ReportPdf.Pages(WriteReport(nest));
        Assert.Equal(5, pages.Length);
        Assert.Matches(@"4\s+Tiny\s+1\s+1", pages[4]);
        Assert.DoesNotContain("detail", string.Join("\n", pages));
    }

    [Theory]
    [InlineData("cell-overflow", "Drawing 2")]
    [InlineData("header-overflow", "Page header")]
    public void Write_UnsupportedLayoutFailsBeforeReplacingDestination(string scenario, string identified)
    {
        var nest = NestReportTestData.CreateMultiPlateNest();
        switch (scenario)
        {
            case "cell-overflow":
                // A row taller than a page would be silently clipped by MigraDoc.
                nest.Plates[0].Parts[2].BaseDrawing.Name = string.Concat(Enumerable.Repeat("0123456789", 60));
                break;
            case "header-overflow":
                nest.Name = string.Join(" ", Enumerable.Repeat("Very long nest name", 40));
                break;
        }
        var path = Path.Combine(directory, "keep.report.pdf");
        File.WriteAllText(path, "keep");
        var before = NestReportBuilderTests.Fingerprint(nest);
        var snapshot = NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt);

        var error = Assert.Throws<NotSupportedException>(() => NestPdfWriter.Write(snapshot, path));

        Assert.Contains(identified, error.Message);
        Assert.Contains("support", error.Message);
        Assert.Equal("keep", File.ReadAllText(path));
        Assert.Equal(new[] { path }, Directory.GetFiles(directory));
        Assert.Equal(before, NestReportBuilderTests.Fingerprint(nest));
    }

    [Fact]
    public void Write_UnsupportedTextIsIdentifiedBeforeReplacingDestination()
    {
        var nest = NestReportTestData.CreateNest();
        nest.Plates[0].Parts[2].BaseDrawing.Name = "Rotated 中";
        var path = Path.Combine(directory, "keep.report.pdf");
        File.WriteAllText(path, "keep");
        var snapshot = NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt);

        var error = Assert.Throws<InvalidOperationException>(() => NestPdfWriter.Write(snapshot, path));

        Assert.Contains("2", error.Message);
        Assert.Contains("U+4E2D", error.Message);
        Assert.Equal("keep", File.ReadAllText(path));
        Assert.Equal(new[] { path }, Directory.GetFiles(directory));
    }

    public void Dispose() => Directory.Delete(directory, true);

    [SkippableFact]
    public void Write_CutTimeEstimateAppearsOnSummaryAndPlatePages()
    {
        var path = Path.Combine(directory, "timed.report.pdf");
        var parameters = new CutParameters { Feedrate = 100, RapidTravelRate = 600, Units = Units.Inches };
        NestPdfWriter.Write(NestReportBuilder.Capture(NestReportTestData.CreateNest(), NestReportTestData.GeneratedAt,
            parameters), path);

        var summary = ReportPdf.Text(path, 1);
        var plate = ReportPdf.Text(path, 2);

        Assert.Contains("Estimated cut time:", summary);
        Assert.DoesNotContain("basis", summary, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Est. cut time", summary);
        // A plate with copies puts its total on a second line, not after a comma.
        Assert.Matches(@"\d+s each", summary);
        Assert.Matches(@"\d+s total", summary);
        Assert.DoesNotContain("each,", summary);
        Assert.Contains("per plate", plate);
        Assert.Contains("Total cut time:", plate);
    }

    private string WriteReport(Nest nest, string name = "test.report.pdf")
    {
        var path = Path.Combine(directory, name);
        NestPdfWriter.Write(NestReportBuilder.Capture(nest, NestReportTestData.GeneratedAt), path);
        return path;
    }

    internal sealed class FailingStream(Stream inner, long limit) : Stream
    {
        private long written;
        public override bool CanRead => false;
        public override bool CanSeek => inner.CanSeek;
        public override bool CanWrite => true;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => inner.Position = value; }
        public override void Flush() => inner.Flush();
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => inner.Seek(offset, origin);
        public override void SetLength(long value) => inner.SetLength(value);

        public override void Write(byte[] buffer, int offset, int count)
        {
            if (written + count > limit)
                throw new IOException("injected late report write failure");
            written += count;
            inner.Write(buffer, offset, count);
        }
    }
}
