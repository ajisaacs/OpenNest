using OpenNest.CNC;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Data;
using OpenNest.Desktop.Estimating;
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
        Machines = { ["Laser 1"] = new MachineRate { HourlyRate = 100, Efficiency = 0.8 } },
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

    private static byte[] Saved(Drawing drawing)
    {
        var holder = new Nest("holder") { Units = Units.Inches };
        holder.Drawings.Add(drawing);
        return NestSnapshot.Capture(holder).Bytes.ToArray();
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
        Assert.Equal(estimate.Groups.Sum(g => g.Sheets), estimate.Sheets);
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

    private sealed class SyncProgress(Action<SetEstimateProgress> report) : IProgress<SetEstimateProgress>
    {
        public void Report(SetEstimateProgress value) => report(value);
    }
}
