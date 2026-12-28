extern alias mcp;

using System.Diagnostics;
using mcp::OpenNest.Mcp.Database;
using mcp::OpenNest.Mcp.Tools;
using OpenNest.Data;
using OpenNest.Data.MaterialLedger;
using OpenNest.Engine.Jobs;
using OpenNest.Engine.NestingEngines;
using OpenNest.Geometry;
using OpenNest.IO;
using OpenNest.Shapes;

namespace OpenNest.Server.Tests;

/// <summary>
/// Nesting on MaterialLedger stock and sheet sizes under one time limit: what a stage that runs
/// out of time leaves, what is kept in its place and which ledger codes stay taken. The ledger is a fake.
/// </summary>
public sealed class McpLedgerNestingTests
{
    /// <summary>Rectangles, except that a solve <c>endless</c> picks searches until it is stopped.</summary>
    private sealed class EndlessOn(Func<NestJob, bool> endless) : INestingEngine
    {
        public NestJobResult Solve(NestJob job, IProgress<NestJobProgress>? progress = null, CancellationToken token = default)
        {
            if (!endless(job))
                return NestingEngineRegistry.Create("Rectangles").Solve(job, progress, token);
            token.WaitHandle.WaitOne();
            throw new OperationCanceledException(token);
        }
    }

    private static bool IsLedgerJob(NestJob job) => LedgerStockMapper.IsLedgerId(job.Plates[0].Id);

    private static string Engine(Func<NestJob, bool> endless)
    {
        var name = "Synthetic-" + Guid.NewGuid();
        NestingEngineRegistry.Register(name, "endless on some solves", () => new EndlessOn(endless));
        return name;
    }

    /// <summary>One free 40x40 sheet, S-1, which holds one of the 30x30 parts.</summary>
    private static ReleaseLedgerStock OneSheetLedger() => new(
        (_, _, _, _) => Task.FromResult<LedgerStockResult>(new LedgerStockResult.Ok(Array.Empty<LedgerStockSpec>(),
        [
            new LedgerStockItem("S-1", 1, LedgerItemKinds.FullSheet, 40, 40, 1, LedgerItemShapes.Rectangular,
                "R1", "Rack 1", null, null, DateTime.UnixEpoch),
        ])),
        _ => Task.FromResult(LedgerCodesInUse.Known(Array.Empty<NestStockCodeUse>())));

    private static Nest ThreeParts()
    {
        var nest = new Nest("N26-0001") { Material = new Material("Synthetic Steel", "Grade A"), Thickness = 0.25 };
        nest.PlateDefaults.Size = new Size(48, 96);
        var drawing = new RectangleShape { Name = "SYN-A", Length = 30, Width = 30 }.GetDrawing();
        drawing.Quantity.Required = 3;
        nest.Drawings.Add(drawing);
        return nest;
    }

    /// <summary>A time limit two stages share, in seconds.</summary>
    private const double Shared = 6;

    /// <summary>
    /// Under two whole limits, so stages that each took their own would pass it, and far enough
    /// over one for a busy machine to stop a solve and finish.
    /// </summary>
    private const double SharedAtMost = 11;

    private static readonly Size[] TwoSizes = [new(48, 48), new(48, 96)];

    private static int Unplaced(Nest nest) => nest.Drawings.Sum(d => d.Quantity.Remaining);

    private static Task<SheetTrialOutcome> NestAsync(Nest nest, ReleaseLedgerStock? ledger, string engine, double seconds,
        params Size[] sizes) =>
        SheetSizeTrials.NestAsync(nest, sizes, ledger, engine, CancellationToken.None, TimeSpan.FromSeconds(seconds));

    [Fact]
    public async Task ALedgerStageThatTimesOut_LeavesTimeForThePlateDefaults_WithinOneLimit()
    {
        var nest = ThreeParts();
        var ledger = OneSheetLedger();
        var clock = Stopwatch.StartNew();

        var outcome = await NestAsync(nest, ledger, Engine(IsLedgerJob), Shared);

        Assert.True(outcome.Nested, outcome.Note);
        Assert.Equal(0, Unplaced(nest));
        Assert.All(nest.Plates, plate => Assert.Empty(plate.StockItemCodes));
        Assert.Empty(ledger.Taken);
        Assert.InRange(clock.Elapsed.TotalSeconds, 0, SharedAtMost);
    }

    [Fact]
    public async Task PlateDefaultsThatTimeOut_LeaveTheLedgerSheetKept_AndSaySo()
    {
        var nest = ThreeParts();
        var clock = Stopwatch.StartNew();

        var outcome = await NestAsync(
            nest, OneSheetLedger(), Engine(job => !IsLedgerJob(job)), Shared);

        Assert.True(outcome.Nested, outcome.Note);
        Assert.Equal((1, 2), (nest.Plates.Count, Unplaced(nest)));
        Assert.Equal(["S-1"], nest.Plates[0].StockItemCodes);
        Assert.Contains("time limit", outcome.Note);
        Assert.InRange(clock.Elapsed.TotalSeconds, 0, SharedAtMost);
    }

    [Fact]
    public async Task StagesThatBothTimeOut_ShareTheLimit()
    {
        var nest = ThreeParts();
        var clock = Stopwatch.StartNew();

        var outcome = await NestAsync(nest, OneSheetLedger(), Engine(_ => true), Shared);

        Assert.False(outcome.Nested);
        Assert.Empty(nest.Plates);
        Assert.InRange(clock.Elapsed.TotalSeconds, 4, SharedAtMost);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFinalSolveThatFindsNothing_KeepsTheBestTrialsLayout(bool withLedger)
    {
        var solves = 0;
        // Three trials: each size and both together. Only the solves after them never end.
        var engine = Engine(job => Interlocked.Increment(ref solves) > 3 && !IsLedgerJob(job));
        var ledger = withLedger ? OneSheetLedger() : null;
        var nest = ThreeParts();

        var outcome = await NestAsync(nest, ledger, engine, 4, TwoSizes);

        Assert.True(outcome.Nested, outcome.Note);
        Assert.Equal(0, Unplaced(nest));
        Assert.All(nest.Plates, plate => Assert.Empty(plate.StockItemCodes));
        Assert.Contains("trial", outcome.Note);
        // The sheet the discarded layout had taken is free for the next group.
        Assert.Empty(ledger?.Taken ?? new Dictionary<string, int>());
        Assert.All(nest.Plates.SelectMany(p => p.Parts), part => Assert.Same(nest.Drawings.Single(), part.BaseDrawing));
    }

    /// <summary>Rings whose holes take discs and angles: without a limit, choosing which part goes
    /// in which hole takes many times the limits used here.</summary>
    private static Nest PartsForCutouts(int rings, int inserts)
    {
        var nest = new Nest("N26-0001");
        nest.PlateDefaults.Size = new Size(48, 96);
        nest.PlateDefaults.PartSpacing = 0.25;
        Add(new RingShape { Name = "SYN-RING", OuterDiameter = 12, InnerDiameter = 9 }, rings);
        Add(new CircleShape { Name = "SYN-DISC", Diameter = 3 }, inserts);
        Add(new LShape { Name = "SYN-ANGLE", Width = 4, Height = 4, LegWidth = 1.5, LegHeight = 1.5 }, inserts);
        return nest;

        void Add(ShapeDefinition shape, int quantity)
        {
            var drawing = shape.GetDrawing();
            drawing.Quantity.Required = quantity;
            nest.Drawings.Add(drawing);
        }
    }

    [Fact]
    public async Task TheLimitCoversTheCutoutPrepass()
    {
        var nest = PartsForCutouts(8, 30);
        var clock = Stopwatch.StartNew();

        var outcome = await NestAsync(nest, null, Engine(_ => false), 2);

        Assert.True(outcome.Nested, outcome.Note);
        Assert.Equal(new[] { 8, 30, 30 }, nest.Drawings.Select(d => d.Quantity.Nested));
        // Unlimited this takes about 40 s, so the bound can be loose.
        Assert.InRange(clock.Elapsed.TotalSeconds, 0, 12);
    }

    [Fact]
    public async Task ATrialWhosePrepassRanOutOfTime_CanBePutOnTheNest()
    {
        var solves = 0;
        var engine = Engine(_ => Interlocked.Increment(ref solves) > 3);
        var nest = PartsForCutouts(4, 12);

        var outcome = await NestAsync(nest, null, engine, 4, TwoSizes);

        Assert.True(outcome.Nested, outcome.Note);
        Assert.Contains("trial", outcome.Note);
        Assert.Equal(new[] { 4, 12, 12 }, nest.Drawings.Select(d => d.Quantity.Nested));
    }

    [Fact]
    public async Task ARenestWhoseLedgerRunFallsShort_KeepsTheTrial()
    {
        var solves = 0;
        var engine = Engine(job => Interlocked.Increment(ref solves) > 3 && !IsLedgerJob(job));
        var ledger = OneSheetLedger();

        var (nest, outcome) = await SheetSizeTrials.NestCopyAsync(SheetSizeTrials.Write(ThreeParts()), null, TwoSizes,
            ledger, engine, CancellationToken.None, TimeSpan.FromSeconds(4));

        Assert.True(outcome.Nested, outcome.Note);
        Assert.Equal((0, 0), (Unplaced(nest), outcome.Chosen.Unplaced));
        Assert.Empty(ledger.Taken);
    }

    [Fact]
    public async Task MakeNests_ReportsAPartialLayout_WithItsCountsAndLedgerCodes()
    {
        using var factory = new ServerFactory();
        using var client = factory.CreateClient();
        var url = client.BaseAddress!.ToString();
        using var library = new RemoteDrawingLibrary(client, url);
        using var sets = new RemoteDrawingSetStore(client, url);
        using var nests = new RemoteNestRepository(client, url);
        var context = new NestServerContext(url, library, sets, nests, group =>
        {
            var nest = new Nest("N26-0001") { Units = group.Units };
            nest.PlateDefaults.Size = new Size(48, 96);
            return Task.FromResult(new OpenNest.Desktop.NewNest(nest, null));
        }, () => "Rectangles", _ => OneSheetLedger(), "Synthetic operator");
        await library.UploadAsync(new DrawingLibraryRecord
        {
            Id = Guid.NewGuid(),
            Name = "SYN-A",
            MaterialName = "Synthetic Steel",
            Thickness = 0.25,
            Units = Units.Inches,
            CutType = CutType.Laser,
        }, DrawingPackage.Write(new RectangleShape { Name = "SYN-A", Length = 30, Width = 30 }.GetDrawing(), Units.Inches));

        var made = await new ReleaseTools(context).MakeNests(drawings: [new DrawingQuantityInput { Drawing = "SYN-A", Quantity = 3 }],
            engine: Engine(job => !IsLedgerJob(job)), timeLimitSeconds: 3);

        Assert.DoesNotContain("No layout was kept", made);
        Assert.Contains("Partial layout", made);
        Assert.Contains("SYN-A: 1 placed, 2 unplaced", made);
        Assert.Contains("MaterialLedger codes on its plates: S-1", made);
        Assert.Equal(1, Assert.Single(await nests.ListAsync()).PlateCount);
        Assert.Equal("S-1", Assert.Single(await nests.GetStockCodesInUseAsync(Guid.Empty)).ItemCode);
    }
}
