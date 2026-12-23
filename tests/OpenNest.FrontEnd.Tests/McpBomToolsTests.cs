using OpenNest.Data;
using OpenNest.Geometry;
using OpenNest.Mcp;
using OpenNest.Mcp.Tools;

namespace OpenNest.FrontEnd.Tests;

/// <summary>read_bom on made-up workbooks and drawings.</summary>
public sealed class McpBomToolsTests : IDisposable
{
    private const string Steel = "Mild Steel A36";

    private readonly McpMachineFolder machines = new();
    private readonly McpBomFolder bom = new();

    public void Dispose()
    {
        machines.Dispose();
        bom.Dispose();
    }

    private BomTools Tools() => new(machines.Settings());

    private void SaveFiber()
    {
        var fiber = machines.Save(McpMachineFolder.Fiber());
        machines.Save(McpMachineFolder.Plasma());
        machines.Save(new NestDefaults { Size = new Size(30, 40), PartSpacing = 1, MachineId = fiber.Id });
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
}
