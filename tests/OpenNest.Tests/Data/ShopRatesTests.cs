using OpenNest.Data;

namespace OpenNest.Tests.Data;

/// <summary>Shop rates: the file and shared JSON round trip, lenient reading and lookups. Rates are made up.</summary>
public sealed class ShopRatesTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "OpenNestTests", Guid.NewGuid().ToString("N"));

    public ShopRatesTests() => Directory.CreateDirectory(directory);

    public void Dispose()
    {
        try { Directory.Delete(directory, recursive: true); } catch (IOException) { }
    }

    private static ShopRates Sample() => new()
    {
        Machines =
        {
            ["Laser 1"] = new MachineRate { HourlyRate = 120 },
            ["Plasma 2"] = new MachineRate { HourlyRate = 60 },
        },
        Materials =
        {
            new MaterialPrice { Name = "Mild Steel", PricePerPound = 0.6 },
            new MaterialPrice { Name = "Mild Steel", Grade = "A572", PricePerPound = 0.75 },
            new MaterialPrice { Name = "Aluminum", Grade = "5052", PricePerPound = 2.5 },
        },
        MaterialMarkup = 1.2,
        LaborRate = 40,
        SetupMinutes = 15,
        RemnantCredit = new RemnantCreditSettings { Enabled = true, SalvageRate = 0.4, MinimumDimension = 10 },
    };

    [Fact]
    public void SaveThenLoad_RoundTrips()
    {
        var path = Path.Combine(directory, "nested", "shop-rates.json");
        Sample().Save(path);

        var loaded = ShopRates.Load(path, out var status);

        Assert.Equal(ShopRatesStatus.Ok, status);
        Assert.Equal(Sample().ToJson(), loaded.ToJson());
        Assert.Equal(120, loaded.FindMachine("Laser 1")!.HourlyRate);
        Assert.Equal(1.2, loaded.MaterialMarkup);
        Assert.Equal(40, loaded.LaborRate);
        Assert.Equal(15, loaded.SetupMinutes);
        Assert.True(loaded.RemnantCredit.Enabled);
        Assert.Equal(0.4, loaded.RemnantCredit.SalvageRate);
        Assert.Equal(10, loaded.RemnantCredit.MinimumDimension);
    }

    [Fact]
    public void Parse_IgnoresTheRetiredEfficiency()
    {
        // Rates saved before efficiency was removed still read; it is dropped and never written back.
        var rates = ShopRates.Parse("""
            { "machines": { "Laser 1": { "hourlyRate": 100, "efficiency": 0.8 } } }
            """, out var status);

        Assert.Equal(ShopRatesStatus.Ok, status);
        Assert.Equal(100, rates.FindMachine("Laser 1")!.HourlyRate);
        Assert.DoesNotContain("efficiency", rates.ToJson());
    }

    [Fact]
    public void Defaults_HaveNoRatesAndNoCredit()
    {
        var rates = ShopRates.Load(Path.Combine(directory, "missing.json"), out var status);

        Assert.Equal(ShopRatesStatus.Missing, status);
        Assert.Empty(rates.Machines);
        Assert.Empty(rates.Materials);
        Assert.Equal(1.0, rates.MaterialMarkup);
        Assert.Equal(0, rates.SetupMinutes);
        Assert.False(rates.RemnantCredit.Enabled);
        Assert.False(File.Exists(Path.Combine(directory, "missing.json")));
    }

    [Fact]
    public void Parse_DropsInvalidFieldsOneByOneAndKeepsUnknownOnes()
    {
        var rates = ShopRates.Parse("""
            {
              "machines": { "Laser 1": { "hourlyRate": -5 }, "": { "hourlyRate": 9 } },
              "materials": [ { "name": "Mild Steel", "pricePerPound": -1 }, { "name": "", "pricePerPound": 1 } ],
              "materialMarkup": 0,
              "setupMinutes": -3,
              "remnantCredit": { "enabled": true, "salvageRate": 2, "minimumDimension": -1 },
              "handling": { "loadMinutes": 4 }
            }
            """, out var status);

        Assert.Equal(ShopRatesStatus.Ok, status);
        var laser = Assert.Single(rates.Machines).Value;
        Assert.Equal(0.0, laser.HourlyRate);
        Assert.Equal(0, Assert.Single(rates.Materials).PricePerPound);
        Assert.Equal(1.0, rates.MaterialMarkup);
        Assert.Equal(0, rates.SetupMinutes);
        Assert.Equal((true, 0.5, 12.0), (rates.RemnantCredit.Enabled, rates.RemnantCredit.SalvageRate, rates.RemnantCredit.MinimumDimension));
        Assert.Contains("\"handling\"", rates.ToJson());
    }

    [Theory]
    [InlineData("{ not json")]
    [InlineData("[1]")]
    [InlineData("""{"setupMinutes":"ten"}""")]
    public void Parse_UnreadableDocumentsReadAsNoRates(string json)
    {
        var rates = ShopRates.Parse(json, out var status);

        Assert.Equal(ShopRatesStatus.Invalid, status);
        Assert.Empty(rates.Machines);
    }

    [Fact]
    public void Lookups_MatchNamesLooselyAndPreferTheExactGrade()
    {
        var rates = Sample();

        Assert.Equal(120, rates.FindMachine("  laser   1 ")!.HourlyRate);
        Assert.Null(rates.FindMachine("Laser 3"));
        Assert.Equal(0.75, rates.FindMaterialPrice("mild steel", "a572")!.PricePerPound);
        Assert.Equal(0.6, rates.FindMaterialPrice("Mild Steel", "A36")!.PricePerPound);
        Assert.Equal(0.6, rates.FindMaterialPrice("Mild Steel", "")!.PricePerPound);
        Assert.Equal(2.5, rates.FindMaterialPrice("Aluminum", "5052")!.PricePerPound);
        // An aluminum grade with no price of its own and no any-grade price has none.
        Assert.Null(rates.FindMaterialPrice("Aluminum", "6061"));
        Assert.Null(rates.FindMaterialPrice("Stainless", "304"));
    }
}
