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

        var outcome = await NestAsync(nest, ledger, Engine(IsLedgerJob), 3);

        Assert.True(outcome.Nested, outcome.Note);
        Assert.Equal(0, Unplaced(nest));
        Assert.All(nest.Plates, plate => Assert.Empty(plate.StockItemCodes));
        Assert.Empty(ledger.Taken);
        Assert.InRange(clock.Elapsed.TotalSeconds, 0, 3.9);
    }

    [Fact]
    public async Task PlateDefaultsThatTimeOut_LeaveTheLedgerSheetKept_AndSaySo()
    {
        var nest = ThreeParts();
        var clock = Stopwatch.StartNew();

        var outcome = await NestAsync(nest, OneSheetLedger(), Engine(job => !IsLedgerJob(job)), 3);

        Assert.True(outcome.Nested, outcome.Note);
        Assert.Equal((1, 2), (nest.Plates.Count, Unplaced(nest)));
        Assert.Equal(["S-1"], nest.Plates[0].StockItemCodes);
        Assert.Contains("time limit", outcome.Note);
        Assert.InRange(clock.Elapsed.TotalSeconds, 0, 3.9);
    }

    [Fact]
    public async Task StagesThatBothTimeOut_ShareTheLimit()
    {
        var nest = ThreeParts();
        var clock = Stopwatch.StartNew();

        var outcome = await NestAsync(nest, OneSheetLedger(), Engine(_ => true), 3);

        Assert.False(outcome.Nested);
        Assert.Empty(nest.Plates);
        Assert.InRange(clock.Elapsed.TotalSeconds, 2, 3.9);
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
