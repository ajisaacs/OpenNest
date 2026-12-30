using OpenNest.Geometry;
using OpenNest.Reporting;
using PdfSharp.Pdf.IO;

namespace OpenNest.Tests.Reporting;

/// <summary>Labels for library drawings with no nest (parts already cut). Made-up data only.</summary>
public sealed class LibraryLabelTests : IDisposable
{
    private static readonly DateTimeOffset At = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);
    private readonly string directory = Path.Combine(Path.GetTempPath(), "opennest-library-labels-" + Guid.NewGuid().ToString("N"));

    public LibraryLabelTests() => Directory.CreateDirectory(directory);

    public void Dispose()
    {
        try { Directory.Delete(directory, true); } catch (IOException) { }
    }

    /// <summary>SYN-PLATE (4" x 2", room for a 1" label) x 3 and SYN-TAB (1" x 3/4", no room) x 50, 1/4" steel.</summary>
    private static List<LibraryLabelItem> Items() =>
    [
        Item("SYN-PLATE", 4, 2, 3, "Acme"),
        Item("SYN-TAB", 1, 0.75, 50, "Acme"),
    ];

    private static LibraryLabelItem Item(string name, double length, double width, long quantity, string customer,
        string material = "0.25\" Steel A36") =>
        new(NestReportTestData.Rectangle(name, length, width), quantity)
        {
            Customer = customer,
            Material = material,
            Thickness = 0.25,
            Units = Units.Inches,
            Density = 0.2836,
        };

    [Fact]
    public void Capture_LabelsEachDrawingInTurnWithItsQuantity()
    {
        var snapshot = LibraryLabelBuilder.Capture(Items(), At, new PartLabelOptions());

        // SYN-TAB is too small for a label, so its 50 parts share one box label (no weight limit).
        Assert.Equal(["Part SYN-PLATE 1 of 3", "Part SYN-PLATE 2 of 3", "Part SYN-PLATE 3 of 3", "Box SYN-TAB Qty 50"],
            snapshot.Labels.Select(Describe).ToArray());
        Assert.All(snapshot.Labels, label =>
        {
            Assert.Equal(0, label.PlateNumber);
            Assert.Equal("Acme", label.Customer);
            Assert.Equal("0.25\" Steel A36", label.Material);
        });
        Assert.Empty(snapshot.Plates);
        Assert.Equal("SYN-TAB", snapshot.DrawingOf(snapshot.Labels[3])?.Name);
        Assert.Equal("SYN-PLATE", snapshot.DrawingOf(snapshot.Labels[0])?.Name);
        Assert.Equal(new PartLabelCount(3, 1), LibraryLabelBuilder.Count(Items(), new PartLabelOptions()));
    }

    [Fact]
    public void Capture_SplitsBoxLabelsByWeight()
    {
        // 1" x 3/4" x 1/4" steel weighs 0.0532 lb: 1 lb holds 18 parts, so 50 take 18 + 18 + 14.
        var options = new PartLabelOptions { MaxBoxWeight = 1 };
        var snapshot = LibraryLabelBuilder.Capture(Items(), At, options);

        Assert.Equal(["Box SYN-TAB Qty 18 (1/3)", "Box SYN-TAB Qty 18 (2/3)", "Box SYN-TAB Qty 14 (3/3)"],
            snapshot.Labels.Where(label => label.Kind == PartLabelKind.Box).Select(Describe).ToArray());
        Assert.Equal("3 (18 each)", Assert.Single(LibraryLabelBuilder.BoxSplits(Items(), options)).Text);
        Assert.Equal(new PartLabelCount(3, 3), LibraryLabelBuilder.Count(Items(), options));
    }

    [Fact]
    public void SplitFor_WeighsMillimeterDrawingsInPounds()
    {
        // 25.4 x 19.05 x 6.35 mm is the same 1" x 3/4" x 1/4" part.
        var item = new LibraryLabelItem(NestReportTestData.Rectangle("SYN-MM", 25.4, 19.05), 50)
        {
            Thickness = 6.35,
            Units = Units.Millimeters,
            Density = 0.2836,
        };

        Assert.Equal(18, LibraryLabelBuilder.SplitFor(item, new PartLabelOptions { MaxBoxWeight = 1 }).PerLabel);
        Assert.True(LibraryLabelBuilder.SplitFor(item with { Density = 0 }, new PartLabelOptions { MaxBoxWeight = 1 }).NoWeight);
    }

    [Fact]
    public void Capture_FollowsChoicesCopiesAndSkipsZeroQuantities()
    {
        var items = Items();
        items.Add(Item("SYN-SPARE", 4, 2, 0, "Acme"));
        var options = new PartLabelOptions
        {
            CopiesPerPart = 2,
            Choices = new Dictionary<string, PartLabelChoice> { ["syn-plate"] = PartLabelChoice.Box, ["SYN-TAB"] = PartLabelChoice.PerPart },
        };

        var snapshot = LibraryLabelBuilder.Capture(items, At, options);

        Assert.Equal(2 + 100, snapshot.Labels.Length);
        Assert.Equal("Box SYN-PLATE Qty 3", Describe(snapshot.Labels[0]));
        Assert.Equal("Box SYN-PLATE Qty 3", Describe(snapshot.Labels[1]));
        Assert.Equal("Part SYN-TAB 1 of 50", Describe(snapshot.Labels[2]));
        Assert.Equal("Part SYN-TAB 1 of 50", Describe(snapshot.Labels[3]));
        Assert.DoesNotContain(snapshot.Labels, label => label.PartName == "SYN-SPARE");
        Assert.Equal(new PartLabelCount(100, 2), LibraryLabelBuilder.Count(items, options));
    }

    [Theory]
    [InlineData(PartLabelChoice.SkipOnce)]
    [InlineData(PartLabelChoice.Never)]
    public void Capture_LeavesOutSkippedDrawings(PartLabelChoice skip)
    {
        var options = new PartLabelOptions
        {
            Choices = new Dictionary<string, PartLabelChoice> { ["SYN-PLATE"] = skip },
        };

        var snapshot = LibraryLabelBuilder.Capture(Items(), At, options);

        Assert.Equal(["Box SYN-TAB Qty 50"], snapshot.Labels.Select(Describe).ToArray());
        Assert.Equal(new PartLabelCount(0, 1), LibraryLabelBuilder.Count(Items(), options));
        Assert.Equal(1, LibraryLabelBuilder.SkippedCount(Items(), options));
    }

    [Fact]
    public void Capture_RefusesARunawayCount()
    {
        var items = new List<LibraryLabelItem> { Item("SYN-PLATE", 4, 2, LibraryLabelBuilder.MaximumLabels + 1, "Acme") };

        Assert.Throws<InvalidOperationException>(() => LibraryLabelBuilder.Capture(items, At, new PartLabelOptions()));
        Assert.Throws<ArgumentOutOfRangeException>(() =>
            LibraryLabelBuilder.Count([Item("SYN-PLATE", 4, 2, -1, "Acme")], new PartLabelOptions()));
    }

    [Theory]
    [InlineData("5160")]
    [InlineData("5163")]
    public void Write_DrawsLibraryLabelsWithNoPlate(string layout)
    {
        var path = Path.Combine(directory, $"library-{layout}.pdf");
        var items = Items();
        items.Add(Item("SYN-BRACKET", 12, 8, 2, "Globex", "10 ga (0.1345\") Steel"));
        var snapshot = LibraryLabelBuilder.Capture(items, At,
            new PartLabelOptions { Layout = LabelSheetLayout.Find(layout)!, Barcode = true });

        PartLabelWriter.Write(snapshot, path);

        using var pdf = PdfReader.Open(path, PdfDocumentOpenMode.Import);
        Assert.Equal(snapshot.SheetCount, pdf.PageCount);
    }

    [SkippableFact]
    public void Write_PrintsEachDrawingsOwnMaterialAndCount()
    {
        var path = Path.Combine(directory, "library-text.pdf");
        var items = Items();
        items.Add(Item("SYN-BRACKET", 12, 8, 2, "Globex", "10 ga (0.1345\") Steel"));
        PartLabelWriter.Write(LibraryLabelBuilder.Capture(items, At, new PartLabelOptions()), path);

        var text = ReportPdf.Text(path, 1);

        Assert.Contains("1 of 3", text);
        Assert.Contains("Qty 50", text);
        Assert.Contains("2 of 2", text);
        Assert.Contains("Steel A36", text);
        Assert.Contains("10 ga", text);
        Assert.Contains("Globex", text);
        Assert.DoesNotContain("Plate", text);
    }

    /// <summary>Writes a made-up library label sheet of each layout to OPENNEST_LABEL_SAMPLES, to print on real labels.</summary>
    [SkippableFact]
    public void WriteSamples()
    {
        var folder = Environment.GetEnvironmentVariable("OPENNEST_LABEL_SAMPLES");
        Skip.If(string.IsNullOrWhiteSpace(folder), "Set OPENNEST_LABEL_SAMPLES to a folder to write sample label sheets.");
        Directory.CreateDirectory(folder);
        var items = Items();
        items.Add(Item("SYN-BRACKET", 12, 8, 2, "Globex", "10 ga (0.1345\") Steel"));
        foreach (var layout in LabelSheetLayout.BuiltIn)
        {
            PartLabelWriter.Write(LibraryLabelBuilder.Capture(items, At,
                new PartLabelOptions { Layout = layout, Barcode = true, MaxBoxWeight = 1 }),
                Path.Combine(folder, $"library-labels-{layout.Id}.pdf"));
        }
    }

    private static string Describe(PartLabel label) => label.Kind == PartLabelKind.Box
        ? $"Box {label.PartName} Qty {label.Total}" + (label.BoxCount > 1 ? $" ({label.BoxIndex}/{label.BoxCount})" : "")
        : $"Part {label.PartName} {label.Index} of {label.Total}";
}
