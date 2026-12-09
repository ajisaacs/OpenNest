using OpenNest.Data;
using OpenNest.Desktop.Estimating;
using OpenNest.Estimating;

namespace OpenNest.Desktop.Tests.Estimating;

/// <summary>Sheet loading and part unloading in a nest estimate, with made-up rates.</summary>
public class NestEstimatorHandlingTests
{
    // The fixture's bracket: 10 x 10 x 0.25 in of steel.
    private const double BracketPounds = 100 * 0.25 * CostEstimateFixture.SteelDensity;

    private static ShopRates Rates(double laborRate = 30, double twoPeoplePounds = 0, double flimsyRatio = 0)
    {
        var rates = CostEstimateFixture.Rates();
        rates.LaborRate = laborRate;
        rates.Handling = new HandlingSettings
        {
            LoadMinutesPerSheet = 4,
            OnePersonMinutes = 1,
            TwoPeopleMinutes = 2,
            CraneMinutes = 6,
            TwoPeoplePounds = twoPeoplePounds,
            CranePounds = 0,
            FlimsyRatio = flimsyRatio,
        };
        return rates;
    }

    private static NestEstimate Estimate(ShopRates rates, Action<Nest>? edit = null)
    {
        var machine = CostEstimateFixture.Laser("60x120");
        var nest = CostEstimateFixture.Nest(machine);
        edit?.Invoke(nest);
        return CostEstimateFixture.Estimate(nest, machine, rates);
    }

    [Fact]
    public void LoadsEverySheetAndUnloadsEveryPartAtTheLaborRate()
    {
        var estimate = Estimate(Rates());

        // Two copies of a plate holding two brackets: two sheets loaded, four parts unloaded by one person.
        Assert.Equal(8, estimate.LoadMinutes, 9);
        Assert.Equal(4, estimate.UnloadMinutes, 9);
        Assert.Equal(TimeSpan.FromMinutes(12), estimate.HandlingTime);
        Assert.Equal(8 / 60.0 * 30, estimate.LoadCost!.Value, 9);
        Assert.Equal(4 / 60.0 * 30, estimate.UnloadCost!.Value, 9);
        Assert.Equal(30, estimate.Rates.LaborRate);
        var bracket = estimate.Drawings.Single();
        Assert.Equal(UnloadHandling.OnePerson, bracket.Unload.Handling);
        Assert.Equal(BracketPounds, bracket.Unload.Pounds!.Value, 9);
        Assert.Equal(40, bracket.Unload.LengthRatio!.Value, 9);
        Assert.Equal(estimate.HandlingCost!.Value, bracket.HandlingCost!.Value, 9);
        Assert.Equal(estimate.TotalCost!.Value, bracket.TotalCost!.Value, 9);
        Assert.Equal(estimate.MaterialCost!.Value + estimate.MachineCost!.Value + estimate.SetupCost!.Value
            + estimate.HandlingCost.Value + estimate.IdleCost!.Value, estimate.TotalCost.Value, 9);
        Assert.Equal(bracket.HandlingCost.Value / 4, bracket.HandlingCostPerPiece!.Value, 9);
    }

    [Fact]
    public void TheMachineWaitsWhenLoadingTheNextSheetOutlastsTheCut()
    {
        var estimate = Estimate(Rates());

        // Two sheets: the second loads (4 min) while the first cuts, so the machine waits the rest
        // at the hourly rate. The first sheet loads before the program and the last unloads after it.
        var cut = estimate.Plates.Single().Time.Total.TotalMinutes;
        Assert.InRange(cut, 0.01, 3.99);
        Assert.Equal(4 - cut, estimate.IdleMinutes!.Value, 9);
        Assert.Equal(TimeSpan.FromMinutes(4 - cut), estimate.IdleTime);
        Assert.Equal((4 - cut) / 60 * 100, estimate.IdleCost!.Value, 9);
        var bracket = estimate.Drawings.Single();
        Assert.Equal(estimate.IdleCost.Value, bracket.IdleCost!.Value, 9);
        Assert.Equal(estimate.TotalCost!.Value, bracket.TotalCost!.Value, 9);
    }

    [Fact]
    public void NoHandlingMinutesMeansNoWait()
    {
        var rates = Rates();
        rates.Handling = new HandlingSettings();
        var estimate = Estimate(rates);

        Assert.Equal(0, estimate.IdleMinutes);
        Assert.Equal(0, estimate.IdleCost);
    }

    [Fact]
    public void AWaitWithoutAnHourlyRateIsUnknownMoney()
    {
        var rates = Rates();
        rates.Machines.Clear();
        var estimate = Estimate(rates);

        Assert.True(estimate.IdleMinutes > 0);
        Assert.Null(estimate.IdleCost);
        Assert.Null(estimate.Drawings.Single().IdleCost);
    }

    [Fact]
    public void TheWeightLimitPicksTwoPeople()
    {
        var estimate = Estimate(Rates(twoPeoplePounds: BracketPounds - 1));

        Assert.Equal(UnloadHandling.TwoPeople, estimate.Drawings.Single().Unload.Handling);
        Assert.Equal(8, estimate.UnloadMinutes, 9);
    }

    [Fact]
    public void ALongPartForItsThicknessTakesTwoPeople()
    {
        // 10 in long in 0.25 in sheet is a ratio of 40.
        Assert.Equal(UnloadHandling.TwoPeople, Estimate(Rates(flimsyRatio: 30)).Drawings.Single().Unload.Handling);
        Assert.Equal(UnloadHandling.OnePerson, Estimate(Rates(flimsyRatio: 50)).Drawings.Single().Unload.Handling);
    }

    [Fact]
    public void AnEtchedLabelApartFromThePart_DoesNotLengthenIt()
    {
        // A scribe stroke 30 in past the 10 in part would make the box 40 in long (a ratio of 160).
        var estimate = Estimate(Rates(flimsyRatio: 50), nest =>
        {
            var program = nest.Drawings.Single().Program;
            program.Codes.Add(new CNC.RapidMove(40, 0));
            program.Codes.Add(new CNC.LinearMove(40, 2) { Layer = CNC.LayerType.Scribe });
        });

        var unload = estimate.Drawings.Single().Unload;
        Assert.Equal(40, unload.LengthRatio!.Value, 9);
        Assert.Equal(UnloadHandling.OnePerson, unload.Handling);
    }

    [Fact]
    public void TheDrawingsOwnChoiceWins()
    {
        var estimate = Estimate(Rates(twoPeoplePounds: 1),
            nest => nest.Drawings.Single().UnloadOverride = UnloadHandling.Crane);

        var unload = estimate.Drawings.Single().Unload;
        Assert.Equal(UnloadHandling.Crane, unload.Handling);
        Assert.True(unload.Overridden);
        Assert.Equal(24, estimate.UnloadMinutes, 9);
        Assert.All(estimate.Plates.Single().Cost.Parts, part => Assert.Equal(UnloadHandling.Crane, part.UnloadHandling));
    }

    [Fact]
    public void WithoutALaborRate_HandlingIsUnknownAndWarned()
    {
        var estimate = Estimate(Rates(laborRate: 0));

        Assert.Null(estimate.Rates.LaborRate);
        Assert.Null(estimate.HandlingCost);
        Assert.Null(estimate.TotalCost);
        Assert.Null(estimate.Drawings.Single().TotalCost);
        Assert.NotNull(estimate.MaterialCost);
        Assert.Equal(TimeSpan.FromMinutes(12), estimate.HandlingTime);
        Assert.Contains(estimate.Warnings, w => w.Contains("no labor rate"));
    }

    [Fact]
    public void WithoutHandlingMinutes_NoLaborRateIsNeeded()
    {
        var estimate = Estimate(CostEstimateFixture.Rates());

        Assert.Equal(0, estimate.HandlingCost);
        Assert.NotNull(estimate.TotalCost);
        Assert.DoesNotContain(estimate.Warnings, w => w.Contains("labor rate"));
    }

    [Fact]
    public void AnUnknownWeight_IsWarnedWhenWeightLimitsAreSet()
    {
        var machine = CostEstimateFixture.Laser("60x120");
        var nest = CostEstimateFixture.Nest(machine);
        nest.Material = new Material("Unobtainium", "");
        var estimate = CostEstimateFixture.Estimate(nest, machine, Rates(twoPeoplePounds: 1));

        var unload = estimate.Drawings.Single().Unload;
        Assert.Null(unload.Pounds);
        Assert.Equal(UnloadHandling.OnePerson, unload.Handling);
        Assert.Contains(estimate.Warnings, w => w.StartsWith("1001 A01 PT01: its weight is unknown"));
    }
}
