using OpenNest.CNC;
using OpenNest.Data;
using OpenNest.Desktop.Estimating;
using OpenNest.Estimating;
using OpenNest.Geometry;

namespace OpenNest.Desktop.Tests.Estimating;

/// <summary>Nest estimates priced with made-up shop rates.</summary>
public class NestEstimatorCostTests
{
    private const double SteelDensity = 0.2836; // lb/in^3

    private static readonly CutParameters Feeds = new()
    {
        Feedrate = 100,
        RapidTravelRate = 300,
        PierceTime = TimeSpan.FromSeconds(0.5),
        Units = Units.Inches,
    };

    private static MachineConfig Laser(params string[] a36Sizes) => new()
    {
        Name = "Laser 1",
        Units = UnitSystem.Inches,
        Materials =
        {
            new MaterialConfig
            {
                Name = "Mild Steel",
                Grade = "A36",
                Density = SteelDensity,
                Thicknesses = { new ThicknessConfig { Value = 0.25, PlateSizes = a36Sizes.ToList() } },
            },
            new MaterialConfig
            {
                Name = "Mild Steel",
                Grade = "A572",
                Density = SteelDensity,
                Thicknesses = { new ThicknessConfig { Value = 0.25 } },
            },
        },
    };

    private static ShopRates Rates(double setupMinutes = 12, bool remnantCredit = false) => new()
    {
        Machines = { ["laser 1"] = new MachineRate { HourlyRate = 100 } },
        Materials = { new MaterialPrice { Name = "Mild Steel", PricePerPound = 0.5 } },
        MaterialMarkup = 1.25,
        SetupMinutes = setupMinutes,
        RemnantCredit = new RemnantCreditSettings { Enabled = remnantCredit, SalvageRate = 0.5, MinimumDimension = 10 },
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

    // Plate 0 (three copies, 60x60) holds two brackets and a gusset; plate 1 (60x120) one bracket.
    private static Nest TwoPlates(string grade = "A36")
    {
        var nest = new Nest("Acme estimate")
        {
            Thickness = 0.25,
            Material = new Material("Mild Steel", grade),
            Units = Units.Inches,
        };
        var machine = Laser();
        nest.Machine = new NestMachine(machine.Id, machine.Name);
        var bracket = new Drawing("1001 A01 PT01", Rectangle(10, 10));
        var gusset = new Drawing("1001 A01 PT02", Rectangle(20, 10));
        bracket.Quantity.Required = 7;
        gusset.Quantity.Required = 3;
        nest.Drawings.Add(bracket);
        nest.Drawings.Add(gusset);

        var first = new Plate(60, 60) { Quantity = 3 };
        first.Parts.Add(new Part(bracket, new Vector(1, 1)));
        first.Parts.Add(new Part(bracket, new Vector(15, 1)));
        first.Parts.Add(new Part(gusset, new Vector(1, 20)));
        nest.Plates.Add(first);

        var second = new Plate(60, 120) { Quantity = 1 };
        second.Parts.Add(new Part(bracket, new Vector(1, 1)));
        nest.Plates.Add(second);
        return nest;
    }

    private static NestEstimate Estimate(Nest nest, ShopRates rates, MachineConfig? machine = null) =>
        NestEstimator.Estimate(nest, new NestEstimateOptions
        {
            CutParameters = Feeds,
            PlanUnplanned = false,
            ShopRates = rates,
            Machine = machine ?? Laser("60x120"),
        });

    [Fact]
    public void WeightBasis_PricesEachSheetAndSplitsItByArea()
    {
        var estimate = Estimate(TwoPlates(), Rates());

        var first = estimate.Plates[0].Cost;
        var pounds = 60 * 60 * 0.25 * SteelDensity;
        Assert.Equal(SheetCostBasis.Weight, first.Sheet.Basis);
        Assert.Equal(pounds * 0.5, first.Sheet.Amount!.Value, 9);
        Assert.Equal(pounds * 0.5 * 1.25 * 3, first.MaterialCost!.Value, 9);
        // Bracket 100 of 400 square inches on plate 0.
        Assert.Equal(first.MaterialCost.Value * 0.25, first.Parts[0].Material!.Value, 9);
        Assert.Equal(new CostRates { HourlyRate = 100, MaterialMarkup = 1.25, SetupMinutes = 12, LaborRate = 0 }, estimate.Rates);
        Assert.DoesNotContain(estimate.Warnings, w => w.Contains("sheet cost") || w.Contains("hourly rate"));
    }

    [Fact]
    public void DrawingsAndPlatesAddUpToTheNestTotals()
    {
        var estimate = Estimate(TwoPlates(), Rates());

        Assert.Equal(estimate.MaterialCost!.Value, estimate.Drawings.Sum(d => d.MaterialCost!.Value), 9);
        Assert.Equal(estimate.MachineCost!.Value, estimate.Drawings.Sum(d => d.MachineCost!.Value), 9);
        Assert.Equal(estimate.SetupCost!.Value, estimate.Drawings.Sum(d => d.SetupCost!.Value), 9);
        Assert.Equal(estimate.TotalCost!.Value, estimate.Drawings.Sum(d => d.TotalCost!.Value), 9);
        Assert.Equal(estimate.MachineCost.Value, estimate.Total.TotalHours * 100, 6);
        // Setup once for the nest (one program with pallet changes), not per plate or sheet.
        Assert.Equal(12 / 60.0 * 100, estimate.SetupCost.Value, 9);
        var bracket = estimate.Drawings[0];
        Assert.Equal(bracket.TotalCost!.Value / bracket.NestedQuantity, bracket.TotalCostPerPiece!.Value, 9);
    }

    [Fact]
    public void Setup_IsSpreadOverThePlatesBySheetAreaTimesCopies()
    {
        var estimate = Estimate(TwoPlates(), Rates());

        // 60 x 60 x 3 copies against 60 x 120 x 1: 10800 and 7200 of 18000 square inches.
        Assert.Equal(20 * 0.6, estimate.Plates[0].Cost.SetupCost!.Value, 9);
        Assert.Equal(20 * 0.4, estimate.Plates[1].Cost.SetupCost!.Value, 9);
    }

    [Fact]
    public void Setup_EstimatingOnePlateChargesOnlyItsShare()
    {
        var nest = TwoPlates();
        var estimate = NestEstimator.Estimate(nest, new NestEstimateOptions
        {
            CutParameters = Feeds,
            PlanUnplanned = false,
            PlateIndices = [1],
            ShopRates = Rates(),
            Machine = Laser("60x120"),
        });

        Assert.Equal(20 * 0.4, estimate.SetupCost!.Value, 9);
    }

    [Fact]
    public void ThePlatesOwnCostThenTheNestDefaultForTheDefaultSize()
    {
        var nest = TwoPlates();
        nest.PlateDefaults.Size = new Size(120, 60);
        nest.PlateDefaults.Cost = 80;
        nest.Plates[0].Cost = 45;

        var estimate = Estimate(nest, Rates());

        Assert.Equal(new SheetCost(45, SheetCostBasis.PlateCost), estimate.Plates[0].Cost.Sheet);
        Assert.Equal(new SheetCost(80, SheetCostBasis.NestDefault), estimate.Plates[1].Cost.Sheet);
        Assert.Equal(45 * 3 + 80, estimate.SheetsCost!.Value, 9);
    }

    [Fact]
    public void MissingRates_WarnAndGiveNullMoney()
    {
        var estimate = Estimate(TwoPlates(), new ShopRates());

        Assert.All(estimate.Plates, plate => Assert.Equal(SheetCostBasis.None, plate.Cost.Sheet.Basis));
        Assert.Null(estimate.MaterialCost);
        Assert.Null(estimate.MachineCost);
        Assert.Null(estimate.SetupCost);
        Assert.Null(estimate.TotalCost);
        Assert.All(estimate.Drawings, d => Assert.Null(d.TotalCostPerPiece));
        Assert.Contains(estimate.Warnings, w => w.Contains("no hourly rate for machine 'Laser 1'"));
        Assert.Contains(estimate.Warnings, w => w.StartsWith("Plates 1, 2 have no sheet cost") && w.Contains("Mild Steel A36"));
        // Sheet shares are still reported.
        Assert.Equal(1, estimate.Plates[0].Material.Parts.Sum(p => p.Share), 12);
    }

    [Fact]
    public void WithoutRatesTheStoredOnesAreRead_AndNoneAreStoredInTheTestFolder()
    {
        var estimate = NestEstimator.Estimate(TwoPlates(), new NestEstimateOptions { CutParameters = Feeds, PlanUnplanned = false });

        Assert.Null(estimate.TotalCost);
        Assert.False(File.Exists(ShopRates.DefaultPath));
    }

    [Theory]
    [InlineData(new[] { "60x120" }, "A36", 0, false)] // 60x60 is not a stocked size
    [InlineData(new[] { "60x120" }, "A36", 1, true)]
    [InlineData(new[] { "60x60", "120x60" }, "A36", 0, true)]
    [InlineData(new[] { "60x120" }, "A572", 1, false)] // the shop lists no sizes for A572
    [InlineData(new string[0], "A36", 0, null)] // no sizes listed: unknown
    [InlineData(new[] { "60x120" }, "Hardox", 1, false)] // a grade not on file
    public void StockedSheets_ComeFromTheMachinesPlateSizes(string[] sizes, string grade, int plate, bool? stocked)
    {
        var nest = TwoPlates(grade);

        Assert.Equal(stocked, NestEstimator.IsStockedSheet(nest, nest.Plates[plate], Laser(sizes)));
        Assert.Equal(stocked == false, NestEstimator.ChargesFullSheet(nest, nest.Plates[plate], Laser(sizes)));
        Assert.Null(NestEstimator.IsStockedSheet(nest, nest.Plates[plate], null));
    }

    // An ungraded nest is judged by every grade's sizes, never by the first grade's alone.
    [Theory]
    [InlineData(new string[0], new[] { "60x120" }, 1, true)] // only the second grade lists it
    [InlineData(new[] { "60x60" }, new[] { "60x120" }, 0, true)] // only the first grade lists it
    [InlineData(new[] { "60x60" }, new[] { "60x60" }, 1, false)] // sizes listed, none this one
    [InlineData(new string[0], new string[0], 1, null)] // no grade lists sizes: unknown
    public void StockedSheets_OfAnUngradedNest_AnyGradesSizes(string[] a36Sizes, string[] a572Sizes, int plate, bool? stocked)
    {
        var nest = TwoPlates("");
        var machine = Laser(a36Sizes);
        machine.Materials[1].Thicknesses[0].PlateSizes = a572Sizes.ToList();

        Assert.Equal(stocked, NestEstimator.IsStockedSheet(nest, nest.Plates[plate], machine));
    }

    [Fact]
    public void RemnantCredit_GoesOnlyToStockedSheetsNotChargedInFull()
    {
        var nest = TwoPlates();
        var estimate = Estimate(nest, Rates(remnantCredit: true));

        // Plate 0 (60x60) is not a stocked size, so it is charged in full; plate 1 is stocked and leaves a drop.
        Assert.True(estimate.Plates[0].Cost.ChargeFullSheet);
        Assert.Equal(0, estimate.Plates[0].Cost.RemnantCredit);
        var stocked = estimate.Plates[1].Cost;
        Assert.False(stocked.ChargeFullSheet);
        Assert.True(stocked.RemnantArea > 0);
        Assert.Equal(stocked.Sheet.Amount!.Value * 0.5 * stocked.RemnantArea / (60 * 120), stocked.RemnantCredit!.Value, 9);

        nest.Plates[1].ChargeFullSheet = true;
        Assert.Equal(0, Estimate(nest, Rates(remnantCredit: true)).Plates[1].Cost.RemnantCredit);
    }

    [Fact]
    public void MillimeterNests_WeighTheSheetInPounds()
    {
        var nest = new Nest("Acme metric") { Units = Units.Millimeters, Thickness = 6.35, Material = new Material("Mild Steel", "A36") };
        var part = new Drawing("1001 A01 PT01", Rectangle(100, 100));
        part.Quantity.Required = 1;
        nest.Drawings.Add(part);
        var plate = new Plate(1524, 3048) { Quantity = 1 };
        plate.Parts.Add(new Part(part, new Vector(10, 10)));
        nest.Plates.Add(plate);

        var estimate = NestEstimator.Estimate(nest, new NestEstimateOptions
        {
            PlanUnplanned = false,
            ShopRates = Rates(),
            Materials = Laser().Materials,
        });

        Assert.Equal(60 * 120 * 0.25 * SteelDensity * 0.5, estimate.Plates[0].Cost.Sheet.Amount!.Value, 6);
    }

    // The fixture's rates with Laser 1's rate as an older version saved it.
    private static ShopRates RatesWithEfficiency(string efficiency)
    {
        var rates = CostEstimateFixture.Rates();
        rates.Machines["Laser 1"] = ShopRates.Parse(
            $$"""{ "machines": { "Laser 1": { "hourlyRate": 100, "efficiency": {{efficiency}} } } }""", out _).FindMachine("Laser 1")!;
        return rates;
    }

    [Fact]
    public void AStoredEfficiency_IsWarnedButNeverApplied()
    {
        var machine = CostEstimateFixture.Laser("60x120");
        var plain = CostEstimateFixture.Estimate(CostEstimateFixture.Nest(machine), machine, CostEstimateFixture.Rates());
        var rates = RatesWithEfficiency("0.8");
        var estimate = CostEstimateFixture.Estimate(CostEstimateFixture.Nest(machine), machine, rates);

        var warning = Assert.Single(estimate.Warnings, w => w.StartsWith("Shop rates for 'Laser 1' still hold efficiency"));
        Assert.Equal(ShopRatesEdit.EfficiencyNotice("Laser 1", rates.FindMachine("Laser 1")), warning);
        Assert.EndsWith("fold it into the hourly rate (100 / " + 0.8.ToString(System.Globalization.CultureInfo.CurrentCulture)
            + " = 125).", warning);
        // Machine money stays at the hourly rate, and the notice does not make the estimate incomplete.
        Assert.Equal(100, estimate.Rates.HourlyRate);
        Assert.Equal(plain.MachineCost, estimate.MachineCost);
        Assert.Equal(plain.TotalCost, estimate.TotalCost);
        Assert.Equal(plain.IsComplete, estimate.IsComplete);
        Assert.DoesNotContain(plain.Warnings, w => w.Contains("efficiency"));
    }

    [Theory]
    [InlineData("1")]
    [InlineData("0")]
    public void AnEfficiencyOlderVersionsReadAsOne_IsNotWarned(string efficiency)
    {
        var machine = CostEstimateFixture.Laser("60x120");
        var estimate = CostEstimateFixture.Estimate(CostEstimateFixture.Nest(machine), machine, RatesWithEfficiency(efficiency));

        Assert.DoesNotContain(estimate.Warnings, w => w.Contains("efficiency"));
    }
}
