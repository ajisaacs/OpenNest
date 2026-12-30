using OpenNest.CNC;
using OpenNest.Geometry;
using OpenNest.Reporting;
using PdfSharp.Pdf.IO;

namespace OpenNest.Tests.Reporting;

/// <summary>Box labels for parts a stick-on label cannot go on. Made-up data only.</summary>
public sealed class PartBoxLabelTests : IDisposable
{
    private static readonly DateTimeOffset At = new(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);
    private readonly string directory = Path.Combine(Path.GetTempPath(), "opennest-box-labels-" + Guid.NewGuid().ToString("N"));

    public PartBoxLabelTests() => Directory.CreateDirectory(directory);

    public void Dispose()
    {
        try { Directory.Delete(directory, true); } catch (IOException) { }
    }

    /// <summary>
    /// "N26-0002" for Acme, job 1001-88R. Plate 1 (2 copies): SYN-TAB (1" x 3/4"), SYN-PLATE
    /// (4" x 2"), SYN-TAB, SYN-TAB; plate 2: SYN-TAB, SYN-PLATE.
    /// </summary>
    private static Nest CreateNest()
    {
        var nest = new Nest("N26-0002")
        {
            Customer = "Acme",
            JobNumber = "1001-88R",
            Material = new Material("Steel", "A36", 0.2836),
            Thickness = 0.125,
            Units = Units.Inches,
        };
        var tab = NestReportTestData.Rectangle("SYN-TAB", 1, 0.75, 7);
        var plateDrawing = NestReportTestData.Rectangle("SYN-PLATE", 4, 2, 3);
        nest.Drawings.Add(tab);
        nest.Drawings.Add(plateDrawing);
        var first = new Plate(24, 48) { Quantity = 2 };
        first.Parts.Add(new Part(tab, new Vector(1, 1)));
        first.Parts.Add(new Part(plateDrawing, new Vector(3, 1)));
        first.Parts.Add(new Part(tab, new Vector(8, 1)));
        first.Parts.Add(new Part(tab, new Vector(10, 1)));
        nest.Plates.Add(first);
        var second = new Plate(24, 48) { Quantity = 1 };
        second.Parts.Add(new Part(tab, new Vector(1, 1)));
        second.Parts.Add(new Part(plateDrawing, new Vector(3, 1)));
        nest.Plates.Add(second);
        return nest;
    }

    /// <summary>A square <paramref name="size"/> on a side; perforated with 1/2" holes on a 1" pitch when asked.</summary>
    private static Drawing Square(string name, double size, bool perforated)
    {
        var program = new Program();
        program.Codes.Add(new RapidMove(0, 0));
        program.Codes.Add(new LinearMove(0, size));
        program.Codes.Add(new LinearMove(size, size));
        program.Codes.Add(new LinearMove(size, 0));
        program.Codes.Add(new LinearMove(0, 0));
        if (perforated)
        {
            for (var x = 0.25; x < size - 0.5; x += 1)
            {
                for (var y = 0.25; y < size - 0.5; y += 1)
                {
                    program.Codes.Add(new RapidMove(x, y));
                    program.Codes.Add(new LinearMove(x + 0.5, y));
                    program.Codes.Add(new LinearMove(x + 0.5, y + 0.5));
                    program.Codes.Add(new LinearMove(x, y + 0.5));
                    program.Codes.Add(new LinearMove(x, y));
                }
            }
        }
        return new Drawing(name, program);
    }

    [Fact]
    public void Fit_ASmallPartHasNoRoomForALabel()
    {
        var nest = CreateNest();
        var fit = new PartLabelFit();

        Assert.False(fit.Fits(nest.Drawings.First(d => d.Name == "SYN-TAB"), LabelSheetLayout.Avery5160, Units.Inches));
        Assert.True(fit.Fits(nest.Drawings.First(d => d.Name == "SYN-PLATE"), LabelSheetLayout.Avery5160, Units.Inches));
        // A 2" x 4" label needs more than the 4" x 2" part has once kept clear of its edges.
        Assert.False(fit.Fits(nest.Drawings.First(d => d.Name == "SYN-PLATE"), LabelSheetLayout.Avery5163, Units.Inches));
    }

    [Fact]
    public void Fit_ALargePartAllHolesHasNoClearSpot()
    {
        var fit = new PartLabelFit();

        Assert.True(fit.Fits(Square("SYN-SOLID", 12, false), LabelSheetLayout.Avery5163, Units.Inches));
        Assert.False(fit.Fits(Square("SYN-SCREEN", 12, true), LabelSheetLayout.Avery5160, Units.Inches));
        Assert.False(fit.Fits(Square("SYN-SCREEN", 12, true), LabelSheetLayout.Avery5163, Units.Inches));
    }

    [Fact]
    public void Fit_ReadsMillimeterDrawingsInMillimeters()
    {
        var fit = new PartLabelFit();

        // 100 mm is about 4": room for a 1" x 2-5/8" label, none in a 30 mm part.
        Assert.True(fit.Fits(Square("SYN-MM", 100, false), LabelSheetLayout.Avery5160, Units.Millimeters));
        Assert.False(fit.Fits(Square("SYN-MM-SMALL", 30, false), LabelSheetLayout.Avery5160, Units.Millimeters));
    }

    [Fact]
    public void Capture_BoxLabelsComeFirstWithTheNestWideQuantity()
    {
        var snapshot = PartLabelBuilder.Capture(CreateNest(), At);

        // SYN-TAB: 3 on plate 1 x 2 sheets, plus 1 on plate 2.
        Assert.Equal(
        [
            "Box SYN-TAB 0 Qty 7",
            "Part SYN-PLATE 1/1 1 of 3", "Part SYN-PLATE 1/2 2 of 3", "Part SYN-PLATE 2/1 3 of 3",
        ], snapshot.Labels.Select(Describe).ToArray());
        Assert.Equal((3, 1), (snapshot.PartLabelCount, snapshot.BoxLabelCount));
        var box = snapshot.Labels[0];
        Assert.Equal(-1, box.PartIndex);
        Assert.Equal("Acme", box.Customer);
        Assert.Equal("SYN-TAB", snapshot.DrawingOf(box)?.Name);
        Assert.Equal(new PartLabelCount(3, 1), PartLabelBuilder.Count(CreateNest(), new PartLabelOptions()));
    }

    [Fact]
    public void Capture_PerPlateBoxLabelsPrecedeTheirPlatesPartLabels()
    {
        var snapshot = PartLabelBuilder.Capture(CreateNest(), At, new PartLabelOptions { BoxLabelsPerPlate = true });

        Assert.Equal(
        [
            "Box SYN-TAB 1 Qty 6", "Part SYN-PLATE 1/1 1 of 3", "Part SYN-PLATE 1/2 2 of 3",
            "Box SYN-TAB 2 Qty 1", "Part SYN-PLATE 2/1 3 of 3",
        ], snapshot.Labels.Select(Describe).ToArray());
    }

    [Fact]
    public void Capture_ChosenPlatesCountOnlyTheirBoxesButKeepThePartCounts()
    {
        var labels = PartLabelBuilder.Capture(CreateNest(), At, new PartLabelOptions { Plates = [2] }).Labels;

        Assert.Equal(["Box SYN-TAB 0 Qty 1", "Part SYN-PLATE 2/1 3 of 3"], labels.Select(Describe).ToArray());
    }

    [Fact]
    public void Capture_ChoicesOverrideTheFitBothWays()
    {
        var options = new PartLabelOptions
        {
            Choices = new Dictionary<string, PartLabelChoice>
            {
                ["syn-tab"] = PartLabelChoice.PerPart,
                ["SYN-PLATE"] = PartLabelChoice.Box,
            },
        };

        var labels = PartLabelBuilder.Capture(CreateNest(), At, options).Labels;

        Assert.Equal("Box SYN-PLATE 0 Qty 3", Describe(labels[0]));
        Assert.Equal(
        [
            "Part SYN-TAB 1/1 1 of 7", "Part SYN-TAB 1/1 2 of 7", "Part SYN-TAB 1/1 3 of 7",
            "Part SYN-TAB 1/2 4 of 7", "Part SYN-TAB 1/2 5 of 7", "Part SYN-TAB 1/2 6 of 7",
            "Part SYN-TAB 2/1 7 of 7",
        ], labels.Skip(1).Select(Describe).ToArray());
        var decisions = PartLabelBuilder.Decisions(CreateNest(), options);
        Assert.Equal(
            [("SYN-TAB", PartLabelChoice.PerPart, PartLabelKind.Part), ("SYN-PLATE", PartLabelChoice.Box, PartLabelKind.Box)],
            decisions.Select(d => (d.Drawing.Name, d.Choice, d.Kind)).ToArray());
    }

    [Theory]
    [InlineData(PartLabelChoice.SkipOnce)]
    [InlineData(PartLabelChoice.Never)]
    public void Capture_LeavesOutSkippedDrawings(PartLabelChoice skip)
    {
        var skipTab = new PartLabelOptions { Choices = new Dictionary<string, PartLabelChoice> { ["syn-tab"] = skip } };

        // The box-labeled drawing goes; the other keeps its count and its place on the plate.
        var snapshot = PartLabelBuilder.Capture(CreateNest(), At, skipTab);
        Assert.Equal(["Part SYN-PLATE 1/1 1 of 3", "Part SYN-PLATE 1/2 2 of 3", "Part SYN-PLATE 2/1 3 of 3"],
            snapshot.Labels.Select(Describe).ToArray());
        Assert.Equal([1, 1, 1], snapshot.Labels.Select(label => label.PartIndex).ToArray());
        Assert.Equal(new PartLabelCount(3, 0), PartLabelBuilder.Count(CreateNest(), skipTab));
        Assert.Empty(PartLabelBuilder.BoxSplits(CreateNest(), skipTab));
        Assert.Equal(["SYN-TAB"], PartLabelBuilder.Skipped(CreateNest(), skipTab).Select(drawing => drawing.Name).ToArray());

        // So does a part-labeled one, per plate too.
        var skipPlate = new PartLabelOptions
        {
            BoxLabelsPerPlate = true,
            Choices = new Dictionary<string, PartLabelChoice> { ["SYN-PLATE"] = skip },
        };
        Assert.Equal(["Box SYN-TAB 1 Qty 6", "Box SYN-TAB 2 Qty 1"],
            PartLabelBuilder.Capture(CreateNest(), At, skipPlate).Labels.Select(Describe).ToArray());
    }

    [Fact]
    public void Skipped_CountsOnlyPartsOnThePrintedPlates()
    {
        var nest = CreateNest();
        nest.Drawings.Add(NestReportTestData.Rectangle("SYN-UNPLACED", 4, 2, 1));
        var extra = NestReportTestData.Rectangle("SYN-EXTRA", 4, 2, 1);
        nest.Drawings.Add(extra);
        nest.Plates[0].Parts.Add(new Part(extra, new Vector(1, 10)));
        var options = new PartLabelOptions
        {
            Choices = new Dictionary<string, PartLabelChoice>
            {
                ["SYN-UNPLACED"] = PartLabelChoice.Never,
                ["SYN-EXTRA"] = PartLabelChoice.Never,
            },
        };

        Assert.Equal(["SYN-EXTRA"], PartLabelBuilder.Skipped(nest, options).Select(drawing => drawing.Name).ToArray());
        Assert.Empty(PartLabelBuilder.Skipped(nest, options with { Plates = [2] }));
    }

    [Fact]
    public void Decisions_ShowWhatAutoDecidedForTheLayout()
    {
        var nest = CreateNest();

        Assert.Equal([PartLabelKind.Box, PartLabelKind.Part],
            PartLabelBuilder.Decisions(nest, new PartLabelOptions()).Select(d => d.Kind).ToArray());
        Assert.Equal([PartLabelKind.Box, PartLabelKind.Box],
            PartLabelBuilder.Decisions(nest, new PartLabelOptions { Layout = LabelSheetLayout.Avery5163 }).Select(d => d.Kind).ToArray());
        Assert.Equal(new PartLabelCount(0, 2),
            PartLabelBuilder.Count(nest, new PartLabelOptions { Layout = LabelSheetLayout.Avery5163 }));
    }

    [Fact]
    public void Capture_CopiesRepeatBoxLabelsToo()
    {
        var labels = PartLabelBuilder.Capture(CreateNest(), At, new PartLabelOptions { Plates = [2], CopiesPerPart = 2 }).Labels;

        Assert.Equal(["Box SYN-TAB 0 Qty 1", "Box SYN-TAB 0 Qty 1", "Part SYN-PLATE 2/1 3 of 3", "Part SYN-PLATE 2/1 3 of 3"],
            labels.Select(Describe).ToArray());
    }

    [Fact]
    public void Write_StartsMixedLabelsAtTheChosenPosition()
    {
        // The last label of a 5160 sheet takes the box label; the part labels go on a new sheet.
        var snapshot = PartLabelBuilder.Capture(CreateNest(), At, new PartLabelOptions { StartRow = 10, StartColumn = 3 });
        var path = Path.Combine(directory, "start.pdf");

        PartLabelWriter.Write(snapshot, path);

        Assert.Equal(29, snapshot.StartPosition);
        Assert.Equal(2, snapshot.SheetCount);
        using var pdf = PdfReader.Open(path, PdfDocumentOpenMode.Import);
        Assert.Equal(2, pdf.PageCount);
    }

    [SkippableTheory]
    [InlineData("5160")]
    [InlineData("5163")]
    public void Write_BoxLabelsShowTheirQuantity(string layout)
    {
        var path = Path.Combine(directory, $"box-{layout}.pdf");
        PartLabelWriter.Write(PartLabelBuilder.Capture(CreateNest(), At,
            new PartLabelOptions { Layout = LabelSheetLayout.Find(layout)!, BoxLabelsPerPlate = true, Barcode = true }), path);

        var text = ReportPdf.Text(path, 1);

        Assert.Contains("SYN-TAB", text);
        Assert.Contains("BOX", text);
        Assert.Contains("Qty 6", text);
        Assert.Contains("Qty 1", text);
        Assert.Contains("Plate 1 (x2)", text);
        Assert.DoesNotContain("of 7", text);
    }

    private static string Describe(PartLabel label) => label.Kind == PartLabelKind.Box
        ? $"Box {label.PartName} {label.PlateNumber} Qty {label.Total}"
        : $"Part {label.PartName} {label.PlateNumber}/{label.SheetCopy} {label.Index} of {label.Total}";
}
