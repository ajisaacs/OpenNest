using OpenNest.CNC;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Data;
using OpenNest.Desktop.Estimating;
using OpenNest.Engine.Jobs;
using OpenNest.Geometry;
using OpenNest.IO;

namespace OpenNest.Desktop.Tests.Estimating;

/// <summary>
/// The set estimate: Make Nests' grouping and Auto Nest on throwaway nests, then each nest's
/// estimate, with made-up drawings, machine and rates. Nothing is saved or changed.
/// </summary>
public class SetEstimateTests
{
    private const string Steel = "Mild Steel";
    private const string Aluminum = "Aluminum";

    private static readonly MachineConfig Laser = new()
    {
        Name = "Laser 1",
        Units = UnitSystem.Inches,
        Materials =
        {
            new MaterialConfig
            {
                Name = Steel,
                Grade = "A36",
                Density = 0.2836,
                Thicknesses = { new ThicknessConfig { Value = 0.25, PlateSizes = ["48x96", "60x120"] } },
            },
            new MaterialConfig
            {
                Name = Aluminum,
                Grade = "5052",
                Density = 0.097,
                Thicknesses = { new ThicknessConfig { Value = 0.125 } },
            },
        },
    };

    private static readonly ShopRates Rates = new()
    {
        Machines = { ["Laser 1"] = new MachineRate { HourlyRate = 100 } },
        Materials =
        {
            new MaterialPrice { Name = Steel, PricePerPound = 0.5 },
            new MaterialPrice { Name = Aluminum, PricePerPound = 2 },
        },
        MaterialMarkup = 1.25,
        SetupMinutes = 12,
    };

    private static readonly CutParameters Feeds = new()
    {
        Feedrate = 100,
        RapidTravelRate = 300,
        PierceTime = TimeSpan.FromSeconds(0.5),
        Units = Units.Inches,
    };

    private static CuttingParameters Leads() => new()
    {
        ExternalLeadIn = new LineLeadIn { Length = 0.3, ApproachAngle = 45 },
        InternalLeadIn = new LineLeadIn { Length = 0.3, ApproachAngle = 45 },
        ExternalLeadOut = new NoLeadOut(),
        InternalLeadOut = new NoLeadOut(),
        PierceClearance = 0.05,
    };

    private static SetEstimateOptions Options(IReadOnlyList<Size>? sizes = null) => new()
    {
        NestDefaults = new NestDefaults
        {
            Size = new Size(48, 96),
            PartSpacing = 0.25,
            EdgeSpacing = new Spacing(0.5, 0.5, 0.5, 0.5),
            MachineId = Laser.Id,
        },
        Machines = [Laser],
        EngineName = "Rectangles",
        SheetSizes = sizes,
        Estimate = new NestEstimateOptions { CutParameters = Feeds, CuttingParameters = Leads(), ShopRates = Rates },
    };

    private static Program Rectangle(double width, double height)
    {
        var program = new Program();
        program.MoveTo(0, 0);
        program.LineTo(0, height);
        program.LineTo(width, height);
        program.LineTo(width, 0);
        program.LineTo(0, 0);
        return program;
    }

    private static Drawing Part(string name, double width, double height, string material, string grade) =>
        new(name, Rectangle(width, height)) { Material = new Material(material, grade) };

    // Two steel parts, and an aluminum one known by its library link, as Make Nests would read it.
    private static List<SetEstimateItem> TwoMaterials()
    {
        var aluminum = Part("1001 A01 PT03", 8, 6, "", "");
        aluminum.Library = new DrawingLibraryLink("http://nest-server.test", Guid.NewGuid(), 2, CutType.Laser, 0.125,
            Aluminum, "5052", Units.Inches, "", "");
        return
        [
            new SetEstimateItem(Part("1001 A01 PT01", 10, 10, Steel, "A36"), 6) { Thickness = 0.25 },
            new SetEstimateItem(aluminum, 3),
            new SetEstimateItem(Part("1001 A01 PT02", 20, 10, Steel, "A36"), 4) { Thickness = 0.25 },
        ];
    }

    // Entry names and contents, not the archive bytes: each ZIP entry header stamps its write
    // time (2 s resolution), so identical saves straddling a tick differ byte for byte.
    private static string Saved(Drawing drawing)
    {
        var holder = new Nest("holder") { Units = Units.Inches };
        holder.Drawings.Add(drawing);
        using var zip = new System.IO.Compression.ZipArchive(
            new MemoryStream(NestSnapshot.Capture(holder).Bytes.ToArray()),
            System.IO.Compression.ZipArchiveMode.Read);
        var saved = new System.Text.StringBuilder();
        foreach (var entry in zip.Entries)
        {
            using var reader = new StreamReader(entry.Open());
            saved.Append(entry.FullName).Append('\n').Append(reader.ReadToEnd()).Append('\n');
        }
        return saved.ToString();
    }

    [Fact]
    public void Groups_UseSetReleasePlansKeys_AndEveryLineIsNestedPlannedAndPriced()
    {
        var items = TwoMaterials();
        var progress = new List<SetEstimateProgress>();

        var estimate = NestEstimator.EstimateSet(items, Options(), new SyncProgress(progress.Add));

        var steelKey = SetReleasePlan.GroupKey(new DrawingLibraryRecord
        {
            MaterialName = "mild steel",
            MaterialGrade = "A36",
            Thickness = 0.25,
            Units = Units.Inches,
            CutType = CutType.Laser,
        });
        var aluminumKey = SetReleasePlan.GroupKey(new DrawingLibraryRecord
        {
            MaterialName = Aluminum,
            MaterialGrade = "5052",
            Thickness = 0.125,
            Units = Units.Inches,
            CutType = CutType.Laser,
        });
        Assert.Equal([aluminumKey, steelKey], estimate.Groups.Select(g => g.Key));
        Assert.Equal([steelKey, aluminumKey, steelKey], estimate.Drawings.Select(d => d.GroupKey));
        Assert.Equal(items, estimate.Drawings.Select(d => d.Item));
        Assert.Equal(["1001 A01 PT01", "1001 A01 PT02"], estimate.Groups[1].Drawings.Select(d => d.Drawing.Name));

        Assert.True(estimate.IsComplete, string.Join("\n", estimate.Warnings));
        Assert.Empty(estimate.Warnings);
        Assert.All(estimate.Drawings, d => Assert.Equal(d.RequestedQuantity, d.PlacedQuantity));
        Assert.All(estimate.Drawings, d => Assert.True(d.TimePerPiece > TimeSpan.Zero));
        Assert.All(estimate.Drawings, d => Assert.True(d.CostPerPiece > 0));
        Assert.All(estimate.Drawings, d => Assert.True(d.SheetEquivalentsPerPiece > 0));
        foreach (var group in estimate.Groups)
        {
            Assert.Equal("Rectangles", group.EngineName);
            Assert.Equal(Laser.Name, group.Nest!.Machine!.Name);
            Assert.All(group.Estimate!.Plates, p => Assert.Equal(PlateEstimatePlan.PlannedForEstimate, p.Plan));
            Assert.Equal(group.Estimate.Sheets, group.Sheets);
        }
        Assert.Equal((int?)estimate.Groups.Sum(g => g.Sheets), estimate.Sheets);
        Assert.Equal(estimate.Groups.Aggregate(TimeSpan.Zero, (t, g) => t + g.Estimate!.Total), estimate.Total);
        Assert.Equal([0, 0, 1, 1], progress.Select(p => p.GroupIndex));
        Assert.Equal([SetEstimateStage.Nesting, SetEstimateStage.Estimating, SetEstimateStage.Nesting, SetEstimateStage.Estimating],
            progress.Select(p => p.Stage));
    }

    [Fact]
    public void GroupEstimates_AreNestEstimatorsOwn_AndPerPieceMoneyAddsUpToTheTotals()
    {
        var options = Options();
        var estimate = NestEstimator.EstimateSet(TwoMaterials(), options);

        foreach (var group in estimate.Groups)
        {
            // The returned nest is the one Auto Nest filled, unplanned: estimating it again agrees.
            var again = NestEstimator.Estimate(group.Nest!, options.Estimate! with { Machine = Laser });
            Assert.Equal(again.Total, group.Estimate!.Total);
            Assert.Equal(again.TotalCost!.Value, group.Estimate.TotalCost!.Value, 9);
            Assert.All(group.Nest!.Plates, p => Assert.Null(p.CuttingPlan));

            var lines = group.Drawings.Sum(d => d.CostPerPiece!.Value * d.PlacedQuantity);
            Assert.Equal(group.Estimate.TotalCost!.Value, lines, 6);
            Assert.Equal(group.Estimate.SheetsCost!.Value * Rates.MaterialMarkup, group.Estimate.MaterialCost!.Value, 6);
            Assert.Equal(group.Sheets, group.Drawings.Sum(d => d.SheetEquivalents), 6);
        }
        Assert.Equal(estimate.Groups.Sum(g => g.Estimate!.TotalCost!.Value), estimate.TotalCost!.Value, 9);
        Assert.Equal(estimate.Drawings.Sum(d => d.CostPerPiece!.Value * d.RequestedQuantity), estimate.TotalCost.Value, 6);
    }

    [Fact]
    public void NothingIsSavedOrChanged_TheInputDrawingsAreCopied()
    {
        var items = TwoMaterials();
        var before = items.Select(i => Saved(i.Drawing)).ToList();
        var materials = items.Select(i => i.Drawing.Material).ToList();

        var estimate = NestEstimator.EstimateSet(items, Options());

        Assert.Equal(before, items.Select(i => Saved(i.Drawing)));
        Assert.All(items, i => Assert.Equal((0, 0), (i.Drawing.Quantity.Required, i.Drawing.Quantity.Nested)));
        Assert.Equal(materials, items.Select(i => i.Drawing.Material));
        var nested = estimate.Groups.SelectMany(g => g.Nest!.Drawings).ToList();
        Assert.Equal(3, nested.Count);
        Assert.DoesNotContain(nested, d => items.Any(i => ReferenceEquals(i.Drawing, d)));
        Assert.DoesNotContain(estimate.Groups.SelectMany(g => g.Nest!.Plates).SelectMany(p => p.Parts),
            part => items.Any(i => ReferenceEquals(i.Drawing, part.BaseDrawing)));
        // A quote is not a release: no MaterialLedger codes, no server name, nothing to save to.
        Assert.All(estimate.Groups, g => Assert.Equal(NestStatus.Quote, g.Nest!.Status));
        Assert.All(estimate.Groups.SelectMany(g => g.Nest!.Plates), p => Assert.Empty(p.StockItemCodes));
    }

    [Fact]
    public void UnplacedParts_AndRefusedLines_MakeTheEstimateIncomplete()
    {
        var huge = Part("1001 A01 PT04", 70, 70, Steel, "A36");
        var unassigned = Part("1001 A01 PT05", 5, 5, Steel, "A36");
        var items = new List<SetEstimateItem>
        {
            new(Part("1001 A01 PT01", 10, 10, Steel, "A36"), 2) { Thickness = 0.25 },
            new(huge, 2) { Thickness = 0.25 },
            new(unassigned, 3),
        };

        var estimate = NestEstimator.EstimateSet(items, Options([new Size(48, 96)]));

        Assert.False(estimate.IsComplete);
        Assert.Equal(5, estimate.UnplacedQuantity);
        var steel = estimate.Groups[0];
        Assert.False(steel.IsComplete);
        Assert.Equal((2, 0, 2), (estimate.Drawings[1].RequestedQuantity, estimate.Drawings[1].PlacedQuantity,
            estimate.Drawings[1].UnplacedQuantity));
        Assert.Equal(2, estimate.Drawings[0].PlacedQuantity);
        Assert.All(steel.Nest!.Plates, p => Assert.Equal(new Size(48, 96), p.Size));

        var refused = estimate.Groups[1];
        Assert.Equal(SetReleasePlan.UnassignedKey, refused.Key);
        Assert.NotEmpty(refused.Refusal);
        Assert.Null(refused.Nest);
        Assert.Equal(3, estimate.Drawings[2].UnplacedQuantity);
        Assert.Null(estimate.Drawings[2].CostPerPiece);
        Assert.Null(estimate.TotalCost);
        Assert.Null(estimate.Total);
        Assert.Null(estimate.Sheets);
        Assert.False(refused.IsNested);
        Assert.Contains(estimate.Warnings, w => w.Contains("1001 A01 PT04: 2 of 2 required not placed."));
        Assert.Contains(estimate.Warnings, w => w.StartsWith("No material or thickness: not nested"));
    }

    [Fact]
    public void Stock_IsTheMachinesPlateSizesByDefault_AndExplicitSizesWin()
    {
        var items = new List<SetEstimateItem> { new(Part("1001 A01 PT01", 50, 50, Steel, "A36"), 2) { Thickness = 0.25 } };

        var machineSizes = NestEstimator.EstimateSet(items, Options());
        var group = Assert.Single(machineSizes.Groups);
        Assert.Equal(2, group.Nest!.PlateOptions.Count);
        Assert.All(group.Nest.Plates, p => Assert.Equal(new Size(60, 120), p.Size));

        var sizes = new Dictionary<string, IReadOnlyList<Size>> { [group.Key] = [new Size(60, 60)] };
        var given = NestEstimator.EstimateSet(items, Options([new Size(48, 96)]) with { GroupSheetSizes = sizes });
        Assert.Empty(given.Groups[0].Nest!.PlateOptions);
        Assert.All(given.Groups[0].Nest!.Plates, p => Assert.Equal(new Size(60, 60), p.Size));
        Assert.Equal(2, given.Groups[0].Sheets);
    }

    [Fact]
    public void ATimeLimit_IsAccepted_AndInvalidInputIsRefused()
    {
        var items = TwoMaterials();
        var limited = NestEstimator.EstimateSet(items, Options() with { TimeLimit = TimeSpan.FromSeconds(20) });
        Assert.True(limited.IsComplete, string.Join("\n", limited.Warnings));

        Assert.Throws<ArgumentOutOfRangeException>(() =>
            NestEstimator.EstimateSet(items, Options() with { TimeLimit = TimeSpan.Zero }));
        Assert.Throws<ArgumentException>(() =>
            NestEstimator.EstimateSet(items, Options() with { EngineName = "No such engine" }));
        Assert.Throws<ArgumentException>(() =>
            NestEstimator.EstimateSet([items[0], items[0] with { Quantity = 2 }], Options()));
        Assert.Throws<ArgumentException>(() => NestEstimator.EstimateSet(items, Options([new Size(0, 96)])));
        // Inch feeds cannot time a millimeter group.
        Assert.Throws<ArgumentException>(() =>
            NestEstimator.EstimateSet([items[0] with { Units = Units.Millimeters }], Options()));
        Assert.ThrowsAny<ArgumentException>(() => NestEstimator.EstimateSet([items[0] with { Quantity = 0 }], Options()));
        using var canceled = new CancellationTokenSource();
        canceled.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => NestEstimator.EstimateSet(items, Options(), token: canceled.Token));
    }

    // A library drawing record as the server returns it.
    private static DrawingLibraryRecord Record(string name, string material = "", double thickness = 0, bool archived = false) => new()
    {
        Id = Guid.NewGuid(),
        Revision = 1,
        Name = name,
        Customer = "Acme",
        MaterialName = material,
        MaterialGrade = material.Length == 0 ? "" : "A36",
        Thickness = thickness,
        Units = Units.Inches,
        CutType = CutType.Laser,
        Archived = archived,
    };

    // A set as the server returns it, every member carrying its drawing's record.
    private static DrawingSetRecord Set(string name, params (DrawingLibraryRecord Drawing, int Quantity)[] members) => new()
    {
        Id = Guid.NewGuid(),
        Revision = 1,
        Name = name,
        Customer = "Acme",
        Members = members.Select(m => new DrawingSetMember { DrawingId = m.Drawing.Id, Quantity = m.Quantity, Drawing = m.Drawing })
            .ToList(),
    };

    [Fact]
    public void LibrarySets_AreGroupedAsMakeNestsGroupsThem_WithMembersSummedAndOnlyNestedPackagesNeeded()
    {
        var a = Record("1001 A01 PT01", Steel, 0.25);
        var b = Record("1001 A01 PT02", Steel, 0.25);
        var loose = Record("1001 A01 PT05");
        var archived = Record("1001 A01 PT06", Steel, 0.25, archived: true);
        var set = Set("Acme kit", (a, 2), (b, 1), (loose, 4), (archived, 1));
        var part = Part("1001 A01 PT07", 6, 6, Steel, "A36");
        part.Customer = "Acme";
        var item = new SetEstimateItem(part, 2) { Thickness = 0.25 };
        var library = new SetEstimateLibrary([new SetReleasePlanLine(set, 3)], [new SetReleaseDrawingLine(a, 1)])
        {
            // No package for the unassigned drawing: its group is refused, so it is never read.
            Packages = new Dictionary<Guid, Drawing>
            {
                [a.Id] = Part(a.Name, 10, 10, "", ""),
                [b.Id] = Part(b.Name, 20, 10, "", ""),
            },
        };

        var estimate = NestEstimator.EstimateSet([item], library, Options());

        Assert.Equal(["1001 A01 PT07", "1001 A01 PT01", "1001 A01 PT02", "1001 A01 PT05"], estimate.Drawings.Select(d => d.Name));
        Assert.Equal([2, 7, 3, 12], estimate.Drawings.Select(d => d.RequestedQuantity));
        Assert.Same(item, estimate.Drawings[0].Item);
        Assert.Same(a, estimate.Drawings[1].LibraryItem!.Drawing);
        Assert.Null(estimate.Drawings[3].Drawing);
        var steel = estimate.Groups[0];
        Assert.True(steel.IsComplete, string.Join("\n", estimate.Warnings));
        Assert.Equal([2, 7, 3], estimate.Drawings.Take(3).Select(d => d.PlacedQuantity));
        Assert.Equal("Acme", steel.Nest!.Customer);
        Assert.Equal(SetReleasePlan.UnassignedKey, estimate.Groups[1].Key);
        Assert.Contains(estimate.Warnings, w => w == "'1001 A01 PT06' is archived in the library, so it was left out.");

        // A nested library drawing needs its package.
        Assert.Throws<ArgumentException>(() => NestEstimator.EstimateSet([], library with
        {
            Packages = new Dictionary<Guid, Drawing> { [a.Id] = Part(a.Name, 10, 10, "", "") },
        }, Options()));

        // Ticked back in, the archived drawing is nested, with Make Nests' note on its group.
        var included = NestEstimator.PlanSet([], library with { IncludeArchived = true });
        Assert.Contains("'1001 A01 PT06' is archived in the library.", included.Groups[0].Warnings);
        var withArchived = NestEstimator.EstimateSet([], library with
        {
            IncludeArchived = true,
            Packages = new Dictionary<Guid, Drawing>(library.Packages!) { [archived.Id] = Part(archived.Name, 5, 5, "", "") },
        }, Options());
        Assert.Contains(withArchived.Warnings, w => w.EndsWith(": '1001 A01 PT06' is archived in the library."));
        Assert.Equal(["'1001 A01 PT06' is archived in the library."], withArchived.Groups[0].Warnings);
    }

    [Fact]
    public void LibrarySets_TakeMakeNestsLimits_NotTheLimitsOfDrawingsOnTheirOwn()
    {
        // Two sets of 300 members: 600 drawings, more than may be released on their own.
        var first = Set("Acme kit 1", Enumerable.Range(0, 300).Select(i => (Record($"1001 A01 P{i:000}"), 1)).ToArray());
        var second = Set("Acme kit 2", Enumerable.Range(0, 300).Select(i => (Record($"1001 A02 P{i:000}"), 1)).ToArray());
        var two = NestEstimator.EstimateSet([], new SetEstimateLibrary([new(first, 1), new(second, 1)], []), Options());
        Assert.Equal(600, two.Drawings.Count);
        Assert.Equal(600, two.UnplacedQuantity);

        // A member of 200 in 1000 kits: 200,000, more than one drawing on its own may ask for.
        var kit = Set("Acme kit 3", (Record("1001 A03 PT01"), 200));
        var many = NestEstimator.EstimateSet([], new SetEstimateLibrary([new(kit, 1000)], []), Options());
        Assert.Equal(200_000, Assert.Single(many.Drawings).RequestedQuantity);

        // Make Nests' own limits still hold, and the message names what is wrong.
        var tooMany = Assert.ThrowsAny<ArgumentException>(() =>
            NestEstimator.EstimateSet([], new SetEstimateLibrary([new(kit, 1001)], []), Options()));
        Assert.Contains("set 'Acme kit 3'", tooMany.Message);
        var item = new SetEstimateItem(Part("1001 A01 PT01", 10, 10, Steel, "A36"), 100_001) { Thickness = 0.25 };
        Assert.Contains("'1001 A01 PT01'", Assert.ThrowsAny<ArgumentException>(() => NestEstimator.EstimateSet([item], Options())).Message);
        var loose = Enumerable.Range(0, 300).Select(i => new SetReleaseDrawingLine(Record($"1001 A04 P{i:000}"), 1)).ToList();
        var items = Enumerable.Range(0, 201).Select(i => new SetEstimateItem(Part($"1001 A05 P{i:000}", 1, 1, "", ""), 1)).ToList();
        Assert.Contains("drawings outside sets", Assert.Throws<ArgumentException>(() =>
            NestEstimator.EstimateSet(items, new SetEstimateLibrary([], loose), Options())).Message);
    }

    [Fact]
    public void AGroupWhoseEngineThrows_IsNotNested_AndTheTotalsShowNoPrice()
    {
        var engine = "SetEstimateTests throwing " + Guid.NewGuid();
        NestingEngineRegistry.Register(engine, "test", () => new Engine((_, _) => throw new InvalidOperationException("synthetic failure")));
        var items = TwoMaterials();

        var estimate = NestEstimator.EstimateSet(items, Options() with { EngineName = engine });

        Assert.False(estimate.IsComplete);
        Assert.All(estimate.Groups, g =>
        {
            Assert.False(g.IsNested);
            Assert.Null(g.Estimate);
            Assert.Contains("synthetic failure", g.Error);
            Assert.Empty(g.Nest!.Plates);
        });
        Assert.All(estimate.Drawings, d => Assert.Null(d.CostPerPiece));
        Assert.Null(estimate.TotalCost);
        Assert.Null(estimate.MaterialCost);
        Assert.Null(estimate.Total);
        Assert.Null(estimate.Sheets);
        Assert.Equal(items.Sum(i => i.Quantity), estimate.UnplacedQuantity);
    }

    [Fact]
    public void AGroupThatTimesOutWithNoLayout_IsNotNested()
    {
        var engine = "SetEstimateTests waiting " + Guid.NewGuid();
        NestingEngineRegistry.Register(engine, "test", () => new Engine((_, token) =>
        {
            token.WaitHandle.WaitOne(TimeSpan.FromSeconds(30));
            token.ThrowIfCancellationRequested();
            throw new InvalidOperationException("The time limit never came.");
        }));
        var items = new List<SetEstimateItem> { new(Part("1001 A01 PT01", 10, 10, Steel, "A36"), 2) { Thickness = 0.25 } };

        var estimate = NestEstimator.EstimateSet(items, Options() with { EngineName = engine, TimeLimit = TimeSpan.FromMilliseconds(200) });

        var group = Assert.Single(estimate.Groups);
        Assert.False(group.IsNested);
        Assert.Contains("time limit", group.Error);
        Assert.Null(estimate.TotalCost);
        Assert.False(estimate.IsComplete);
    }

    [Fact]
    public void AnUnavailableSavedEngine_FallsBackToDefault_WithAWarningOnly()
    {
        var items = new List<SetEstimateItem> { new(Part("1001 A01 PT01", 10, 10, Steel, "A36"), 1) { Thickness = 0.25 } };
        var options = Options() with
        {
            EngineName = null,
            EngineSelection = new EngineSelectionSettings { EngineName = "No such plug-in" },
            TimeLimit = TimeSpan.FromSeconds(2),
        };

        var estimate = NestEstimator.EstimateSet(items, options);

        Assert.Equal(EngineSelectionSettings.DefaultEngineName, Assert.Single(estimate.Groups).EngineName);
        Assert.Contains("Saved Auto Nest engine 'No such plug-in' is unavailable. Using Default.", estimate.Warnings);
        Assert.True(estimate.IsComplete, string.Join("\n", estimate.Warnings));
    }

    [Fact]
    public void CuttingParameters_NeedTheNestedGroupsInOneUnitSystem()
    {
        var inch = new SetEstimateItem(Part("1001 A01 PT01", 10, 10, Steel, "A36"), 1) { Thickness = 0.25 };
        var metric = new SetEstimateItem(Part("1001 A01 PT02", 100, 100, Steel, "A36"), 1) { Thickness = 6, Units = Units.Millimeters };
        var leadsOnly = Options() with { Estimate = new NestEstimateOptions { CuttingParameters = Leads(), ShopRates = Rates } };

        Assert.Contains("carry no units", Assert.Throws<ArgumentException>(() =>
            NestEstimator.EstimateSet([inch, metric], leadsOnly)).Message);

        // A refused millimeter line is not nested, so it does not count.
        var refused = NestEstimator.EstimateSet([inch, metric with { Thickness = null }], leadsOnly);
        Assert.True(refused.Groups[0].IsNested);
        Assert.False(refused.Groups[1].IsNested);
    }

    private sealed class SyncProgress(Action<SetEstimateProgress> report) : IProgress<SetEstimateProgress>
    {
        public void Report(SetEstimateProgress value) => report(value);
    }

    private sealed class Engine(Func<NestJob, CancellationToken, NestJobResult> solve) : INestingEngine
    {
        public NestJobResult Solve(NestJob job, IProgress<NestJobProgress>? progress = null, CancellationToken token = default) =>
            solve(job, token);
    }
}
