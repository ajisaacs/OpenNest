using OpenNest.Geometry;
using OpenNest.Reporting;
using PdfSharp.Pdf.IO;

namespace OpenNest.Tests.Reporting;

/// <summary>Box labels split so each label's parts weigh at most a limit. Made-up data only.</summary>
public sealed class PartLabelWeightSplitTests : IDisposable
{
    private static readonly DateTimeOffset At = new(2026, 12, 15, 9, 0, 0, TimeSpan.Zero);
    private const double Steel = 0.2836;
    private readonly string directory = Path.Combine(Path.GetTempPath(), "opennest-label-weights-" + Guid.NewGuid().ToString("N"));

    public PartLabelWeightSplitTests() => Directory.CreateDirectory(directory);

    public void Dispose()
    {
        try { Directory.Delete(directory, true); } catch (IOException) { }
    }

    /// <summary>
    /// "N26-0003" for Acme, job 1001-88R, 1/4" steel: one plate running <paramref name="sheets"/>
    /// sheets of <paramref name="count"/> 5" x 5" parts (1.7725 lb each).
    /// </summary>
    private static Nest CreateNest(int count, double density = Steel, int sheets = 1)
    {
        var nest = new Nest("N26-0003")
        {
            Customer = "Acme",
            JobNumber = "1001-88R",
            Material = new Material("Steel", "A36", density),
            Thickness = 0.25,
            Units = Units.Inches,
        };
        var drawing = NestReportTestData.Rectangle("SYN-SQ", 5, 5, count * sheets);
        nest.Drawings.Add(drawing);
        var plate = new Plate(120, 120) { Quantity = sheets };
        AddParts(plate, drawing, count);
        nest.Plates.Add(plate);
        return nest;
    }

    private static void AddParts(Plate plate, Drawing drawing, int count)
    {
        for (var i = 0; i < count; i++)
            plate.Parts.Add(new Part(drawing, new Vector(1 + i % 8 * 6, 1 + i / 8 * 6)));
    }

    private static PartLabelOptions Boxed(double limit) => new()
    {
        Choices = new Dictionary<string, PartLabelChoice> { ["SYN-SQ"] = PartLabelChoice.Box },
        MaxBoxWeight = limit,
    };

    private static string Describe(PartLabel label) =>
        $"{label.PlateNumber} {label.BoxIndex}/{label.BoxCount} Qty {label.Total}";

    [Fact]
    public void Split_FillsEachLabelToTheLimitAndTheLastTakesTheRemainder()
    {
        // 1.7725 lb each: 5 parts (8.9 lb) fit under 10 lb, 6 would not.
        var nest = CreateNest(12);

        var snapshot = PartLabelBuilder.Capture(nest, At, Boxed(10));

        Assert.Equal(["0 1/3 Qty 5", "0 2/3 Qty 5", "0 3/3 Qty 2"], snapshot.Labels.Select(Describe).ToArray());
        Assert.Equal(new PartLabelCount(0, 3), PartLabelBuilder.Count(nest, Boxed(10)));
        Assert.All(snapshot.Labels, label => Assert.False(label.NoWeight || label.OverLimit));
        Assert.Equal("1 of 3 · Qty 5", PartLabelWriter.BoxCountText(snapshot.Labels[0]));
        var split = Assert.Single(PartLabelBuilder.BoxSplits(nest, Boxed(10)));
        Assert.Equal((12L, 3, "3 (5 each)"), (split.Quantity, split.LabelCount, split.Text));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(40)] // 12 parts weigh 21.3 lb
    public void Split_NoLimitOrRoomForAllIsOneLabel(double limit)
    {
        var label = Assert.Single(PartLabelBuilder.Capture(CreateNest(12), At, Boxed(limit)).Labels);

        Assert.Equal("0 1/1 Qty 12", Describe(label));
        Assert.Equal("Qty 12", PartLabelWriter.BoxCountText(label));
    }

    [Fact]
    public void Split_PerPlateSplitsEachPlatesCount()
    {
        // Plate 1 runs 2 sheets of 6 (12), plate 2 has 3: per plate 5+5+2 and 3; nest-wide 5+5+5.
        var nest = CreateNest(6, sheets: 2);
        var second = new Plate(120, 120) { Quantity = 1 };
        AddParts(second, nest.Drawings.First(), 3);
        nest.Plates.Add(second);

        var perPlate = PartLabelBuilder.Capture(nest, At, Boxed(10) with { BoxLabelsPerPlate = true }).Labels;
        var nestWide = PartLabelBuilder.Capture(nest, At, Boxed(10)).Labels;

        Assert.Equal(["1 1/3 Qty 5", "1 2/3 Qty 5", "1 3/3 Qty 2", "2 1/1 Qty 3"], perPlate.Select(Describe).ToArray());
        Assert.Equal(["0 1/3 Qty 5", "0 2/3 Qty 5", "0 3/3 Qty 5"], nestWide.Select(Describe).ToArray());
    }

    [Fact]
    public void Split_PerPlateBoxLabelsStillPrecedeTheirPlatesPartLabels()
    {
        var nest = CreateNest(7);
        var big = NestReportTestData.Rectangle("SYN-BIG", 10, 6, 1);
        nest.Drawings.Add(big);
        nest.Plates[0].Parts.Add(new Part(big, new Vector(60, 60)));

        var labels = PartLabelBuilder.Capture(nest, At, Boxed(10) with { BoxLabelsPerPlate = true }).Labels;

        Assert.Equal([PartLabelKind.Box, PartLabelKind.Box, PartLabelKind.Part], labels.Select(l => l.Kind).ToArray());
    }

    [Fact]
    public void Split_WithNoWeightIsNotSplitAndSaysWhy()
    {
        var nest = CreateNest(12, density: 0);

        var snapshot = PartLabelBuilder.Capture(nest, At, Boxed(10));

        var label = Assert.Single(snapshot.Labels);
        Assert.Equal("0 1/1 Qty 12", Describe(label));
        Assert.True(label.NoWeight);
        Assert.Equal(1, snapshot.NoWeightBoxLabelCount);
        Assert.Equal("1 (no weight: not split)", PartLabelBuilder.BoxSplits(nest, Boxed(10)).Single().Text);
        // With no limit there is nothing to say.
        Assert.False(PartLabelBuilder.Capture(nest, At, Boxed(0)).Labels.Single().NoWeight);
    }

    [Fact]
    public void Split_UsesTheCatalogDensityWhenTheMaterialHasNone()
    {
        var labels = PartLabelBuilder.Capture(CreateNest(12, density: 0), At, Boxed(10) with { CatalogDensity = Steel }).Labels;

        Assert.Equal(3, labels.Length);
    }

    [Fact]
    public void Split_APartOverTheLimitGoesOnePerLabelAndSaysSo()
    {
        var nest = CreateNest(3);

        var labels = PartLabelBuilder.Capture(nest, At, Boxed(1.5)).Labels;

        Assert.Equal(["0 1/3 Qty 1", "0 2/3 Qty 1", "0 3/3 Qty 1"], labels.Select(Describe).ToArray());
        Assert.All(labels, label => Assert.True(label.OverLimit));
        Assert.Equal("3 (1 each: a part weighs over 1.5 lb)", PartLabelBuilder.BoxSplits(nest, Boxed(1.5)).Single().Text);
    }

    [Fact]
    public void Split_MillimeterNestsAreWeighedInPounds()
    {
        // 127 mm square, 6.35 mm thick: the 1.7725 lb part in millimeters, 5 to 10 lb.
        var nest = new Nest("N26-0004")
        {
            Material = new Material("Steel", "A36", Steel),
            Thickness = 6.35,
            Units = Units.Millimeters,
        };
        var drawing = NestReportTestData.Rectangle("SYN-SQ", 127, 127, 12);
        nest.Drawings.Add(drawing);

        var split = PartLabelBuilder.SplitFor(drawing, nest, Boxed(10));

        Assert.Equal(1.7725, split.PartWeight!.Value, 4);
        Assert.Equal(5, split.PerLabel);
    }

    [Fact]
    public void Write_TheStartPositionCountsTheExtraLabels()
    {
        // 14 parts at 5 a label: 3 box labels from row 10, column 2 of a 5160, two on the first sheet.
        var snapshot = PartLabelBuilder.Capture(CreateNest(14), At, Boxed(10) with { StartRow = 10, StartColumn = 2 });
        var path = Path.Combine(directory, "start.pdf");

        PartLabelWriter.Write(snapshot, path);

        Assert.Equal(3, snapshot.BoxLabelCount);
        Assert.Equal(28, snapshot.StartPosition);
        Assert.Equal(2, snapshot.SheetCount);
        using var pdf = PdfReader.Open(path, PdfDocumentOpenMode.Import);
        Assert.Equal(2, pdf.PageCount);
    }

    [SkippableTheory]
    [InlineData("5160")]
    [InlineData("5163")]
    public void Write_SplitLabelsCountTheirBoxes(string layout)
    {
        var path = Path.Combine(directory, $"split-{layout}.pdf");
        PartLabelWriter.Write(PartLabelBuilder.Capture(CreateNest(12), At,
            Boxed(10) with { Layout = LabelSheetLayout.Find(layout)! }), path);

        var text = ReportPdf.Text(path, 1);

        Assert.Contains("BOX", text);
        Assert.Contains("1 of 3", text);
        Assert.Contains("3 of 3", text);
        Assert.Contains("Qty 5", text);
        Assert.Contains("Qty 2", text);
    }

    /// <summary>
    /// With OPENNEST_LABEL_SAMPLES set to a folder, writes made-up weight-split box labels on each
    /// layout: 92 steel squares at 40 lb a label (22, 22, 22, 22, 4) beside part-labeled plates.
    /// </summary>
    [SkippableFact]
    public void WriteSamples()
    {
        var folder = Environment.GetEnvironmentVariable("OPENNEST_LABEL_SAMPLES");
        Skip.If(string.IsNullOrWhiteSpace(folder), "Set OPENNEST_LABEL_SAMPLES to a folder to write sample label sheets.");
        Directory.CreateDirectory(folder);
        var nest = CreateNest(46, sheets: 2);
        var big = NestReportTestData.Rectangle("1001 A01 PT01", 10, 6, 2);
        nest.Drawings.Add(big);
        nest.Plates[0].Parts.Add(new Part(big, new Vector(60, 60)));
        foreach (var layout in LabelSheetLayout.BuiltIn)
        {
            PartLabelWriter.Write(PartLabelBuilder.Capture(nest, At, Boxed(40) with { Layout = layout }, "3 ga"),
                Path.Combine(folder, $"N26-0003.weight-split-{layout.Id}.pdf"));
        }
    }
}
