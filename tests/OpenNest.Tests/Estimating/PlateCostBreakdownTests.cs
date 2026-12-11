using OpenNest.CNC;
using OpenNest.Estimating;
using OpenNest.Geometry;

namespace OpenNest.Tests.Estimating;

/// <summary>Money per part on a plate, from plain made-up rates.</summary>
public class PlateCostBreakdownTests
{
    private static readonly CutParameters Parameters = new()
    {
        Feedrate = 100,
        RapidTravelRate = 600,
        PierceTime = TimeSpan.FromSeconds(1),
        Units = Units.Inches,
    };

    private static Program Rectangle(double width, double height)
    {
        var program = new Program();
        program.Codes.Add(new RapidMove(0, 0));
        program.Codes.Add(new LinearMove(width, 0));
        program.Codes.Add(new LinearMove(width, height));
        program.Codes.Add(new LinearMove(0, height));
        program.Codes.Add(new LinearMove(0, 0));
        return program;
    }

    // A 30x30 part and a 10x10 part (shares 0.9 and 0.1) on a 100x100 sheet.
    private static Plate Plate(int quantity)
    {
        var plate = new Plate(100, 100) { Quantity = quantity };
        plate.Parts.Add(new Part(new Drawing("1001 A01 PT01", Rectangle(30, 30)), new Vector(1, 1)));
        plate.Parts.Add(new Part(new Drawing("1001 A01 PT02", Rectangle(10, 10)), new Vector(40, 1)));
        return plate;
    }

    private static PlateCostBreakdown Cost(Plate plate, CostRates rates, SheetCost sheet = null, bool chargeFullSheet = false,
        double remnantArea = 0, bool timed = true) =>
        PlateCostBreakdown.From(PlateMaterialShare.From(plate),
            timed ? PlateTimeBreakdown.From(CutSimulation.Build(plate, Parameters), plate) : null,
            sheet ?? new SheetCost(200, SheetCostBasis.PlateCost), rates, chargeFullSheet, remnantArea);

    [Fact]
    public void MaterialFollowsTheAreaSharesTimesTheMarkupAndQuantity()
    {
        var cost = Cost(Plate(quantity: 3), new CostRates { HourlyRate = 60, MaterialMarkup = 1.5 });

        Assert.Equal(200 * 1.5 * 3, cost.MaterialCost!.Value, 9);
        Assert.Equal(200 * 1.5 * 3 * 0.9, cost.Parts[0].Material!.Value, 9);
        Assert.Equal(200 * 1.5 * 3 * 0.1, cost.Parts[1].Material!.Value, 9);
        Assert.Equal(cost.MaterialCost!.Value, cost.Parts.Sum(p => p.Material!.Value), 9);
        Assert.Equal(1, cost.Parts.Sum(p => p.Share), 12);
    }

    [Fact]
    public void MachineIsTimeAtTheHourlyRateAndSumsOverParts()
    {
        var plate = Plate(quantity: 2);
        var time = PlateTimeBreakdown.From(CutSimulation.Build(plate, Parameters), plate);

        var cost = Cost(plate, new CostRates { HourlyRate = 90 });

        Assert.Equal(time.Total.TotalHours * 2 * 90, cost.MachineCost!.Value, 9);
        Assert.Equal(time.Parts[0].Total.TotalHours * 2 * 90, cost.Parts[0].Machine!.Value, 9);
        Assert.Equal(cost.MachineCost!.Value, cost.Parts.Sum(p => p.Machine!.Value), 9);
    }

    [Fact]
    public void SetupIsChargedOnceWhateverThePlatesQuantity()
    {
        var rates = new CostRates { HourlyRate = 120, SetupMinutes = 15 };

        var one = Cost(Plate(quantity: 1), rates);
        var three = Cost(Plate(quantity: 3), rates);

        Assert.Equal(30, one.SetupCost!.Value, 9);
        Assert.Equal(30, three.SetupCost!.Value, 9);
        Assert.Equal(27, three.Parts[0].Setup!.Value, 9);
        Assert.Equal(3, three.Parts[1].Setup!.Value, 9);
        Assert.Equal(three.MaterialCost + three.MachineCost + three.SetupCost, three.TotalCost);
    }

    [Fact]
    public void SetupShareChargesThePlatesPartOfTheProgramsSetup()
    {
        var plate = Plate(quantity: 3);
        var cost = PlateCostBreakdown.From(PlateMaterialShare.From(plate), null, new SheetCost(200, SheetCostBasis.PlateCost),
            new CostRates { HourlyRate = 120, SetupMinutes = 15 }, chargeFullSheet: false, remnantArea: 0, setupShare: 0.25);

        Assert.Equal(7.5, cost.SetupCost!.Value, 9);
        Assert.Equal(cost.SetupCost.Value, cost.Parts.Sum(p => p.Setup!.Value), 9);
        Assert.Throws<ArgumentOutOfRangeException>(() => PlateCostBreakdown.From(PlateMaterialShare.From(plate), null,
            SheetCost.None, new CostRates(), chargeFullSheet: false, remnantArea: 0, setupShare: 1.5));
    }

    [Fact]
    public void RemnantCreditTakesTheSalvageRateOfTheDropsShare()
    {
        var cost = Cost(Plate(quantity: 2), new CostRates { HourlyRate = 60, SalvageRate = 0.5 }, remnantArea: 2500);

        // A quarter of the sheet at half its value: 200 x 0.5 x 0.25.
        Assert.Equal(25, cost.RemnantCredit!.Value, 9);
        Assert.Equal(175, cost.NetSheetCost!.Value, 9);
        Assert.Equal(350, cost.MaterialCost!.Value, 9);
        Assert.Equal(2500, cost.RemnantArea);
    }

    [Fact]
    public void ChargeFullSheet_SkipsTheRemnantCredit()
    {
        var cost = Cost(Plate(quantity: 1), new CostRates { SalvageRate = 0.5 }, chargeFullSheet: true, remnantArea: 2500);

        Assert.True(cost.ChargeFullSheet);
        Assert.Equal(0, cost.RemnantCredit);
        Assert.Equal(0, cost.RemnantArea);
        Assert.Equal(200, cost.MaterialCost!.Value, 9);
    }

    [Fact]
    public void NoSalvageRate_GivesNoCredit()
    {
        var cost = Cost(Plate(quantity: 1), new CostRates(), remnantArea: 2500);

        Assert.Equal(0, cost.RemnantCredit);
        Assert.Equal(200, cost.NetSheetCost);
    }

    [Fact]
    public void MissingInputs_GiveNullMoneyNotZero()
    {
        var noRate = Cost(Plate(quantity: 1), new CostRates { SetupMinutes = 10 }, SheetCost.None);
        var untimed = Cost(Plate(quantity: 1), new CostRates { HourlyRate = 60 }, timed: false);

        Assert.Null(noRate.MaterialCost);
        Assert.Null(noRate.RemnantCredit);
        Assert.Null(noRate.MachineCost);
        Assert.Null(noRate.SetupCost);
        Assert.Null(noRate.TotalCost);
        Assert.All(noRate.Parts, part => Assert.Null(part.Total));
        Assert.Null(untimed.MachineCost);
        Assert.All(untimed.Parts, part => Assert.Null(part.Machine));
        Assert.NotNull(untimed.MaterialCost);
        Assert.Equal(0, untimed.SetupCost);
    }

    [Fact]
    public void SheetCost_TakesThePlateCostThenTheNestDefaultThenTheWeight()
    {
        Assert.Equal(new SheetCost(10, SheetCostBasis.PlateCost), SheetCost.Resolve(10, 20, 100, 0.5));
        Assert.Equal(new SheetCost(0, SheetCostBasis.PlateCost), SheetCost.Resolve(0, 20, 100, 0.5));
        Assert.Equal(new SheetCost(20, SheetCostBasis.NestDefault), SheetCost.Resolve(null, 20, 100, 0.5));
        Assert.Equal(new SheetCost(50, SheetCostBasis.Weight), SheetCost.Resolve(null, null, 100, 0.5));
        Assert.Equal(SheetCost.None, SheetCost.Resolve(null, null, 100, null));
        Assert.Equal(SheetCost.None, SheetCost.Resolve(null, null, null, 0.5));
        Assert.Equal(SheetCost.None, SheetCost.Resolve(-1, double.NaN, 0, 0.5));
    }

    [Fact]
    public void SheetPounds_ConvertMillimetersToCubicInches()
    {
        // 48 x 96 x 0.25 in of steel at 0.2836 lb/in^3.
        var inches = SheetCost.SheetPounds(48 * 96, 0.25, Units.Inches, 0.2836)!.Value;
        var millimeters = SheetCost.SheetPounds(48 * 25.4 * 96 * 25.4, 0.25 * 25.4, Units.Millimeters, 0.2836)!.Value;

        Assert.Equal(48 * 96 * 0.25 * 0.2836, inches, 9);
        Assert.Equal(inches, millimeters, 6);
        Assert.Null(SheetCost.SheetPounds(48 * 96, 0, Units.Inches, 0.2836));
        Assert.Null(SheetCost.SheetPounds(48 * 96, 0.25, Units.Inches, 0));
    }

    private static readonly CostRates Handling = new()
    {
        HourlyRate = 60,
        LaborRate = 30,
        LoadMinutes = 4,
        OnePersonUnloadMinutes = 0.5,
        TwoPeopleUnloadMinutes = 2,
        CraneUnloadMinutes = 6,
    };

    [Fact]
    public void Handling_LoadsEverySheetAndUnloadsEveryPartAtTheLaborRate()
    {
        var plate = Plate(quantity: 3);
        var large = plate.Parts[0];
        var cost = PlateCostBreakdown.From(PlateMaterialShare.From(plate),
            PlateTimeBreakdown.From(CutSimulation.Build(plate, Parameters), plate),
            new SheetCost(200, SheetCostBasis.PlateCost), Handling, chargeFullSheet: false, remnantArea: 0,
            unloadOf: part => ReferenceEquals(part, large) ? UnloadHandling.Crane : UnloadHandling.OnePerson);

        // Three sheets loaded at 4 min; the crane part 6 min and the small one 0.5 min, three times each.
        Assert.Equal(12, cost.LoadMinutes, 9);
        Assert.Equal(3 * 6 + 3 * 0.5, cost.UnloadMinutes, 9);
        Assert.Equal(12 / 60.0 * 30, cost.LoadCost!.Value, 9);
        Assert.Equal(19.5 / 60 * 30, cost.UnloadCost!.Value, 9);
        Assert.Equal(cost.LoadCost.Value + cost.UnloadCost.Value, cost.HandlingCost!.Value, 9);
        Assert.Equal(UnloadHandling.Crane, cost.Parts[0].UnloadHandling);
        Assert.Equal(UnloadHandling.OnePerson, cost.Parts[1].UnloadHandling);
        // Loading follows the area shares (0.9 and 0.1); unloading is each part's own.
        Assert.Equal(cost.LoadCost.Value * 0.9, cost.Parts[0].Load!.Value, 9);
        Assert.Equal(18 / 60.0 * 30, cost.Parts[0].Unload!.Value, 9);
        Assert.Equal(cost.HandlingCost.Value, cost.Parts.Sum(p => p.Handling!.Value), 9);
        Assert.Equal(cost.TotalCost!.Value, cost.Parts.Sum(p => p.Total!.Value), 9);
        Assert.Equal(cost.MaterialCost!.Value + cost.MachineCost!.Value + cost.SetupCost!.Value + cost.HandlingCost.Value,
            cost.TotalCost.Value, 9);
    }

    [Fact]
    public void Packing_ChargesEveryPartsWeightOnEveryCopy_InHandling()
    {
        var plate = Plate(quantity: 3);
        var large = plate.Parts[0];
        var rates = new CostRates { HourlyRate = 60, LaborRate = 0, PackingPerPound = 2 };
        var cost = PlateCostBreakdown.From(PlateMaterialShare.From(plate),
            PlateTimeBreakdown.From(CutSimulation.Build(plate, Parameters), plate),
            new SheetCost(200, SheetCostBasis.PlateCost), rates, chargeFullSheet: false, remnantArea: 0,
            poundsOf: part => ReferenceEquals(part, large) ? 10 : 1.5);

        // 10 lb and 1.5 lb, three copies each, at 2 a pound.
        Assert.Equal(60, cost.Parts[0].Packing!.Value, 9);
        Assert.Equal(9, cost.Parts[1].Packing!.Value, 9);
        Assert.Equal(69, cost.PackingCost!.Value, 9);
        Assert.Equal(69, cost.HandlingCost!.Value, 9);
        Assert.Equal(cost.TotalCost!.Value, cost.Parts.Sum(p => p.Total!.Value), 9);
        Assert.Equal(cost.MaterialCost!.Value + cost.MachineCost!.Value + cost.SetupCost!.Value + 69, cost.TotalCost.Value, 9);

        // The copy WithIdle makes keeps it.
        Assert.Equal(69, cost.WithIdle(0, 0, rates).PackingCost!.Value, 9);

        // A weight it cannot know leaves packing, handling and the total unknown, never zero.
        var unknown = PlateCostBreakdown.From(PlateMaterialShare.From(plate), null,
            new SheetCost(200, SheetCostBasis.PlateCost), rates, chargeFullSheet: false, remnantArea: 0,
            poundsOf: part => ReferenceEquals(part, large) ? null : 1.5);
        Assert.Null(unknown.PackingCost);
        Assert.Null(unknown.HandlingCost);

        // Without a packing rate, no weight is needed.
        Assert.Equal(0, Cost(plate, rates with { PackingPerPound = 0 }).PackingCost);
        Assert.Throws<ArgumentOutOfRangeException>(() => Cost(plate, rates with { PackingPerPound = -1 }));
    }

    [Fact]
    public void Idle_SpreadsTheLoadWaitByAreaAndTheUnloadWaitByUnloadMinutes()
    {
        var plate = Plate(quantity: 3);
        var large = plate.Parts[0];
        var cost = PlateCostBreakdown.From(PlateMaterialShare.From(plate),
            PlateTimeBreakdown.From(CutSimulation.Build(plate, Parameters), plate),
            new SheetCost(200, SheetCostBasis.PlateCost), Handling, chargeFullSheet: false, remnantArea: 0,
            unloadOf: part => ReferenceEquals(part, large) ? UnloadHandling.Crane : UnloadHandling.OnePerson)
            .WithIdle(loadIdleMinutes: 2, unloadIdleMinutes: 13, Handling);

        Assert.Equal(15, cost.IdleMinutes!.Value, 9);
        Assert.Equal(15 / 60.0 * 60, cost.IdleCost!.Value, 9);
        // Load wait by area (0.9); unload wait by unload minutes (crane 6 of 6.5 per copy).
        Assert.Equal(2 / 60.0 * 60 * 0.9 + 13 / 60.0 * 60 * 6 / 6.5, cost.Parts[0].Idle!.Value, 9);
        Assert.Equal(cost.IdleCost.Value, cost.Parts.Sum(p => p.Idle!.Value), 9);
        Assert.Equal(cost.TotalCost!.Value, cost.Parts.Sum(p => p.Total!.Value), 9);
        Assert.Equal(cost.MaterialCost!.Value + cost.MachineCost!.Value + cost.SetupCost!.Value + cost.HandlingCost!.Value
            + cost.IdleCost.Value, cost.TotalCost.Value, 9);
    }

    [Fact]
    public void Idle_UnknownOrWithoutAnHourlyRate_IsNullMoney()
    {
        var unknown = Cost(Plate(quantity: 1), Handling).WithIdle(null, 0, Handling);
        var noRate = Cost(Plate(quantity: 1), Handling with { HourlyRate = null })
            .WithIdle(1, 0, Handling with { HourlyRate = null });
        var none = Cost(Plate(quantity: 1), Handling).WithIdle(0, 0, Handling);

        Assert.Null(unknown.IdleMinutes);
        Assert.Null(unknown.TotalCost);
        Assert.Null(noRate.IdleCost);
        Assert.Equal(0, none.IdleCost);
        Assert.NotNull(none.TotalCost);
    }

    [Fact]
    public void Handling_WithoutALaborRate_IsUnknownOnlyWhenThereAreMinutes()
    {
        var noLabor = Cost(Plate(quantity: 1), Handling with { LaborRate = null });
        var noMinutes = Cost(Plate(quantity: 1), new CostRates { HourlyRate = 60 });

        Assert.Null(noLabor.LoadCost);
        Assert.Null(noLabor.UnloadCost);
        Assert.Null(noLabor.TotalCost);
        Assert.All(noLabor.Parts, part => Assert.Null(part.Handling));
        Assert.NotNull(noLabor.MaterialCost);
        Assert.Equal(0, noMinutes.HandlingCost);
        Assert.NotNull(noMinutes.TotalCost);
        Assert.All(noMinutes.Parts, part => Assert.Equal(UnloadHandling.OnePerson, part.UnloadHandling));
    }

    [Fact]
    public void Handling_AtALaborRateOfZero_CostsNothing()
    {
        var free = Cost(Plate(quantity: 1), Handling with { LaborRate = 0 });

        Assert.True(free.LoadMinutes + free.UnloadMinutes > 0);
        Assert.Equal(0, free.LoadCost);
        Assert.Equal(0, free.UnloadCost);
        Assert.Equal(0, free.HandlingCost);
        Assert.NotNull(free.TotalCost);
        Assert.All(free.Parts, part => Assert.Equal(0, part.Handling));
    }

    [Fact]
    public void InvalidRates_AreRefused()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => Cost(Plate(1), new CostRates { MaterialMarkup = -1 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => Cost(Plate(1), new CostRates { SalvageRate = 1.5 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => Cost(Plate(1), new CostRates { HourlyRate = -5 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => Cost(Plate(1), new CostRates(), remnantArea: -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => Cost(Plate(1), new CostRates { LaborRate = -1 }));
        Assert.Throws<ArgumentOutOfRangeException>(() => Cost(Plate(1), new CostRates { LoadMinutes = double.NaN }));
        Assert.Throws<ArgumentOutOfRangeException>(() => Cost(Plate(1), new CostRates { CraneUnloadMinutes = -2 }));
    }
}
