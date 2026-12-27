using OpenNest.Data;
using OpenNest.Geometry;
using OpenNest.IO;
using OpenNest.Mcp;
using OpenNest.Mcp.Tools;

namespace OpenNest.FrontEnd.Tests;

/// <summary>read_bom and import_bom on made-up workbooks and drawings.</summary>
public sealed class McpBomToolsTests : IDisposable
{
    private const string Steel = "Mild Steel A36";

    private readonly McpMachineFolder machines = new();
    private readonly McpBomFolder bom = new();
    private readonly NestSession session = new();

    public void Dispose()
    {
        machines.Dispose();
        bom.Dispose();
    }

    private BomTools Tools() => new(session, machines.Settings());

    private string Output => bom.File("Nests");

    private static Nest ReadNest(string path) => new NestReader(path).Read();

    private void SaveFiber()
    {
        var fiber = machines.Save(McpMachineFolder.Fiber());
        machines.Save(McpMachineFolder.Plasma());
        machines.Save(new NestDefaults { Size = new Size(30, 40), PartSpacing = 1, MachineId = fiber.Id });
    }

    [Fact]
    public async Task ImportBom_ListsADrawingReadFromALayout_AndStillMakesItsNest()
    {
        SaveFiber();
        OpenNest.IO.Tests.LayoutOnlyDxf.Write(bom.File("PT01.dxf"), 10, 4);
        bom.Drawing("PT02");
        bom.Bom(("PT01", 5, Steel, 0.25), ("PT02", 1, Steel, 0.25));
        var note = "PT01: " + OpenNest.IO.Tests.LayoutOnlyDxf.Note;

        var loaded = await Tools().ImportBom(bom.BomPath);

        Assert.False(ToolErrorResults.IsErrorText(loaded), loaded);
        Assert.Contains("Drawings to check (1):", loaded);
        Assert.Contains(note, loaded);
        Assert.Contains("PT01: 5 required", loaded);

        var written = await Tools().ImportBom(bom.BomPath, outputFolder: Output);

        Assert.False(ToolErrorResults.IsErrorText(written), written);
        Assert.Contains("Drawings to check (1):", written);
        Assert.Contains(note, written);
        Assert.Equal(2, ReadNest(Directory.GetFiles(Output).Single()).Drawings.Count);
    }

    private static void AssertRefused(string answer, string because)
    {
        Assert.StartsWith("Error:", answer);
        Assert.Contains(because, answer);
    }

    [Fact]
    public void ReadBom_ListsRowsAndTheNestsTheyMake_AndWritesNothing()
    {
        SaveFiber();
        var pt01 = bom.Drawing("1001 A01 PT01");
        bom.Drawing("1001 A01 PT02");
        bom.Bom(("1001 A01 PT01", 4, Steel, 0.25), ("1001 A01 PT02", null, Steel, "1/4"), ("1001 A01 PT02", 3, "Aluminum", 0.5),
            ("1001 A01 PT09", 2, Steel, 0.25), (null, 1, Steel, 0.25), ("1001 A01 PT01", 1, "x\nError: not one", null));
        var files = machines.Files();
        var folder = Directory.GetFiles(bom.Path);

        var text = Tools().ReadBom(bom.BomPath);

        Assert.False(ToolErrorResults.IsErrorText(text));
        Assert.Contains("Machine: Fiber 1 | units inches", text);
        Assert.Contains("Rows to resolve, or leave out (3):", text);
        Assert.Contains("Row 5: 1001 A01 PT09 | qty 2 | Mild Steel A36 | 0.25 in | (no drawing) | No drawing found", text);
        Assert.Contains("Row 6: (no name)", text);
        Assert.Contains("Needs thickness", text);
        Assert.Contains($"Row 2: 1001 A01 PT01 | qty 4 | Mild Steel A36 | 0.25 in | {pt01} | Ready", text);
        Assert.Contains("Row 3: 1001 A01 PT02 | qty 1 (assumed: the BOM gives none)", text);
        Assert.Contains("Nests to make (2):", text);
        Assert.Contains("1001-88R - 0.25 Mild Steel A36 | Mild Steel A36 0.25 in | 2 part type(s), 5 copies "
            + "| plate sizes 48x96, 60x120 | part spacing 0.375, edge spacing left 0.5", text);
        Assert.Contains("1001-88R - 0.5 Aluminum | Aluminum 0.5 in | 1 part type(s), 3 copies "
            + "| plate sizes 30x40 (nest default; the machine lists none) | part spacing 1", text);
        Assert.Contains("no machine settings for this material and thickness", text);
        Assert.Equal(files, machines.Files());
        Assert.Equal(folder, Directory.GetFiles(bom.Path));
    }

    [Fact]
    public void ReadBom_NeverGuessesAmongSeveralDrawings()
    {
        bom.Drawing("Old/1001 A01 PT01");
        bom.Drawing("New/1001 A01 PT01");
        bom.Drawing("New/1001 A01 PT02");
        bom.Bom(("1001 A01 PT01", 1, Steel, 0.25), ("1001 A01 PT02", 1, Steel, 0.25));

        var text = Tools().ReadBom(bom.BomPath);

        Assert.Contains("Row 2: 1001 A01 PT01 | qty 1 | Mild Steel A36 | 0.25 in | (no drawing) | Several drawings found", text);
        Assert.Contains("Ready (drawing from a subfolder)", text);
        Assert.Contains("Machine: (none on file)", text);
        Assert.Empty(machines.Files());
    }

    [Fact]
    public void ReadBom_TakesAnotherMachineUnitsAndFolder()
    {
        SaveFiber();
        bom.Drawing("Parts/1001 A01 PT01");
        bom.Bom(("1001 A01 PT01", 1, "Stainless Steel 304", 3.429));

        var text = Tools().ReadBom(bom.BomPath, bom.File("Parts"), "millimeters", "plasma 2");

        Assert.Contains("Machine: Plasma 2 | units millimeters", text);
        Assert.Contains("Stainless Steel 304 3.429 mm", text);
        Assert.Contains("part spacing 15.24", text);
    }

    [Fact]
    public void ReadBom_RefusesWhatItCannotRead()
    {
        File.WriteAllText(bom.File("text.xlsx"), "not a workbook");
        bom.Bom();
        var tools = Tools();

        AssertRefused(tools.ReadBom("bom.xlsx"), "absolute path");
        AssertRefused(tools.ReadBom(bom.File("missing.xlsx")), "file not found");
        AssertRefused(tools.ReadBom(bom.File("text.xlsx")), "could not read the BOM");
        AssertRefused(tools.ReadBom(bom.BomPath), "no part rows");
        AssertRefused(tools.ReadBom(bom.BomPath, bom.File("missing")), "drawings folder");
        AssertRefused(tools.ReadBom(bom.BomPath, units: "feet"), "Use inches or millimeters");
        AssertRefused(tools.ReadBom(bom.BomPath, machine: "Missing"), "no machine");
    }

    [Fact]
    public async Task ImportBom_WritesANestPerMaterialAndThickness_SetUpForTheMachine()
    {
        SaveFiber();
        bom.Drawing("1001 A01 PT01");
        bom.Drawing("1001 A01 PT02", 6);
        bom.Bom(("1001 A01 PT01", 4, Steel, 0.25), ("1001 A01 PT02", null, Steel, 0.25), ("1001 A01 PT01", 2, Steel, 0.25),
            ("1001 A01 PT02", 3, "Aluminum", 0.5));
        var before = session.Nest;

        var text = await Tools().ImportBom(bom.BomPath, outputFolder: Output, customer: "Acme");

        Assert.StartsWith($"Wrote 2 nest(s) to {Output}", text);
        Assert.Contains("Rows without a BOM quantity, taken as 1 (1):", text);
        Assert.Same(before, session.Nest);
        Assert.Equal(new[] { "1001-88R - 0.25 Mild Steel A36.nest", "1001-88R - 0.5 Aluminum.nest" },
            Directory.GetFiles(Output).Select(Path.GetFileName).Order());

        var steel = ReadNest(Path.Combine(Output, "1001-88R - 0.25 Mild Steel A36.nest"));
        Assert.Equal(("1001-88R - 0.25 Mild Steel A36", "Acme", "Fiber 1"), (steel.Name, steel.Customer, steel.Machine.Name));
        Assert.Equal(("Mild Steel", "A36", 0.25), (steel.Material.Name, steel.Material.Grade, steel.Thickness));
        Assert.Equal(new[] { (48.0, 96.0), (60.0, 120.0) }, steel.PlateOptions.Select(o => (o.Width, o.Length)));
        Assert.Equal(0.375, steel.PlateDefaults.PartSpacing);
        Assert.Equal(new Spacing(0.5, 0.5, 0.5, 0.5), steel.PlateDefaults.EdgeSpacing);
        Assert.Equal(3, steel.PlateDefaults.ClampRail.Clamps.Count);
        Assert.NotNull(steel.SupportBed);
        Assert.Equal(new[] { ("1001 A01 PT01", 6), ("1001 A01 PT02", 1) },
            steel.Drawings.OrderBy(d => d.Name).Select(d => (d.Name, d.Quantity.Required)));
        Assert.Equal(new Size(48, 96), steel.PlateDefaults.Size);

        var aluminum = ReadNest(Path.Combine(Output, "1001-88R - 0.5 Aluminum.nest"));
        Assert.Equal((new Size(30, 40), 1.0), (aluminum.PlateDefaults.Size, aluminum.PlateDefaults.PartSpacing));
        Assert.Empty(aluminum.PlateOptions);

        // The steps the answer gives: a file keeps no empty plate, so one is made first.
        Assert.Contains("load_nest, create_plate", text);
        await new InputTools(session).LoadNest(Path.Combine(Output, "1001-88R - 0.25 Mild Steel A36.nest"));
        Assert.Empty(session.Nest.Plates);
        new SetupTools(session).CreatePlate();
        var nested = new NestingTools(session).AutoNestJob(0,
            [new SessionDrawingInput { Drawing = "1001 A01 PT01", Quantity = 6 }], "Rectangles");
        Assert.False(ToolErrorResults.IsErrorText(nested), nested);
        Assert.Equal(6, session.Nest.Plates.Sum(plate => plate.Parts.Count));
    }

    [Fact]
    public async Task ImportBom_RefusesAFileAlreadyThere_BeforeWritingAny_UnlessOverwrite()
    {
        bom.Drawing("PT01");
        bom.Bom(("PT01", 1, "Aluminum", 0.25), ("PT01", 2, Steel, 0.25));
        Directory.CreateDirectory(Output);
        var taken = Path.Combine(Output, "Job 1-2 - 0.25 Mild Steel A36.nest");
        File.WriteAllText(taken, "kept");

        AssertRefused(await Tools().ImportBom(bom.BomPath, outputFolder: Output, jobName: "Job 1/2"), "already there");
        Assert.Equal("kept", File.ReadAllText(Assert.Single(Directory.GetFiles(Output))));

        var text = await Tools().ImportBom(bom.BomPath, outputFolder: Output, jobName: "Job 1/2", overwrite: true);
        Assert.False(ToolErrorResults.IsErrorText(text));
        Assert.Equal("Job 1/2 - 0.25 Mild Steel A36", ReadNest(taken).Name);
        Assert.Equal(2, Directory.GetFiles(Output).Length);
    }

    [Fact]
    public async Task ImportBom_PutsOneNestInTheSession_AndAutoNestCompletesIt()
    {
        SaveFiber();
        bom.Drawing("PT01");
        bom.Bom(("PT01", 5, Steel, 0.25));
        session.Nest.Drawings.Add(new Drawing("old", new CNC.Program()));

        var text = await Tools().ImportBom(bom.BomPath);

        Assert.False(ToolErrorResults.IsErrorText(text));
        Assert.Contains("Replaced the session's previous nest: its 1 drawing(s) and 0 plate(s)", text);
        Assert.Contains("PT01: 5 required", text);
        Assert.DoesNotContain("Drawings to check", text);
        Assert.Equal("1001-88R - 0.25 Mild Steel A36", session.Nest.Name);
        Assert.False(Directory.Exists(Output));

        var nested = new NestingTools(session).AutoNestJob(0, [new SessionDrawingInput { Drawing = "PT01", Quantity = 5 }], "Rectangles");
        Assert.False(ToolErrorResults.IsErrorText(nested), nested);
        Assert.Equal(5, session.Nest.Plates.Sum(plate => plate.Parts.Count));
    }

    [Fact]
    public async Task ImportBom_RefusesUnresolvedRows_UnlessLeftOutOrSettledByOverrides()
    {
        bom.Drawing("Old/PT01", 4);
        var chosen = bom.Drawing("New/PT01", 6);
        bom.Drawing("New/PT02");
        bom.Bom(("PT01", 1, Steel, 0.25), ("PT02", null, null, 0.25), ("PT09", 7, Steel, 0.25), ("PT02", 2, Steel, 0.25));
        var before = session.Nest;

        var refused = await Tools().ImportBom(bom.BomPath);
        AssertRefused(refused, "3 row(s) cannot be imported");
        Assert.Contains("Row 2: PT01", refused);
        Assert.Contains("Several drawings found", refused);
        Assert.Contains("Needs material", refused);
        Assert.Contains("Row 4: PT09", refused);
        Assert.DoesNotContain("Row 5:", refused);
        Assert.Same(before, session.Nest);

        var partial = await Tools().ImportBom(bom.BomPath, skipUnresolved: true);
        Assert.Contains("Rows left out: they could not be imported (3):", partial);
        Assert.Equal(("PT02", 2), session.Nest.Drawings.Select(d => (d.Name, d.Quantity.Required)).Single());

        var settled = await Tools().ImportBom(bom.BomPath, overrides:
        [
            new BomRowInput { Row = 2, DrawingPath = chosen, Quantity = 3 },
            new BomRowInput { Row = 3, Material = Steel, Thickness = 0.25 },
            new BomRowInput { Row = 4, Skip = true },
        ]);
        Assert.Contains("Rows skipped as asked (1):", settled);
        Assert.Equal(new[] { ("PT01", 3), ("PT02", 3) },
            session.Nest.Drawings.OrderBy(d => d.Name).Select(d => (d.Name, d.Quantity.Required)));
        Assert.Equal(6, session.Nest.Drawings.Single(d => d.Name == "PT01").Program.BoundingBox().Length, 3);
    }

    [Fact]
    public async Task AQuantityThatIsNotAWholeNumber_IsNeverTakenAsAnother()
    {
        bom.Drawing("PT01");
        bom.Bom(("PT01", "12 EA", Steel, 0.25), ("PT01", 2.9, Steel, 0.25));

        var read = Tools().ReadBom(bom.BomPath);
        Assert.Contains("Row 2: PT01 | qty not read: \"12 EA\"", read);
        Assert.Contains("qty not read: \"2.9\"", read);
        Assert.DoesNotContain("assumed", read);
        AssertRefused(await Tools().ImportBom(bom.BomPath), "2 row(s) cannot be imported");

        await Tools().ImportBom(bom.BomPath, overrides: [new BomRowInput { Row = 2, Quantity = 12 }, new BomRowInput { Row = 3, Quantity = 3 }]);
        Assert.Equal(15, Assert.Single(session.Nest.Drawings).Quantity.Required);
    }

    [Fact]
    public async Task ImportBom_ReportsADrawingThatDoesNotImport_AndMakesTheRest()
    {
        bom.Drawing("PT01");
        File.WriteAllText(bom.File("PT02.dxf"), "not a drawing");
        bom.Bom(("PT01", 1, Steel, 0.25), ("PT02", 1, Steel, 0.25), ("PT02", 1, "Aluminum", 0.25));

        var text = await Tools().ImportBom(bom.BomPath, outputFolder: Output);

        Assert.StartsWith("Wrote 1 nest(s)", text);
        Assert.Contains("Drawings NOT imported (2):", text);
        Assert.Contains("Nests NOT made: none of their drawings could be imported (1):", text);
        Assert.Single(Directory.GetFiles(Output));

        var none = await Tools().ImportBom(bom.BomPath, outputFolder: Output, overwrite: true, overrides:
            [new BomRowInput { Row = 2, Skip = true }]);
        AssertRefused(none, "none of the drawings could be imported");
    }

    [Fact]
    public async Task ImportBom_RefusalsChangeNothing()
    {
        bom.Drawing("PT01");
        bom.Bom(("PT01", 1, Steel, 0.25), ("PT01", 1, Steel, 0.2504));
        var before = session.Nest;
        var tools = Tools();
        Task<string> Override(params BomRowInput[] rows) => tools.ImportBom(bom.BomPath, overrides: rows);

        AssertRefused(await tools.ImportBom(bom.BomPath), "the BOM makes 2 nests");
        // Both thicknesses read 0.25 in a nest's name.
        AssertRefused(await tools.ImportBom(bom.BomPath, outputFolder: Output), "2 nests would be written to");
        AssertRefused(await tools.ImportBom(bom.BomPath, outputFolder: "Nests"), "absolute path");
        AssertRefused(await tools.ImportBom(bom.BomPath, outputFolder: Output, setName: "Kit"), "not both");
        AssertRefused(await tools.ImportBom(bom.BomPath, setName: "Kit"), "no nest server");
        AssertRefused(await tools.ImportBom(bom.BomPath, setName: "Kit", cutType: "Saw"), "cut type");
        AssertRefused(await Override(new BomRowInput { Row = 1 }), "no part in row 1");
        AssertRefused(await Override(new BomRowInput { Row = 2 }, new BomRowInput { Row = 2 }), "overridden twice");
        AssertRefused(await Override(new BomRowInput { Row = 2, Quantity = 0 }), "quantity");
        AssertRefused(await Override(new BomRowInput { Row = 2, Thickness = double.NaN }), "thickness");
        AssertRefused(await Override(new BomRowInput { Row = 2, Material = " " }), "material");
        AssertRefused(await Override(new BomRowInput { Row = 2, DrawingPath = bom.File("PT09.dxf") }), "drawingPath");
        AssertRefused(await Override(new BomRowInput { Row = 2, DrawingPath = bom.BomPath }), "drawingPath");
        AssertRefused(await Override(new BomRowInput { Row = 2, Skip = true }, new BomRowInput { Row = 3, Skip = true }), "no row");
        Assert.Same(before, session.Nest);
        Assert.False(Directory.Exists(Output));
        Assert.Empty(machines.Files());
    }
}
