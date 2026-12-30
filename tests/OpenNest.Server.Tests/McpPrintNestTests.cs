extern alias mcp;

using mcp::OpenNest.Mcp.Database;
using mcp::OpenNest.Mcp.Tools;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Geometry;
using OpenNest.Reporting;
using OpenNest.Shapes;
using PdfSharp.Pdf;
using PdfSharp.Pdf.IO;

namespace OpenNest.Server.Tests;

/// <summary>
/// <c>print_nest</c> against the in-process server: nest reports and part printouts of saved
/// nests merged into one PDF in the order asked, the drawing filter, the desktop's capture inputs
/// (machine density, thickness name, bend angle) and the refusals that write nothing.
/// </summary>
public sealed class McpPrintNestTests : IDisposable
{
    private static readonly DateTimeOffset At = new(2026, 12, 11, 9, 30, 0, TimeSpan.Zero);

    private readonly ServerFactory factory = new();
    private readonly HttpClient client;
    private readonly RemoteNestRepository nests;
    private readonly RemoteDrawingLibrary library;
    private readonly RemoteDrawingSetStore sets;
    private readonly NestServerContext context;
    private readonly string desktop;
    private readonly string machinesDirectory;
    private readonly string userSettings;
    private readonly PrintTools tools;

    public McpPrintNestTests()
    {
        client = factory.CreateClient();
        var url = client.BaseAddress!.ToString();
        library = new RemoteDrawingLibrary(client, url);
        sets = new RemoteDrawingSetStore(client, url);
        nests = new RemoteNestRepository(client, url);
        var directory = Path.Combine(factory.DirectoryPath, "desktop");
        desktop = Path.Combine(directory, "Desktop");
        machinesDirectory = Path.Combine(directory, "Machines");
        Directory.CreateDirectory(desktop);
        Directory.CreateDirectory(machinesDirectory);
        userSettings = Path.Combine(directory, "user-settings.json");
        var machines = new MachineSettingsSource(
            new SharedSettingsSource(() => new NestStorageSettings(), _ => throw new InvalidOperationException("File mode")),
            new MachineUserSettingsFile(userSettings), machinesDirectory,
            Path.Combine(directory, "defaults.json"), Path.Combine(directory, "clamps.json"),
            Path.Combine(directory, "grid.json"));
        context = new NestServerContext(url, library, sets, nests,
            _ => throw new InvalidOperationException("No new nests here."), () => "Rectangles", null, "Synthetic operator");
        tools = new PrintTools(context, machines) { UserSettingsPath = userSettings, DefaultFolder = desktop, Now = () => At };
    }

    public void Dispose()
    {
        nests.Dispose();
        sets.Dispose();
        library.Dispose();
        client.Dispose();
        factory.Dispose();
    }

    private static Drawing Rectangle(string name, double length)
    {
        var drawing = new RectangleShape { Name = name, Length = length, Width = 2 }.GetDrawing();
        drawing.Quantity.Required = 1;
        return drawing;
    }

    // A saved nest of the given drawings, one of each on a plate, with an optional cut-off drawing.
    private async Task<NestRecord> SaveAsync(string name, Action<Nest>? change = null, params Drawing[] drawings)
    {
        var nest = new Nest(name) { Units = Units.Inches, Thickness = 0.25, Material = new Material("Synthetic Steel", "Grade A") };
        var plate = new Plate(48, 96) { Quantity = 1 };
        var x = 1.0;
        foreach (var drawing in drawings)
        {
            nest.Drawings.Add(drawing);
            plate.Parts.Add(new Part(drawing, new Vector(x, 1)));
            x += 3;
        }
        nest.Plates.Add(plate);
        change?.Invoke(nest);
        var bytes = SheetSizeTrials.Write(nest);
        return await nests.UploadAsync(bytes, NestRecordFactory.FromNest(nest, Guid.NewGuid(), bytes.LongLength));
    }

    private static List<string> Bookmarks(PdfOutlineCollection outlines) =>
        outlines.Select(o => o.Title).ToList();

    [Fact]
    public async Task Both_MergesEachNestsReportThenItsPrintouts_InTheOrderAsked()
    {
        await SaveAsync("N26-0001", null, Rectangle("1001 A01 PT01", 4), Rectangle("1001 A01 PT02", 5));
        await SaveAsync("N26-0002", null, Rectangle("1001 A02 PT01", 6));
        var path = Path.Combine(desktop, "merged.pdf");

        var result = await tools.PrintNest(new[] { "N26-0002", "n26-0001" }, "both", output: path);

        Assert.StartsWith($"Wrote {path} (", result);
        Assert.Contains("- N26-0002 part printouts: 1001 A02 PT01", result);
        Assert.Contains("- N26-0001 part printouts: 1001 A01 PT01, 1001 A01 PT02", result);
        Assert.True(result.IndexOf("N26-0002 nest report", StringComparison.Ordinal)
            < result.IndexOf("N26-0001 nest report", StringComparison.Ordinal));
        using var pdf = PdfReader.Open(path, PdfDocumentOpenMode.Import);
        Assert.Equal(
            new[] { "N26-0002 nest report", "N26-0002 part printouts", "N26-0001 nest report", "N26-0001 part printouts" },
            Bookmarks(pdf.Outlines));
        Assert.Equal(new[] { "1001 A01 PT01", "1001 A01 PT02" }, Bookmarks(pdf.Outlines[3].Outlines));
        // Each report's pages plus one printout page per drawing.
        Assert.Contains($"({pdf.PageCount} page(s))", result);
        Assert.True(pdf.PageCount >= 5);
    }

    [Fact]
    public async Task Labels_WriteOneLabelPerPart_OnTheChosenSheet()
    {
        await SaveAsync("N26-0011", nest => nest.Plates[0].Quantity = 2,
            Rectangle("1001 A11 PT01", 4), Rectangle("1001 A11 PT02", 5));

        // Neither 2"-wide part has room for a 2" x 4" label; give them one each anyway.
        var result = await tools.PrintNest(new[] { "N26-0011" }, "labels", labelLayout: "5163", barcode: true, startPosition: "5,2",
            partLabels: new[] { "1001 A11 PT01", "1001 a11 pt02" });

        var path = Path.Combine(desktop, "N26-0011.labels.pdf");
        Assert.Equal($"Wrote {path} (2 page(s)).", result.Split('\n')[0].TrimEnd());
        Assert.Contains("- N26-0011 part labels: 4 label(s) on 2 sheet(s)", result);
        Assert.Contains("starting at row 5, column 2, with barcodes.", result);
        using var pdf = PdfReader.Open(path, PdfDocumentOpenMode.Import);
        Assert.Equal(2, pdf.PageCount);
    }

    [Fact]
    public async Task Labels_GiveSmallPartsBoxLabels_UnlessToldOtherwise()
    {
        await SaveAsync("N26-0013", nest => nest.Plates[0].Quantity = 3,
            Rectangle("1001 A13 PT01", 4), Rectangle("SYN-TAB", 1));

        var auto = await tools.PrintNest(new[] { "N26-0013" }, "labels", labelLayout: "5160");
        Assert.Contains("- N26-0013 part labels: 3 part label(s) + 1 box label(s) on 1 sheet(s)", auto);

        var forced = await tools.PrintNest(new[] { "N26-0013" }, "labels", labelLayout: "5160",
            boxLabels: new[] { "1001 A13 PT01" }, partLabels: new[] { "SYN-TAB" }, boxLabelsPerPlate: true);
        Assert.Contains("- N26-0013 part labels: 3 part label(s) + 1 box label(s) on 1 sheet(s)", forced);
        Assert.Contains("Box labels print per plate", forced);

        var unknown = await tools.PrintNest(new[] { "N26-0013" }, "labels", boxLabels: new[] { "SYN-NOWHERE" });
        Assert.Contains("'SYN-NOWHERE' is not a drawing in these nests.", unknown);
    }

    [Fact]
    public async Task Labels_LeaveOutDrawingsSetToNever_UnlessNamed()
    {
        await SaveAsync("N26-0017", null, Rectangle("1001 A17 PT01", 4), Rectangle("SYN-SQUARE", 1));
        UserSettingsFile.Update(userSettings, new PartLabelSettings()
            .WithChoices([new KeyValuePair<string, PartLabelChoice>("SYN-SQUARE", PartLabelChoice.Never)]).WriteTo);

        var result = await tools.PrintNest(new[] { "N26-0017" }, "labels", labelLayout: "5160");
        Assert.Contains("- N26-0017 part labels: 1 label(s) on 1 sheet(s)", result);
        Assert.Contains("N26-0017: no labels for SYN-SQUARE (set to Never", result);

        var named = await tools.PrintNest(new[] { "N26-0017" }, "labels", labelLayout: "5160", boxLabels: new[] { "SYN-SQUARE" });
        Assert.Contains("- N26-0017 part labels: 1 part label(s) + 1 box label(s) on 1 sheet(s)", named);
        Assert.DoesNotContain("no labels for", named);
    }

    [Fact]
    public async Task Labels_SayWhyWhenEveryDrawingIsSetToNever()
    {
        await SaveAsync("N26-0018", null, Rectangle("SYN-SQUARE", 1));
        UserSettingsFile.Update(userSettings, new PartLabelSettings()
            .WithChoices([new KeyValuePair<string, PartLabelChoice>("SYN-SQUARE", PartLabelChoice.Never)]).WriteTo);

        var result = await tools.PrintNest(new[] { "N26-0018" }, "labels");

        Assert.Contains("no labels for SYN-SQUARE", result);
        Assert.DoesNotContain("no parts on its plates", result);
        Assert.Empty(Directory.GetFiles(desktop));
    }

    [Fact]
    public async Task Labels_SplitBoxLabelsByWeight()
    {
        // 1" x 2" x 1/4" steel tabs weigh 0.14 lb: 2 to a 0.3 lb label, so 3 take two labels.
        await SaveAsync("N26-0015", nest =>
        {
            nest.Plates[0].Quantity = 3;
            nest.Material = new Material("Synthetic Steel", "Grade A", 0.2836);
        }, Rectangle("SYN-TAB", 1));

        var split = await tools.PrintNest(new[] { "N26-0015" }, "labels", labelLayout: "5160", maxBoxWeight: 0.3);
        Assert.Contains("- N26-0015 part labels: 2 box label(s) on 1 sheet(s)", split);
        Assert.Contains("  - SYN-TAB: 2 box labels (2, 1)", split);
        Assert.Contains("Box labels hold at most 0.3 lb of parts each.", split);

        var over = await tools.PrintNest(new[] { "N26-0015" }, "labels", labelLayout: "5160", maxBoxWeight: 0.1);
        Assert.Contains("  - SYN-TAB: 3 box labels (1, 1, 1), one part each: a part weighs more than the limit", over);

        var whole = await tools.PrintNest(new[] { "N26-0015" }, "labels", labelLayout: "5160", maxBoxWeight: 0);
        Assert.Contains("  - SYN-TAB: 1 box label (3)", whole);
        Assert.Contains("Box labels are not split by weight.", whole);

        var refused = await tools.PrintNest(new[] { "N26-0015" }, "labels", maxBoxWeight: -1);
        Assert.Contains("maxBoxWeight must be 0 to", refused);
    }

    [Fact]
    public async Task Labels_SayWhenBoxLabelsCannotBeWeighed()
    {
        // The nest material has no density.
        await SaveAsync("N26-0016", nest => nest.Plates[0].Quantity = 3, Rectangle("SYN-TAB", 1));

        var result = await tools.PrintNest(new[] { "N26-0016" }, "labels", labelLayout: "5160", maxBoxWeight: 0.3);

        Assert.Contains("  - SYN-TAB: 1 box label (3), not split: no material density or thickness to weigh the parts", result);
    }

    [Theory]
    [InlineData("parts", "SYN-TAB", null, "use what 'labels'")]
    [InlineData("labels", "SYN-TAB", "syn-tab", "named in both")]
    public async Task Labels_RefuseConflictingBoxChoices(string what, string box, string? part, string message)
    {
        await SaveAsync("N26-0014", null, Rectangle("SYN-TAB", 1));

        var result = await tools.PrintNest(new[] { "N26-0014" }, what, boxLabels: new[] { box },
            partLabels: part == null ? null : new[] { part });

        Assert.Contains(message, result);
        Assert.Empty(Directory.GetFiles(desktop));
    }

    [Theory]
    [InlineData("labels", "9999", null, "not a label sheet")]
    [InlineData("labels", "5160", "11,1", "not a label on a 5160 sheet")]
    [InlineData("labels", null, "row 2", "not a label on")]
    public async Task Labels_RefuseAnUnknownSheetOrStart(string what, string? layout, string? start, string message)
    {
        await SaveAsync("N26-0012", null, Rectangle("1001 A12 PT01", 4));

        var result = await tools.PrintNest(new[] { "N26-0012" }, what, labelLayout: layout, startPosition: start);

        Assert.Contains(message, result);
        Assert.Empty(Directory.GetFiles(desktop));
    }

    [Fact]
    public async Task Parts_DefaultsToEveryDrawing_OnTheDesktopNamedAfterTheNest()
    {
        await SaveAsync("N26-0003", null, Rectangle("1001 A03 PT01", 4), Rectangle("1001 A03 PT02", 3));

        var result = await tools.PrintNest(new[] { "N26-0003" }, "parts");

        var path = Path.Combine(desktop, "N26-0003.printout.pdf");
        Assert.Equal($"Wrote {path} (2 page(s)).", result.Split('\n')[0].TrimEnd());
        Assert.Contains("- N26-0003 part printouts: 1001 A03 PT01, 1001 A03 PT02", result);
        using var pdf = PdfReader.Open(path, PdfDocumentOpenMode.Import);
        Assert.Equal(2, pdf.PageCount);
        // A lone section keeps the printout writer's own bookmarks, one per part.
        Assert.Equal(new[] { "1001 A03 PT01", "1001 A03 PT02" }, Bookmarks(pdf.Outlines));
        Assert.Equal(new[] { Path.GetFileName(path) }, Directory.GetFiles(desktop).Select(Path.GetFileName));

        // A second print replaces the file.
        Assert.StartsWith($"Wrote {path} (2 page(s)).", await tools.PrintNest(new[] { "N26-0003" }, "parts"));
        Assert.Single(Directory.GetFiles(desktop));
    }

    [Fact]
    public async Task Drawings_PrintsOnlyThoseAcrossTheNests_AndNamesANestWithNone()
    {
        await SaveAsync("N26-0004", null, Rectangle("1001 A04 PT01", 4), Rectangle("1001 A04 PT02", 5));
        await SaveAsync("N26-0005", null, Rectangle("1001 A05 PT01", 6));

        var result = await tools.PrintNest(new[] { "N26-0004", "N26-0005" }, "parts", drawings: new[] { "1001 a04 pt02" });

        var path = Path.Combine(desktop, "N26-0004 + N26-0005.printout.pdf");
        Assert.StartsWith($"Wrote {path} (1 page(s)).", result);
        Assert.Contains("- N26-0004 part printouts: 1001 A04 PT02", result);
        Assert.Contains("N26-0005: no printouts", result);
        using var pdf = PdfReader.Open(path, PdfDocumentOpenMode.Import);
        Assert.Equal(1, pdf.PageCount);
    }

    [Fact]
    public async Task NestFiles_PrintBesideSavedNests_AndNeedNoServerOnTheirOwn()
    {
        await SaveAsync("N26-0001", null, Rectangle("1001 A01 PT01", 4));
        var file = Path.Combine(factory.DirectoryPath, "1001-88R.nest");
        var nest = new Nest(null) { Units = Units.Inches, Thickness = 0.25, Material = new Material("Synthetic Steel", "Grade A") };
        nest.Drawings.Add(Rectangle("1001 A02 PT01", 5));
        await File.WriteAllBytesAsync(file, SheetSizeTrials.Write(nest));

        var mixed = await tools.PrintNest(new[] { file, "N26-0001" }, "parts");
        Assert.StartsWith($"Wrote {Path.Combine(desktop, "1001-88R + N26-0001.printout.pdf")} (2 page(s)).", mixed);
        Assert.Contains("- 1001-88R part printouts: 1001 A02 PT01", mixed);
        Assert.StartsWith($"Error: '{file}' is named twice", await tools.PrintNest(new[] { file, file }, "parts"));

        var machines = new MachineSettingsSource(
            new SharedSettingsSource(() => new NestStorageSettings(), _ => throw new InvalidOperationException("File mode")),
            new MachineUserSettingsFile(userSettings), machinesDirectory);
        var offline = new PrintTools(NestServerContext.FromStorage(new NestStorageSettings()), machines)
        {
            UserSettingsPath = userSettings,
            DefaultFolder = desktop,
            Now = () => At,
        };
        Assert.Contains("- 1001-88R nest report: ", await offline.PrintNest(new[] { file }, "nest"));
        Assert.StartsWith("Error: OpenNest is not in Database mode", await offline.PrintNest(new[] { file, "N26-0001" }, "nest"));
        Assert.StartsWith("Error: file not found", await offline.PrintNest(new[] { file + ".nest" }, "nest"));
        await File.WriteAllTextAsync(file, "not a nest");
        Assert.StartsWith($"Error: '{file}' could not be read as a nest", await offline.PrintNest(new[] { file }, "nest"));
    }

    [Fact]
    public async Task Refusals_WriteNothing()
    {
        await SaveAsync("N26-0006", null, Rectangle("1001 A06 PT01", 4));

        Assert.StartsWith("Error: No nest is named 'N26-9999'", await tools.PrintNest(new[] { "N26-0006", "N26-9999" }, "both"));
        Assert.StartsWith("Error: Not in N26-0006: 1001 A06 PT99.",
            await tools.PrintNest(new[] { "N26-0006" }, "parts", drawings: new[] { "1001 A06 PT99" }));
        Assert.StartsWith("Error: drawings chooses part printouts",
            await tools.PrintNest(new[] { "N26-0006" }, "nest", drawings: new[] { "1001 A06 PT01" }));
        Assert.StartsWith("Error: 'everything' is not a choice", await tools.PrintNest(new[] { "N26-0006" }, "everything"));
        Assert.StartsWith("Error: 'sideways' is not a bend angle",
            await tools.PrintNest(new[] { "N26-0006" }, "parts", bendAngle: "sideways"));
        Assert.StartsWith("Error: 'n26-0006' is named twice", await tools.PrintNest(new[] { "N26-0006", "n26-0006" }, "nest"));
        Assert.StartsWith("Error: Give at least one nest", await tools.PrintNest(Array.Empty<string>(), "nest"));
        Assert.StartsWith("Error: The output must be a .pdf file",
            await tools.PrintNest(new[] { "N26-0006" }, "nest", output: Path.Combine(desktop, "report.txt")));
        Assert.StartsWith("Error: The folder",
            await tools.PrintNest(new[] { "N26-0006" }, "nest", output: Path.Combine(desktop, "missing", "report.pdf")));
        Assert.Empty(Directory.GetFiles(desktop));
    }

    [Fact]
    public async Task BendAngle_IsTheDesktopsChoice_UnlessTheCallGivesOne()
    {
        await SaveAsync("N26-0007", null, Rectangle("1001 A07 PT01", 4));
        UserSettingsFile.Write(userSettings, new Dictionary<string, string> { [PrintoutBendAngleOption.SettingName] = "Included" });

        Assert.Contains("Bend angles: Included angle (press brake).", await tools.PrintNest(new[] { "N26-0007" }, "parts"));
        Assert.Contains("Bend angles: Bend angle (SolidWorks).", await tools.PrintNest(new[] { "N26-0007" }, "parts", bendAngle: "bend"));
        Assert.DoesNotContain("Bend angles", await tools.PrintNest(new[] { "N26-0007" }, "nest"));
    }

    [Fact]
    public async Task TheNestsMachine_IsReadFromTheSavedMachines_AndAMissingOneIsSaid()
    {
        var machine = new MachineConfig
        {
            Name = "Synthetic laser",
            Materials = { new MaterialConfig { Name = "Synthetic Steel", Grade = "Grade A", Density = 0.25 } },
        };
        new LocalJsonProvider(machinesDirectory).SaveMachine(machine);
        await SaveAsync("N26-0008", n => n.Machine = new NestMachine(machine.Id, machine.Name), Rectangle("1001 A08 PT01", 4));
        await SaveAsync("N26-0009", n => n.Machine = new NestMachine(Guid.NewGuid(), "Retired laser"), Rectangle("1001 A09 PT01", 4));

        Assert.DoesNotContain("was not found", await tools.PrintNest(new[] { "N26-0008" }, "both"));
        Assert.Contains("N26-0009: its machine (Retired laser) was not found",
            await tools.PrintNest(new[] { "N26-0009" }, "both"));
    }

    [Fact]
    public void CapturePrintouts_TakesDensityAndThicknessNameFromTheNestsMachine_AndTheGivenBendAngle()
    {
        var nest = new Nest("N26-0010") { Units = Units.Inches, Thickness = 0.0598, Material = new Material("Steel", "A36") };
        var drawing = Rectangle("1001 A10 PT01", 4);
        nest.Drawings.Add(drawing);
        var other = new MachineConfig { Name = "Other", Materials = { new MaterialConfig { Name = "Steel", Grade = "A36", Density = 0.5 } } };
        var own = new MachineConfig { Name = "Own", Materials = { new MaterialConfig { Name = "Steel", Grade = "A36", Density = 0.2836 } } };
        own.Materials[0].Thicknesses.Add(new ThicknessConfig { Value = 0.0598, Name = "16 ga" });
        nest.Machine = new NestMachine(own.Id, own.Name);

        var snapshot = PrintTools.CapturePrintouts(nest, new[] { drawing }, new[] { other, own }, PrintoutBendAngle.Included, At);

        Assert.Equal(("16 ga", PrintoutBendAngle.Included, At), (snapshot.ThicknessName, snapshot.BendAngle, snapshot.GeneratedAt));
        // A 4 x 2 rectangle, 0.0598 thick, at the nest machine's density.
        Assert.Equal(8 * 0.0598 * 0.2836, snapshot.Parts.Single().Weight!.Value, 6);
    }

    [Fact]
    public void DefaultFileName_JoinsTheNestsAndNamesTheKind()
    {
        Assert.Equal("N26-0001.report.pdf", PrintTools.DefaultFileName(new[] { "N26-0001" }, report: true, parts: false));
        Assert.Equal("N26-0001.printout.pdf", PrintTools.DefaultFileName(new[] { "N26-0001" }, report: false, parts: true));
        Assert.Equal("N26-0001 + N26-0002.report+printout.pdf",
            PrintTools.DefaultFileName(new[] { "N26-0001", "N26-0002" }, report: true, parts: true));
        Assert.Equal("A_B.report.pdf", PrintTools.DefaultFileName(new[] { "A/B" }, report: true, parts: false));
    }
}
