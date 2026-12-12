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
          "machines": { "laser 1": { "hourlyRate": 100 }, "Old Laser": { "hourlyRate": 60 } },
          "materials": [ { "name": "Mild Steel", "grade": "", "pricePerPound": 0.5 } ],
          "materialMarkup": 1.25, "laborRate": 40, "setupMinutes": 12,
          "remnantCredit": { "enabled": true, "salvageRate": 0.4, "minimumDimension": 10 },
          "handling": { "loadMinutesPerSheet": 3, "onePersonMinutes": 0.25, "twoPeopleMinutes": 1.5, "craneMinutes": 5,
                        "twoPeoplePounds": 50, "cranePounds": 150, "flimsyRatio": 400 },
          "futureField": { "kept": true }
        }
        """, out _);

    [Fact]
    public void ListsMachinesOnFileThenRatedOnesNotOnFile()
    {
        var edit = ShopRatesEdit.From(Stored(), new[] { "Laser 2", "Laser  1" }, Us);

        Assert.Equal(new[] { "Laser  1", "Laser 2", "Old Laser" }, edit.Machines.Select(m => m.Machine));
        Assert.Equal(new MachineRateRow("Laser  1", "100"), edit.Machines[0]);
        Assert.Equal(new MachineRateRow("Laser 2", ""), edit.Machines[1]);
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
        Assert.Equal(60, rates.FindMachine("Old Laser")!.HourlyRate);
        Assert.Null(rates.FindMachine("Laser 2")); // offered, never rated: not saved
        Assert.Equal(0.5, rates.FindMaterialPrice("Mild Steel", "A36")!.PricePerPound);
        Assert.Equal(40, rates.LaborRate);
        Assert.Equal(12, rates.SetupMinutes);
        Assert.True(rates.RemnantCredit.Enabled);
        Assert.Equal(10, rates.RemnantCredit.MinimumDimension);
        var handling = rates.Handling;
        Assert.Equal((3, 0.25, 1.5, 5.0), (handling.LoadMinutesPerSheet, handling.OnePersonMinutes, handling.TwoPeopleMinutes, handling.CraneMinutes));
        Assert.Equal((50, 150, 400.0), (handling.TwoPeoplePounds, handling.CranePounds, handling.FlimsyRatio));
        using var json = JsonDocument.Parse(rates.ToJson());
        Assert.True(json.RootElement.GetProperty("futureField").GetProperty("kept").GetBoolean());
    }

    [Theory]
    [InlineData("-5")]
    [InlineData("abc")]
    public void RefusesOutOfRangeHourlyRates(string hourly)
    {
        var edit = new ShopRatesEdit { Machines = new[] { new MachineRateRow("Laser 1", hourly) } };

        Assert.False(edit.TryBuild(new ShopRates(), out var rates, out var errors, Us));
        Assert.Null(rates);
        Assert.Contains(errors, e => e.StartsWith("Laser 1:") && e.Contains("hourly rate"));
    }

    [Theory]
    [InlineData("en-US", "1,5")]
    [InlineData("de-DE", "1.5")]
    public void RefusesMisplacedGroupSeparators(string culture, string hourly)
    {
        var edit = new ShopRatesEdit { Machines = new[] { new MachineRateRow("Laser 1", hourly) } };

        Assert.False(edit.TryBuild(new ShopRates(), out var rates, out _, CultureInfo.GetCultureInfo(culture)));
        Assert.Null(rates);
    }

    [Theory]
    [InlineData("en-US", "1,250.50", "0.55")]
    [InlineData("de-DE", "1.250,50", "0,55")]
    public void ReadsRatesInTheirCulture(string culture, string hourly, string price)
    {
        var edit = new ShopRatesEdit
        {
            Machines = new[] { new MachineRateRow("Laser 1", hourly) },
            Materials = new[] { new MaterialPriceRow("Mild Steel", "", price) },
        };

        Assert.True(edit.TryBuild(new ShopRates(), out var rates, out var errors, CultureInfo.GetCultureInfo(culture)),
            string.Join("; ", errors));
        Assert.Equal(1250.5, rates!.FindMachine("Laser 1")!.HourlyRate);
        Assert.Equal(0.55, rates.FindMaterialPrice("Mild Steel", "")!.PricePerPound);
    }

    [Fact]
    public void PackingRate_ShowsSavesAndIsChecked()
    {
        var stored = new ShopRates { Machines = { ["Laser 1"] = new MachineRate { HourlyRate = 100, PackingPerPound = 6.5 } } };
        var edit = ShopRatesEdit.From(stored, new[] { "Laser 1", "Laser 2" }, Us);
        Assert.Equal(new MachineRateRow("Laser 1", "100", true, "6.5"), edit.Machines[0]);

        // A machine with only a packing rate is saved; a bad one is refused.
        edit = edit with { Machines = [edit.Machines[0], new MachineRateRow("Laser 2", "", true, "4")] };
        Assert.True(edit.TryBuild(stored, out var rates, out var errors, Us), string.Join("; ", errors));
        Assert.Equal(6.5, rates!.FindMachine("Laser 1")!.PackingPerPound);
        Assert.Equal((0, 4), (rates.FindMachine("Laser 2")!.HourlyRate, rates.FindMachine("Laser 2")!.PackingPerPound));

        edit = edit with { Machines = [new MachineRateRow("Laser 1", "100", true, "-1")] };
        Assert.False(edit.TryBuild(stored, out _, out errors, Us));
        Assert.Contains(errors, e => e.Contains("packing rate"));
    }

    [Fact]
    public void Kilograms_AreTypedAndShownAsIs_AndStoredInPounds()
    {
        var edit = new ShopRatesEdit
        {
            WeightUnit = WeightUnit.Kilograms,
            Machines = [new MachineRateRow("Laser 1", "100", true, "0.35")],
            Materials = [new MaterialPriceRow("Mild Steel", "", "1.5")],
            TwoPeopleWeight = 20,
            CraneWeight = 70,
        };

        Assert.True(edit.TryBuild(new ShopRates(), out var rates, out var errors, Us), string.Join("; ", errors));
        Assert.Equal(1.5 * 0.45359237, rates!.Materials.Single().PricePerPound, 12);
        Assert.Equal(0.35 * 0.45359237, rates.FindMachine("Laser 1")!.PackingPerPound, 12);
        Assert.Equal(44.092, rates.Handling.TwoPeoplePounds, 3);
        Assert.Equal(154.324, rates.Handling.CranePounds, 3);

        // What was typed shows again after a save and reload, with no conversion noise.
        var shown = ShopRatesEdit.From(ShopRates.Parse(rates.ToJson(), out _), new[] { "Laser 1" }, Us);
        Assert.Equal(WeightUnit.Kilograms, shown.WeightUnit);
        Assert.Equal("1.5", shown.Materials.Single().Price);
        Assert.Equal("0.35", shown.Machines.Single().PackingRate);
        Assert.Equal((20.0, 70.0), (shown.TwoPeopleWeight, shown.CraneWeight));
    }

    [Fact]
    public void ConvertTo_KeepsWhatTheRatesMean()
    {
        var pounds = new ShopRatesEdit
        {
            Machines = [new MachineRateRow("Laser 1", "100", true, "", "5"), new MachineRateRow("Laser 2", "", true, "abc")],
            Materials = [new MaterialPriceRow("Mild Steel", "", "0,55"), new MaterialPriceRow("Aluminum", "", "")],
            TwoPeopleWeight = 50,
        };
        var german = CultureInfo.GetCultureInfo("de-DE");

        var kilograms = pounds.ConvertTo(WeightUnit.Kilograms, german);

        Assert.Equal("1,2125424", kilograms.Materials[0].Price);
        Assert.Equal(22.6796185, kilograms.TwoPeopleWeight, 7);
        Assert.Equal(0, kilograms.CraneWeight); // off stays off
        // Blank and unreadable cells stay as typed; other cells do not change.
        Assert.Equal("", kilograms.Materials[1].Price);
        Assert.Equal(pounds.Machines, kilograms.Machines);

        var back = kilograms.ConvertTo(WeightUnit.Pounds, german);
        Assert.Equal("0,55", back.Materials[0].Price);
        Assert.Equal(50, back.TwoPeopleWeight);
        Assert.Same(back, back.ConvertTo(WeightUnit.Pounds, german));
    }

    [Theory]
    [InlineData(WeightUnit.Pounds, WeightUnit.Kilograms)]
    [InlineData(WeightUnit.Kilograms, WeightUnit.Pounds)]
    public void SwitchingTheUnitAndBack_GivesWhatWasTyped(WeightUnit typedIn, WeightUnit other)
    {
        for (var i = 1; i <= 5000; i++)
        {
            var price = (i * 0.0037m).ToString(Us);
            var edit = new ShopRatesEdit
            {
                WeightUnit = typedIn,
                Materials = [new MaterialPriceRow("Mild Steel", "", price)],
                CraneWeight = i / 10.0,
            };

            var back = edit.ConvertTo(other, Us).ConvertTo(typedIn, Us);

            Assert.Equal(double.Parse(price, Us), double.Parse(back.Materials[0].Price, Us));
            Assert.Equal(edit.CraneWeight, back.CraneWeight);
        }
    }

    [Fact]
    public void APriceProblemNamesTheUnit()
    {
        var edit = new ShopRatesEdit { WeightUnit = WeightUnit.Kilograms, Materials = [new MaterialPriceRow("Aluminum", "", "-1")] };

        Assert.False(edit.TryBuild(new ShopRates(), out _, out var errors, Us));
        Assert.Contains("price per kilogram", Assert.Single(errors));
    }

    [Fact]
    public void SetupMinutes_ShowsSavesAndIsChecked()
    {
        var stored = new ShopRates
        {
            SetupMinutes = 20,
            Machines = { ["Laser 1"] = new MachineRate { HourlyRate = 100, SetupMinutes = 5 }, ["Laser 3"] = new MachineRate { HourlyRate = 80 } },
        };
        var edit = ShopRatesEdit.From(stored, new[] { "Laser 1", "Laser 2", "Laser 3" }, Us);
        Assert.Equal(new MachineRateRow("Laser 1", "100", true, "", "5"), edit.Machines[0]);
        // Blank: the shop default.
        Assert.Equal("", edit.Machines.Single(m => m.Machine == "Laser 3").SetupMinutes);

        // A machine with only setup minutes is saved, zero included; blank keeps the shop default.
        edit = edit with
        {
            Machines = [edit.Machines[0], new MachineRateRow("Laser 2", "", true, "", "0"), new MachineRateRow("Laser 3", "80", true, "", " ")],
        };
        Assert.True(edit.TryBuild(stored, out var rates, out var errors, Us), string.Join("; ", errors));
        Assert.Equal(5, rates!.FindMachine("Laser 1")!.SetupMinutes);
        Assert.Equal((0, (double?)0), (rates.FindMachine("Laser 2")!.HourlyRate, rates.FindMachine("Laser 2")!.SetupMinutes));
        Assert.Null(rates.FindMachine("Laser 3")!.SetupMinutes);
        Assert.Equal(20, rates.SetupMinutes);

        foreach (var bad in new[] { "-1", "abc" })
        {
            edit = edit with { Machines = [new MachineRateRow("Laser 1", "100", true, "", bad)] };
            Assert.False(edit.TryBuild(stored, out _, out errors, Us));
            Assert.Contains(errors, e => e.Contains("setup minutes"));
        }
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

    [Fact]
    public void RefusesNegativeHandlingAndACraneWeightNotAboveTwoPeople()
    {
        Assert.False(new ShopRatesEdit { LoadMinutesPerSheet = -1, FlimsyRatio = -1 }
            .TryBuild(new ShopRates(), out _, out var errors, Us));
        Assert.Equal(new[] { "Handling times must be zero or more.", "Unload limits must be zero (off) or more." }, errors);

        Assert.False(new ShopRatesEdit { TwoPeopleWeight = 150, CraneWeight = 100 }
            .TryBuild(new ShopRates(), out _, out errors, Us));
        Assert.Equal("The crane weight must be above the two-people weight.", Assert.Single(errors));

        // Either weight limit may be off on its own.
        Assert.True(new ShopRatesEdit { TwoPeopleWeight = 0, CraneWeight = 100 }.TryBuild(new ShopRates(), out _, out _, Us));
    }

    // Made-up rates as an older version saved them, with an efficiency on one machine.
    private static ShopRates WithEfficiency() => ShopRates.Parse("""
        {
          "machines": { "laser 1": { "hourlyRate": 100, "efficiency": 0.8, "futureField": 3 }, "Old Laser": { "hourlyRate": 60 } },
          "laborRate": 40,
          "handling": { "loadMinutesPerSheet": 3 },
          "futureField": { "kept": true }
        }
        """, out _);

    [Fact]
    public void AStoredEfficiencyIsNoticedWithTheRateItFoldsInto()
    {
        var stored = WithEfficiency();

        Assert.Equal("Shop rates for 'laser 1' still hold efficiency 0.8, which estimates no longer apply; fold it into "
            + "the hourly rate (100 / 0.8 = 125).", ShopRatesEdit.EfficiencyNotice("laser 1", stored.FindMachine("Laser 1"), Us));
        Assert.Null(ShopRatesEdit.EfficiencyNotice("Old Laser", stored.FindMachine("Old Laser"), Us));
        Assert.Equal(105.88, ShopRatesEdit.FoldedRate(90, 0.85));
    }

    [Fact]
    public void AnUntouchedSaveKeepsTheEfficiency()
    {
        var stored = WithEfficiency();

        Assert.True(ShopRatesEdit.From(stored, new[] { "Laser 1" }, Us).TryBuild(stored, out var rates, out _, Us));

        Assert.Equal(0.8, rates!.FindMachine("Laser 1")!.StoredEfficiency);
        Assert.Equal(100, rates.FindMachine("Laser 1")!.HourlyRate);
    }

    [Fact]
    public void FoldingSetsTheTypedRateOverTheEfficiencyAndDropsIt()
    {
        var stored = WithEfficiency();
        var edit = ShopRatesEdit.From(stored, new[] { "Laser 1", "Laser 2" }, Us);

        var folded = edit.FoldEfficiencies(stored, out var without, Us);

        Assert.Equal("125", folded.Machines[0].HourlyRate);
        Assert.Equal(edit.Machines.Skip(1), folded.Machines.Skip(1));
        Assert.Null(without.FindMachine("Laser 1")!.StoredEfficiency);
        // The rates read are left as they were until saved.
        Assert.Equal(0.8, stored.FindMachine("Laser 1")!.StoredEfficiency);
        Assert.True(folded.TryBuild(without, out var rates, out var errors, Us), string.Join("; ", errors));
        Assert.Equal(125, rates!.FindMachine("Laser 1")!.HourlyRate);
        Assert.Equal(new[] { "futureField" }, rates.FindMachine("Laser 1")!.Unknown!.Keys);
        Assert.Equal(60, rates.FindMachine("Old Laser")!.HourlyRate);
        Assert.Equal(3, rates.Handling.LoadMinutesPerSheet);
        using var json = JsonDocument.Parse(rates.ToJson());
        Assert.False(json.RootElement.GetProperty("machines").GetProperty("Laser 1").TryGetProperty("efficiency", out _));
        Assert.True(json.RootElement.TryGetProperty("futureField", out _));
    }

    [Fact]
    public void FoldingLeavesARateThatDoesNotReadAndItsEfficiency()
    {
        var stored = WithEfficiency();
        var edit = ShopRatesEdit.From(stored, new[] { "Laser 1" }, Us);
        edit = edit with { Machines = [edit.Machines[0] with { HourlyRate = "fast" }, .. edit.Machines.Skip(1)] };

        var folded = edit.FoldEfficiencies(stored, out var without, Us);

        Assert.Equal("fast", folded.Machines[0].HourlyRate);
        Assert.Equal(0.8, without.FindMachine("Laser 1")!.StoredEfficiency);
    }
    [Fact]
    public void NoticesFollowTheRowsShown_RatesTypedAndMachinesDeleted()
    {
        var stored = WithEfficiency();
        var edit = ShopRatesEdit.From(stored, new[] { "Laser 1" }, Us);

        Assert.Equal(new[] { ShopRatesEdit.EfficiencyNotice("Laser 1", stored.FindMachine("Laser 1"), Us) },
            edit.EfficiencyNotices(stored, Us));

        var retyped = edit with { Machines = [edit.Machines[0] with { HourlyRate = "80" }, .. edit.Machines.Skip(1)] };
        Assert.Contains("(80 / 0.8 = 100)", Assert.Single(retyped.EfficiencyNotices(stored, Us)));

        var deleted = edit with { Machines = edit.Machines.Skip(1).ToList() };
        Assert.Empty(deleted.EfficiencyNotices(stored, Us));
    }
}
