extern alias mcp;

using mcp::OpenNest.Mcp;
using mcp::OpenNest.Mcp.Database;
using mcp::OpenNest.Mcp.Tools;
using OpenNest.Data;
using OpenNest.IO;
using OpenNest.Shapes;

namespace OpenNest.Server.Tests;

/// <summary><c>insert_library_drawings</c> against the in-process server: what joins the session's nest, and that a refusal adds nothing.</summary>
public sealed class McpInsertLibraryDrawingsTests : IDisposable
{
    private readonly ServerFactory factory = new();
    private readonly HttpClient client;
    private readonly RemoteNestRepository nests;
    private readonly RemoteDrawingLibrary library;
    private readonly RemoteDrawingSetStore sets;
    private readonly NestSession session = new();
    private readonly SessionServerTools tools;

    public McpInsertLibraryDrawingsTests()
    {
        client = factory.CreateClient();
        var url = client.BaseAddress!.ToString();
        library = new RemoteDrawingLibrary(client, url);
        sets = new RemoteDrawingSetStore(client, url);
        nests = new RemoteNestRepository(client, url);
        tools = new SessionServerTools(session, new NestServerContext(url, library, sets, nests,
            _ => throw new InvalidOperationException("No new nests here."), () => "Rectangles", null, "Synthetic operator"));
        session.Nest.Units = Units.Inches;
    }

    public void Dispose()
    {
        nests.Dispose();
        sets.Dispose();
        library.Dispose();
        client.Dispose();
        factory.Dispose();
    }

    private async Task<DrawingLibraryRecord> StoreAsync(string name, string material = "Synthetic Steel",
        double thickness = 0.25, Units units = Units.Inches)
    {
        var drawing = new RectangleShape { Name = name, Length = 4, Width = 2 }.GetDrawing();
        return await library.UploadAsync(new DrawingLibraryRecord
        {
            Id = Guid.NewGuid(),
            Name = name,
            Customer = "Acme",
            MaterialName = material,
            MaterialGrade = "Grade A",
            Thickness = thickness,
            Units = units,
            CutType = CutType.Laser,
            SavedBy = "Synthetic operator",
        }, DrawingPackage.Write(drawing, units));
    }

    private static DrawingQuantityInput Line(string drawing, int quantity) => new() { Drawing = drawing, Quantity = quantity };

    [Fact]
    public async Task Drawings_JoinTheNest_WhichTakesTheFirstOnesMaterial()
    {
        var first = await StoreAsync("1001 A01 PT01");
        await StoreAsync("1001 A01 PT02", "Synthetic Aluminum", 0.5);

        var added = await tools.InsertLibraryDrawings(new[] { Line("1001 a01 pt01", 3), Line("1001 A01 PT02", 2) });

        Assert.StartsWith("Added 2 library drawing(s)", added);
        Assert.Contains("- 1001 A01 PT01 rev 1: 4 x 2 (X by Y), Synthetic Steel Grade A 0.25 in, 3 required", added);
        Assert.Contains("  Warning: library drawing '1001 A01 PT02' (Acme) revision 1 differs from this nest", added);
        Assert.Contains("it is now Synthetic Steel Grade A 0.25 in", added);
        var nest = session.Nest;
        Assert.Equal(("Synthetic Steel", "Grade A", 0.25), (nest.Material.Name, nest.Material.Grade, nest.Thickness));
        Assert.Equal(new[] { 3, 2 }, nest.Drawings.OrderBy(d => d.Name).Select(d => d.Quantity.Required));
        Assert.Equal(first.Id, session.GetDrawing("1001 A01 PT01").Library!.Id);

        // The same revision again adds to its quantity.
        var more = await tools.InsertLibraryDrawings(new[] { Line(first.Id.ToString(), 4) });
        Assert.Contains("4 more, 7 required", more);
        Assert.Contains("Nest material: Synthetic Steel Grade A 0.25 in", more);
        Assert.Equal(2, nest.Drawings.Count);
        Assert.StartsWith("Created 1001-88R revision 1.", await tools.SaveServerNest(name: "1001-88R"));
    }

    [Fact]
    public async Task OneRefusedDrawing_AddsNone()
    {
        await StoreAsync("1001 A01 PT01");
        await StoreAsync("1001 A01 PT02");
        await StoreAsync("1001 A01 PT03", units: Units.Millimeters);
        session.Nest.Drawings.Add(new RectangleShape { Name = "1001 A01 PT02", Length = 9, Width = 9 }.GetDrawing());

        await RefusesAsync("already has a drawing named '1001 A01 PT02'", Line("1001 A01 PT01", 1), Line("1001 A01 PT02", 1));
        await RefusesAsync("Converting units is not supported", Line("1001 A01 PT01", 1), Line("1001 A01 PT03", 1));
        await RefusesAsync("No library drawing is named '1001 A01 PT09'", Line("1001 A01 PT01", 1), Line("1001 A01 PT09", 1));
        await RefusesAsync("is listed twice", Line("1001 A01 PT01", 1), Line("1001 A01 PT01", 1));
        await RefusesAsync("quantity of '1001 A01 PT01' must be", Line("1001 A01 PT01", 0));
        await RefusesAsync("Give at least one library drawing");
    }

    private async Task RefusesAsync(string reason, params DrawingQuantityInput[] drawings)
    {
        var refused = await tools.InsertLibraryDrawings(drawings);

        Assert.StartsWith("Error: ", refused);
        Assert.Contains(reason, refused);
        Assert.EndsWith("Nothing was added.", refused);
        Assert.Equal("1001 A01 PT02", Assert.Single(session.Nest.Drawings).Name);
        Assert.Equal(0, session.Nest.Thickness);
    }
}
