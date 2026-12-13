extern alias mcp;

using System.IO.Compression;
using mcp::OpenNest.Mcp.Database;
using mcp::OpenNest.Mcp.Tools;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Desktop.Packaging;
using OpenNest.Geometry;
using OpenNest.Shapes;

namespace OpenNest.Server.Tests;

/// <summary>
/// <c>export_package</c> against the in-process server: saved nests and .nest files in one zip,
/// hidden names, and the refusals that write nothing. What a package holds is tested with
/// <c>NestPackage</c> in OpenNest.Desktop.Tests.
/// </summary>
public sealed class McpExportPackageTests : IDisposable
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
    private readonly ExportedPackageLog log;
    private readonly PackageTools tools;

    public McpExportPackageTests()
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
        log = new ExportedPackageLog(
            () => new NestStorageSettings { Mode = NestStorageMode.Database, ServerUrl = url },
            new ExportedPackageFiles(Path.Combine(directory, "ExportedPackages")), "Synthetic operator",
            server => new RemoteExportedPackages(client, server));
        tools = new PackageTools(context, machines, log) { DefaultFolder = desktop, Now = () => At };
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

    private static List<string> Entries(string zip)
    {
        using var archive = ZipFile.OpenRead(zip);
        return archive.Entries.Select(e => e.FullName).Order(StringComparer.Ordinal).ToList();
    }

    [Fact]
    public async Task ServerNestAndFile_GoInOneZip_OnTheDesktopNamedAfterTheFirstNest()
    {
        await SaveAsync("N26-0001", null, Rectangle("1001 A01 PT01", 4), Rectangle("Test square", 3));
        var file = Path.Combine(factory.DirectoryPath, "N26-0002.nest");
        var nest = new Nest("N26-0002") { Units = Units.Inches, Thickness = 0.25, Material = new Material("Synthetic Steel", "Grade A") };
        var drawing = Rectangle("1001 A02 PT01", 6);
        nest.Drawings.Add(drawing);
        nest.Plates.Add(new Plate(48, 96) { Quantity = 1 });
        nest.Plates[0].Parts.Add(new Part(drawing));
        new OpenNest.IO.NestWriter(nest).Write(file);

        var result = await tools.ExportPackage(new[] { "n26-0001", file }, exclude: new[] { "test SQUARE" });

        var zip = Path.Combine(desktop, "N26-0001.zip");
        Assert.StartsWith($"Wrote {zip} (2 part(s), 2 piece(s)).", result);
        Assert.Contains("- N26-0002: 1 sheet(s)", result);
        Assert.DoesNotContain("INTERNAL", result);
        var entries = Entries(zip);
        Assert.Contains("Nest Reports/N26-0001.report.pdf", entries);
        Assert.Contains("Nest Reports/N26-0002.report.pdf", entries);
        Assert.Equal(new[] { "1001 A01 PT01.dxf", "1001 A02 PT01.dxf" },
            entries.Where(e => e.StartsWith("Parts/")).Select(e => e.Split('/')[^1]));
    }

    [Fact]
    public async Task HiddenNames_UseTheNeutralName_AndGiveTheInternalList()
    {
        await SaveAsync("N26-0003", n => n.Customer = "Acme", Rectangle("1001 A03 PT01", 4));

        var result = await tools.ExportPackage(new[] { "N26-0003" }, genericPartNames: true, replaceCustomer: "");

        Assert.StartsWith($"Wrote {Path.Combine(desktop, "RFQ1211.zip")} (", result);
        Assert.Contains("do not send: " + Path.Combine(desktop, "RFQ1211 Original Names - INTERNAL.xlsx"), result);
        Assert.Contains("- N26-0003 -> RFQ1211: 1 sheet(s)", result);
        Assert.Contains("- 1001 A03 PT01 -> RFQ1211-01: 1 | Synthetic Steel Grade A |", result);
        Assert.DoesNotContain(Entries(Path.Combine(desktop, "RFQ1211.zip")), e => e.Contains("1001") || e.Contains("N26"));

        Assert.Contains("File > Past Packages", result);
        var package = Assert.Single((await log.SearchAsync("rfq1211-01")).Packages);
        Assert.Equal(("RFQ1211", At, "Synthetic operator", ""),
            (package.Name, package.ExportedAt, package.ExportedBy, package.ReplacementCustomer));
        var part = Assert.Single(package.Parts);
        Assert.Equal(("1001 A03 PT01", "Acme", "N26-0003"), (part.OriginalName, part.Customer, part.Nests));

        // The second package of that name is a record of its own, with a warning.
        Assert.DoesNotContain("already used", result);
        result = await tools.ExportPackage(new[] { "N26-0003" }, genericPartNames: true, replaceCustomer: "", overwrite: true);
        Assert.Contains("RFQ1211 was already used", result);
        Assert.Equal(2, (await log.SearchAsync("")).Total);
    }

    [Fact]
    public async Task RealNames_AreNotRecorded()
    {
        await SaveAsync("N26-0005", null, Rectangle("1001 A05 PT01", 4));

        Assert.DoesNotContain("Past Packages", await tools.ExportPackage(new[] { "N26-0005" }));

        Assert.Empty((await log.SearchAsync("")).Packages);
    }

    [Fact]
    public async Task Refusals_WriteNothing()
    {
        await SaveAsync("N26-0004", null, Rectangle("1001 A04 PT01", 4));
        var one = new[] { "N26-0004" };

        Assert.StartsWith("Error: Give at least one nest", await tools.ExportPackage(Array.Empty<string>()));
        Assert.StartsWith("Error: No nest is named 'N26-9999'", await tools.ExportPackage(new[] { "N26-9999" }));
        Assert.StartsWith("Error: 'n26-0004' is named twice", await tools.ExportPackage(new[] { "N26-0004", "n26-0004" }));
        Assert.StartsWith("Error: Not in N26-0004: 1001 A04 PT99", await tools.ExportPackage(one, exclude: new[] { "1001 A04 PT99" }));
        Assert.StartsWith("Error: The folder", await tools.ExportPackage(one, folder: Path.Combine(desktop, "missing")));
        Assert.StartsWith("Error: No package was written", await tools.ExportPackage(one, name: "N26-0004", genericPartNames: true));
        Assert.Empty(Directory.GetFiles(desktop));

        var zip = Path.Combine(desktop, "N26-0004.zip");
        File.WriteAllText(zip, "mine");
        Assert.StartsWith("Error: Already there: " + zip, await tools.ExportPackage(one));
        Assert.Equal("mine", File.ReadAllText(zip));
        Assert.StartsWith("Wrote " + zip, await tools.ExportPackage(one, overwrite: true));
    }
}
