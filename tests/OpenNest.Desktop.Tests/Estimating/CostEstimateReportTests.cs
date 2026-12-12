using System.Globalization;
using OpenNest.Data;
using OpenNest.Desktop.Estimating;

namespace OpenNest.Desktop.Tests.Estimating;

public class CostEstimateReportTests
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    [Fact]
    public void UnknownMoneyShowsADash_NeverZero()
    {
        var machine = CostEstimateFixture.Laser("60x120");
        var report = new CostEstimateReport(
            CostEstimateFixture.Estimate(CostEstimateFixture.Nest(machine), machine, new ShopRates()), ShopRatesStatus.Missing, Us);

        foreach (var label in new[] { "Sheets cost", "Material", "Machine", "Setup", "Total" })
            Assert.Equal(MoneyText.Unknown, report.Totals.Single(t => t.Label == label).Value);
        var drawing = report.Drawings.Single();
        Assert.All(new[] { drawing.Material, drawing.Machine, drawing.Setup, drawing.Total, drawing.PerPiece },
            cell => Assert.Equal(MoneyText.Unknown, cell));
        var plate = report.Plates.Single();
        Assert.Equal(MoneyText.Unknown, plate.SheetCost);
        Assert.Equal(MoneyText.Unknown, plate.Cost);
        Assert.Equal("none", plate.Basis);
        // Only handling and idle read zero: no handling minutes are set, so there is nothing to charge.
        Assert.Equal("$0.00", report.Totals.Single(t => t.Label == "Handling").Value);
        Assert.Equal("$0.00", report.Totals.Single(t => t.Label == "Idle").Value);
        Assert.Equal("00s", report.Totals.Single(t => t.Label == "Idle time").Value);
        Assert.Equal("$0.00", drawing.Handling);
        Assert.Equal("$0.00", drawing.Idle);
        Assert.Equal(4, report.ToTabSeparated("N26-0001").Split("$0.00").Length - 1);
        Assert.Equal("No shop rates are set: open Shop Rates to enter them.", report.Warnings[0]);
        Assert.Contains("no hourly rate", report.RatesText);
    }

    [Fact]
    public void PricedEstimateShowsMoneyPerDrawingAndPlate()
    {
        var machine = CostEstimateFixture.Laser("60x120");
        var estimate = CostEstimateFixture.Estimate(CostEstimateFixture.Nest(machine), machine, CostEstimateFixture.Rates());
        var report = new CostEstimateReport(estimate, ShopRatesStatus.Ok, Us);

        Assert.Equal(MoneyText.Format(estimate.TotalCost, Us), report.Totals.Single(t => t.Label == "Total").Value);
        Assert.Equal("2", report.Totals.Single(t => t.Label == "Sheets").Value);
        Assert.DoesNotContain(report.Totals, t => t.Label == "Remnant credit"); // credit is off
        var drawing = report.Drawings.Single();
        Assert.Equal("1001 A01 PT01", drawing.Drawing);
        Assert.Equal("4 (1 unplaced)", drawing.Quantity);
        Assert.Equal(MoneyText.Format(estimate.Drawings[0].TotalCostPerPiece, Us), drawing.PerPiece);
        var plate = report.Plates.Single();
        Assert.Equal(("1", "2", "by weight", "No"), (plate.Plate, plate.Quantity, plate.Basis, plate.FullSheet));
        Assert.StartsWith("Unplanned", plate.Plan);
        Assert.Contains("Rates: $100.00/h, ", report.RatesText);
        // Point at the time per piece: it is split by kind.
        Assert.StartsWith("Per piece:", drawing.TimeNote);
        Assert.Contains("Cut, outside ", drawing.TimeNote);
        Assert.Contains("Pierce ", drawing.TimeNote);
        Assert.Equal("Total", report.TimeRows.Single(r => r.IsTotal).Cells[0]);
    }

    [Fact]
    public void HandlingShowsInTheTotalsAndPerDrawing()
    {
        var machine = CostEstimateFixture.Laser("60x120");
        var nest = CostEstimateFixture.Nest(machine);
        nest.Drawings.Single().UnloadOverride = UnloadHandling.Crane;
        var rates = CostEstimateFixture.Rates();
        rates.LaborRate = 30;
        rates.Handling = new HandlingSettings { LoadMinutesPerSheet = 4, CraneMinutes = 6 };
        var estimate = CostEstimateFixture.Estimate(nest, machine, rates);
        var report = new CostEstimateReport(estimate, ShopRatesStatus.Ok, Us);

        Assert.Equal(MoneyText.Format(estimate.HandlingCost, Us), report.Totals.Single(t => t.Label == "Handling").Value);
        Assert.Equal("32m 00s", report.Totals.Single(t => t.Label == "Handling time").Value);
        var drawing = report.Drawings.Single();
        Assert.Equal("Crane (set)", drawing.Unload);
        Assert.StartsWith("Set on the drawing", drawing.UnloadNote);
        Assert.Contains("Weight 7.1 lb", drawing.UnloadNote);
        Assert.Equal(MoneyText.Format(estimate.Drawings[0].HandlingCost, Us), drawing.Handling);
        Assert.Contains("Unloading ", drawing.HandlingNote);
        Assert.Contains("labor $30.00/h, load 4 min, unload 0/0/6 min", report.RatesText);
    }

    [Fact]
    public void AShopOnKilogramsReadsWeightsInKilograms_ForTheSameMoney()
    {
        var machine = CostEstimateFixture.Laser("60x120");
        var nest = CostEstimateFixture.Nest(machine);
        var rates = CostEstimateFixture.Rates();
        rates.Machines[machine.Name].PackingPerPound = 0.45359237; // 1 per kilogram
        var pounds = CostEstimateFixture.Estimate(nest, machine, rates);
        rates.WeightUnit = WeightUnit.Kilograms;
        var kilograms = CostEstimateFixture.Estimate(nest, machine, rates);
        var report = new CostEstimateReport(kilograms, ShopRatesStatus.Ok, Us);

        Assert.Equal(pounds.TotalCost, kilograms.TotalCost);
        Assert.Contains("Weight 3.2 kg", report.Drawings.Single().UnloadNote);
        Assert.Contains(", packing $1.00/kg", report.RatesText);
        Assert.Contains(", packing $0.45/lb", new CostEstimateReport(pounds, ShopRatesStatus.Ok, Us).RatesText);
    }

    [Fact]
    public void ALaborRateOfZeroReadsAsNoSeparateCharge()
    {
        var machine = CostEstimateFixture.Laser("60x120");
        var rates = CostEstimateFixture.Rates();
        rates.LaborRate = 0;
        rates.Handling = new HandlingSettings { LoadMinutesPerSheet = 4 };
        var estimate = CostEstimateFixture.Estimate(CostEstimateFixture.Nest(machine), machine, rates);
        var report = new CostEstimateReport(estimate, ShopRatesStatus.Ok, Us);

        Assert.Contains(", no separate labor charge, ", report.RatesText);
        Assert.Equal(MoneyText.Format(0, Us), report.Totals.Single(t => t.Label == "Handling").Value);
    }

    [Fact]
    public void RemnantCreditShowsOnlyWhileItIsOn()
    {
        var machine = CostEstimateFixture.Laser("60x120");
        var estimate = CostEstimateFixture.Estimate(CostEstimateFixture.Nest(machine), machine, CostEstimateFixture.Rates(remnantCredit: true));
        var report = new CostEstimateReport(estimate, ShopRatesStatus.Ok, Us);

        Assert.True(estimate.RemnantCredit > 0);
        Assert.Equal("-" + MoneyText.Format(estimate.RemnantCredit, Us), report.Totals.Single(t => t.Label == "Remnant credit").Value);
        Assert.Contains("remnant credit 50%", report.RatesText);
        // Sheets cost, less the credit, plus the markup is the material, and so are the cents shown.
        Assert.Equal(estimate.MaterialCost!.Value,
            estimate.SheetsCost!.Value - estimate.RemnantCredit!.Value + estimate.MaterialMarkupCost!.Value, 6);
        decimal Shown(string label) =>
            decimal.Parse(report.Totals.Single(t => t.Label.StartsWith(label)).Value, NumberStyles.Currency, Us);
        Assert.Equal(Shown(CostEstimateReport.MarkedUpMaterialLabel),
            Shown("Sheets cost") + Shown("Remnant credit") + Shown("Markup"));
    }

    [Fact]
    public void MaterialShowsHowItIsFigured_SheetsCostThenMarkup()
    {
        var machine = CostEstimateFixture.Laser("60x120");
        var estimate = CostEstimateFixture.Estimate(CostEstimateFixture.Nest(machine), machine, CostEstimateFixture.Rates());
        var report = new CostEstimateReport(estimate, ShopRatesStatus.Ok, Us);

        var labels = report.Totals.Select(t => t.Label).ToList();
        var sheets = labels.IndexOf("Sheets cost");
        Assert.Equal(new[] { "Sheets cost", "Markup (25%)", CostEstimateReport.MarkedUpMaterialLabel, "Machine" },
            labels.Skip(sheets).Take(4));
        var markup = report.Totals[sheets + 1];
        Assert.Equal("+" + MoneyText.Format(estimate.MaterialMarkupCost, Us), markup.Value);
        Assert.Equal(CostEstimateTotalStyle.Detail, markup.Style);
        var material = report.Totals[sheets + 2];
        Assert.Equal(MoneyText.Format(estimate.MaterialCost, Us), material.Value);
        Assert.Equal(CostEstimateTotalStyle.Normal, material.Style);
        Assert.Equal(estimate.SheetsCost!.Value * 1.25, estimate.MaterialCost!.Value, 6);
        Assert.Equal(estimate.SheetsCost!.Value * 0.25, estimate.MaterialMarkupCost!.Value, 6);
        // The material steps, the other money and the total are set apart.
        Assert.Equal(new[] { "Sheets cost", "Machine", "Total" }, report.Totals.Where(t => t.StartsGroup).Select(t => t.Label));
    }

    [Fact]
    public void WithoutAMarkup_MaterialIsPlain()
    {
        var machine = CostEstimateFixture.Laser("60x120");
        var rates = CostEstimateFixture.Rates();
        rates.MaterialMarkup = 1;
        var report = new CostEstimateReport(
            CostEstimateFixture.Estimate(CostEstimateFixture.Nest(machine), machine, rates), ShopRatesStatus.Ok, Us);

        Assert.DoesNotContain(report.Totals, t => t.Label.StartsWith("Markup"));
        Assert.Contains(report.Totals, t => t.Label == "Material");
    }

    [Fact]
    public void StatusSaysWhyItIsNotComplete()
    {
        var machine = CostEstimateFixture.Laser("60x120");
        var report = new CostEstimateReport(
            CostEstimateFixture.Estimate(CostEstimateFixture.Nest(machine), machine, CostEstimateFixture.Rates()), ShopRatesStatus.Ok, Us);

        Assert.False(report.IsComplete);
        Assert.StartsWith("Not complete:", report.StatusText);
        Assert.Contains("1 part(s) not placed", report.StatusText);
        Assert.Contains("without a plan", report.StatusText);
    }

    [Fact]
    public void UnreadableRatesAreNamed()
    {
        var machine = CostEstimateFixture.Laser();
        var report = new CostEstimateReport(
            CostEstimateFixture.Estimate(CostEstimateFixture.Nest(machine), machine, new ShopRates()), ShopRatesStatus.Invalid, Us);

        Assert.Equal("The shop rates could not be read, so no money was estimated.", report.Warnings[0]);
    }

    [Fact]
    public void CopiesAsTabSeparatedText()
    {
        var machine = CostEstimateFixture.Laser("60x120");
        var report = new CostEstimateReport(
            CostEstimateFixture.Estimate(CostEstimateFixture.Nest(machine), machine, CostEstimateFixture.Rates()), ShopRatesStatus.Ok, Us);

        var lines = report.ToTabSeparated("N26-0001").Split(Environment.NewLine);

        Assert.Equal("Cost estimate\tN26-0001", lines[0]);
        Assert.Contains(string.Join("\t", CostEstimateReport.DrawingHeaders), lines);
        Assert.Contains(string.Join("\t", CostEstimateReport.PlateHeaders), lines);
        Assert.Contains(lines, l => l.StartsWith("1001 A01 PT01\t4 (1 unplaced)\t"));
        Assert.Contains(lines, l => l.StartsWith("Total\t$"));
        Assert.Contains("Warnings", lines);
    }
}
