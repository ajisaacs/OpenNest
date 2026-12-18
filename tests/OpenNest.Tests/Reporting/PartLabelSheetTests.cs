using OpenNest.CNC;
using OpenNest.Geometry;
using OpenNest.Reporting;
using PdfSharp.Drawing;
using PdfSharp.Pdf.IO;

namespace OpenNest.Tests.Reporting;

/// <summary>Printed part labels: sheet layouts, label order and the PDF. Made-up data only.</summary>
public sealed class PartLabelSheetTests : IDisposable
{
    /// <summary>Set to a folder to write a sample sheet of each layout there, for a print check.</summary>
    public const string SamplesVariable = "OPENNEST_LABEL_SAMPLES";

    private static readonly DateTimeOffset At = new(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);
    private readonly string directory = Path.Combine(Path.GetTempPath(), "opennest-labels-" + Guid.NewGuid().ToString("N"));

    public PartLabelSheetTests() => Directory.CreateDirectory(directory);

    public void Dispose()
    {
        try { Directory.Delete(directory, true); } catch (IOException) { }
    }

    /// <summary>
    /// "N26-0001" for Acme, job 1001-88R. Plate 1 (2 copies): PT01, PT02 (formed), PT01 and a
    /// cut-off; plate 2: PT02, PT01; plate 3 is empty stock.
    /// </summary>
    public static Nest CreateNest()
    {
        var nest = new Nest("N26-0001")
        {
            Customer = "Acme",
            JobNumber = "1001-88R",
            Material = new Material("Steel", "A36", 0.2836),
            Thickness = 0.125,
            Units = Units.Inches,
        };
        var first = NestReportTestData.Rectangle("1001 A01 PT01", 4, 2, 5);
        var second = NestReportTestData.Rectangle("1001 A01 PT02", 3, 3, 3);
        second.FormedOverride = true;
        nest.Drawings.Add(first);
        nest.Drawings.Add(second);
        var cutoffProgram = new Program();
        cutoffProgram.Codes.Add(new RapidMove(20, 0));
        cutoffProgram.Codes.Add(new LinearMove(20, 24));
        var cutoff = new Drawing("Cutoff", cutoffProgram) { IsCutOff = true };
        nest.Drawings.Add(cutoff);

        var plate = new Plate(24, 48) { Quantity = 2 };
        plate.Parts.Add(new Part(first, new Vector(1, 1)));
        plate.Parts.Add(new Part(second, new Vector(6, 1)));
        plate.Parts.Add(new Part(first, new Vector(10, 1)));
        plate.Parts.Add(new Part(cutoff));
        nest.Plates.Add(plate);
        var other = new Plate(24, 48) { Quantity = 1 };
        other.Parts.Add(new Part(second, new Vector(1, 1)));
        other.Parts.Add(new Part(first, new Vector(5, 1)));
        nest.Plates.Add(other);
        nest.Plates.Add(new Plate(24, 48));
        return nest;
    }

    [Theory]
    [InlineData("5160", 3, 10, 0.1875, 0.5, 2.625, 1.0, 2.75, 1.0)]
    [InlineData("5163", 2, 5, 0.15625, 0.5, 4.0, 2.0, 4.1875, 2.0)]
    public void Layout_MatchesAveryMeasurements(string id, int columns, int rows, double side, double top,
        double width, double height, double horizontalPitch, double verticalPitch)
    {
        var layout = LabelSheetLayout.Find(id)!;

        Assert.Equal((columns, rows), (layout.Columns, layout.Rows));
        for (var row = 0; row < rows; row++)
        {
            for (var column = 0; column < columns; column++)
            {
                var cell = layout.Cell(row, column);
                Assert.Equal(side + column * horizontalPitch, cell.Left, 0.01);
                Assert.Equal(top + row * verticalPitch, cell.Top, 0.01);
                Assert.Equal(width, cell.Width, 0.01);
                Assert.Equal(height, cell.Height, 0.01);
            }
        }
        // The sheet is symmetric: the last column ends as far from the right edge as the first starts.
        Assert.Equal(side, 8.5 - layout.Cell(0, columns - 1).Right, 0.01);
        Assert.Equal(top, 11 - layout.Cell(rows - 1, 0).Bottom, 0.01);
        Assert.Equal(layout.Cell(1, 1), layout.Cell(columns + 1));
    }

    [Fact]
    public void Layout_FindsBuiltInsByIdAndDefaultsTo5160()
    {
        Assert.Same(LabelSheetLayout.Avery5160, LabelSheetLayout.BuiltIn[0]);
        Assert.Same(LabelSheetLayout.Avery5163, LabelSheetLayout.Find(" 5163 "));
        Assert.Null(LabelSheetLayout.Find("9999"));
        Assert.False(LabelSheetLayout.Avery5160.HasThumbnail);
        Assert.True(LabelSheetLayout.Avery5163.HasThumbnail);
    }

    [Fact]
    public void Capture_FollowsEachPlatesPartOrderCopyByCopyAndLeavesOutCutoffs()
    {
        var snapshot = PartLabelBuilder.Capture(CreateNest(), At);

        Assert.Equal(
        [
            "1001 A01 PT01 1/1 1 of 5", "1001 A01 PT02 1/1 1 of 3", "1001 A01 PT01 1/1 2 of 5",
            "1001 A01 PT01 1/2 3 of 5", "1001 A01 PT02 1/2 2 of 3", "1001 A01 PT01 1/2 4 of 5",
            "1001 A01 PT02 2/1 3 of 3", "1001 A01 PT01 2/1 5 of 5",
        ], snapshot.Labels.Select(Describe).ToArray());
        Assert.All(snapshot.Labels, label => Assert.Equal("Acme", label.Customer));
        Assert.Equal([false, true, false], snapshot.Labels.Take(3).Select(label => label.Formed).ToArray());
        Assert.Equal("N26-0001", snapshot.NestName);
        Assert.Equal("1001-88R", snapshot.JobNumber);
        Assert.Equal("0.125\" Steel A36", snapshot.Material);
        // The empty stock at the end is not a plate to label.
        Assert.Equal([1, 2], snapshot.Plates.Select(plate => plate.Number).ToArray());
        Assert.All(snapshot.Labels, label => Assert.True(label.Barcode.IsDefaultOrEmpty));
    }

    [Fact]
    public void Capture_FollowsAPlannedCutOrder()
    {
        var nest = CreateNest();
        var plate = nest.Plates[1];
        // Plan Cutting reorders the plate's parts; labels follow.
        var part = plate.Parts[1];
        plate.Parts.RemoveAt(1);
        plate.Parts.Insert(0, part);

        var labels = PartLabelBuilder.Capture(nest, At, new PartLabelOptions { Plates = [2] }).Labels;

        Assert.Equal(["1001 A01 PT01 2/1 5 of 5", "1001 A01 PT02 2/1 3 of 3"], labels.Select(Describe).ToArray());
        Assert.Equal([0, 1], labels.Select(label => label.PartIndex).ToArray());
    }

    [Fact]
    public void Capture_ChosenPlatesKeepTheirCountsAcrossTheNest()
    {
        var labels = PartLabelBuilder.Capture(CreateNest(), At, new PartLabelOptions { Plates = [2] }).Labels;

        Assert.Equal(["1001 A01 PT02 2/1 3 of 3", "1001 A01 PT01 2/1 5 of 5"], labels.Select(Describe).ToArray());
    }

    [Fact]
    public void Capture_RepeatsEachPartsCopiesTogether()
    {
        var labels = PartLabelBuilder.Capture(CreateNest(), At, new PartLabelOptions { Plates = [2], CopiesPerPart = 2 }).Labels;

        Assert.Equal(["1001 A01 PT02 2/1 3 of 3", "1001 A01 PT02 2/1 3 of 3", "1001 A01 PT01 2/1 5 of 5", "1001 A01 PT01 2/1 5 of 5"],
            labels.Select(Describe).ToArray());
        Assert.Equal(new PartLabelCount(4, 0), PartLabelBuilder.Count(CreateNest(), new PartLabelOptions { Plates = [2], CopiesPerPart = 2 }));
        Assert.Equal(new PartLabelCount(8, 0), PartLabelBuilder.Count(CreateNest(), new PartLabelOptions()));
    }

    [Fact]
    public void Capture_DrawingCustomerWinsOverTheNests()
    {
        var nest = CreateNest();
        nest.Drawings.Single(drawing => drawing.Name == "1001 A01 PT02").Customer = "Acme West";

        var labels = PartLabelBuilder.Capture(nest, At).Labels;

        Assert.Equal(["Acme", "Acme West"], labels.Take(2).Select(label => label.Customer).ToArray());
    }

    [Fact]
    public void Capture_StartPositionSkipsCellsAndCarriesOntoTheNextSheet()
    {
        var options = new PartLabelOptions { StartRow = 10, StartColumn = 2 };

        var snapshot = PartLabelBuilder.Capture(CreateNest(), At, options);

        Assert.Equal(28, snapshot.StartPosition);
        Assert.Equal(2, snapshot.SheetCount);
        Assert.Equal(1, PartLabelBuilder.Capture(CreateNest(), At).SheetCount);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(11, 1)]
    [InlineData(1, 4)]
    public void Capture_RefusesAStartOffTheSheet(int row, int column)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PartLabelBuilder.Capture(CreateNest(), At, new PartLabelOptions { StartRow = row, StartColumn = column }));
    }

    [Fact]
    public void Capture_CarriesThePrintOffset()
    {
        var snapshot = PartLabelBuilder.Capture(CreateNest(), At, new PartLabelOptions { OffsetX = -0.03, OffsetY = 0.056 });

        Assert.Equal(-0.03, snapshot.OffsetX);
        Assert.Equal(0.056, snapshot.OffsetY);
    }

    [Theory]
    [InlineData(0.6, 0)]
    [InlineData(0, -0.51)]
    [InlineData(double.NaN, 0)]
    [InlineData(0, double.PositiveInfinity)]
    public void Capture_RefusesAnOffsetPastTheLimit(double x, double y)
    {
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PartLabelBuilder.Capture(CreateNest(), At, new PartLabelOptions { OffsetX = x, OffsetY = y }));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            PartLabelWriter.WriteAlignmentPage(LabelSheetLayout.Avery5160, Path.Combine(directory, "refused.pdf"), At, x, y));
    }

    [Theory]
    [InlineData(0, 0, "No print offset")]
    [InlineData(0, 0.056, "Print offset: 0.056 in down")]
    [InlineData(-0.03, -0.0125, "Print offset: 0.03 in left, 0.013 in up")]
    [InlineData(0.1, 0, "Print offset: 0.1 in right")]
    public void OffsetText_SaysWhichWayThePageMoves(double x, double y, string expected) =>
        Assert.Equal(expected, PartLabelWriter.OffsetText(x, y));

    [Fact]
    public void LabelPdfsAskForActualSize()
    {
        var labels = Path.Combine(directory, "actual-size.pdf");
        var alignment = Path.Combine(directory, "actual-size-align.pdf");

        PartLabelWriter.Write(PartLabelBuilder.Capture(CreateNest(), At, new PartLabelOptions { OffsetY = 0.056 }), labels);
        PartLabelWriter.WriteAlignmentPage(LabelSheetLayout.Avery5160, alignment, At, 0, 0.056);

        foreach (var path in new[] { labels, alignment })
        {
            // The catalog's viewer preferences, as a print dialog reads them.
            var text = System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(path));
            Assert.Matches(@"/Catalog\b[^>]*/ViewerPreferences\b", text);
            Assert.Matches(@"/PrintScaling\s*/None\b", text);
        }
    }

    [Fact]
    public void Capture_RefusesAPlateWithoutParts()
    {
        var error = Assert.Throws<ArgumentException>(() =>
            PartLabelBuilder.Capture(CreateNest(), At, new PartLabelOptions { Plates = [3] }));
        Assert.Contains("plate 3", error.Message);
    }

    [Fact]
    public void Capture_BarcodeHoldsTheDrawingName()
    {
        var snapshot = PartLabelBuilder.Capture(CreateNest(), At, new PartLabelOptions { Barcode = true });

        Assert.Equal(Code128.Encode("1001 A01 PT01"), snapshot.Labels[0].Barcode);
        Assert.Empty(snapshot.BarcodeProblems);
    }

    [Fact]
    public void Capture_LeavesOutABarcodeItCannotPrintAndSaysWhy()
    {
        var nest = CreateNest();
        nest.Drawings.Single(drawing => drawing.Name == "1001 A01 PT02").Name = "1001 A01 PT02 é";
        nest.Drawings.Single(drawing => drawing.Name == "1001 A01 PT01").Name = new string('X', 40);

        var snapshot = PartLabelBuilder.Capture(nest, At, new PartLabelOptions { Barcode = true });

        Assert.All(snapshot.Labels, label => Assert.True(label.Barcode.IsDefaultOrEmpty));
        Assert.Equal(2, snapshot.BarcodeProblems.Length);
        Assert.Contains("printable ASCII", snapshot.BarcodeProblems[1]);
        Assert.Contains("too long", snapshot.BarcodeProblems[0]);
    }

    [Fact]
    public void Code128_PatternsAreWellFormed()
    {
        var patterns = Enumerable.Range(0, 107).Select(value => Code128.Pattern(value).ToString()).ToList();

        Assert.Equal(107, patterns.Distinct().Count());
        for (var value = 0; value < 107; value++)
        {
            var widths = patterns[value].Select(c => c - '0').ToArray();
            Assert.Equal(value == Code128.Stop ? 13 : 11, widths.Sum());
            // Bars always add up to an even number of modules: Code 128's own parity check.
            Assert.Equal(0, widths.Where((_, index) => index % 2 == 0).Sum() % 2);
        }
    }

    [Fact]
    public void Code128_EncodesSubsetBWithItsChecksum()
    {
        var symbols = Code128.Encode("Wikipedia");

        Assert.Equal([104, 55, 73, 75, 73, 80, 69, 68, 73, 65, 88, 106], symbols.ToArray());
        Assert.Equal(12 * 11 + 2, Code128.Modules(symbols));
    }

    [Fact]
    public void Code128_SwitchesToSubsetCForDigitRuns()
    {
        // Four leading digits start in C; the rest is B.
        Assert.Equal([105, 10, 1, 100, 0, 33, 16, 17, 0, 48, 52, 16, 17, 69, 106],
            Code128.Encode("1001 A01 PT01").ToArray());
        // An odd run keeps its first digit in B, then pairs the rest in C.
        var mixed = Code128.Encode("A12345").ToArray();
        Assert.Equal([104, 33, 17, 99, 23, 45], mixed[..6]);
        Assert.Equal(Code128.Checksum(mixed[..6]), mixed[6]);
        // Three digits stay in B.
        Assert.Equal([104, 17, 18, 19], Code128.Encode("123").ToArray()[..4]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("PTé01")]
    [InlineData("tab\there")]
    public void Code128_RefusesTextItCannotEncode(string text)
    {
        Assert.False(Code128.CanEncode(text));
        Assert.Throws<ArgumentException>(() => Code128.Encode(text));
    }

    [Fact]
    public void Write_FillsSheetsFromTheStartPosition()
    {
        var path = Path.Combine(directory, "labels.pdf");
        var snapshot = PartLabelBuilder.Capture(CreateNest(), At, new PartLabelOptions { StartRow = 10, StartColumn = 2 });

        PartLabelWriter.Write(snapshot, path);

        using var pdf = PdfReader.Open(path, PdfDocumentOpenMode.Import);
        Assert.Equal(2, pdf.PageCount);
        foreach (var page in pdf.Pages)
            Assert.Equal((612, 792), ReportPdf.EffectiveSize(page));
    }

    [Theory]
    [InlineData("5160")]
    [InlineData("5163")]
    public void Write_DrawsBothLayoutsWithBarcodes(string id)
    {
        var path = Path.Combine(directory, id + ".pdf");
        var options = new PartLabelOptions { Layout = LabelSheetLayout.Find(id)!, Barcode = true };

        PartLabelWriter.Write(PartLabelBuilder.Capture(CreateNest(), At, options, "11 ga"), path);

        using var pdf = PdfReader.Open(path, PdfDocumentOpenMode.Import);
        Assert.Equal(1, pdf.PageCount);
    }

    [SkippableFact]
    public void Write_PrintsEachPartsDetails()
    {
        var path = Path.Combine(directory, "text.pdf");
        // The test parts are too small for a 2" x 4" label; give them one each anyway.
        PartLabelWriter.Write(PartLabelBuilder.Capture(CreateNest(), At,
            new PartLabelOptions { Layout = LabelSheetLayout.Avery5163, Choices = PerPart }), path);

        var text = ReportPdf.Text(path, 1);

        Assert.Contains("1001 A01 PT01", text);
        Assert.Contains("1001 A01 PT02", text);
        Assert.Contains("Acme", text);
        Assert.Contains("Job 1001-88R", text);
        Assert.Contains("Plate 1, sheet 2/2", text);
        Assert.Contains("5 of 5", text);
        Assert.Contains("Steel A36", text);
        Assert.DoesNotContain("Cutoff", text);
    }

    [SkippableFact]
    public void Write_SmallLabelPutsTheNestPlateAndCountOnOneLine()
    {
        var path = Path.Combine(directory, "small.pdf");
        PartLabelWriter.Write(PartLabelBuilder.Capture(CreateNest(), At), path);

        var text = ReportPdf.Text(path, 1);

        Assert.Contains("Acme · 1001-88R", text);
        Assert.Contains("N26-0001 · Plate 2 · 3 of 3", text);
    }

    [Fact]
    public void FitText_ShrinksThenCutsOffLongText()
    {
        var gfx = XGraphics.CreateMeasureContext(new XSize(500, 500), XGraphicsUnit.Point, XPageDirection.Downwards);
        ReportFonts.Initialize();

        var (font, text) = PartLabelWriter.FitText(gfx, "1001 A01 PT01", true, 12, 6, 2000);
        Assert.Equal(12, font.Size);
        Assert.Equal("1001 A01 PT01", text);

        var width = gfx.MeasureString("1001 A01 PT01", new XFont(ReportFonts.Family, 12, XFontStyleEx.Bold)).Width;
        (font, text) = PartLabelWriter.FitText(gfx, "1001 A01 PT01", true, 12, 6, width * 0.75);
        Assert.True(font.Size < 12 && font.Size >= 6);
        Assert.Equal("1001 A01 PT01", text);

        var longName = new string('W', 80);
        (font, text) = PartLabelWriter.FitText(gfx, longName, true, 12, 6, 100);
        Assert.Equal(6, font.Size);
        Assert.EndsWith("...", text);
        Assert.True(gfx.MeasureString(text, font).Width <= 100);
    }

    [Theory]
    [InlineData("5160")]
    [InlineData("5163")]
    public void WriteAlignmentPage_IsOneLetterPage(string id)
    {
        var path = Path.Combine(directory, "align-" + id + ".pdf");

        PartLabelWriter.WriteAlignmentPage(LabelSheetLayout.Find(id)!, path, At);

        using var pdf = PdfReader.Open(path, PdfDocumentOpenMode.Import);
        Assert.Equal(1, pdf.PageCount);
        Assert.Equal((612, 792), ReportPdf.EffectiveSize(pdf.Pages[0]));
    }

    /// <summary>Writes a sheet of each layout and their alignment pages when <see cref="SamplesVariable"/> names a folder.</summary>
    [SkippableFact]
    public void WriteSamples()
    {
        var folder = Environment.GetEnvironmentVariable(SamplesVariable);
        Skip.If(string.IsNullOrWhiteSpace(folder), $"Set {SamplesVariable} to a folder to write sample label sheets.");
        Directory.CreateDirectory(folder);
        var nest = CreateNest();
        // Two more drawings, six of each on plate 2, one with a name too long for its line.
        var plate = nest.Plates[1];
        string[] names = ["1001 A02 PT03", "1001 A02 PT04 Long description of a formed bracket"];
        for (var index = 0; index < names.Length; index++)
        {
            var drawing = NestReportTestData.Rectangle(names[index], 3, 2, 6);
            nest.Drawings.Add(drawing);
            for (var copy = 0; copy < 6; copy++)
                plate.Parts.Add(new Part(drawing, new Vector(1 + copy * 3.5, 6 + index * 4)));
        }
        nest.Plates[1].Quantity = 2;
        // A tab too small for a label, so each sheet starts with a box label.
        var tab = NestReportTestData.Rectangle("1001 A02 PT05", 1, 0.75, 8);
        nest.Drawings.Add(tab);
        for (var copy = 0; copy < 4; copy++)
            nest.Plates[0].Parts.Add(new Part(tab, new Vector(14 + copy * 1.5, 1)));
        foreach (var layout in LabelSheetLayout.BuiltIn)
        {
            PartLabelWriter.Write(PartLabelBuilder.Capture(nest, At,
                new PartLabelOptions { Layout = layout, Barcode = true }, "11 ga"),
                Path.Combine(folder, $"N26-0001.labels-{layout.Id}.pdf"));
            PartLabelWriter.WriteAlignmentPage(layout, Path.Combine(folder, $"alignment-{layout.Id}.pdf"), At);
        }
    }

    /// <summary>Both test drawings labeled part by part, whatever fits.</summary>
    internal static readonly IReadOnlyDictionary<string, PartLabelChoice> PerPart = new Dictionary<string, PartLabelChoice>
    {
        ["1001 A01 PT01"] = PartLabelChoice.PerPart,
        ["1001 A01 PT02"] = PartLabelChoice.PerPart,
    };

    private static string Describe(PartLabel label) =>
        $"{label.PartName} {label.PlateNumber}/{label.SheetCopy} {label.Index} of {label.Total}";
}
