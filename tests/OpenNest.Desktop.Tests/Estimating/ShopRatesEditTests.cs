using System.Globalization;
using System.Text.Json;
using OpenNest.Data;
using OpenNest.Desktop.Estimating;

namespace OpenNest.Desktop.Tests.Estimating;

public class ShopRatesEditTests
{
    private static readonly CultureInfo Us = CultureInfo.GetCultureInfo("en-US");

    private static ShopRates Stored() => ShopRates.Parse("""
        {
          "machines": { "laser 1": { "hourlyRate": 100, "efficiency": 0.8 }, "Old Laser": { "hourlyRate": 60 } },
          "materials": [ { "name": "Mild Steel", "grade": "", "pricePerPound": 0.5 } ],
          "materialMarkup": 1.25, "laborRate": 40, "setupMinutes": 12,
          "remnantCredit": { "enabled": true, "salvageRate": 0.4, "minimumDimension": 10 },
          "futureField": { "kept": true }
        }
        """, out _);

    [Fact]
    public void ListsMachinesOnFileThenRatedOnesNotOnFile()
    {
        var edit = ShopRatesEdit.From(Stored(), new[] { "Laser 2", "Laser  1" }, Us);

        Assert.Equal(new[] { "Laser  1", "Laser 2", "Old Laser" }, edit.Machines.Select(m => m.Machine));
        Assert.Equal(new MachineRateRow("Laser  1", "100", "0.8"), edit.Machines[0]);
        Assert.Equal(new MachineRateRow("Laser 2", "", "1"), edit.Machines[1]);
        Assert.False(edit.Machines[2].OnFile);
        Assert.Equal(new MaterialPriceRow("Mild Steel", "", "0.5"), edit.Materials.Single());
        Assert.Equal(1.25, edit.MaterialMarkup);
        Assert.True(edit.RemnantCreditEnabled);
        Assert.Equal(0.4, edit.SalvageRate);
    }

    [Fact]
    public void SavingAnUntouchedDialogKeepsEveryValueAndUnknownFields()
    {
        var stored = Stored();
        var edit = ShopRatesEdit.From(stored, new[] { "Laser 1", "Laser 2" }, Us);

        Assert.True(edit.TryBuild(stored, out var rates, out var errors, Us), string.Join("; ", errors));

        Assert.Equal(100, rates!.FindMachine("Laser 1")!.HourlyRate);
        Assert.Equal(0.8, rates.FindMachine("Laser 1")!.Efficiency);
        Assert.Equal(60, rates.FindMachine("Old Laser")!.HourlyRate);
        Assert.Null(rates.FindMachine("Laser 2")); // offered, never rated: not saved
        Assert.Equal(0.5, rates.FindMaterialPrice("Mild Steel", "A36")!.PricePerPound);
        Assert.Equal(40, rates.LaborRate);
        Assert.Equal(12, rates.SetupMinutes);
        Assert.True(rates.RemnantCredit.Enabled);
        Assert.Equal(10, rates.RemnantCredit.MinimumDimension);
        using var json = JsonDocument.Parse(rates.ToJson());
        Assert.True(json.RootElement.GetProperty("futureField").GetProperty("kept").GetBoolean());
    }

    [Theory]
    [InlineData("-5", "1", "hourly rate")]
    [InlineData("abc", "1", "hourly rate")]
    [InlineData("100", "0", "efficiency")]
    [InlineData("100", "-0.5", "efficiency")]
    [InlineData("100", "1.6", "efficiency")]
    [InlineData("100", "80", "efficiency")]
    public void RefusesOutOfRangeMachineRates(string hourly, string efficiency, string named)
    {
        var edit = new ShopRatesEdit { Machines = new[] { new MachineRateRow("Laser 1", hourly, efficiency) } };

        Assert.False(edit.TryBuild(new ShopRates(), out var rates, out var errors, Us));
        Assert.Null(rates);
        Assert.Contains(errors, e => e.StartsWith("Laser 1:") && e.Contains(named));
    }

    [Theory]
    [InlineData("en-US", "1,5", "0.8")]
    [InlineData("en-US", "90", "0,8")]
    [InlineData("de-DE", "1.5", "0,8")]
    public void RefusesMisplacedGroupSeparators(string culture, string hourly, string efficiency)
    {
        var edit = new ShopRatesEdit { Machines = new[] { new MachineRateRow("Laser 1", hourly, efficiency) } };

        Assert.False(edit.TryBuild(new ShopRates(), out var rates, out _, CultureInfo.GetCultureInfo(culture)));
        Assert.Null(rates);
    }

    [Theory]
    [InlineData("en-US", "1,250.50", "0.8", "0.55")]
    [InlineData("de-DE", "1.250,50", "0,8", "0,55")]
    public void ReadsRatesInTheirCulture(string culture, string hourly, string efficiency, string price)
    {
        var edit = new ShopRatesEdit
        {
            Machines = new[] { new MachineRateRow("Laser 1", hourly, efficiency) },
            Materials = new[] { new MaterialPriceRow("Mild Steel", "", price) },
        };

        Assert.True(edit.TryBuild(new ShopRates(), out var rates, out var errors, CultureInfo.GetCultureInfo(culture)),
            string.Join("; ", errors));
        Assert.Equal(1250.5, rates!.FindMachine("Laser 1")!.HourlyRate);
        Assert.Equal(0.8, rates.FindMachine("Laser 1")!.Efficiency);
        Assert.Equal(0.55, rates.FindMaterialPrice("Mild Steel", "")!.PricePerPound);
    }

    [Theory]
    [InlineData("1.5")]
    [InlineData("0.05")]
    [InlineData("")]
    public void TakesEfficienciesUpToTheLimit(string efficiency)
    {
        var edit = new ShopRatesEdit { Machines = new[] { new MachineRateRow("Laser 1", "90", efficiency) } };

        Assert.True(edit.TryBuild(new ShopRates(), out var rates, out _, Us));
        Assert.Equal(efficiency == "" ? 1 : double.Parse(efficiency, Us), rates!.FindMachine("Laser 1")!.Efficiency);
    }

    [Fact]
    public void ChecksMaterialRows()
    {
        var edit = new ShopRatesEdit
        {
            Materials = new[]
            {
                new MaterialPriceRow("", "", ""), // blank rows are skipped
                new MaterialPriceRow("Mild Steel", "A36", "0.55"),
                new MaterialPriceRow("mild  steel", "a36", "0.6"),
                new MaterialPriceRow("", "304", "2"),
                new MaterialPriceRow("Aluminum", "", ""),
                new MaterialPriceRow("Stainless", "", "-1"),
            },
        };

        Assert.False(edit.TryBuild(new ShopRates(), out _, out var errors, Us));

        Assert.Equal(4, errors.Count);
        Assert.Contains("mild  steel a36 is listed more than once.", errors);
        Assert.Contains(errors, e => e.StartsWith("Material row 4:"));
        Assert.Contains(errors, e => e.StartsWith("Aluminum (any grade):") && e.Contains("price per pound"));
        Assert.Contains(errors, e => e.StartsWith("Stainless (any grade):"));
    }

    [Fact]
    public void RefusesOutOfRangeValues()
    {
        var edit = new ShopRatesEdit
        {
            MaterialMarkup = 0,
            LaborRate = -1,
            SetupMinutes = -1,
            SalvageRate = 1.5,
            MinimumDimension = -2,
        };

        Assert.False(edit.TryBuild(new ShopRates(), out _, out var errors, Us));
        Assert.Equal(5, errors.Count);
    }
}
