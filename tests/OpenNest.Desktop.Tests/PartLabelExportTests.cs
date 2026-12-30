using OpenNest.Data;
using OpenNest.Reporting;

namespace OpenNest.Desktop.Tests;

public sealed class PartLabelExportTests : IDisposable
{
    private static readonly DateTimeOffset At = new(2026, 12, 15, 9, 30, 0, TimeSpan.Zero);
    private readonly string folder = Path.Combine(Path.GetTempPath(), $"opennest-desktop-labels-{Guid.NewGuid():N}");

    public PartLabelExportTests() => Directory.CreateDirectory(folder);

    public void Dispose()
    {
        if (Directory.Exists(folder))
            Directory.Delete(folder, true);
    }

    [Fact]
    public void LabelFileName_IsTheNestNameDotLabelsPdf() =>
        Assert.Equal("export job.labels.pdf", PartLabelExport.LabelFileName(PlateExportTests.CreateJob()));

    [Theory]
    [InlineData("")]
    [InlineData("a/b")]
    public void LabelFileName_RefusesUnusableNames(string name)
    {
        var nest = PlateExportTests.CreateJob();
        nest.Name = name;

        Assert.Throws<InvalidOperationException>(() => PartLabelExport.LabelFileName(nest));
    }

    [Fact]
    public void AlignmentFileName_NamesTheLayout() =>
        Assert.Equal("label-alignment-5163.pdf", PartLabelExport.AlignmentFileName(LabelSheetLayout.Avery5163));

    [Fact]
    public void Write_WritesAPdf_AndLeavesTheNestUntouched()
    {
        var nest = PlateExportTests.CreateJob();
        var nested = nest.Drawings.Select(d => d.Quantity.Nested).ToList();
        var modified = nest.DateLastModified;
        var path = Path.Combine(folder, PartLabelExport.LabelFileName(nest));

        var snapshot = PartLabelExport.Capture(nest, At, Array.Empty<MachineConfig>(), new PartLabelSettings().ToOptions());
        PartLabelExport.Write(snapshot, path);

        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(path), 0, 4));
        Assert.Equal(nested, nest.Drawings.Select(d => d.Quantity.Nested).ToList());
        Assert.Equal(modified, nest.DateLastModified);
        Assert.Equal(new[] { path }, Directory.GetFiles(folder));
    }

    [Fact]
    public void WriteAlignmentPage_WritesAPdf()
    {
        var path = Path.Combine(folder, PartLabelExport.AlignmentFileName(LabelSheetLayout.Avery5160));

        PartLabelExport.WriteAlignmentPage(LabelSheetLayout.Avery5160, path);

        Assert.Equal("%PDF", System.Text.Encoding.ASCII.GetString(File.ReadAllBytes(path), 0, 4));
    }

    [Theory]
    [InlineData(47, 1, 1, "47 labels on 2 sheets")]
    [InlineData(1, 1, 1, "1 label on 1 sheet")]
    [InlineData(2, 10, 3, "2 labels on 2 sheets")]
    [InlineData(30, 1, 1, "30 labels on 1 sheet")]
    [InlineData(0, 1, 1, "No parts to label.")]
    public void Summary_CountsThePartlyUsedFirstSheet(int labels, int row, int column, string expected) =>
        Assert.Equal(expected, PartLabelExport.Summary(new PartLabelCount(labels, 0), LabelSheetLayout.Avery5160, row, column));

    [Theory]
    [InlineData(112, 6, "112 part labels + 6 box labels on 4 sheets")]
    [InlineData(1, 1, "1 part label + 1 box label on 1 sheet")]
    [InlineData(0, 2, "2 box labels on 1 sheet")]
    public void Summary_CountsPartAndBoxLabels(int parts, int boxes, string expected) =>
        Assert.Equal(expected, PartLabelExport.Summary(new PartLabelCount(parts, boxes), LabelSheetLayout.Avery5160, 1, 1));

    [Fact]
    public void ChoiceText_ShowsWhatAutoDecided()
    {
        Assert.Equal("Per part", PartLabelExport.ChoiceText(PartLabelChoice.PerPart));
        Assert.Equal("Auto (box)", PartLabelExport.DecisionText(PartLabelChoice.Auto, PartLabelKind.Box));
        Assert.Equal("Auto (per part)", PartLabelExport.DecisionText(PartLabelChoice.Auto, PartLabelKind.Part));
        Assert.Equal("Box", PartLabelExport.DecisionText(PartLabelChoice.Box, PartLabelKind.Box));
    }

    [Fact]
    public void Settings_SurviveARoundTrip()
    {
        var settings = new Dictionary<string, string> { ["Other"] = "kept" };
        var chosen = new PartLabelSettings
        {
            Layout = LabelSheetLayout.Avery5163,
            Barcode = true,
            StartRow = 4,
            StartColumn = 2,
            BoxLabelsPerPlate = true,
        }.WithChoices(new Dictionary<string, PartLabelChoice>
        {
            ["1001 A01 PT01"] = PartLabelChoice.Box,
            ["1001 A01 PT02"] = PartLabelChoice.PerPart,
            ["1001 A01 PT03"] = PartLabelChoice.Auto,
        });

        chosen.WriteTo(settings);

        Assert.Equal(chosen, PartLabelSettings.Read(settings));
        Assert.Equal("kept", settings["Other"]);
        Assert.Equal("5163", settings[PartLabelSettings.LayoutName]);
        // Auto is what a drawing not named gets, so it is not stored.
        Assert.Equal(2, PartLabelSettings.Read(settings).Choices.Count);
        Assert.Equal(PartLabelChoice.Box, PartLabelSettings.Read(settings).ChoiceFor(" 1001 a01 pt01 "));
    }

    [Fact]
    public void Settings_KeepOtherDrawingsChoicesAndForgetAuto()
    {
        var saved = new PartLabelSettings().WithChoices(new Dictionary<string, PartLabelChoice>
        {
            ["1001 A01 PT01"] = PartLabelChoice.Box,
            ["1001 A01 PT02"] = PartLabelChoice.Box,
        });

        var changed = saved.WithChoices(new Dictionary<string, PartLabelChoice>
        {
            ["1001 a01 pt02"] = PartLabelChoice.Auto,
            ["1001 A01 PT03"] = PartLabelChoice.PerPart,
        });

        Assert.Equal(PartLabelChoice.Box, changed.ChoiceFor("1001 A01 PT01"));
        Assert.Equal(PartLabelChoice.Auto, changed.ChoiceFor("1001 A01 PT02"));
        Assert.Equal(PartLabelChoice.PerPart, changed.ChoiceFor("1001 A01 PT03"));
        Assert.Equal(PartLabelChoice.Box, saved.ChoiceFor("1001 A01 PT02"));
    }

    [Fact]
    public void Settings_RememberNeverButNotSkipOnce()
    {
        var saved = new PartLabelSettings().WithChoices(new Dictionary<string, PartLabelChoice>
        {
            ["SYN-BOXED"] = PartLabelChoice.Box,
            ["SYN-SCRAP"] = PartLabelChoice.Never,
        });

        var remembered = saved.Remember(new Dictionary<string, PartLabelChoice>
        {
            ["SYN-PRINTED"] = PartLabelChoice.SkipOnce,
            ["SYN-BOXED"] = PartLabelChoice.SkipOnce,
            ["SYN-SCRAP"] = PartLabelChoice.SkipOnce,
            ["SYN-SQUARE"] = PartLabelChoice.Never,
        });

        Assert.Equal(PartLabelChoice.Auto, remembered.ChoiceFor("SYN-PRINTED"));
        // Skipping once leaves how the part is labeled next time alone, but takes back Never.
        Assert.Equal(PartLabelChoice.Box, remembered.ChoiceFor("SYN-BOXED"));
        Assert.Equal(PartLabelChoice.Auto, remembered.ChoiceFor("SYN-SCRAP"));

        var settings = new Dictionary<string, string>();
        remembered.WithChoices([new KeyValuePair<string, PartLabelChoice>("SYN-PRINTED", PartLabelChoice.SkipOnce)])
            .WriteTo(settings);
        var read = PartLabelSettings.Read(settings);
        Assert.Equal(PartLabelChoice.Never, read.ChoiceFor("syn-square"));
        Assert.Equal(PartLabelChoice.Auto, read.ChoiceFor("SYN-PRINTED"));
    }

    [Theory]
    [InlineData(3, 0, 1, "3 labels on 1 sheet, 1 drawing skipped")]
    [InlineData(0, 5, 2, "5 box labels on 1 sheet, 2 drawings skipped")]
    [InlineData(0, 0, 2, "No parts to label, 2 drawings skipped.")]
    public void Summary_SaysHowManyDrawingsAreSkipped(int parts, int boxes, int skipped, string expected) =>
        Assert.Equal(expected, PartLabelExport.Summary(new PartLabelCount(parts, boxes), LabelSheetLayout.Avery5160, 1, 1,
            skipped: skipped));

    [Theory]
    [InlineData(PartLabelChoice.Auto, PartLabelKind.Box, "Box label (auto)")]
    [InlineData(PartLabelChoice.PerPart, PartLabelKind.Part, "Part labels")]
    [InlineData(PartLabelChoice.SkipOnce, PartLabelKind.None, "No labels")]
    [InlineData(PartLabelChoice.Never, PartLabelKind.None, "No labels")]
    public void PrintsText_SaysWhatADrawingGets(PartLabelChoice choice, PartLabelKind kind, string expected) =>
        Assert.Equal(expected, PartLabelExport.PrintsText(choice, kind));

    [Fact]
    public void Settings_KeepOnlyTheMostRecentChoices()
    {
        var many = Enumerable.Range(0, PartLabelSettings.MaximumChoices + 5)
            .Select(i => new KeyValuePair<string, PartLabelChoice>($"SYN-{i}", PartLabelChoice.Box));

        var saved = new PartLabelSettings().WithChoices(many);

        Assert.Equal(PartLabelSettings.MaximumChoices, saved.Choices.Count);
        Assert.Equal(PartLabelChoice.Auto, saved.ChoiceFor("SYN-0"));
        Assert.Equal(PartLabelChoice.Box, saved.ChoiceFor($"SYN-{PartLabelSettings.MaximumChoices + 4}"));
    }

    [Fact]
    public void Settings_DefaultWhenMissingOrUnreadable()
    {
        Assert.Equal(new PartLabelSettings(), PartLabelSettings.Read(new Dictionary<string, string>()));

        var read = PartLabelSettings.Read(new Dictionary<string, string>
        {
            [PartLabelSettings.LayoutName] = "nope",
            [PartLabelSettings.BarcodeName] = "maybe",
            [PartLabelSettings.StartRowName] = "12",
            [PartLabelSettings.StartColumnName] = "2",
            [PartLabelSettings.ChoicesName] = "{not json",
        });

        Assert.Same(LabelSheetLayout.Avery5160, read.Layout);
        Assert.False(read.Barcode);
        // Row 12 is off a 10-row sheet, so the start goes back to the first label.
        Assert.Equal((1, 1), (read.StartRow, read.StartColumn));
        Assert.Empty(read.Choices);
        var odd = PartLabelSettings.Read(new Dictionary<string, string>
        {
            [PartLabelSettings.ChoicesName] = "{\"SYN-A\":\"box\",\"SYN-B\":\"Sideways\",\"SYN-C\":\"Auto\"}",
        });
        Assert.Equal(["SYN-A"], odd.Choices.Keys.ToArray());
    }

    [Fact]
    public void Settings_BecomeBuilderOptions()
    {
        var fit = new PartLabelFit();
        var options = new PartLabelSettings
        {
            Layout = LabelSheetLayout.Avery5163,
            Barcode = true,
            StartRow = 2,
            StartColumn = 2,
            BoxLabelsPerPlate = true,
        }.WithChoices([new KeyValuePair<string, PartLabelChoice>("SYN-A", PartLabelChoice.Box)]).ToOptions([1], 3, fit);

        Assert.Same(LabelSheetLayout.Avery5163, options.Layout);
        Assert.True(options.Barcode);
        Assert.Equal((2, 2), (options.StartRow, options.StartColumn));
        Assert.Equal([1], options.Plates);
        Assert.Equal(3, options.CopiesPerPart);
        Assert.True(options.BoxLabelsPerPlate);
        Assert.Equal(PartLabelChoice.Box, options.ChoiceFor("syn-a"));
        Assert.Same(fit, options.Fit);
    }

    [Theory]
    [InlineData(null, 40)]
    [InlineData("25.5", 25.5)]
    [InlineData("0", 0)]
    [InlineData("-3", 40)]
    [InlineData("NaN", 40)]
    [InlineData("heavy", 40)]
    [InlineData("1000000", 40)]
    public void MaxBoxWeight_ReadsItsDefaultWhenMissingOrUnreadable(string stored, double expected)
    {
        var settings = new Dictionary<string, string>();
        if (stored != null)
            settings[PartLabelSettings.MaxBoxWeightName] = stored;

        Assert.Equal(expected, PartLabelSettings.Read(settings).MaxBoxWeight);
    }

    [Fact]
    public void MaxBoxWeight_RoundTripsAndReachesTheOptions()
    {
        var settings = new Dictionary<string, string>();
        var chosen = new PartLabelSettings { MaxBoxWeight = 12.5 };

        chosen.WriteTo(settings);
        var read = PartLabelSettings.Read(settings);

        Assert.Equal(chosen, read);
        Assert.NotEqual(new PartLabelSettings(), read);
        Assert.Equal(12.5, read.ToOptions().MaxBoxWeight);
        Assert.Equal(0.25, read.ToOptions(catalogDensity: 0.25).CatalogDensity);
        Assert.Equal(PartLabelSettings.DefaultMaxBoxWeight, new PartLabelSettings().MaxBoxWeight);
    }

    [Fact]
    public void Offset_RoundTripsAndReachesTheOptions()
    {
        var settings = new Dictionary<string, string>();
        var chosen = new PartLabelSettings { OffsetX = -0.02, OffsetY = 0.056 };

        chosen.WriteTo(settings);
        var read = PartLabelSettings.Read(settings);

        Assert.Equal(chosen, read);
        Assert.NotEqual(new PartLabelSettings(), read);
        Assert.Equal(-0.02, read.ToOptions().OffsetX);
        Assert.Equal(0.056, read.ToOptions().OffsetY);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("down a bit")]
    [InlineData("0.75")]
    [InlineData("-1")]
    [InlineData("NaN")]
    public void Offset_ReadsNoneWhenMissingUnreadableOrPastTheLimit(string stored)
    {
        var settings = new Dictionary<string, string>();
        if (stored != null)
        {
            settings[PartLabelSettings.OffsetXName] = stored;
            settings[PartLabelSettings.OffsetYName] = stored;
        }

        var read = PartLabelSettings.Read(settings);

        Assert.Equal(0, read.OffsetX);
        Assert.Equal(0, read.OffsetY);
    }

    [Fact]
    public void Summary_SaysWhenBoxLabelsCouldNotBeSplit()
    {
        Assert.Equal("3 part labels + 2 box labels on 1 sheet" + PartLabelExport.NoWeightNote,
            PartLabelExport.Summary(new PartLabelCount(3, 2), LabelSheetLayout.Avery5160, 1, 1, unweighed: true));
        Assert.Equal("3 labels on 1 sheet",
            PartLabelExport.Summary(new PartLabelCount(3, 0), LabelSheetLayout.Avery5160, 1, 1, unweighed: true));
    }

    [Fact]
    public void Capture_WeighsPartsWithTheMachineCatalogDensity()
    {
        // A nest material with no density of its own: the nest's machine's material defaults weigh it.
        var nest = new Nest("N26-0005")
        {
            Customer = "Acme",
            Material = new Material("Steel", "A36", 0),
            Thickness = 0.25,
            Units = Units.Inches,
        };
        var program = new OpenNest.CNC.Program();
        program.Codes.Add(new OpenNest.CNC.RapidMove(0, 0));
        program.Codes.Add(new OpenNest.CNC.LinearMove(0, 5));
        program.Codes.Add(new OpenNest.CNC.LinearMove(5, 5));
        program.Codes.Add(new OpenNest.CNC.LinearMove(5, 0));
        program.Codes.Add(new OpenNest.CNC.LinearMove(0, 0));
        var drawing = new Drawing("SYN-SQ", program);
        nest.Drawings.Add(drawing);
        var plate = new Plate(60, 60) { Quantity = 1 };
        for (var i = 0; i < 6; i++)
            plate.Parts.Add(new Part(drawing, new OpenNest.Geometry.Vector(1 + i * 6, 1)));
        nest.Plates.Add(plate);
        var machine = new MachineConfig { Materials = [new MaterialConfig { Name = "Steel", Grade = "A36", Density = 0.2836 }] };
        var options = (new PartLabelSettings { MaxBoxWeight = 10 })
            .WithChoices([new KeyValuePair<string, PartLabelChoice>("SYN-SQ", PartLabelChoice.Box)])
            .ToOptions();

        Assert.Equal(0.2836, PartLabelExport.CatalogDensity(nest, machine, null));
        var weighed = PartLabelExport.Capture(nest, At, machine, options);
        var unweighed = PartLabelExport.Capture(nest, At, (MachineConfig)null, options);

        // 1.77 lb each: 5 to a 10 lb label; unweighed, all 6 on one.
        Assert.Equal([5L, 1L], weighed.Labels.Select(l => l.Total).ToArray());
        Assert.Equal(0, weighed.NoWeightBoxLabelCount);
        Assert.Equal([6L], unweighed.Labels.Select(l => l.Total).ToArray());
        Assert.Equal(1, unweighed.NoWeightBoxLabelCount);
    }
}
