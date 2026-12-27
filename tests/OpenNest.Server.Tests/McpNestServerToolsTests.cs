extern alias mcp;

using mcp::OpenNest.Mcp;
using mcp::OpenNest.Mcp.Database;
using mcp::OpenNest.Mcp.Tools;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.Engine.Jobs;
using OpenNest.Geometry;
using OpenNest.IO;
using OpenNest.IO.Tests;
using OpenNest.Shapes;

namespace OpenNest.Server.Tests;

/// <summary>
/// The MCP nest server tools against the in-process server: sets made from library drawings
/// by name, a release planned and made into nested, server-named Draft nests on the best of
/// several sheet sizes, a merge into a draft, a guarded re-nest and undo.
/// </summary>
public sealed class McpNestServerToolsTests
{
    private sealed class Server : IDisposable
    {
        public Server()
        {
            Factory = new ServerFactory();
            Client = Factory.CreateClient();
            Url = Client.BaseAddress!.ToString();
            Library = new RemoteDrawingLibrary(Client, Url);
            Sets = new RemoteDrawingSetStore(Client, Url);
            Nests = new RemoteNestRepository(Client, Url);
            var directory = Path.Combine(Factory.DirectoryPath, "desktop");
            Directory.CreateDirectory(directory);
            var userSettings = Path.Combine(directory, "user-settings.json");
            Machines = new MachineSettingsSource(
                new SharedSettingsSource(() => new NestStorageSettings(), _ => throw new InvalidOperationException("File mode")),
                new MachineUserSettingsFile(userSettings), Path.Combine(directory, "Machines"),
                Path.Combine(directory, "defaults.json"), Path.Combine(directory, "clamps.json"),
                Path.Combine(directory, "grid.json"));
            var newNests = new NewNestSource(Machines, new NewNestUserSettingsFile(userSettings), () => Nests);
            Context = new NestServerContext(Url, Library, Sets, Nests, group => newNests.CreateAsync(group),
                () => "Rectangles", null, "Synthetic operator");
            DrawingTools = new LibraryDrawingTools(Context);
            SetTools = new DrawingSetTools(Context);
            ReleaseTools = new ReleaseTools(Context);
            NestTools = new ServerNestTools(Context);
            Input = new InputTools(Session, Context);
        }

        public ServerFactory Factory { get; }
        public MachineSettingsSource Machines { get; }
        public HttpClient Client { get; }
        public string Url { get; }
        public RemoteDrawingLibrary Library { get; }
        public RemoteDrawingSetStore Sets { get; }
        public RemoteNestRepository Nests { get; }
        public NestServerContext Context { get; }
        public NestSession Session { get; } = new();
        public LibraryDrawingTools DrawingTools { get; }
        public DrawingSetTools SetTools { get; }
        public ReleaseTools ReleaseTools { get; }
        public ServerNestTools NestTools { get; }
        public InputTools Input { get; }

        public async Task<DrawingLibraryRecord> StoreAsync(string name, double length, string material)
        {
            var drawing = new RectangleShape { Name = name, Length = length, Width = 2 }.GetDrawing();
            return await Library.UploadAsync(new DrawingLibraryRecord
            {
                Id = Guid.NewGuid(),
                Name = name,
                Customer = "Synthetic customer",
                MaterialName = material,
                MaterialGrade = "Grade A",
                Thickness = 0.25,
                Units = Units.Inches,
                CutType = CutType.Laser,
                SavedBy = "Synthetic operator",
            }, DrawingPackage.Write(drawing, Units.Inches));
        }

        public async Task<Nest> ReadAsync(Guid id)
        {
            using var stream = new MemoryStream((await Nests.GetFileAsync(id))!, writable: false);
            return new NestReader(stream).Read();
        }

        public void Dispose()
        {
            Nests.Dispose();
            Sets.Dispose();
            Library.Dispose();
            Client.Dispose();
            Factory.Dispose();
        }
    }

    private static DrawingQuantityInput Member(string drawing, int quantity) => new() { Drawing = drawing, Quantity = quantity };

    [Fact]
    public async Task Sets_AreMadeFromDrawingNames_AndSavedOverTheirCurrentRevision()
    {
        using var server = new Server();
        var a = await server.StoreAsync("SYN-A", 4, "Synthetic Steel");
        await server.StoreAsync("SYN-B", 5, "Synthetic Steel");

        var created = await server.SetTools.CreateSet("Synthetic kit", new[] { Member("syn-a", 3), Member("SYN-B", 1) },
            "Synthetic set customer", "Synthetic notes");
        Assert.StartsWith("Created set.", created);
        var set = (await server.Sets.QueryAsync(new DrawingSetQuery { Search = "Synthetic kit" })).Items.Single();
        Assert.Contains($"id {set.Id}", created);
        Assert.Contains("x3 SYN-A", created);

        Assert.StartsWith("Error: A set named 'Synthetic kit' already exists",
            await server.SetTools.CreateSet("synthetic kit", new[] { Member("SYN-A", 1) }));
        Assert.StartsWith("Error: No library drawing is named 'SYN-Z'",
            await server.SetTools.CreateSet("Other kit", new[] { Member("SYN-Z", 1) }));
        Assert.StartsWith("Error:", await server.SetTools.CreateSet("Other kit", new[] { Member("SYN-A", 1), Member(a.Id.ToString(), 2) }));

        var updated = await server.SetTools.UpdateSet("Synthetic kit", notes: "Changed notes",
            members: new[] { Member(a.Id.ToString(), 5) });
        Assert.StartsWith("Saved revision 2.", updated);
        var stored = (await server.Sets.GetAsync(set.Id))!;
        Assert.Equal(("Changed notes", "Synthetic set customer", 5), (stored.Notes, stored.Customer, stored.Members.Single().Quantity));

        Assert.Contains("- Notes: \"Synthetic notes\" -> \"Changed notes\"", updated);
        Assert.Contains("- Members: 2 (4 per kit) -> 1 (5 per kit)", updated);
        Assert.StartsWith("Nothing to change; 'Synthetic kit' stays at revision 2.",
            await server.SetTools.UpdateSet("synthetic kit", notes: "Changed notes", archived: false));
        Assert.Equal(2, (await server.Sets.GetAsync(set.Id))!.Revision);

        var archivedResult = await server.SetTools.UpdateSet(set.Id.ToString(), archived: true);
        Assert.StartsWith("Saved revision 3.", archivedResult);
        Assert.Contains("- Archived: no -> yes", archivedResult);
        Assert.True((await server.Sets.GetAsync(set.Id))!.Archived);
        Assert.StartsWith("Nothing to change; 'Synthetic kit' stays at revision 3 (archived).",
            await server.SetTools.UpdateSet("Synthetic kit", archived: true));
        Assert.StartsWith("Error: 'Synthetic kit' is archived; pass archived: false",
            await server.SetTools.UpdateSet("Synthetic kit", customer: "Acme"));
        Assert.Equal(3, (await server.Sets.GetAsync(set.Id))!.Revision);

        // Restoring and editing in one call: the restore comes first, since the server edits only a live set.
        var restored = await server.SetTools.UpdateSet("Synthetic kit", customer: "Acme", archived: false);
        Assert.StartsWith("Saved revision 5.", restored);
        Assert.Contains("- Customer: \"Synthetic set customer\" -> \"Acme\"", restored);
        Assert.Contains("- Archived: yes -> no", restored);
        var live = (await server.Sets.GetAsync(set.Id))!;
        Assert.Equal((false, "Acme", 5), (live.Archived, live.Customer, live.Members.Single().Quantity));

        // Editing and archiving in one call: the edit is saved, then archived.
        var both = await server.SetTools.UpdateSet("Synthetic kit", notes: "Archived notes", archived: true);
        Assert.StartsWith("Saved revision 7.", both);
        var final = (await server.Sets.GetAsync(set.Id))!;
        Assert.Equal((true, "Archived notes"), (final.Archived, final.Notes));
        Assert.StartsWith("Saved revision 8.", await server.SetTools.UpdateSet("Synthetic kit", archived: false));

        var found = await server.DrawingTools.SearchLibraryDrawings(search: "SYN", material: "Synthetic Steel");
        Assert.StartsWith("2 of 2 drawings", found);
        Assert.Contains("In 1 set(s):", await server.DrawingTools.GetLibraryDrawing("SYN-A"));
    }

    [Fact]
    public async Task MakeNests_ReleasesNestedServerNamedDrafts_MergesRenestsAndUndoes()
    {
        using var server = new Server();
        var a = await server.StoreAsync("SYN-A", 4, "Synthetic Steel");
        var b = await server.StoreAsync("SYN-B", 5, "Synthetic Steel");
        var c = await server.StoreAsync("SYN-C", 6, "Synthetic Aluminum");
        Assert.StartsWith("Created set.", await server.SetTools.CreateSet("Synthetic kit",
            new[] { Member("SYN-A", 3), Member("SYN-B", 1), Member("SYN-C", 2) }, "Synthetic set customer"));
        var kit = new[] { new ReleaseSetInput { Set = "Synthetic kit", Quantity = 2 } };
        var steelKey = SetReleasePlan.GroupKey(a);
        var aluminumKey = SetReleasePlan.GroupKey(c);

        var plan = await server.ReleaseTools.PlanRelease(kit);
        Assert.Contains($"Group {steelKey}: can be released", plan);
        Assert.Contains($"Group {aluminumKey}: can be released", plan);
        Assert.Contains("SYN-A x 6", plan);
        Assert.Contains("Drafts to merge into: none", plan);
        Assert.Empty((await server.Nests.ListAsync()));

        Assert.StartsWith("Error: Sheet size 'big'", await server.ReleaseTools.MakeNests(kit, sheetSizes: new[] { "big" }));
        Assert.StartsWith("Error: Unknown engine", await server.ReleaseTools.MakeNests(kit, engine: "No such engine"));
        Assert.Empty((await server.Nests.ListAsync()));

        var made = await server.ReleaseTools.MakeNests(kit, notes: "Synthetic job", sheetSizes: new[] { "12x12", "48x48" });
        var release = (await server.Sets.QueryReleasesAsync()).Items.Single();
        Assert.StartsWith($"Release {release.Id} recorded (2 nest(s)).", made);
        Assert.Equal("Synthetic job", release.Notes);
        Assert.Contains("Sheet sizes tried (chose ", made);
        var year = DateTime.Now.Year;
        var names = new HashSet<string>();
        foreach (var released in release.Nests)
        {
            var record = (await server.Nests.GetMetadataAsync(released.NestId))!;
            names.Add(record.Name);
            Assert.Equal(NestStatus.Draft, record.Status);
            Assert.Contains($"Nest {record.Name} | id {record.Id} | revision 1 | new", made);
            var nest = await server.ReadAsync(record.Id);
            Assert.NotEmpty(nest.Plates);
            Assert.All(nest.Drawings, d => Assert.Equal(0, d.Quantity.Remaining));
            Assert.All(nest.Plates, p => Assert.Contains(SheetSizes.Format(p.Size), new[] { "12x12", "48x48" }));
        }
        Assert.Equal(new HashSet<string> { NestNames.Format(year, 1), NestNames.Format(year, 2) }, names);
        var steelId = release.Nests.Single(n => n.MaterialName == "Synthetic Steel").NestId;
        var steelName = (await server.Nests.GetMetadataAsync(steelId))!.Name;

        // A drawing on its own merges into the steel draft, which the plan offers.
        Assert.Contains($"Drafts to merge into (optional): {steelName} id {steelId} rev 1",
            await server.ReleaseTools.PlanRelease(drawings: new[] { Member("SYN-A", 1) }));
        var merged = await server.ReleaseTools.MakeNests(drawings: new[] { Member("SYN-A", 1) },
            merge: new[] { new MergeInput { Group = steelKey, Draft = steelName } });
        Assert.Contains($"Nest {steelName} | id {steelId} | revision 2 | merged into revision 1", merged);
        Assert.Equal(7, (await server.ReadAsync(steelId)).Drawings.Single(d => d.Name == "SYN-A").Quantity.Required);
        var mergeRelease = (await server.Sets.QueryReleasesAsync(drawingId: a.Id)).Items.Single();

        // Too small a sheet leaves parts unplaced, so nothing is saved.
        var tooSmall = await server.NestTools.RenestServerNest(steelName, new[] { "3x3" });
        Assert.Contains("Not saved", tooSmall);
        Assert.Equal(2, (await server.Nests.GetMetadataAsync(steelId))!.Revision);
        Assert.Contains("Not saved (save=false)", await server.NestTools.RenestServerNest(steelId.ToString(), new[] { "48x48" }, save: false));
        Assert.Equal(2, (await server.Nests.GetMetadataAsync(steelId))!.Revision);

        var renested = await server.NestTools.RenestServerNest(steelName, new[] { "48x48" });
        Assert.Contains("Saved revision 3", renested);
        var resized = await server.ReadAsync(steelId);
        Assert.All(resized.Plates, p => Assert.Equal("48x48", SheetSizes.Format(p.Size)));
        Assert.All(resized.Drawings, d => Assert.Equal(0, d.Quantity.Remaining));
        Assert.Equal(NestStatus.Draft, resized.Status);
        var summary = await server.NestTools.GetServerNest(steelName);
        Assert.Contains("revision 3 | Draft", summary);
        Assert.Contains("SYN-A: 7 / 7", summary);
        Assert.Contains("SYN-B: 2 / 2", summary);
        var loaded = await server.Input.LoadNest(steelName);
        Assert.StartsWith($"Loaded nest: {steelName} | id {steelId} | revision 3 | Draft", loaded);
        Assert.Equal(steelName, server.Session.Nest.Name);
        Assert.All(server.Session.Nest.Plates, p => Assert.Equal("48x48", SheetSizes.Format(p.Size)));
        // The merged draft changed after the merge, so undo is refused until it is skipped.
        var refused = await server.ReleaseTools.UndoRelease(mergeRelease.Id.ToString());
        Assert.StartsWith("Error: nothing was undone", refused);
        Assert.Contains(steelId.ToString(), refused);
        Assert.StartsWith("Error:", await server.ReleaseTools.UndoRelease(release.Id.ToString()));
        var undone = await server.ReleaseTools.UndoRelease(release.Id.ToString(), new[] { steelId.ToString() });
        Assert.StartsWith("Undone.", undone);
        var aluminumId = release.Nests.Single(n => n.MaterialName == "Synthetic Aluminum").NestId;
        Assert.Null(await server.Nests.GetMetadataAsync(aluminumId));
        Assert.Equal(3, (await server.Nests.GetMetadataAsync(steelId))!.Revision);
        Assert.Contains("undo: Deleted", await server.ReleaseTools.GetRelease(release.Id.ToString()));
        _ = b;
    }

    [Fact]
    public async Task LoadNest_LoadsASavedNestByNameOrId_ReplacingTheSessionAndItsCuttingProposal()
    {
        using var server = new Server();
        await server.StoreAsync("SYN-A", 4, "Synthetic Steel");
        Assert.Contains("recorded (1 nest(s))",
            await server.ReleaseTools.MakeNests(drawings: new[] { Member("SYN-A", 2) }, sheetSizes: new[] { "48x48" }));
        var record = (await server.Nests.ListAsync()).Single();

        // The session holds another nest with a cutting plan waiting to be applied.
        var square = new RectangleShape { Name = "square", Length = 10, Width = 10 }.GetDrawing();
        var planned = new Plate(100, 100)
        {
            CuttingParameters = new CuttingParameters
            {
                ExternalLeadIn = new LineLeadIn { Length = 0.3, ApproachAngle = 45 },
                InternalLeadIn = new LineLeadIn { Length = 0.3, ApproachAngle = 45 },
                ExternalLeadOut = new NoLeadOut(),
                InternalLeadOut = new NoLeadOut(),
                PierceClearance = 0.05,
            },
        };
        planned.Parts.Add(new Part(square, new Vector(1, 1)));
        server.Session.Nest.Drawings.Add(square);
        server.Session.Nest.Plates.Add(planned);
        var cutting = new CuttingTools(server.Session);
        Assert.Contains("Call apply_cutting_plan to apply this plan", cutting.PlanCutting());

        var byName = await server.Input.LoadNest(record.Name.ToLowerInvariant());

        Assert.StartsWith($"Loaded nest: {record.Name} | id {record.Id} | revision {record.Revision} | Draft", byName);
        Assert.Contains("Replaced the session's previous nest: its 1 drawing(s) and 1 plate(s)", byName);
        Assert.Contains("Material: Synthetic Steel Grade A 0.25 in", byName);
        Assert.Contains(" | units Inches", byName);
        Assert.Contains("Plates: 1", byName);
        Assert.Contains("  Plate 0: 48x48, parts=2, utilization=", byName);
        Assert.Contains(", work area=", byName);
        Assert.Contains("Drawings: 1", byName);
        Assert.Contains("  SYN-A: bbox=2.00 x 4.00, required=2, nested=2", byName);
        var loaded = server.Session.Nest;
        Assert.Equal(record.Name, loaded.Name);
        Assert.Equal("SYN-A", Assert.Single(loaded.Drawings).Name);
        Assert.StartsWith("Error: no cutting plan to apply", cutting.ApplyCuttingPlan());
        Assert.False(planned.Parts[0].HasManualLeadIns);

        // A name no nest has changes nothing; an id loads the same nest again.
        Assert.StartsWith("Error: No nest is named 'N26-NOPE'", await server.Input.LoadNest("N26-NOPE"));
        Assert.Same(loaded, server.Session.Nest);
        var byId = await server.Input.LoadNest(record.Id.ToString());
        Assert.StartsWith($"Loaded nest: {record.Name} | id {record.Id} | revision {record.Revision} | Draft", byId);
        Assert.NotSame(loaded, server.Session.Nest);

        // A file is still read with a nest server set up, and both routes summarize alike after
        // the line that says where the nest came from.
        var file = Path.Combine(server.Factory.DirectoryPath, "desktop", "saved.nest");
        Assert.StartsWith("Saved nest", server.Input.SaveNest(file));
        var fromFile = await server.Input.LoadNest(file);
        Assert.StartsWith($"Loaded nest: {record.Name} | file {file}", fromFile);
        Assert.Equal(byId.Split('\n').Skip(1), fromFile.Split('\n').Skip(1));

        // Nothing went back to the server.
        Assert.Equal(record.Revision, (await server.Nests.GetMetadataAsync(record.Id))!.Revision);
    }

    private sealed class Notes : IProgress<ModelContextProtocol.ProgressNotificationValue>
    {
        private readonly List<string> messages = new();

        public string[] Messages
        {
            get
            {
                lock (messages)
                    return messages.ToArray();
            }
        }

        public void Report(ModelContextProtocol.ProgressNotificationValue value)
        {
            lock (messages)
                messages.Add(value.Message!);
        }
    }

    /// <summary>Searches until it is stopped and never finds a layout.</summary>
    private sealed class EndlessEngine : INestingEngine
    {
        public NestJobResult Solve(NestJob job, IProgress<NestJobProgress>? progress = null, CancellationToken token = default)
        {
            token.WaitHandle.WaitOne();
            throw new OperationCanceledException(token);
        }
    }

    [Fact]
    public async Task MakeNests_ReportsEachGroupsProgress_UnderATimeLimit()
    {
        using var server = new Server();
        await server.StoreAsync("SYN-A", 4, "Synthetic Steel");
        await server.StoreAsync("SYN-C", 6, "Synthetic Aluminum");
        var drawings = new[] { Member("SYN-A", 2), Member("SYN-C", 2) };
        var notes = new Notes();

        Assert.StartsWith("Error: timeLimitSeconds must be", await server.ReleaseTools.MakeNests(drawings: drawings, timeLimitSeconds: 0));
        Assert.Empty(await server.Nests.ListAsync());
        var made = await server.ReleaseTools.MakeNests(drawings: drawings, sheetSizes: new[] { "24x24", "48x48" },
            timeLimitSeconds: 60, progress: notes);

        Assert.Contains("recorded (2 nest(s))", made);
        Assert.DoesNotContain("No layout was kept", made);
        Assert.Contains(notes.Messages, m => m.Contains("(group 1 of 2), 24x24 (1 of 4)") && m.Contains("of 60 s"));
        Assert.Contains(notes.Messages, m => m.Contains("(group 2 of 2), ") && m.Contains("(4 of 4)"));
        Assert.Contains(notes.Messages, m => m.Contains("best plan 1 sheet(s)"));
    }

    [Fact]
    public async Task MakeNests_SavesAGroupWithNoLayoutByItsDeadline_AndSaysSo()
    {
        using var server = new Server();
        await server.StoreAsync("SYN-A", 4, "Synthetic Steel");
        await server.StoreAsync("SYN-C", 6, "Synthetic Aluminum");
        var engine = "Endless-" + Guid.NewGuid();
        NestingEngineRegistry.Register(engine, "never finds a layout", () => new EndlessEngine());

        var clock = System.Diagnostics.Stopwatch.StartNew();
        var made = await server.ReleaseTools.MakeNests(drawings: new[] { Member("SYN-A", 2), Member("SYN-C", 2) },
            engine: engine, timeLimitSeconds: 4);

        // The two groups share the limit; one each would take twice as long.
        Assert.InRange(clock.Elapsed.TotalSeconds, 3, 7.5);
        Assert.Contains("recorded (2 nest(s))", made);
        Assert.Equal(3, made.Split("No layout was kept within its share of the 4 s limit").Length);
        Assert.Contains("SYN-A x2", made);
        var saved = await server.Nests.ListAsync();
        Assert.Equal(2, saved.Count);
        Assert.All(saved, nest => Assert.Equal(0, nest.PlateCount));
    }

    [Fact]
    public async Task MakeNests_MergesIntoADraftItCannotReadInFull_OnlyWhenAccepted()
    {
        using var server = new Server();
        var drawing = await server.StoreAsync("SYN-A", 4, "Synthetic Steel");
        await server.ReleaseTools.MakeNests(drawings: new[] { Member("SYN-A", 1) });
        var draft = Assert.Single(await server.Nests.ListAsync());
        var good = (await server.Nests.GetFileAsync(draft.Id))!;
        var json = NestArchiveJson.NestJson(good);
        json["drawings"]![0]!["cutPins"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject());
        draft = await server.Nests.UpdateFileAsync(draft.Id, NestArchiveJson.ReplaceNestJson(good, json), draft, draft.Revision);
        var merge = new[] { new MergeInput { Group = SetReleasePlan.GroupKey(drawing), Draft = draft.Name } };

        var refused = await server.ReleaseTools.MakeNests(drawings: new[] { Member("SYN-A", 1) }, merge: merge);

        Assert.StartsWith($"Error: parts of {draft.Name} could not be read", refused);
        Assert.Equal(2, (await server.Nests.GetMetadataAsync(draft.Id))!.Revision);
        Assert.Contains("merged into revision 2", await server.ReleaseTools.MakeNests(drawings: new[] { Member("SYN-A", 1) },
            merge: merge, acceptReadWarnings: true));
    }

    [Fact]
    public async Task SearchServerNests_FiltersSortsAndPagesOnTheServer()
    {
        using var server = new Server();
        await SaveNestAsync(server, "N26-0001", "Acme", "1001-88R", "Synthetic Steel", "Grade A", 0.25, NestStatus.Draft);
        await SaveNestAsync(server, "N26-0002", "Acme", "1002-02", "Synthetic Steel", "", 0.5, NestStatus.ToBeCut);
        var other = await SaveNestAsync(server, "N26-0003", "", "", "Synthetic Aluminum", "", 0.25, NestStatus.Superseded);
        var tools = server.NestTools;

        var all = await tools.SearchServerNests(sort: "name", descending: false);
        Assert.StartsWith("3 of 3 nests (offset 0):", all);
        Assert.Equal(new[] { "N26-0001", "N26-0002", "N26-0003" },
            all.Split('\n').Skip(1).Where(l => l.Length > 0).Select(l => l.Substring(2, 8)));
        Assert.Contains($"- N26-0003 | id {other.Id} rev 1 | Superseded | customer (none) | job (none) | "
            + $"Synthetic Aluminum 0.25 in | 0 plate(s), 0 part(s) | saved {other.SavedAt:yyyy-MM-dd HH:mm}", all);

        Assert.StartsWith("1 of 1 nests", await tools.SearchServerNests("1001-88r"));
        Assert.StartsWith("2 of 2 nests", await tools.SearchServerNests("acme"));
        Assert.Contains("- N26-0002 |", await tools.SearchServerNests(status: "to be cut"));
        Assert.StartsWith("2 of 2 nests", await tools.SearchServerNests(hideSuperseded: true));
        Assert.StartsWith("1 of 1 nests", await tools.SearchServerNests(material: "synthetic steel", grade: "grade a", thickness: 0.25));
        Assert.StartsWith("2 of 2 nests", await tools.SearchServerNests(grade: ""));

        var second = await tools.SearchServerNests(sort: "Name", descending: false, offset: 1, limit: 1);
        Assert.StartsWith("1 of 3 nests (offset 1):", second);
        Assert.Contains("- N26-0002 |", second);

        Assert.StartsWith("Error: 'cut' is not a status", await tools.SearchServerNests(status: "cut"));
        Assert.StartsWith("Error: 'color' is not a column to sort by; use SavedAt", await tools.SearchServerNests(sort: "color"));
        Assert.StartsWith("Error: thickness must be", await tools.SearchServerNests(thickness: -1));
    }

    private static async Task<NestRecord> SaveNestAsync(Server server, string name, string customer, string job,
        string material, string grade, double thickness, NestStatus status)
    {
        var nest = new Nest(name)
        {
            Customer = customer,
            JobNumber = job,
            Material = new Material(material, grade),
            Thickness = thickness,
            Status = status,
        };
        var bytes = SheetSizeTrials.Write(nest);
        return await server.Nests.UploadAsync(bytes, NestRecordFactory.FromNest(nest, Guid.NewGuid(), bytes.LongLength));
    }

    [Fact]
    public async Task UpdateLibraryDrawing_SavesANewRevisionInTheLibrarySpelling_AndRefusesUnknownMaterials()
    {
        using var server = new Server();
        var a = await server.StoreAsync("SYN-A", 4, "Synthetic Steel");
        var stainless = await server.StoreAsync("SYN-S", 5, "Synthetic Stainless");
        await server.Library.UpdateMetadataAsync(stainless.Id, new DrawingLibraryRecord
        {
            Id = stainless.Id,
            Name = stainless.Name,
            Customer = stainless.Customer,
            MaterialName = stainless.MaterialName,
            MaterialGrade = "304",
            Thickness = 0.25,
            Units = Units.Inches,
            CutType = CutType.Laser,
            SavedBy = "Synthetic operator",
        }, stainless.Revision);

        Assert.StartsWith("Error: No library drawing uses the material 'Unobtanium'",
            await server.DrawingTools.UpdateLibraryDrawing("SYN-A", material: "Unobtanium"));
        Assert.StartsWith("Error: No library drawing of Synthetic Stainless uses the grade '316'",
            await server.DrawingTools.UpdateLibraryDrawing("SYN-A", material: "Synthetic Stainless", grade: "316"));
        Assert.StartsWith("Error: thickness", await server.DrawingTools.UpdateLibraryDrawing("SYN-A", thickness: 0));
        Assert.Equal(1, (await server.Library.GetAsync(a.Id))!.Revision);

        // Matched ignoring case and spacing, saved as the library spells it.
        var updated = await server.DrawingTools.UpdateLibraryDrawing("syn-a", material: "synthetic  STAINLESS", grade: "304", thickness: 0.135);
        Assert.StartsWith("Saved revision 2.", updated);
        var stored = (await server.Library.GetAsync(a.Id))!;
        Assert.Equal(("Synthetic Stainless", "304", 0.135, "Synthetic customer", "SYN-A"),
            (stored.MaterialName, stored.MaterialGrade, stored.Thickness, stored.Customer, stored.Name));
        Assert.Equal(a.PackageSha256, stored.PackageSha256);
        Assert.Contains("Was: SYN-A", updated);
        Assert.Contains("Synthetic Steel Grade A 0.25 in", updated);

        Assert.StartsWith("Nothing to change", await server.DrawingTools.UpdateLibraryDrawing(a.Id.ToString(), grade: "304"));
        Assert.StartsWith("Saved revision 3.", await server.DrawingTools.UpdateLibraryDrawing("SYN-A", notes: "Synthetic notes", customer: "Acme"));
        Assert.Equal(("Synthetic notes", "Acme"), ((await server.Library.GetAsync(a.Id))!.Notes, (await server.Library.GetAsync(a.Id))!.Customer));

        // A new material needs newMaterial; a duplicate of another drawing needs allowDuplicate.
        Assert.StartsWith("Saved revision 4.", await server.DrawingTools.UpdateLibraryDrawing("SYN-A", material: "Unobtanium", grade: "X1", newMaterial: true));
        var duplicate = await server.DrawingTools.UpdateLibraryDrawing("SYN-S", name: "SYN-A", customer: "Acme", material: "Unobtanium", grade: "X1", thickness: 0.135);
        Assert.StartsWith("Error: nothing was saved; other active library drawings", duplicate);
        Assert.Equal(2, (await server.Library.GetAsync(stainless.Id))!.Revision);
    }

    [Fact]
    public async Task AddLibraryDrawing_ImportsAFileIntoTheLibrary_AndGuardsItsName()
    {
        using var server = new Server();
        await server.StoreAsync("SYN-A", 4, "Synthetic Steel");
        var directory = Path.Combine(server.Factory.DirectoryPath, "files");
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, "SYN-FLANGE.svg");
        await File.WriteAllTextAsync(file, Svg(4, 2));

        Assert.StartsWith("Error: file not found", await server.DrawingTools.AddLibraryDrawing(Path.Combine(directory, "missing.dxf"), "Synthetic Steel", 0.5));
        Assert.StartsWith("Error: material is required", await server.DrawingTools.AddLibraryDrawing(file, thickness: 0.5));
        Assert.StartsWith("Error: thickness is required", await server.DrawingTools.AddLibraryDrawing(file, "Synthetic Steel"));
        Assert.StartsWith("Error: No library drawing uses the material 'Unobtanium'",
            await server.DrawingTools.AddLibraryDrawing(file, "Unobtanium", 0.5));

        // Named after the file, in the library's spelling, ready for plan_release.
        var added = await server.DrawingTools.AddLibraryDrawing(file, "synthetic STEEL", 0.5, grade: "grade a", customer: "Acme", notes: "Synthetic notes");
        Assert.StartsWith("Added a new library drawing.", added);
        Assert.DoesNotContain("Warning", added);
        Assert.Contains("Name: SYN-FLANGE", added);
        Assert.Contains("Revision: 1", added);
        Assert.Contains("Bounding box: 4 x 2 in (X by Y)", added);
        var stored = (await server.Library.QueryAsync(new DrawingLibraryQuery { Search = "SYN-FLANGE" })).Items.Single();
        Assert.Contains($"Id: {stored.Id}", added);
        Assert.Equal(("Synthetic Steel", "Grade A", 0.5, "Acme", "Synthetic notes", CutType.Laser, "Synthetic operator"),
            (stored.MaterialName, stored.MaterialGrade, stored.Thickness, stored.Customer, stored.Notes, stored.CutType, stored.SavedBy));
        Assert.Contains("can be released", await server.ReleaseTools.PlanRelease(
            drawings: new[] { new DrawingQuantityInput { Drawing = "SYN-FLANGE", Quantity = 2 } }));

        // The same name again is refused unless it revises that drawing or is allowed as a separate one.
        await File.WriteAllTextAsync(file, Svg(5, 2));
        var again = await server.DrawingTools.AddLibraryDrawing(file, "Synthetic Steel", 0.5);
        Assert.StartsWith("Error: nothing was saved; the library already has 1 active drawing(s) named 'SYN-FLANGE'", again);
        Assert.Contains($"id {stored.Id}", again);

        var revised = await server.DrawingTools.AddLibraryDrawing(file, revise: "SYN-FLANGE");
        Assert.StartsWith("Saved revision 2 of 'SYN-FLANGE'.", revised);
        Assert.Contains("Bounding box: 5 x 2 in (X by Y)", revised);
        var current = (await server.Library.GetAsync(stored.Id))!;
        Assert.Equal(("Synthetic Steel", "Grade A", 0.5, "Acme", "Synthetic notes"),
            (current.MaterialName, current.MaterialGrade, current.Thickness, current.Customer, current.Notes));
        Assert.NotEqual(stored.PackageSha256, current.PackageSha256);

        Assert.StartsWith("Added a new library drawing.", await server.DrawingTools.AddLibraryDrawing(file, "Synthetic Steel", 0.25,
            name: "SYN-FLANGE", allowDuplicate: true));
        Assert.Equal(2, (await server.Library.QueryAsync(new DrawingLibraryQuery { Search = "SYN-FLANGE" })).Total);
    }

    [Fact]
    public async Task AddLibraryDrawing_SaysAFileWasReadFromALayout_AndItsImportRowCarriesTheNote()
    {
        using var server = new Server();
        await server.StoreAsync("SYN-A", 4, "Synthetic Steel");
        var directory = Path.Combine(server.Factory.DirectoryPath, "files");
        Directory.CreateDirectory(directory);
        var note = OpenNest.IO.Tests.LayoutOnlyDxf.Note;
        var file = OpenNest.IO.Tests.LayoutOnlyDxf.Write(
            Path.Combine(directory, "SYN-PLATE.dxf"), 10, 4);

        var import = new LibraryFileImport(server.Library, server.Url, "Synthetic operator");
        var row = import.Read(file);

        Assert.Null(row.ImportError);
        Assert.Equal(note, Assert.Single(row.Warnings));
        Assert.Equal(note + " New library drawing.", row.Noted("New library drawing."));

        var added = await server.DrawingTools.AddLibraryDrawing(
            file, "synthetic STEEL", 0.5, grade: "grade a");

        Assert.StartsWith("Added a new library drawing.", added);
        Assert.Contains("  Warning: " + note, added);
        Assert.Contains("Name: SYN-PLATE", added);
    }

    [Fact]
    public async Task LibraryFileImport_PicksTheActionFromSameNames_AndRefusesWhatItCannotSave()
    {
        using var server = new Server();
        var directory = Path.Combine(server.Factory.DirectoryPath, "files");
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, "SYN-A.svg");
        await File.WriteAllTextAsync(file, Svg(4, 2));
        var import = new LibraryFileImport(server.Library, server.Url, "Synthetic operator");

        var row = import.Read(file);
        Assert.Equal("SYN-A", row.Name);
        Assert.Empty(row.Warnings);
        Assert.Equal("Skipped.", row.Noted("Skipped."));
        row.MaterialName = "Synthetic Steel";
        row.Thickness = 0.25;
        Assert.Equal("the library has not been checked for this name", import.GetError(row));
        await import.CheckNameAsync(row);
        Assert.Equal(LibraryImportAction.Add, row.Action);
        Assert.Null(import.GetError(row));

        var first = await server.StoreAsync("syn-a", 4, "Synthetic Steel");
        await import.CheckNameAsync(row);
        Assert.Equal(LibraryImportAction.Revise, row.Action);
        Assert.Equal(first.Id, row.SameName.Single().Id);

        await server.StoreAsync("SYN-A", 5, "Synthetic Steel");
        await server.StoreAsync("Syn-A", 5, "Synthetic Steel");
        await import.CheckNameAsync(row);
        Assert.Equal(LibraryImportAction.Skip, row.Action);
        Assert.Null(await import.SaveAsync(row));
        row.Action = LibraryImportAction.Revise;
        Assert.Null(await import.SaveAsync(row));
        Assert.StartsWith("3 library drawings are named", row.SaveError);
        row.Action = LibraryImportAction.Add;
        Assert.StartsWith("the library already has 3 active drawings", import.GetError(row));
        row.Action = LibraryImportAction.AddSeparate;
        Assert.Equal(DrawingLibrarySaveOutcome.Created, (await import.SaveAsync(row))!.Outcome);

        Assert.Equal("file not found", import.Read(Path.Combine(directory, "missing.dxf")).ImportError);
        var text = Path.Combine(directory, "notes.txt");
        await File.WriteAllTextAsync(text, "not a drawing");
        Assert.Equal("not a DXF, DWG or SVG file", import.Read(text).ImportError);
    }

    private static string Svg(double width, double height) =>
        $"<svg xmlns=\"http://www.w3.org/2000/svg\" width=\"{width}in\" height=\"{height}in\" viewBox=\"0 0 {width} {height}\">"
        + $"<rect x=\"0\" y=\"0\" width=\"{width}\" height=\"{height}\" fill=\"none\" stroke=\"black\"/></svg>";

    [Fact]
    public async Task UpdateServerNest_ChangesMaterialAsEditNestDoes_AndListsDrawingsThatDiffer()
    {
        using var server = new Server();
        await server.StoreAsync("SYN-A", 4, "Synthetic Steel");
        await server.StoreAsync("SYN-S", 5, "Synthetic Stainless");
        Assert.Contains("recorded (1 nest(s))", await server.ReleaseTools.MakeNests(drawings: new[] { Member("SYN-A", 2) }, nestAfterRelease: false));
        var record = (await server.Nests.ListAsync()).Single();
        var nest = await server.ReadAsync(record.Id);
        nest.ThicknessName = "Synthetic gauge";
        var bytes = SheetSizeTrials.Write(nest);
        record = await server.Nests.UpdateFileAsync(record.Id, bytes, NestRecordFactory.FromNest(nest, record.Id, bytes.LongLength), record.Revision);

        Assert.StartsWith("Error: Give a field to change", await server.NestTools.UpdateServerNest(record.Name));
        Assert.StartsWith("Error: No library drawing uses the material", await server.NestTools.UpdateServerNest(record.Name, material: "Unobtanium"));

        // Material and grade only: the thickness and its name stay.
        var updated = await server.NestTools.UpdateServerNest(record.Name, material: "synthetic stainless", grade: "grade a");
        Assert.StartsWith($"Saved {record.Name} revision {record.Revision + 1}", updated);
        Assert.Contains("Now: Synthetic Stainless Grade A 0.25 in (Synthetic gauge)", updated);
        Assert.Contains("- SYN-A: Synthetic Steel Grade A 0.25 in", updated);
        var saved = (await server.Nests.GetMetadataAsync(record.Id))!;
        Assert.Equal(("Synthetic Stainless", "Grade A", 0.25, "Synthetic gauge"), (saved.Material, saved.MaterialGrade, saved.Thickness, saved.ThicknessName));
        var reread = await server.ReadAsync(record.Id);
        Assert.Equal(("Synthetic Stainless", "Grade A", 0.25), (reread.Material.Name, reread.Material.Grade, reread.Thickness));
        Assert.Equal(2, reread.Drawings.Single(d => d.Name == "SYN-A").Quantity.Required);
        // The drawings the nest holds follow its material, which reports and packages group by.
        Assert.Contains("Drawings given the nest's material: 1 of 1 (SYN-A)", updated);
        Assert.All(reread.Drawings, d => Assert.Equal(("Synthetic Stainless", "Grade A"), (d.Material.Name, d.Material.Grade)));

        Assert.StartsWith("Nothing to change", await server.NestTools.UpdateServerNest(record.Id.ToString(), grade: "Grade A"));

        // A nest whose own material is right but whose drawings are not is repaired by the same call.
        var stale = await server.ReadAsync(record.Id);
        foreach (var drawing in stale.Drawings)
            drawing.Material = new Material("Synthetic Steel", "Grade A", drawing.Material.Density);
        var staleBytes = SheetSizeTrials.Write(stale);
        var staleRecord = await server.Nests.UpdateFileAsync(record.Id, staleBytes,
            NestRecordFactory.FromNest(stale, record.Id, staleBytes.LongLength), saved.Revision);
        var repaired = await server.NestTools.UpdateServerNest(record.Name, material: "Synthetic Stainless", grade: "Grade A");
        Assert.StartsWith($"Saved {record.Name} revision {staleRecord.Revision + 1}", repaired);
        Assert.Contains("Drawings given the nest's material: 1 of 1", repaired);
        Assert.All((await server.ReadAsync(record.Id)).Drawings, d => Assert.Equal("Synthetic Stainless", d.Material.Name));

        // A new thickness clears the old thickness name.
        Assert.Contains("Now: Synthetic Stainless Grade A 0.135 in", await server.NestTools.UpdateServerNest(record.Name, thickness: 0.135));
        saved = (await server.Nests.GetMetadataAsync(record.Id))!;
        Assert.Equal((0.135, ""), (saved.Thickness, saved.ThicknessName));
    }

    [Fact]
    public async Task UpdateServerNest_SetsStatus_SavingARevisionWhoseArchiveAndRecordAgree_AndRefusesConflicts()
    {
        using var server = new Server();
        await server.StoreAsync("SYN-A", 4, "Synthetic Steel");
        Assert.Contains("recorded (1 nest(s))", await server.ReleaseTools.MakeNests(drawings: new[] { Member("SYN-A", 2) }, nestAfterRelease: false));
        var record = (await server.Nests.ListAsync()).Single();
        Assert.Equal(NestStatus.Draft, record.Status);

        Assert.StartsWith("Error: 'cut' is not a status", await server.NestTools.UpdateServerNest(record.Name, status: "cut"));
        Assert.StartsWith("Error: '1' is not a status", await server.NestTools.UpdateServerNest(record.Name, status: "1"));
        Assert.StartsWith("Error: No nest is named", await server.NestTools.UpdateServerNest("N26-NOPE", status: "Quote"));

        // Friendly spellings read as the server's status names.
        var result = await server.NestTools.UpdateServerNest(record.Name, status: "to be cut");
        Assert.StartsWith($"Saved {record.Name} revision {record.Revision + 1}", result);
        Assert.Contains("- Status: Draft -> To Be Cut", result);
        Assert.DoesNotContain("Material", result);
        var saved = (await server.Nests.GetMetadataAsync(record.Id))!;
        Assert.Equal((record.Revision + 1, NestStatus.ToBeCut), (saved.Revision, saved.Status));
        var reread = await server.ReadAsync(record.Id);
        Assert.Equal(NestStatus.ToBeCut, reread.Status);
        Assert.Equal(record.Name, reread.Name);
        Assert.Equal(2, reread.Drawings.Single(d => d.Name == "SYN-A").Quantity.Required);

        Assert.StartsWith("Nothing to change", await server.NestTools.UpdateServerNest(record.Id.ToString(), status: "TOBECUT"));
        Assert.Equal(saved.Revision, (await server.Nests.GetMetadataAsync(record.Id))!.Revision);

        // A stale revision is refused and nothing is saved.
        var stale = await server.NestTools.UpdateServerNest(record.Name, status: "has_been_cut", notes: "Synthetic note", revision: record.Revision);
        Assert.StartsWith($"Error: Someone saved {record.Name} since revision {record.Revision} (now revision {saved.Revision})", stale);
        var unchanged = (await server.Nests.GetMetadataAsync(record.Id))!;
        Assert.Equal((saved.Revision, NestStatus.ToBeCut, ""), (unchanged.Revision, unchanged.Status, unchanged.Comments));
        Assert.Equal(NestStatus.ToBeCut, (await server.ReadAsync(record.Id)).Status);

        var cut = await server.NestTools.UpdateServerNest(record.Name, status: "Has-Been-Cut", revision: saved.Revision);
        Assert.Contains("- Status: To Be Cut -> Has Been Cut", cut);
        var final = (await server.Nests.GetMetadataAsync(record.Id))!;
        Assert.Equal((saved.Revision + 1, NestStatus.HasBeenCut), (final.Revision, final.Status));
        Assert.Equal(NestStatus.HasBeenCut, (await server.ReadAsync(record.Id)).Status);
    }

    [Fact]
    public async Task UpdateServerNest_MergedInto_MarksSupersededAndNotesTheOtherNest()
    {
        using var server = new Server();
        await server.StoreAsync("SYN-A", 4, "Synthetic Steel");
        await server.StoreAsync("SYN-B", 4, "Synthetic Stainless");
        await server.ReleaseTools.MakeNests(drawings: new[] { Member("SYN-A", 2), Member("SYN-B", 2) }, nestAfterRelease: false);
        var nests = (await server.Nests.ListAsync()).OrderBy(n => n.Name, StringComparer.Ordinal).ToList();
        Assert.Equal(2, nests.Count);
        var (merged, target) = (nests[0], nests[1]);

        Assert.StartsWith("Error: mergedInto marks the nest Superseded",
            await server.NestTools.UpdateServerNest(merged.Name, status: "Quote", mergedInto: target.Name));
        Assert.StartsWith("Error: mergedInto: No nest is named",
            await server.NestTools.UpdateServerNest(merged.Name, mergedInto: "N26-NOPE"));
        Assert.StartsWith("Error: mergedInto names this same nest",
            await server.NestTools.UpdateServerNest(merged.Name, mergedInto: merged.Id.ToString()));
        Assert.Equal(merged.Revision, (await server.Nests.GetMetadataAsync(merged.Id))!.Revision);

        var result = await server.NestTools.UpdateServerNest(merged.Name, notes: "Synthetic note", mergedInto: target.Name.ToLowerInvariant());
        Assert.Contains("- Status: Draft -> Superseded", result);
        var note = NestStatuses.MergedIntoNote(target.Name);
        var saved = (await server.Nests.GetMetadataAsync(merged.Id))!;
        Assert.Equal(NestStatus.Superseded, saved.Status);
        Assert.Equal("Synthetic note" + Environment.NewLine + note, saved.Comments);
        var reread = await server.ReadAsync(merged.Id);
        Assert.Equal((NestStatus.Superseded, saved.Comments), (reread.Status, reread.Notes));

        // Repeating it changes nothing; the target nest is left alone.
        Assert.StartsWith("Nothing to change", await server.NestTools.UpdateServerNest(merged.Name, mergedInto: target.Id.ToString()));
        Assert.Equal(NestStatus.Draft, (await server.Nests.GetMetadataAsync(target.Id))!.Status);

        // Superseded nests drop out of a list that hides them.
        var active = await server.Nests.QueryAsync(new NestQuery { HideSuperseded = true });
        Assert.Equal(target.Id, Assert.Single(active.Items).Id);
    }

    [Fact]
    public async Task UpdateServerNest_WritesNotesCustomerAndJobNumberToArchiveAndRecord_WithoutTouchingPlatesOrDrawings()
    {
        using var server = new Server();
        await server.StoreAsync("SYN-A", 4, "Synthetic Steel");
        Assert.Contains("recorded (1 nest(s))", await server.ReleaseTools.MakeNests(drawings: new[] { Member("SYN-A", 2) }, sheetSizes: new[] { "48x96" }));
        var record = (await server.Nests.ListAsync()).Single();
        // A stock code and a drawing whose material differs from the nest's: only a material change touches them.
        var nest = await server.ReadAsync(record.Id);
        Assert.Contains(nest.Plates, p => p.Parts.Count > 0);
        nest.Plates[0].StockItemCodes = ["SYN-SHEET-1"];
        foreach (var drawing in nest.Drawings)
            drawing.Material = new Material("Synthetic Other", "Grade B", drawing.Material.Density);
        var bytes = SheetSizeTrials.Write(nest);
        record = await server.Nests.UpdateFileAsync(record.Id, bytes, NestRecordFactory.FromNest(nest, record.Id, bytes.LongLength), record.Revision);

        const string notes = "Job 1001\nPO 2002-88\nSYN-A x2";
        var result = await server.NestTools.UpdateServerNest(record.Name, notes: notes, customer: " Acme ", jobNumber: "1001, 1002");
        Assert.StartsWith($"Saved {record.Name} revision {record.Revision + 1}", result);
        Assert.Contains("- Customer: ", result);
        Assert.Contains("-> \"Acme\"", result);
        Assert.Contains("- Job number:", result);
        Assert.Contains("-> \"1001, 1002\"", result);
        Assert.Contains("- Notes: (blank) -> \"Job 1001", result);
        Assert.DoesNotContain("Drawings given", result);

        var saved = (await server.Nests.GetMetadataAsync(record.Id))!;
        Assert.Equal((record.Revision + 1, notes, "Acme", "1001, 1002"), (saved.Revision, saved.Comments, saved.Customer, saved.JobNumber));
        Assert.Equal((record.Status, record.Name, record.Material, record.Thickness), (saved.Status, saved.Name, saved.Material, saved.Thickness));
        var reread = await server.ReadAsync(record.Id);
        Assert.Equal((notes, "Acme", "1001, 1002"), (reread.Notes, reread.Customer, reread.JobNumber));
        Assert.Equal(new[] { "SYN-SHEET-1" }, reread.Plates[0].StockItemCodes);
        Assert.All(reread.Drawings, d => Assert.Equal(("Synthetic Other", "Grade B"), (d.Material.Name, d.Material.Grade)));

        // Notes are echoed with their later lines indented, so a note line starting with "Error:"
        // never makes a saved change, or a later summary, read as a failed call.
        const string errorNote = "Recut 2 pcs\nError: first batch on the wrong gauge";
        var noted = await server.NestTools.UpdateServerNest(record.Name, notes: errorNote);
        Assert.StartsWith($"Saved {record.Name} revision {record.Revision + 2}", noted);
        Assert.Contains("\n  PO 2002-88\n  SYN-A x2\" -> \"Recut 2 pcs\n  Error: first batch on the wrong gauge\"", noted);
        Assert.False(ToolErrorResults.IsErrorText(noted));
        Assert.Equal(errorNote, (await server.Nests.GetMetadataAsync(record.Id))!.Comments);
        var summary = await server.NestTools.GetServerNest(record.Name);
        Assert.Contains("Comments: Recut 2 pcs\n  Error: first batch on the wrong gauge", summary);
        Assert.False(ToolErrorResults.IsErrorText(summary));

        // Clearing notes is a change too.
        Assert.Contains("- Notes: \"Recut 2 pcs", await server.NestTools.UpdateServerNest(record.Name, notes: ""));
        Assert.Equal("", (await server.Nests.GetMetadataAsync(record.Id))!.Comments);
        Assert.Equal("", (await server.ReadAsync(record.Id)).Notes);
    }

    [Fact]
    public async Task UpdateServerNest_ChangesStatusAndMaterialInOneRevision_AndSavesNothingWhenNothingDiffers()
    {
        using var server = new Server();
        await server.StoreAsync("SYN-A", 4, "Synthetic Steel");
        await server.StoreAsync("SYN-S", 5, "Synthetic Stainless");
        Assert.Contains("recorded (1 nest(s))", await server.ReleaseTools.MakeNests(drawings: new[] { Member("SYN-A", 2) }, nestAfterRelease: false));
        var record = (await server.Nests.ListAsync()).Single();

        var result = await server.NestTools.UpdateServerNest(record.Name, status: "To Be Cut", material: "Synthetic Stainless", notes: "PO 2002-88");
        Assert.StartsWith($"Saved {record.Name} revision {record.Revision + 1}", result);
        Assert.Contains("- Status: Draft -> To Be Cut", result);
        Assert.Contains("- Material: \"Synthetic Steel\" -> \"Synthetic Stainless\"", result);
        Assert.Contains("- Notes: (blank) -> \"PO 2002-88\"", result);
        Assert.Contains("Drawings given the nest's material: 1 of 1 (SYN-A)", result);
        var revisions = await server.Nests.GetRevisionsAsync(record.Id);
        Assert.Equal(record.Revision + 1, revisions.Items.Max(r => r.Revision));
        var saved = (await server.Nests.GetMetadataAsync(record.Id))!;
        Assert.Equal((record.Revision + 1, NestStatus.ToBeCut, "Synthetic Stainless", "PO 2002-88"),
            (saved.Revision, saved.Status, saved.Material, saved.Comments));
        var reread = await server.ReadAsync(record.Id);
        Assert.Equal((NestStatus.ToBeCut, "Synthetic Stainless", "PO 2002-88"), (reread.Status, reread.Material.Name, reread.Notes));

        // The same values again change nothing and save nothing.
        var same = await server.NestTools.UpdateServerNest(record.Id.ToString(), status: "tobecut", material: "synthetic stainless",
            notes: "PO 2002-88", customer: record.Customer, name: record.Name);
        Assert.StartsWith($"Nothing to change; {record.Name} stays at revision {saved.Revision}", same);
        Assert.Equal(saved.Revision, (await server.Nests.GetMetadataAsync(record.Id))!.Revision);
    }

    [Fact]
    public async Task UpdateServerNest_RenamesANest_AndRefusesANameAnotherNestHas()
    {
        using var server = new Server();
        await server.StoreAsync("SYN-A", 4, "Synthetic Steel");
        await server.StoreAsync("SYN-C", 6, "Synthetic Aluminum");
        Assert.Contains("recorded (2 nest(s))", await server.ReleaseTools.MakeNests(
            drawings: new[] { Member("SYN-A", 2), Member("SYN-C", 1) }, nestAfterRelease: false));
        var records = (await server.Nests.ListAsync()).OrderBy(n => n.Name, StringComparer.Ordinal).ToList();
        var (first, second) = (records[0], records[1]);

        Assert.Equal("Error: name cannot be blank.", await server.NestTools.UpdateServerNest(first.Name, name: "  "));
        Assert.Equal("Error: thickness must be a number greater than zero.", await server.NestTools.UpdateServerNest(first.Name, thickness: 0));
        Assert.Equal("Error: thickness must be a number greater than zero.",
            await server.NestTools.UpdateServerNest(first.Name, thickness: double.NaN));
        var clash = await server.NestTools.UpdateServerNest(first.Name, name: second.Name.ToLowerInvariant(), status: "Quote");
        Assert.StartsWith($"Error: Another nest is already named '{second.Name}' (id {second.Id})", clash);
        var unchanged = (await server.Nests.GetMetadataAsync(first.Id))!;
        Assert.Equal((first.Revision, first.Name, first.Status), (unchanged.Revision, unchanged.Name, unchanged.Status));

        var renamed = await server.NestTools.UpdateServerNest(first.Id.ToString(), name: " N26-0001 ");
        Assert.Contains($"- Name: \"{first.Name}\" -> \"N26-0001\"", renamed);
        Assert.Equal("N26-0001", (await server.Nests.GetMetadataAsync(first.Id))!.Name);
        Assert.Equal("N26-0001", (await server.ReadAsync(first.Id)).Name);
    }

    [Fact]
    public async Task EstimateSet_QuotesALibrarySet_AndWritesNothingToTheServer()
    {
        using var server = new Server();
        var a = await server.StoreAsync("SYN-A", 4, "Synthetic Steel");
        var b = await server.StoreAsync("SYN-B", 5, "Synthetic Steel");
        var c = await server.StoreAsync("SYN-C", 6, "Synthetic Aluminum");
        Assert.StartsWith("Created set.", await server.SetTools.CreateSet("Synthetic kit",
            new[] { Member("SYN-A", 3), Member("SYN-B", 1), Member("SYN-C", 2) }, "Synthetic set customer"));
        var set = (await server.Sets.QueryAsync(new DrawingSetQuery { Search = "Synthetic kit" })).Items.Single();
        var session = new mcp::OpenNest.Mcp.NestSession();
        var tools = new EstimateSetTools(session, server.Machines, null, server.Context);

        var result = await tools.EstimateSet(sets: new[] { new ReleaseSetInput { Set = "Synthetic kit", Quantity = 2 } },
            libraryDrawings: new[] { Member("SYN-C", 1) }, engine: "Rectangles", sheetSizes: new[] { "48x96" });

        using var json = System.Text.Json.JsonDocument.Parse(result);
        var root = json.RootElement;
        var groups = root.GetProperty("groups").EnumerateArray().ToList();
        Assert.Equal(new[] { SetReleasePlan.GroupKey(c), SetReleasePlan.GroupKey(a) }, groups.Select(g => g.GetProperty("key").GetString()));
        var placed = root.GetProperty("drawings").EnumerateArray()
            .ToDictionary(d => d.GetProperty("name").GetString()!, d => d.GetProperty("placed").GetInt32());
        Assert.Equal(new Dictionary<string, int> { ["SYN-A"] = 6, ["SYN-B"] = 2, ["SYN-C"] = 5 }, placed);
        Assert.Equal(0, root.GetProperty("totals").GetProperty("unplaced").GetInt32());

        // A quote is not a release: no nest saved, no release recorded, nothing numbered, nothing edited.
        Assert.Empty(await server.Nests.ListAsync());
        Assert.Empty((await server.Sets.QueryReleasesAsync()).Items);
        Assert.Equal(set.Revision, (await server.Sets.GetAsync(set.Id))!.Revision);
        foreach (var drawing in new[] { a, b, c })
            Assert.Equal(drawing.Revision, (await server.Library.GetAsync(drawing.Id))!.Revision);
        Assert.Equal(1, await server.Nests.AllocateNestNumberAsync(DateTime.Now.Year));
        Assert.Empty(session.AllDrawings());
    }

    [Fact]
    public async Task EstimateSet_TakesASetAsMakeNestsDoes_NotAsDrawingsOnTheirOwn()
    {
        using var server = new Server();
        // No material: Make Nests refuses its group, so it is not nested and its package is not read.
        await server.StoreAsync("SYN-D", 4, "");
        Assert.StartsWith("Created set.", await server.SetTools.CreateSet("Synthetic big kit", new[] { Member("SYN-D", 200) },
            "Synthetic set customer"));
        var tools = new EstimateSetTools(new mcp::OpenNest.Mcp.NestSession(), server.Machines, null, server.Context);

        // 200 in each of 1000 kits is 200,000: more than a drawing on its own may ask for, as in Make Nests.
        using var json = System.Text.Json.JsonDocument.Parse(await tools.EstimateSet(
            sets: new[] { new ReleaseSetInput { Set = "Synthetic big kit", Quantity = 1000 } }, engine: "Rectangles"));
        var root = json.RootElement;
        var drawing = Assert.Single(root.GetProperty("drawings").EnumerateArray());
        Assert.Equal((200_000, 0), (drawing.GetProperty("requested").GetInt32(), drawing.GetProperty("placed").GetInt32()));
        var group = Assert.Single(root.GetProperty("groups").EnumerateArray());
        Assert.Equal(SetReleasePlan.UnassignedKey, group.GetProperty("key").GetString());
        Assert.False(group.GetProperty("nested").GetBoolean());

        // Make Nests' own limit on kits, naming the set.
        Assert.StartsWith("Error: The quantity of set 'Synthetic big kit'", await tools.EstimateSet(
            sets: new[] { new ReleaseSetInput { Set = "Synthetic big kit", Quantity = 1001 } }, engine: "Rectangles"));
    }

    [Fact]
    public async Task MakeNests_RefusesEveryGroupWhenOneCannotBeReleased()
    {
        using var server = new Server();
        await server.StoreAsync("SYN-A", 4, "Synthetic Steel");
        var unassigned = await server.StoreAsync("SYN-U", 4, "");

        var result = await server.ReleaseTools.MakeNests(drawings: new[] { Member("SYN-A", 1), Member(unassigned.Id.ToString(), 1) });

        Assert.StartsWith("Error: nothing was released.", result);
        Assert.Contains("no material or thickness", result);
        Assert.Empty(await server.Nests.ListAsync());
        var partial = await server.ReleaseTools.MakeNests(drawings: new[] { Member("SYN-A", 1), Member(unassigned.Id.ToString(), 1) },
            skipRefusedGroups: true, nestAfterRelease: false);
        Assert.Contains("recorded (1 nest(s))", partial);
        Assert.Contains("not released:", partial);
        Assert.Single(await server.Nests.ListAsync());
    }

    [Fact]
    public void SheetSizes_ParseWidthByLength_AndRejectOthers()
    {
        var sizes = SheetSizes.Parse(new[] { "60x120", " 72 X 144 ", "60*120", "12.5x48" }, out var error);
        Assert.Null(error);
        Assert.Equal(new[] { "60x120", "72x144", "12.5x48" }, sizes.Select(SheetSizes.Format));
        foreach (var bad in new[] { "60", "0x10", "-1x5", "ax5", "1x2x3", "NaNx4" })
        {
            Assert.Null(SheetSizes.Parse(new[] { bad }, out error));
            Assert.Contains(bad, error);
        }
        Assert.Empty(SheetSizes.Parse(null, out _));
    }

    [Fact]
    public void SheetTrials_RankKeptThenUnplacedThenSheetsThenArea()
    {
        var choice = SheetChoice.Single(new Size(60, 120));
        SheetTrial Trial(bool kept, int unplaced, int sheets, double area) => new(choice, kept, unplaced, sheets, area, 0, "");
        var trials = new List<SheetTrial>
        {
            Trial(false, 0, 0, 0),
            Trial(true, 0, 3, 3 * 7200),
            Trial(true, 1, 1, 7200),
            Trial(true, 0, 1, 72 * 144),
            Trial(true, 0, 1, 7200),
        };
        trials.Sort(SheetTrial.Compare);
        Assert.Equal(new[] { (true, 0, 1, 7200.0), (true, 0, 1, 72 * 144.0), (true, 0, 3, 3 * 7200.0), (true, 1, 1, 7200.0), (false, 0, 0, 0.0) },
            trials.Select(t => (t.Kept, t.Unplaced, t.Sheets, t.SheetArea)));
    }

    [Fact]
    public async Task Tools_ReportWhenThereIsNoNestServer()
    {
        var context = NestServerContextWithoutServer();
        const string error = "Error: OpenNest is not in Database mode";
        Assert.StartsWith(error, await new LibraryDrawingTools(context).SearchLibraryDrawings());
        Assert.StartsWith(error, await new DrawingSetTools(context).SearchSets());
        Assert.StartsWith(error, await new ReleaseTools(context).GetRelease(Guid.NewGuid().ToString()));
        Assert.StartsWith(error, await new ServerNestTools(context).GetServerNest("N26-0001"));
        // load_nest still reads files, so its answer says a name is not one before giving the reason.
        Assert.StartsWith("Error: 'N26-0001' is not a .nest file path, and no saved nest can be read from the nest server: "
            + "OpenNest is not in Database mode", await new InputTools(new NestSession(), context).LoadNest("N26-0001"));
    }

    // File mode, as storage.json says when the desktop has no nest server.
    private static NestServerContext NestServerContextWithoutServer() => NestServerContext.FromStorage(new NestStorageSettings());
}
