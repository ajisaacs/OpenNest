using OpenNest.CNC;
using OpenNest.Data;
using OpenNest.Desktop.Estimating;
using OpenNest.Estimating;
using OpenNest.Geometry;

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
    public void AnUntimedPlateLeavesItsNeighborsIdleAsAnUpperBound()
    {
        var machine = CostEstimateFixture.Laser("60x120");
        var nest = CostEstimateFixture.Nest(machine);
        var bracket = nest.Drawings.Single();
        nest.Plates[0].Quantity = 1;
        for (var i = 0; i < 3; i++)
        {
            var plate = new Plate(60, 120) { Quantity = 1 };
            plate.Parts.Add(new Part(bracket, new Vector(1, 1)));
            plate.Parts.Add(new Part(bracket, new Vector(15, 1)));
            nest.Plates.Add(plate);
        }
        // Plate 4 is last: nothing waits beside it, so it makes no idle approximate.
        var untimed = new[] { nest.Plates[1], nest.Plates[3] };
        var estimate = NestEstimator.Estimate(nest, new NestEstimateOptions
        {
            CutParameters = CostEstimateFixture.Feeds,
            PlanUnplanned = false,
            ShopRates = Rates(),
            Machine = machine,
            Simulate = (plate, parameters) => untimed.Contains(plate)
                ? throw new InvalidOperationException("Made-up timing failure.")
                : CutSimulation.Build(plate, parameters),
        });

        // While the untimed plate 2 cuts, plate 1 unloads (2 parts, 2 min) and plate 3 loads (4 min):
        // its cut counts as zero, so all 6 min is wait, split 2 : 4 at the hourly rate. Plate 3's
        // own cut is known, so plate 4's load wait is exact.
        var plates = estimate.Plates;
        Assert.Null(plates[1].Time);
        Assert.Null(plates[1].Cost.MachineCost);
        Assert.Null(plates[1].Cost.TotalCost);
        Assert.Equal(2, plates[0].Cost.IdleMinutes!.Value, 9);
        Assert.Equal(4, plates[2].Cost.IdleMinutes!.Value, 9);
        Assert.Null(plates[3].Time);
        Assert.Equal(2 / 60.0 * 100, plates[0].Cost.IdleCost!.Value, 9);
        Assert.NotNull(plates[0].Cost.TotalCost);
        Assert.NotNull(plates[2].Cost.TotalCost);
        Assert.Contains(estimate.Warnings, w => w.Contains("could not be timed"));
        Assert.Contains(estimate.Warnings, w => w.StartsWith("The machine idle of plates 1, 3 is approximate")
            && w.Contains("plate 2 could not be timed") && w.Contains("may be high"));
        Assert.DoesNotContain(estimate.Warnings, w => w.Contains("plates 2, 4"));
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

    private const string LaborNotCharged = "Labor rate is 0: loading and unloading are not charged separately.";

    [Fact]
    public void ALaborRateOfZero_ChargesNoSeparateLaborAndSaysSo()
    {
        var charged = Estimate(Rates());
        var estimate = Estimate(Rates(laborRate: 0));

        Assert.Equal(0, estimate.Rates.LaborRate);
        Assert.Equal(0, estimate.LoadCost);
        Assert.Equal(0, estimate.UnloadCost);
        Assert.Equal(0, estimate.HandlingCost);
        Assert.NotNull(estimate.TotalCost);
        Assert.NotNull(estimate.Drawings.Single().TotalCost);
        Assert.Equal(TimeSpan.FromMinutes(12), estimate.HandlingTime);
        Assert.Contains(LaborNotCharged, estimate.Warnings);
        Assert.DoesNotContain(estimate.Warnings, w => w.Contains("no usable labor rate"));
        // The note is informational: the estimate is as complete as one with a labor rate.
        Assert.Equal(charged.IsComplete, estimate.IsComplete);
        Assert.DoesNotContain(LaborNotCharged, charged.Warnings);
    }

    [Fact]
    public void ALaborRateNotSet_ReadsAsZero()
    {
        var stored = ShopRates.Parse(Rates().ToJson().Replace("\"laborRate\": 30", "\"laborRate\": null"), out var status);

        Assert.Equal(ShopRatesStatus.Ok, status);
        Assert.Equal(0, stored.LaborRate);
        var estimate = Estimate(stored);
        Assert.Equal(0, estimate.HandlingCost);
        Assert.Contains(LaborNotCharged, estimate.Warnings);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(double.NaN)]
    public void AnInvalidLaborRate_LeavesHandlingUnknownAndWarned(double laborRate)
    {
        var estimate = Estimate(Rates(laborRate: laborRate));

        Assert.Null(estimate.Rates.LaborRate);
        Assert.Null(estimate.HandlingCost);
        Assert.Null(estimate.TotalCost);
        Assert.Null(estimate.Drawings.Single().TotalCost);
        Assert.NotNull(estimate.MaterialCost);
        Assert.Equal(TimeSpan.FromMinutes(12), estimate.HandlingTime);
        Assert.Contains(estimate.Warnings, w => w.Contains("no usable labor rate"));
        Assert.DoesNotContain(LaborNotCharged, estimate.Warnings);
    }

    [Fact]
    public void WithoutHandlingMinutes_NoLaborRateIsNeeded()
    {
        var estimate = Estimate(CostEstimateFixture.Rates());

        Assert.Equal(0, estimate.HandlingCost);
        Assert.NotNull(estimate.TotalCost);
        Assert.DoesNotContain(estimate.Warnings, w => w.Contains("labor rate", StringComparison.OrdinalIgnoreCase));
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
