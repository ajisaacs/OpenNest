using System.Globalization;
using OpenNest.Desktop.Estimating;
using OpenNest.Estimating;
using OpenNest.Geometry;

namespace OpenNest.Desktop.Tests.Estimating;

public class SheetCostEditTests
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    [Theory]
    [InlineData(null)]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void UnknownMoneyIsADash_NeverZero(double? money)
    {
        Assert.Equal(MoneyText.Unknown, MoneyText.Format(money, Us));
        Assert.NotEqual(0.0.ToString("C2", Us), MoneyText.Format(money, Us));
    }

    [Fact]
    public void KnownMoneyIsCurrency()
    {
        Assert.Equal("$0.00", MoneyText.Format(0, Us));
        Assert.Equal("$1,234.57", MoneyText.Format(1234.567, Us));
    }

    [Theory]
    [InlineData("", null)]
    [InlineData("   ", null)]
    [InlineData("0", 0.0)]
    [InlineData("125.5", 125.5)]
    [InlineData("$1,250.50", 1250.5)]
    public void CostTextReads(string text, double? expected)
    {
        Assert.True(MoneyText.TryParseCost(text, out var cost, Us));
        Assert.Equal(expected, cost);
    }

    [Theory]
    [InlineData("-1")]
    [InlineData("($5)")]
    [InlineData("abc")]
    [InlineData("NaN")]
    public void NegativeOrUnreadableCostIsRefused(string text) =>
        Assert.False(MoneyText.TryParseCost(text, out _, Us));

    [Theory]
    [InlineData("en-US", "1,234.50", 1234.5)]
    [InlineData("en-US", "$1,234,567", 1234567.0)]
    [InlineData("en-US", "12,345", 12345.0)]
    [InlineData("de-DE", "1.234,50", 1234.5)]
    [InlineData("de-DE", "1.234,50 €", 1234.5)]
    [InlineData("de-DE", "0,55", 0.55)]
    [InlineData("de-DE", "1234,5", 1234.5)]
    public void WellPlacedGroupSeparatorsRead(string culture, string text, double expected)
    {
        Assert.True(MoneyText.TryParseCost(text, out var cost, CultureInfo.GetCultureInfo(culture)));
        Assert.Equal(expected, cost);
    }

    // A decimal separator from another culture is not grouping: reading it as one multiplies.
    [Theory]
    [InlineData("en-US", "0,55")]
    [InlineData("en-US", "1,5")]
    [InlineData("en-US", "1,23,456")]
    [InlineData("en-US", "1234,56.7")]
    [InlineData("en-US", ",5")]
    [InlineData("de-DE", "1.5")]
    [InlineData("de-DE", "0.55")]
    [InlineData("de-DE", "12.34,5")]
    public void MisplacedGroupSeparatorsAreRefused(string culture, string text) =>
        Assert.False(MoneyText.TryParseCost(text, out _, CultureInfo.GetCultureInfo(culture)));

    [Fact]
    public void CostTextRoundTripsExactly()
    {
        var cost = 1 / 3.0;
        Assert.True(MoneyText.TryParseCost(MoneyText.FormatCost(cost, Us), out var read, Us));
        Assert.Equal(cost, read);
        Assert.Equal("", MoneyText.FormatCost(null, Us));
    }

    [Theory]
    [InlineData(null, ChargeFullSheetChoice.Automatic)]
    [InlineData(true, ChargeFullSheetChoice.Yes)]
    [InlineData(false, ChargeFullSheetChoice.No)]
    public void ChargeFullSheetChoicesRoundTrip(bool? stored, ChargeFullSheetChoice choice)
    {
        Assert.Equal(choice, SheetCostText.ChoiceOf(stored));
        Assert.Equal(stored, SheetCostText.ValueOf(choice));
    }

    [Fact]
    public void AutomaticSaysWhatItResolvesTo()
    {
        Assert.Contains("now Yes", SheetCostText.AutomaticItem(false));
        Assert.Contains("now No", SheetCostText.AutomaticItem(true));
        Assert.Contains("now No", SheetCostText.AutomaticItem(null));
        Assert.Equal("Automatic", SheetCostText.AutomaticItem(null, known: false));
        Assert.Equal(new[] { "Yes", "No" }, SheetCostText.ChargeFullSheetItems(true).Skip(1));
    }

    [Fact]
    public void ContextShowsTheCostABlankBoxWouldUse()
    {
        var machine = CostEstimateFixture.Laser("60x120");
        var nest = CostEstimateFixture.Nest(machine);
        var context = new PlateCostContext(nest, machine, CostEstimateFixture.Rates());
        var plate = nest.Plates[0];
        plate.Cost = 999; // the plate's own cost is not what a blank box gives

        var byWeight = context.AutomaticCost(plate);
        Assert.Equal(SheetCostBasis.Weight, byWeight.Basis);
        Assert.Equal(60 * 120 * 0.25 * CostEstimateFixture.SteelDensity * 0.5, byWeight.Amount!.Value, 9);
        Assert.StartsWith("Blank uses $", SheetCostText.BlankCostText(byWeight, Us));
        Assert.EndsWith("(by weight)", SheetCostText.BlankCostText(byWeight, Us));

        nest.PlateDefaults.Cost = 80;
        Assert.Equal(new SheetCost(80, SheetCostBasis.NestDefault), context.AutomaticCost(plate));
        Assert.Equal(SheetCostBasis.Weight, context.AutomaticCost(new Plate(new Size(48, 96))).Basis);

        Assert.True(context.IsStocked(plate));
        Assert.False(context.IsStocked(new Plate(new Size(48, 96))));
        Assert.Equal(999, plate.Cost); // only read
    }

    [Fact]
    public void WithoutAPriceABlankCostHasNone()
    {
        var machine = CostEstimateFixture.Laser();
        var nest = CostEstimateFixture.Nest(machine);
        var context = new PlateCostContext(nest, machine, new Data.ShopRates());

        Assert.Equal(SheetCost.None, context.AutomaticCost(nest.Plates[0]));
        Assert.StartsWith("Blank: no sheet cost", SheetCostText.BlankCostText(SheetCost.None, Us));
        Assert.Null(context.IsStocked(nest.Plates[0]));
    }
}
