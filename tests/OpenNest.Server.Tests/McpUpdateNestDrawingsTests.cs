extern alias mcp;

using mcp::OpenNest.Mcp;
using mcp::OpenNest.Mcp.Database;
using mcp::OpenNest.Mcp.Tools;
using OpenNest.Data;
using OpenNest.Geometry;
using OpenNest.IO;
using CutProgram = OpenNest.CNC.Program;

namespace OpenNest.Server.Tests;

/// <summary>
/// <c>update_server_nest_drawings</c> against the in-process server: the dry run that saves
/// nothing, the saved revision and its guards, what is skipped and why, and what the layout check
/// reports. The swap rules themselves are covered by <c>LibraryDrawingUpdateTests</c>.
/// </summary>
public sealed class McpUpdateNestDrawingsTests : IDisposable
{
    private const string First = "1001 A01 PT01";
    private const string Second = "1001 A01 PT02";

    private readonly ServerFactory factory = new();
    private readonly BeforeSaveHandler beforeSave = new();
    private readonly HttpClient client;
    private readonly string serverKey;
    private readonly RemoteNestRepository nests;
    private readonly RemoteDrawingLibrary library;
    private readonly RemoteDrawingSetStore sets;
    private readonly ServerNestTools tools;

    public McpUpdateNestDrawingsTests()
    {
        client = factory.CreateDefaultClient(beforeSave);
        var url = client.BaseAddress!.ToString();
        serverKey = url.TrimEnd('/'); // As library links store the address.
        library = new RemoteDrawingLibrary(client, url);
        sets = new RemoteDrawingSetStore(client, url);
        nests = new RemoteNestRepository(client, url);
        tools = new ServerNestTools(new NestServerContext(url, library, sets, nests,
            _ => throw new InvalidOperationException("No new nests here."), () => "Rectangles", null, "Synthetic operator"));
    }

    public void Dispose()
    {
        nests.Dispose();
        sets.Dispose();
        library.Dispose();
        client.Dispose();
        factory.Dispose();
    }

    /// <summary>Runs <see cref="Action"/> once, just before the next nest file is sent to the server.</summary>
    private sealed class BeforeSaveHandler : DelegatingHandler
    {
        public Func<Task>? Action { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Action is { } action && request.Method == HttpMethod.Put && request.RequestUri!.AbsolutePath.EndsWith("/file"))
            {
                Action = null;
                await action();
            }

            return await base.SendAsync(request, cancellationToken);
        }
    }

    /// <summary>A rectangle cut from its lower-left corner; left open, the layout check cannot read it.</summary>
    private static CutProgram Rectangle(double length, bool closed = true)
    {
        var program = new CutProgram();
        program.MoveTo(0, 0);
        program.LineTo(length, 0);
        program.LineTo(length, 2);
        program.LineTo(0, 2);
        if (closed)
            program.LineTo(0, 0);
        return program;
    }

    private static DrawingLibraryRecord Details(Guid id, string name) => new()
    {
        Id = id,
        Name = name,
        Customer = "Acme",
        MaterialName = "Synthetic Steel",
        MaterialGrade = "Grade A",
        Thickness = 0.25,
        Units = Units.Inches,
        CutType = CutType.Laser,
        SavedBy = "Synthetic operator",
    };

    /// <summary>Revision 1 in the library, 4 x 2, and the nest's copy of it.</summary>
    private async Task<Drawing> StoreAsync(string name)
    {
        var record = await library.UploadAsync(Details(Guid.NewGuid(), name),
            DrawingPackage.Write(new Drawing(name, Rectangle(4)), Units.Inches));
        return new Drawing(name, Rectangle(4))
        {
            Library = new DrawingLibraryLink(serverKey, record.Id, record.Revision, CutType.Laser, 0.25, "Synthetic Steel", "Grade A",
                Units.Inches, "", ""),
        };
    }

    private Task<DrawingLibraryRecord> ReviseAsync(Drawing drawing, CutProgram program) =>
        library.UpdatePackageAsync(drawing.Library!.Id, Details(drawing.Library.Id, drawing.Name),
            DrawingPackage.Write(new Drawing(drawing.Name, program), Units.Inches), drawing.Library.Revision);

    private static Plate NewPlate(params (Drawing Drawing, double X, double Y)[] parts)
    {
        var plate = new Plate(48, 96) { Quantity = 1, PartSpacing = 0.25, EdgeSpacing = new Spacing(0, 0) };
        foreach (var (drawing, x, y) in parts)
            plate.Parts.Add(new Part(drawing, new Vector(x, y)));
        return plate;
    }

    private async Task<NestRecord> SaveAsync(NestStatus status, Drawing[] drawings, params Plate[] plates)
    {
        var nest = new Nest("N26-0001")
        {
            Units = Units.Inches,
            Thickness = 0.25,
            Material = new Material("Synthetic Steel", "Grade A"),
            Status = status,
        };
        foreach (var drawing in drawings)
        {
            drawing.Quantity.Required = 5;
            nest.Drawings.Add(drawing);
        }

        foreach (var plate in plates)
            nest.Plates.Add(plate);
        var bytes = SheetSizeTrials.Write(nest);
        return await nests.UploadAsync(bytes, NestRecordFactory.FromNest(nest, Guid.NewGuid(), bytes.LongLength));
    }

    private async Task<Nest> ReadAsync(Guid id) => SheetSizeTrials.Read((await nests.GetFileAsync(id))!);

    private async Task AssertUntouchedAsync(NestRecord record, byte[] archive)
    {
        Assert.Equal(record.Revision, (await nests.GetMetadataAsync(record.Id))!.Revision);
        Assert.Equal(archive, await nests.GetFileAsync(record.Id));
    }

    [Fact]
    public async Task ByDefault_ReportsTheUpdateAndSavesNothing_ThenSavesOneRevisionWhenAsked()
    {
        var changed = await StoreAsync(First);
        var current = await StoreAsync(Second);
        var record = await SaveAsync(NestStatus.Draft, [changed, current],
            NewPlate((current, 1, 1)), NewPlate((changed, 1, 1), (current, 10, 1), (changed, 1, 10)));
        await ReviseAsync(changed, Rectangle(5));
        var archive = (await nests.GetFileAsync(record.Id))!;

        var dryRun = await tools.UpdateServerNestDrawings("n26-0001");

        Assert.StartsWith($"Dry run: nothing was saved. Call again with save: true and revision: {record.Revision}", dryRun);
        Assert.Contains($"- {First}: rev 1, latest 2, 2 nested | update", dryRun);
        Assert.Contains("  Warning: Its size changes from 4 x 2 to 5 x 2.", dryRun);
        Assert.Contains($"- {Second}: rev 1, latest 1, 2 nested | skipped: Already the latest revision", dryRun);
        Assert.Contains("Result on a copy of the nest:", dryRun);
        Assert.Contains("Replaced 2 placed parts on 1 plate.", dryRun);
        Assert.Contains("The layout check found no problems on those plates.", dryRun);
        Assert.DoesNotContain("Note: this nest is", dryRun);
        Assert.False(ToolErrorResults.IsErrorText(dryRun));
        await AssertUntouchedAsync(record, archive);

        var saved = await tools.UpdateServerNestDrawings(record.Id.ToString(), save: true, revision: record.Revision);

        Assert.StartsWith($"Saved N26-0001 revision {record.Revision + 1} (was {record.Revision}).", saved);
        Assert.Contains("The layout check found no problems on those plates.", saved);
        Assert.Equal(record.Revision + 1, (await nests.GetMetadataAsync(record.Id))!.Revision);
        var reread = await ReadAsync(record.Id);
        var drawing = reread.Drawings.Single(d => d.Name == First);
        Assert.Equal((2, 5, 2), (drawing.Library!.Revision, drawing.Quantity.Required, drawing.Quantity.Nested));
        Assert.Equal(1, reread.Drawings.Single(d => d.Name == Second).Library!.Revision);
        Assert.Equal(new[] { (First, 1.0, 1.0, 5.0), (Second, 10.0, 1.0, 4.0), (First, 1.0, 10.0, 5.0) },
            reread.Plates[1].Parts.Select(p => (p.BaseDrawing.Name, p.Location.X, p.Location.Y, p.BoundingBox.Length)));

        // The same call again finds nothing to do, saved or not.
        Assert.StartsWith($"Nothing to update; N26-0001 stays at revision {record.Revision + 1}.",
            await tools.UpdateServerNestDrawings("N26-0001", save: true));
        Assert.Equal(record.Revision + 1, (await nests.GetMetadataAsync(record.Id))!.Revision);
    }

    [Fact]
    public async Task OverlapsSpacingAndEdges_AreReportedPerPlate_InTheDryRunAndTheSave()
    {
        var drawing = await StoreAsync(First);
        var record = await SaveAsync(NestStatus.ToBeCut, [drawing],
            NewPlate((drawing, 1, 1)),
            NewPlate((drawing, 1, 1), (drawing, 5.5, 1), (drawing, 1, 20), (drawing, 6.1, 20), (drawing, 91.5, 40)));
        await ReviseAsync(drawing, Rectangle(5));
        const string finding = "- Plate 2: 1 pair of parts overlaps; 1 pair of parts is closer than the part spacing; 1 part is off the plate.";

        var dryRun = await tools.UpdateServerNestDrawings("N26-0001");

        Assert.Contains("The layout check needs your attention:", dryRun);
        Assert.Contains(finding, dryRun);
        Assert.DoesNotContain("- Plate 1:", dryRun);
        Assert.DoesNotContain("incomplete", dryRun);
        Assert.Contains("Note: this nest is To Be Cut, so its sheets may already be posted or cut", dryRun);

        var saved = await tools.UpdateServerNestDrawings("N26-0001", save: true);
        Assert.StartsWith($"Saved N26-0001 revision {record.Revision + 1}", saved);
        Assert.Contains(finding, saved);
    }

    [Fact]
    public async Task ACheckThatCouldNotReadAPart_IsReportedAsIncomplete_NeverAsClear()
    {
        var drawing = await StoreAsync(First);
        await SaveAsync(NestStatus.Draft, [drawing], NewPlate((drawing, 1, 1)));
        await ReviseAsync(drawing, Rectangle(4, closed: false));

        var dryRun = await tools.UpdateServerNestDrawings("N26-0001");

        Assert.Contains("- Plate 1: 1 part could not be checked.", dryRun);
        Assert.Contains("The check is incomplete on plate 1:", dryRun);
        Assert.DoesNotContain("no problems", dryRun);
    }

    [Fact]
    public async Task ASaveMadeSinceTheNestWasRead_RefusesTheUpdate()
    {
        var drawing = await StoreAsync(First);
        var record = await SaveAsync(NestStatus.Draft, [drawing], NewPlate((drawing, 1, 1)));
        await ReviseAsync(drawing, Rectangle(5));

        // Someone else saves between this call's read and its write.
        beforeSave.Action = async () => Assert.StartsWith("Saved", await tools.UpdateServerNest("N26-0001", notes: "Synthetic note"));
        var raced = await tools.UpdateServerNestDrawings("N26-0001", save: true, revision: record.Revision);

        Assert.StartsWith($"Error: Someone saved N26-0001 since revision {record.Revision} (now revision {record.Revision + 1}); nothing was changed.", raced);
        Assert.Null(beforeSave.Action);

        // A revision that is already old is refused before anything is worked out, dry run or not.
        foreach (var save in new[] { false, true })
            Assert.StartsWith($"Error: Someone saved N26-0001 since revision {record.Revision}",
                await tools.UpdateServerNestDrawings("N26-0001", save: save, revision: record.Revision));
        var now = (await nests.GetMetadataAsync(record.Id))!;
        Assert.Equal((record.Revision + 1, "Synthetic note"), (now.Revision, now.Comments));
        Assert.Equal(1, Assert.Single((await ReadAsync(record.Id)).Drawings).Library!.Revision);
    }

    [Fact]
    public async Task OnlyTheNamedDrawingsChange_AndEverySkippedOneSaysWhy()
    {
        var asked = await StoreAsync(First);
        var notAsked = await StoreAsync(Second);
        var archived = await StoreAsync("1001 A01 PT03");
        var local = new Drawing("1001 A01 PT04", Rectangle(4));
        var elsewhere = new Drawing("1001 A01 PT05", Rectangle(4))
        {
            Library = new DrawingLibraryLink("http://other.test:8090", Guid.NewGuid(), 3, CutType.Laser, 0.25, "Synthetic Steel",
                "Grade A", Units.Inches, "", ""),
        };
        var missing = new Drawing("1001 A01 PT06", Rectangle(4))
        {
            Library = new DrawingLibraryLink(serverKey, Guid.NewGuid(), 1, CutType.Laser, 0.25, "Synthetic Steel", "Grade A",
                Units.Inches, "", ""),
        };
        var record = await SaveAsync(NestStatus.Draft, [asked, notAsked, archived, local, elsewhere, missing],
            NewPlate((asked, 1, 1), (notAsked, 1, 10)));
        await ReviseAsync(asked, Rectangle(5));
        await ReviseAsync(notAsked, Rectangle(5));
        await library.ArchiveAsync(archived.Library!.Id, 1);
        var archive = (await nests.GetFileAsync(record.Id))!;

        var unknown = await tools.UpdateServerNestDrawings("N26-0001", [First, "1001 A01 PT99"], save: true);
        Assert.StartsWith("Error: N26-0001 has no drawing named '1001 A01 PT99'.", unknown);
        Assert.Contains($"Its drawings: {First}, {Second}", unknown);

        // Only drawings that cannot be updated: nothing to save, and not a failure.
        var skipped = await tools.UpdateServerNestDrawings("N26-0001", ["1001 A01 PT04"], save: true);
        Assert.StartsWith("Nothing to update; N26-0001 stays at revision", skipped);
        Assert.Contains("- 1001 A01 PT03: rev 1, latest 2, 0 nested | skipped: Archived in the library", skipped);
        Assert.Contains("- 1001 A01 PT04: rev (none), latest (unknown), 0 nested | skipped: Not from the library", skipped);
        Assert.Contains("- 1001 A01 PT05: rev 3, latest (unknown), 0 nested | skipped: From the drawing library on another server", skipped);
        Assert.Contains("- 1001 A01 PT06: rev 1, latest (unknown), 0 nested | skipped: No longer in the drawing library", skipped);
        await AssertUntouchedAsync(record, archive);

        var saved = await tools.UpdateServerNestDrawings("N26-0001", [First.ToLowerInvariant()], save: true);
        Assert.StartsWith("Saved", saved);
        Assert.Contains($"- {Second}: rev 1, latest 2, 1 nested | newer revision available, not asked for", saved);
        var reread = await ReadAsync(record.Id);
        Assert.Equal((2, 1), (reread.Drawings.Single(d => d.Name == First).Library!.Revision,
            reread.Drawings.Single(d => d.Name == Second).Library!.Revision));
    }

    [Fact]
    public async Task ADrawingWithNoPlacedParts_IsUpdatedWithNoPlateToCheck()
    {
        var drawing = await StoreAsync(First);
        await SaveAsync(NestStatus.Draft, [drawing]);
        await ReviseAsync(drawing, Rectangle(5));

        var dryRun = await tools.UpdateServerNestDrawings("N26-0001");

        Assert.Contains($"Updated '{First}' from revision 1 to 2.", dryRun);
        Assert.Contains("No placed part changed, so there was no plate to check.", dryRun);
    }

    [Fact]
    public async Task AnUnknownNest_OrNoNestServer_IsAnError()
    {
        Assert.StartsWith("Error: No nest is named 'N26-NOPE'", await tools.UpdateServerNestDrawings("N26-NOPE"));
        var offline = new ServerNestTools(NestServerContext.FromStorage(new NestStorageSettings()));
        Assert.StartsWith("Error: OpenNest is not in Database mode", await offline.UpdateServerNestDrawings("N26-0001"));
    }
}
