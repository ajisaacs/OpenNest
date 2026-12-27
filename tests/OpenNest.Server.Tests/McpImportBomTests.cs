extern alias mcp;

using mcp::OpenNest.Mcp;
using mcp::OpenNest.Mcp.Database;
using mcp::OpenNest.Mcp.Tools;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.FrontEnd.Tests;
using OpenNest.IO;
using OpenNest.IO.Bom;

namespace OpenNest.Server.Tests;

/// <summary><c>import_bom</c> with setName against the in-process server.</summary>
public sealed class McpImportBomTests : IDisposable
{
    private readonly ServerFactory factory = new();
    private readonly McpBomFolder bom = new();
    private readonly HttpClient client;
    private readonly RemoteDrawingLibrary library;
    private readonly RemoteDrawingSetStore sets;
    private readonly RemoteNestRepository nests;
    private readonly NestServerContext context;
    private readonly BomTools tools;

    public McpImportBomTests()
    {
        client = factory.CreateClient();
        var url = client.BaseAddress!.ToString();
        library = new RemoteDrawingLibrary(client, url);
        sets = new RemoteDrawingSetStore(client, url);
        nests = new RemoteNestRepository(client, url);
        context = new NestServerContext(url, library, sets, nests,
            _ => throw new InvalidOperationException("No new nests here."), () => "Rectangles", null, "Synthetic operator");

        var directory = Path.Combine(factory.DirectoryPath, "desktop");
        var machinesDirectory = Path.Combine(directory, "Machines");
        Directory.CreateDirectory(directory);
        new LocalJsonProvider(machinesDirectory).SaveMachine(new MachineConfig
        {
            Name = "Fiber 1",
            Materials = { new MaterialConfig { Name = "Mild Steel", Grade = "A36" } },
        });
        var machines = new MachineSettingsSource(
            new SharedSettingsSource(() => new NestStorageSettings(), _ => throw new InvalidOperationException("File mode")),
            new MachineUserSettingsFile(Path.Combine(directory, "user-settings.json")), machinesDirectory,
            Path.Combine(directory, "defaults.json"), Path.Combine(directory, "clamps.json"), Path.Combine(directory, "grid.json"));
        tools = new BomTools(new NestSession(), machines, context);
    }

    public void Dispose()
    {
        nests.Dispose();
        sets.Dispose();
        library.Dispose();
        client.Dispose();
        factory.Dispose();
        bom.Dispose();
    }

    private async Task<IReadOnlyList<DrawingLibraryRecord>> LibraryAsync() =>
        (await library.QueryAsync(new DrawingLibraryQuery())).Items;

    private async Task<DrawingSetRecord> SetAsync(string name)
    {
        var found = Assert.Single((await sets.QueryAsync(new DrawingSetQuery { Search = name })).Items);
        return (await sets.GetAsync(found.Id))!;
    }

    [Fact]
    public async Task SetName_ListsADrawingReadFromALayout_AndStillStoresIt()
    {
        OpenNest.IO.Tests.LayoutOnlyDxf.Write(bom.File("1001 A01 PT03.dxf"), 10, 4);
        bom.Drawing("1001 A01 PT04");
        bom.Bom(
            ("1001 A01 PT03", 2, "Mild Steel A36", 0.25),
            ("1001 A01 PT04", 1, "Mild Steel A36", 0.25));

        var text = await tools.ImportBom(bom.BomPath, setName: "1001-88R Layout", customer: "Acme");

        Assert.StartsWith("Created the drawing set.", text);
        Assert.Contains("Drawings to check (1):", text);
        Assert.Contains("1001 A01 PT03: " + OpenNest.IO.Tests.LayoutOnlyDxf.Note, text);
        Assert.Equal(2, (await SetAsync("1001-88R Layout")).Members.Count);
    }

    [Fact]
    public async Task SetName_StoresTheDrawingsOnce_AndMakesASetTheReleaseToolsTake()
    {
        bom.Drawing("1001 A01 PT01");
        bom.Drawing("1001 A01 PT02");
        bom.Bom(("1001 A01 PT01", 2, "Mild Steel A36", 0.25), ("1001 A01 PT02", null, "Aluminum", 0.5),
            ("1001 A01 PT01", 3, "Mild Steel A36", 0.25));

        var text = await tools.ImportBom(bom.BomPath, setName: "1001-88R Rack", customer: "Acme");

        Assert.StartsWith("Created the drawing set.", text);
        Assert.Contains("1001 A01 PT01: New library drawing", text);
        var set = await SetAsync("1001-88R Rack");
        Assert.Equal(("Acme", "Imported from BOM 1001-88R BOM.xlsx."), (set.Customer, set.Notes));
        Assert.Equal(new[] { ("1001 A01 PT01", 5), ("1001 A01 PT02", 1) }, set.Members.Select(m => (m.Drawing!.Name, m.Quantity)));
        var steel = set.Members[0].Drawing!;
        // The desktop's set import keeps the whole text as the name; a grade there would miss its drawings.
        Assert.Equal(("Mild Steel A36", "", 0.25, "Acme"), (steel.MaterialName, steel.MaterialGrade, steel.Thickness, steel.Customer));

        var release = await new ReleaseTools(context).PlanRelease([new ReleaseSetInput { Set = "1001-88R Rack", Quantity = 2 }]);
        Assert.Contains("1001 A01 PT01 x 10", release);
        Assert.DoesNotContain("REFUSED", release);

        // The name is taken; under another the same drawings are reused, and a changed one is revised.
        Assert.StartsWith("Error: a set named", await tools.ImportBom(bom.BomPath, setName: "1001-88r rack", customer: "Acme"));
        bom.Drawing("1001 A01 PT02", 7);
        var again = await tools.ImportBom(bom.BomPath, setName: "Second", customer: "Acme");
        Assert.Contains("1001 A01 PT01: In the library (revision 1)", again);
        Assert.Contains("1001 A01 PT02: New revision 2 (geometry changed)", again);
        Assert.Equal(2, (await LibraryAsync()).Count);
    }

    [Fact]
    public async Task SetName_ReusesTheDrawingsTheDesktopImported()
    {
        var path = bom.Drawing("1001 A01 PT01");
        bom.Bom(("1001 A01 PT01", 2, "Mild Steel A36", 0.25));
        var rows = BomImportRows.Build(new BomReader(bom.BomPath).GetItems(), Path.GetDirectoryName(path));
        var items = BomSetItems.From(BomSetDrawings.Build(rows, Units.Inches), "Acme", Units.Inches, CutType.Laser, "Desktop operator");
        var desktop = await DrawingSetImport.PlanAsync(library, items, DrawingPackage.GeometryKey);
        await desktop.ApplyAsync(library, new DrawingSetEditSession(sets, null, "Desktop operator") { Name = "Desktop" });

        var text = await tools.ImportBom(bom.BomPath, setName: "Agent", customer: "Acme");

        Assert.Contains("1001 A01 PT01: In the library (revision 1)", text);
        Assert.Single(await LibraryAsync());
    }

    [Fact]
    public async Task SetName_StoresNothing_WhileRowsOrDrawingsAreUnresolved()
    {
        bom.Drawing("1001 A01 PT01");
        bom.Bom(("1001 A01 PT01", 2, "Aluminum", 0.25), ("1001 A01 PT09", 1, "Aluminum", 0.25),
            ("1001 A01 PT01", DrawingSetRules.MaxQuantity + 1, "Aluminum", 0.5));

        Assert.StartsWith("Error: 1 row(s) cannot be imported", await tools.ImportBom(bom.BomPath, setName: "Kit"));
        var tooMany = await tools.ImportBom(bom.BomPath, setName: "Kit", overrides: [new BomRowInput { Row = 3, Skip = true }]);
        Assert.StartsWith("Error: 1 drawing(s) cannot join the set", tooMany);
        Assert.StartsWith("Error:", await tools.ImportBom(bom.BomPath, setName: new string('x', 5000), skipUnresolved: true));
        Assert.Empty(await LibraryAsync());
        Assert.Empty((await sets.QueryAsync(new DrawingSetQuery())).Items);

        var text = await tools.ImportBom(bom.BomPath, setName: "Kit", skipUnresolved: true);
        Assert.Contains("Drawings NOT imported (1):", text);
        Assert.Contains("Rows left out: they could not be imported (1):", text);
        Assert.Equal(2, Assert.Single((await SetAsync("Kit")).Members).Quantity);
    }
}
