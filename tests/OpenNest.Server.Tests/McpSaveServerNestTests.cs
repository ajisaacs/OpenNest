extern alias mcp;

using System.Text.Json.Nodes;
using mcp::OpenNest.Mcp;
using mcp::OpenNest.Mcp.Database;
using mcp::OpenNest.Mcp.Tools;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Data;
using OpenNest.Data.MaterialLedger;
using OpenNest.Desktop;
using OpenNest.Geometry;
using OpenNest.IO;
using OpenNest.IO.Tests;
using OpenNest.Shapes;

namespace OpenNest.Server.Tests;

/// <summary>
/// <c>save_server_nest</c> against the in-process server: a loaded nest saved back as its next
/// revision, new nests and copies, every refusal, and saves whose reply was lost.
/// </summary>
public sealed class McpSaveServerNestTests : IDisposable
{
    private readonly ServerFactory factory = new();
    private readonly UnreliableHandler network = new();
    private readonly HttpClient client;
    private readonly RemoteNestRepository nests;
    private readonly RemoteDrawingLibrary library;
    private readonly RemoteDrawingSetStore sets;
    private readonly NestServerContext context;
    private readonly NestSession session = new();
    private readonly InputTools input;
    private readonly ServerNestTools serverTools;
    private readonly SessionServerTools tools;

    public McpSaveServerNestTests()
    {
        client = factory.CreateDefaultClient(network);
        var url = client.BaseAddress!.ToString();
        library = new RemoteDrawingLibrary(client, url);
        sets = new RemoteDrawingSetStore(client, url);
        nests = new RemoteNestRepository(client, url);
        context = new NestServerContext(url, library, sets, nests,
            _ => throw new InvalidOperationException("No new nests here."), () => "Rectangles", null, "Synthetic operator");
        input = new InputTools(session, context);
        serverTools = new ServerNestTools(context);
        tools = new SessionServerTools(session, context);
    }

    public void Dispose()
    {
        nests.Dispose();
        sets.Dispose();
        library.Dispose();
        client.Dispose();
        factory.Dispose();
    }

    /// <summary>Loses the reply of the next write the server stores, and can fail every read after it.</summary>
    private sealed class UnreliableHandler : DelegatingHandler
    {
        public bool LoseNextWrite { get; set; }

        public bool DropNextWrite { get; set; }

        public bool ThenGoOffline { get; set; }

        public bool Offline { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (Offline)
                throw new HttpRequestException("Synthetic outage.");
            var isSave = request.Content is MultipartFormDataContent;
            if (isSave && DropNextWrite)
            {
                DropNextWrite = false;
                Offline = ThenGoOffline;
                throw new HttpRequestException("Synthetic request lost.");
            }
            var response = await base.SendAsync(request, cancellationToken);
            if (!isSave || !LoseNextWrite)
                return response;
            LoseNextWrite = false;
            Offline = ThenGoOffline;
            response.Dispose();
            throw new HttpRequestException("Synthetic reply lost.");
        }
    }

    private static Nest TwoSquares(string? name = "N26-0001")
    {
        var nest = new Nest(name)
        {
            Units = Units.Inches,
            Thickness = 0.25,
            Material = new Material("Synthetic Steel", "Grade A"),
            Customer = "Acme",
            Status = NestStatus.Draft,
        };
        var square = new RectangleShape { Name = "1001 A01 PT01", Length = 10, Width = 10 }.GetDrawing();
        square.Quantity.Required = 2;
        nest.Drawings.Add(square);
        var plate = new Plate(48, 96)
        {
            Quantity = 1,
            CuttingParameters = new CuttingParameters
            {
                ExternalLeadIn = new LineLeadIn { Length = 0.3, ApproachAngle = 45 },
                InternalLeadIn = new LineLeadIn { Length = 0.3, ApproachAngle = 45 },
                ExternalLeadOut = new NoLeadOut(),
                InternalLeadOut = new NoLeadOut(),
                PierceClearance = 0.05,
            },
        };
        plate.Parts.Add(new Part(square, new Vector(1, 1)));
        plate.Parts.Add(new Part(square, new Vector(15, 1)));
        nest.Plates.Add(plate);
        return nest;
    }

    private async Task<NestRecord> StoreAsync(string name, NestStatus status = NestStatus.Draft)
    {
        var nest = TwoSquares(name);
        nest.Status = status;
        var bytes = SheetSizeTrials.Write(nest);
        return await nests.UploadAsync(bytes, NestRecordFactory.FromNest(nest, Guid.NewGuid(), bytes.LongLength));
    }

    private async Task<NestRecord> CurrentAsync(Guid id) => (await nests.GetMetadataAsync(id))!;

    [Fact]
    public async Task ALoadedNest_IsSavedAsItsNextRevision_WithItsCuttingPlan_AndCanBeSavedAgain()
    {
        var stored = await StoreAsync("N26-0001");
        await input.LoadNest("N26-0001");
        var cutting = new CuttingTools(session);
        Assert.Contains("Call apply_cutting_plan", cutting.PlanCutting());
        cutting.ApplyCuttingPlan();
        Assert.Equal(PlatePlanState.Ready, PlatePlanStatus.Of(session.Nest.Plates[0]).State);

        var saved = await tools.SaveServerNest(notes: "Planned");

        Assert.StartsWith("Saved N26-0001 revision 2 (was 1).", saved);
        Assert.Contains($"Id: {stored.Id} | Draft | Synthetic Steel Grade A 0.25 in", saved);
        Assert.Contains("Plates: 1, parts: 2", saved);
        Assert.Contains("  Plate 0: 48x96 x1, 2 part(s) each | Plan: ready", saved);
        Assert.Equal((2, "Planned", "Acme"), ((await CurrentAsync(stored.Id)).Revision,
            (await CurrentAsync(stored.Id)).Comments, (await CurrentAsync(stored.Id)).Customer));

        // The session stays on the revision it wrote, so the next change saves too.
        session.Nest.Plates[0].Parts.RemoveAt(1);
        Assert.StartsWith("Saved N26-0001 revision 3 (was 2).", await tools.SaveServerNest());
        Assert.Contains("Plate 0: 48x96, parts=1", await input.LoadNest("N26-0001"));
        Assert.Single(await nests.ListAsync());

        // The part left keeps the lead-ins the plan gave it.
        Assert.True(session.Nest.Plates[0].Parts[0].HasManualLeadIns);
    }

    [Fact]
    public async Task APostedProgram_NamesTheRevisionItCameFrom_AndSaysWhenTheNestWasEditedSince()
    {
        await StoreAsync("N26-0001");
        await input.LoadNest("N26-0001");
        var folder = Directory.CreateTempSubdirectory("post-source").FullName;
        try
        {
            var posts = Directory.CreateDirectory(Path.Combine(folder, "Posts")).FullName;
            File.Copy(typeof(SourcePost).Assembly.Location, Path.Combine(posts, "Fake.Posts.dll"));
            string Posted()
            {
                var cnc = Path.Combine(folder, "job.cnc");
                var answer = new OutputTools(session).PostNest(cnc, SourcePost.PostName, acknowledgeRisks: true,
                    overwrite: true, postsDir: posts);
                Assert.True(File.Exists(cnc), answer);
                return File.ReadAllText(cnc);
            }

            Assert.Contains(" REV 1 BY ", Posted());

            session.Nest.Plates[0].Parts.RemoveAt(1);
            Assert.Contains(" REV 1 EDITED BY ", Posted());

            Assert.StartsWith("Saved N26-0001 revision 2", await tools.SaveServerNest());
            Assert.Contains(" REV 2 BY ", Posted());
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Writes the source it was handed, and nothing else.</summary>
    public sealed class SourcePost : IPostProcessor, IPostProcessorSourceAware
    {
        public const string PostName = "Source Test Post";

        private PostSource? source;

        public string Name => PostName;

        public string Author => "Tests";

        public string Description => "Writes the source it was handed";

        public void UseSource(Nest nest, PostSource handed) => source = handed;

        public void Post(Nest nest, Stream outputStream) =>
            outputStream.Write(System.Text.Encoding.ASCII.GetBytes(source?.Comment ?? ""));

        public void Post(Nest nest, string outputFile)
        {
            using var stream = File.Create(outputFile);
            Post(nest, stream);
        }
    }

    [Fact]
    public async Task ANestSavedOnTheServerSinceItWasLoaded_IsNotOverwritten()
    {
        var stored = await StoreAsync("N26-0001");
        await input.LoadNest("N26-0001");
        Assert.StartsWith("Saved N26-0001 revision 2", await serverTools.UpdateServerNest("N26-0001", customer: "Acme West"));
        session.Nest.Plates[0].Parts.RemoveAt(1);

        for (var attempt = 0; attempt < 2; attempt++)
        {
            var refused = await tools.SaveServerNest(notes: "Mine");
            Assert.StartsWith("Error: N26-0001 was saved on the nest server since the session read revision 1 (now revision 2)", refused);
        }
        var current = await CurrentAsync(stored.Id);
        Assert.Equal((2, "Acme West", "", 2), (current.Revision, current.Customer, current.Comments, current.PartCount));
        Assert.Equal("", session.Nest.Notes);

        // The session's work can still be kept, or redone on the current revision.
        Assert.StartsWith("Created N26-0001 B revision 1.", await tools.SaveServerNest(name: "N26-0001 B", asNew: true));
        await input.LoadNest("N26-0001");
        Assert.StartsWith("Saved N26-0001 revision 3 (was 2).", await tools.SaveServerNest());
    }

    [Fact]
    public async Task ANewNest_GetsTheServersNextNumber_OrTheNameGiven()
    {
        session.Nest = TwoSquares(null);
        var expected = NestNames.Format(DateTime.Now.Year, 1);

        var created = await tools.SaveServerNest();

        Assert.StartsWith($"Created {expected} revision 1.", created);
        Assert.Equal(expected, session.Nest.Name);
        var record = Assert.Single(await nests.ListAsync());
        Assert.Contains($"Id: {record.Id}", created);
        Assert.StartsWith($"Saved {expected} revision 2 (was 1).", await tools.SaveServerNest());

        // A nest put into the session, as new_nest does, is not the one saved before.
        session.Nest = TwoSquares(null);
        Assert.StartsWith("Error: Another nest is already named", await tools.SaveServerNest(name: expected.ToLowerInvariant()));
        Assert.Null(session.Nest.Name);
        Assert.StartsWith("Created 1001-88R nest revision 1.", await tools.SaveServerNest(name: "1001-88R nest"));
        Assert.Equal(2, (await CurrentAsync(record.Id)).Revision);
        Assert.Equal(2, (await nests.ListAsync()).Count);
    }

    [Fact]
    public async Task ANestLoadedFromAFile_BecomesANewNest()
    {
        await StoreAsync("N26-0001");
        await input.LoadNest("N26-0001");
        var file = Path.Combine(factory.DirectoryPath, "copy.nest");
        Assert.StartsWith("Saved nest", input.SaveNest(file));
        await input.LoadNest(file);

        Assert.StartsWith("Error: Another nest is already named 'N26-0001'", await tools.SaveServerNest());
        Assert.StartsWith("Created N26-0002 revision 1.", await tools.SaveServerNest(name: "N26-0002"));
        Assert.Equal(2, (await nests.ListAsync()).Count);
    }

    [Fact]
    public async Task ANestThatHasBeenCut_IsReadOnlyUntilItsStatusChanges()
    {
        var stored = await StoreAsync("N26-0001", NestStatus.HasBeenCut);
        await input.LoadNest("N26-0001");

        var refused = await tools.SaveServerNest();

        Assert.StartsWith("Error: N26-0001 is Has Been Cut, so it is read-only.", refused);
        Assert.Contains("update_server_nest", refused);
        Assert.Equal(1, (await CurrentAsync(stored.Id)).Revision);
        await serverTools.UpdateServerNest("N26-0001", status: "Draft");
        await input.LoadNest("N26-0001");
        Assert.StartsWith("Saved N26-0001 revision 3 (was 2).", await tools.SaveServerNest());
    }

    [Fact]
    public async Task AsNew_LeavesTheOriginal_AndMovesTheSessionToTheCopy()
    {
        var stored = await StoreAsync("N26-0001");
        await input.LoadNest("N26-0001");

        Assert.StartsWith("Error: asNew needs a name", await tools.SaveServerNest(asNew: true));
        Assert.StartsWith("Error: Another nest is already named 'N26-0001'", await tools.SaveServerNest(name: "n26-0001", asNew: true));
        var created = await tools.SaveServerNest(name: "N26-0002", asNew: true);

        Assert.StartsWith("Created N26-0002 revision 1.", created);
        Assert.Contains($"(id {stored.Id}) is unchanged", created);
        Assert.Equal(("N26-0001", 1), ((await CurrentAsync(stored.Id)).Name, (await CurrentAsync(stored.Id)).Revision));
        Assert.StartsWith("Saved N26-0002 revision 2 (was 1).", await tools.SaveServerNest());
    }

    [Fact]
    public async Task AnIncompleteNest_IsRefused_AndSoIsABlankName()
    {
        Assert.StartsWith("Error: The session's nest has no drawings", await tools.SaveServerNest());
        session.Nest = TwoSquares();
        session.Nest.Thickness = 0;
        Assert.StartsWith("Error: The session's nest needs a material and a thickness", await tools.SaveServerNest());
        session.Nest = TwoSquares();
        session.Nest.Material = new Material();
        Assert.Contains("update_nest", await tools.SaveServerNest());
        Assert.Empty(await nests.ListAsync());

        await StoreAsync("N26-0001");
        await input.LoadNest("N26-0001");
        Assert.StartsWith("Error: name cannot be blank", await tools.SaveServerNest(name: " "));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ALostReply_IsLookedUpAtOnce(bool loaded)
    {
        await LoadOrMakeAsync(loaded);
        network.LoseNextWrite = true;

        var saved = await tools.SaveServerNest();

        Assert.StartsWith(loaded ? "Saved N26-0001 revision 2 (was 1)." : "Created N26-0001 revision 1.", saved);
        Assert.Single(await nests.ListAsync());
        Assert.StartsWith("Saved N26-0001 revision", await tools.SaveServerNest());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASaveThatCouldNotBeConfirmed_IsFoundByTheNextCall_WhichSavesNothingMore(bool loaded)
    {
        await LoadOrMakeAsync(loaded);
        network.LoseNextWrite = network.ThenGoOffline = true;
        Assert.StartsWith("Error: The nest server did not confirm the save", await tools.SaveServerNest(notes: "Sent"));
        Assert.StartsWith("Error: An earlier save was not confirmed", await tools.SaveServerNest());

        network.Offline = false;
        var found = await tools.SaveServerNest(notes: "Later");

        Assert.StartsWith("The earlier save, whose reply was lost, did reach the nest server: N26-0001", found);
        var record = Assert.Single(await nests.ListAsync());
        Assert.Equal((loaded ? 2 : 1, "Sent"), (record.Revision, record.Comments));
        Assert.StartsWith("Saved N26-0001 revision", await tools.SaveServerNest(notes: "Later"));
        Assert.Equal("Later", Assert.Single(await nests.ListAsync()).Comments);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ASaveThatNeverArrived_IsSentByTheNextCall(bool loaded)
    {
        await LoadOrMakeAsync(loaded);
        network.DropNextWrite = network.ThenGoOffline = true;
        Assert.StartsWith("Error: The nest server did not confirm the save", await tools.SaveServerNest(notes: "Lost"));

        network.Offline = false;
        Assert.StartsWith(loaded ? "Saved N26-0001 revision 2" : "Created N26-0001 revision 1.", await tools.SaveServerNest());
        Assert.Equal("", Assert.Single(await nests.ListAsync()).Comments);
    }

    [Fact]
    public async Task ACopyThatFailed_LeavesTheNestItCameFromSavable()
    {
        await LoadOrMakeAsync(loaded: true);
        network.DropNextWrite = true;
        Assert.StartsWith("Error: Nothing was saved.", await tools.SaveServerNest(name: "N26-0002", asNew: true));
        Assert.Equal("N26-0001", session.Nest.Name);

        Assert.StartsWith("Saved N26-0001 revision 2 (was 1).", await tools.SaveServerNest());
        Assert.Single(await nests.ListAsync());
    }

    /// <summary>A stored nest whose sheet is the ledger's SYN-1.</summary>
    private async Task<NestRecord> StoreCodedAsync(string name, NestStatus status = NestStatus.Draft)
    {
        var nest = TwoSquares(name);
        nest.Status = status;
        nest.Plates[0].StockItemCodes = ["SYN-1"];
        var bytes = SheetSizeTrials.Write(nest);
        return await nests.UploadAsync(bytes, NestRecordFactory.FromNest(nest, Guid.NewGuid(), bytes.LongLength));
    }

    private const string OtherNestsOnly =
        "Ledger codes checked on other nests only; the ledger was not checked: MaterialLedger unreachable (no answer).";

    private NestServerContext WithLedger(Func<Task<LedgerStockResult>> readStock) =>
        new(context.ServerUrl, library, sets, nests, _ => throw new InvalidOperationException("No new nests here."),
            () => "Rectangles", null, "Synthetic operator")
        {
            LedgerReaders = new LedgerReaders((_, _, _, _) => readStock(),
                (_, _) => Task.FromResult<LedgerHoldsResult>(new LedgerHoldsResult.Ok(Array.Empty<LedgerHold>()))),
        };

    private async Task<string[]> NestsHoldingAsync(string code) =>
        (await nests.GetStockCodesInUseAsync(Guid.Empty)).Where(use => use.ItemCode == code).Select(use => use.NestName).Order().ToArray();

    [Fact]
    public async Task ACopyOfANestOnALedgerSheet_IsRefused()
    {
        await StoreCodedAsync("N26-0001");
        await input.LoadNest("N26-0001");

        var refused = await tools.SaveServerNest(name: "N26-0002", asNew: true);

        Assert.StartsWith("Error:", refused);
        Assert.Contains("plate 0: SYN-1", refused);
        Assert.Contains("n nest N26-0001", refused);
        Assert.Contains("stockCodes", refused);
        Assert.Single(await nests.ListAsync());
        // The nest's own code is no conflict in a plain save.
        Assert.StartsWith("Saved N26-0001 revision 2", await tools.SaveServerNest());
    }

    [Fact]
    public async Task ASheetAnotherNestTookSinceTheLoad_IsRefused()
    {
        var stored = await StoreCodedAsync("N26-0001");
        await input.LoadNest("N26-0001");
        await StoreCodedAsync("N26-0002");

        var refused = await tools.SaveServerNest();

        Assert.StartsWith("Error:", refused);
        Assert.Contains("n nest N26-0002", refused);
        Assert.Equal(1, (await CurrentAsync(stored.Id)).Revision);
        Assert.Equal(["SYN-1"], session.Nest.Plates[0].StockItemCodes);
    }

    [Theory]
    [InlineData("keep", new[] { "N26-0001", "N26-0002" })]
    [InlineData("remove", new[] { "N26-0001" })]
    public async Task StockCodes_SaysWhatBecomesOfATakenSheet(string choice, string[] holders)
    {
        await StoreCodedAsync("N26-0001");
        await input.LoadNest("N26-0001");
        Assert.StartsWith("Error: unknown stockCodes", await tools.SaveServerNest(name: "N26-0002", asNew: true, stockCodes: "drop"));

        var created = await tools.SaveServerNest(name: "N26-0002", asNew: true, stockCodes: choice);

        Assert.StartsWith("Created N26-0002 revision 1.", created);
        Assert.Contains("- plate 0: SYN-1: On nest N26-0001", created);
        Assert.Equal(holders, await NestsHoldingAsync("SYN-1"));
        Assert.Equal(2, session.Nest.Plates[0].Parts.Count);
    }

    [Fact]
    public async Task ARemovedCode_ComesBackWhenTheSaveFails()
    {
        await StoreCodedAsync("N26-0001");
        await input.LoadNest("N26-0001");
        network.DropNextWrite = true;

        Assert.StartsWith("Error: Nothing was saved.", await tools.SaveServerNest(name: "N26-0002", asNew: true, stockCodes: "remove"));

        Assert.Equal(["SYN-1"], session.Nest.Plates[0].StockItemCodes);
    }

    [Fact]
    public async Task ACopyOfACutNest_DoesNotClaimTheSheetsItUsed()
    {
        await StoreCodedAsync("N26-0001", NestStatus.HasBeenCut);
        await input.LoadNest("N26-0001");

        Assert.Contains("SYN-1: On nest N26-0001 (Has Been Cut)", await tools.SaveServerNest(name: "N26-0002", asNew: true));
        Assert.StartsWith("Created", await tools.SaveServerNest(name: "N26-0002", asNew: true, stockCodes: "remove"));
        Assert.Empty(session.Nest.Plates[0].StockItemCodes);
    }

    [Theory]
    [InlineData(true, true, "Error: MaterialLedger stock codes", "Not free in MaterialLedger")]
    [InlineData(false, true, "Saved N26-0001 revision 2", "Note: " + OtherNestsOnly)]
    [InlineData(true, false, "Saved N26-0001 revision 2", "Plates: 1")]
    public async Task ASave_AsksAConfiguredLedger_WhichNeverBlocksWhenUnreachable(bool reachable, bool gone, string start, string says)
    {
        await StoreCodedAsync("N26-0001");
        await input.LoadNest("N26-0001");
        LedgerStockItem[] free = gone ? [] : [new LedgerStockItem("SYN-1", 1, LedgerItemKinds.FullSheet, 48, 96, 1,
            LedgerItemShapes.Rectangular, "R1", "Rack 1", null, null, DateTime.UnixEpoch)];
        LedgerStockResult stock = reachable
            ? new LedgerStockResult.Ok(Array.Empty<LedgerStockSpec>(), free)
            : new LedgerStockResult.Unreachable("no answer");
        using var withLedger = WithLedger(() => Task.FromResult(stock));

        var answer = await new SessionServerTools(session, withLedger).SaveServerNest();

        Assert.StartsWith(start, answer);
        Assert.Contains(says, answer);
    }

    [Theory]
    [InlineData(false, OtherNestsOnly)]
    [InlineData(true, "Ledger codes checked on other nests only; the ledger was not checked: refused.")]
    public async Task ACopyIsRefused_AlthoughTheLedgerCannotBeRead(bool throws, string says)
    {
        await StoreCodedAsync("N26-0001");
        await input.LoadNest("N26-0001");
        using var withLedger = WithLedger(() => throws
            ? throw new HttpRequestException("refused")
            : Task.FromResult<LedgerStockResult>(new LedgerStockResult.Unreachable("no answer")));

        var refused = await new SessionServerTools(session, withLedger).SaveServerNest(name: "N26-0002", asNew: true);

        Assert.StartsWith("Error: MaterialLedger stock codes", refused);
        Assert.Contains("- plate 0: SYN-1: On nest N26-0001", refused);
        Assert.Contains(says, refused);
        Assert.Equal(["N26-0001"], await NestsHoldingAsync("SYN-1"));
    }

    [Fact]
    public async Task WithNeitherTheLedgerNorTheOtherNests_NothingIsChecked()
    {
        var nest = new Nest("N26-0001") { Material = new Material("Synthetic Steel"), Thickness = 0.25 };
        nest.CreatePlate().StockItemCodes = ["SYN-1"];
        var ledger = new LedgerReaders(
            (_, _, _, _) => Task.FromResult<LedgerStockResult>(new LedgerStockResult.Unreachable("no answer")),
            (_, _) => Task.FromResult<LedgerHoldsResult>(new LedgerHoldsResult.Ok(Array.Empty<LedgerHold>())));

        var review = await LedgerCodeReview.RunAsync(nest, Guid.Empty, ledger,
            (_, _) => Task.FromResult(LedgerCodesInUse.Unknown("nests are saved as files")), CancellationToken.None);

        Assert.Empty(review.Conflicts);
        Assert.Equal("Ledger codes not re-checked: MaterialLedger unreachable (no answer)", review.Note);
    }

    [Fact]
    public async Task ACopyOfACutNest_StartsAsADraft_ThatCanBeSavedAgain()
    {
        var stored = await StoreAsync("N26-0001", NestStatus.HasBeenCut);
        await input.LoadNest("N26-0001");

        var created = await tools.SaveServerNest(name: "N26-0002", asNew: true);

        Assert.StartsWith("Created N26-0002 revision 1.", created);
        Assert.Contains("starts as Draft", created);
        Assert.Equal(NestStatus.HasBeenCut, (await CurrentAsync(stored.Id)).Status);
        Assert.StartsWith("Saved N26-0002 revision 2 (was 1).", await tools.SaveServerNest());
    }

    [Fact]
    public async Task ACutNestInTheSession_TakesNoNewDrawings()
    {
        await StoreAsync("N26-0001", NestStatus.HasBeenCut);
        await input.LoadNest("N26-0001");

        var answers = new[]
        {
            input.ImportDrawing(Path.Combine(factory.DirectoryPath, "part.dxf")),
            input.CreateDrawing("1001 A01 PT02", "rectangle"),
            await tools.InsertLibraryDrawings([new DrawingQuantityInput { Drawing = "1001 A01 PT03" }]),
        };

        Assert.All(answers, answer => Assert.StartsWith("Error: this nest Has Been Cut", answer));
        Assert.Single(session.Nest.Drawings);
    }

    /// <summary>A stored nest whose drawing holds a library link the reader cannot read.</summary>
    private async Task<(NestRecord Record, byte[] Archive)> StoreDamagedAsync(string name)
    {
        var nest = TwoSquares(name);
        var good = SheetSizeTrials.Write(nest);
        var json = NestArchiveJson.NestJson(good);
        json["drawings"]![0]!["library"] = new JsonObject { ["serverKey"] = "" };
        var archive = NestArchiveJson.ReplaceNestJson(good, json);
        return (await nests.UploadAsync(archive, NestRecordFactory.FromNest(nest, Guid.NewGuid(), archive.LongLength)), archive);
    }

    [Fact]
    public async Task ANestReadWithWarnings_IsNotSavedOverItsRecord_UnlessAccepted()
    {
        const string Lost = "Warning: Drawing '1001 A01 PT01': its drawing library link could not be read";
        var (stored, archive) = await StoreDamagedAsync("N26-0001");
        Assert.Contains(Lost, await input.LoadNest("N26-0001"));

        var refused = await tools.SaveServerNest();
        Assert.StartsWith("Error: parts of N26-0001 could not be read", refused);
        Assert.Contains(Lost, refused);
        Assert.Contains("acceptReadWarnings", refused);
        Assert.StartsWith("Error: parts of N26-0001", await serverTools.UpdateServerNest("N26-0001", customer: "Acme West"));
        Assert.StartsWith("Error: parts of N26-0001", await serverTools.UpdateServerNestDrawings("N26-0001", save: true));
        Assert.StartsWith("Error: parts of N26-0001", await serverTools.RenestServerNest("N26-0001"));
        Assert.Contains(Lost, await serverTools.RenestServerNest("N26-0001", save: false));
        Assert.Equal(archive, await nests.GetFileAsync(stored.Id));

        // A copy leaves the record as it is, and so needs no consent.
        Assert.StartsWith("Created N26-0002", await tools.SaveServerNest(name: "N26-0002", asNew: true));
        Assert.StartsWith("Saved N26-0002 revision 2", await tools.SaveServerNest());

        await input.LoadNest("N26-0001");
        Assert.StartsWith("Saved N26-0001 revision 2", await tools.SaveServerNest(acceptReadWarnings: true));
        Assert.StartsWith("Saved N26-0001 revision 3", await tools.SaveServerNest());
        Assert.DoesNotContain("Warning", await input.LoadNest("N26-0001"));
    }

    [Fact]
    public async Task AFileReadWithWarnings_ListsThem()
    {
        var (_, archive) = await StoreDamagedAsync("N26-0001");
        var file = Path.Combine(factory.DirectoryPath, "damaged.nest");
        await File.WriteAllBytesAsync(file, archive);

        Assert.Contains("Not everything could be read (1)", await input.LoadNest(file));
        Assert.StartsWith("Created N26-0002", await tools.SaveServerNest(name: "N26-0002"));
    }

    private async Task LoadOrMakeAsync(bool loaded)
    {
        if (!loaded)
        {
            session.Nest = TwoSquares();
            return;
        }
        await StoreAsync("N26-0001");
        await input.LoadNest("N26-0001");
    }
}
