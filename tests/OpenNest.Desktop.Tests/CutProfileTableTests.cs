using System.Globalization;
using OpenNest.Data;

namespace OpenNest.Desktop.Tests;

/// <summary>The Profiles table of a machine thickness, as Machine Configuration edits it.</summary>
public class CutProfileTableTests
{
    [Fact]
    public void Cells_ShowAndTakeEachValue_BlankNumbersNotSet()
    {
        var culture = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
        try
        {
            var profile = new CutProfileConfig();
            foreach (var (column, text) in new[]
            {
                (CutProfileTable.Column.Gas, " N2 "), (CutProfileTable.Column.Lens, "7.5"),
                (CutProfileTable.Column.Nozzle, "2.0 S"), (CutProfileTable.Column.Kerf, "0.012"),
                (CutProfileTable.Column.Feed, "90"), (CutProfileTable.Column.HoleFeed, "45"),
                (CutProfileTable.Column.Pierce, "1.5"), (CutProfileTable.Column.Library, "MS250N2"),
            })
                Assert.Null(CutProfileTable.Set(profile, column, text));

            Assert.Equal(("N2, 7.5 lens, 2.0 S nozzle", 0.012, 90d, 45d, 1.5, "MS250N2"),
                (profile.Key, profile.Kerf, profile.Feedrate, profile.HoleFeedrate, profile.PierceSeconds, profile.Library));
            Assert.Equal("0.012", CutProfileTable.Text(profile, CutProfileTable.Column.Kerf));

            Assert.Null(CutProfileTable.Set(profile, CutProfileTable.Column.Feed, ""));
            Assert.Null(profile.Feedrate);
            Assert.Equal("", CutProfileTable.Text(profile, CutProfileTable.Column.Feed));
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
        }
    }

    [Theory]
    [InlineData(CutProfileTable.Column.Kerf, "-0.1")]
    [InlineData(CutProfileTable.Column.Kerf, "abc")]
    [InlineData(CutProfileTable.Column.Feed, "0")]
    [InlineData(CutProfileTable.Column.HoleFeed, "10000")]
    [InlineData(CutProfileTable.Column.Pierce, "101")]
    [InlineData(CutProfileTable.Column.Pierce, "NaN")]
    public void AValueOutOfRange_IsRefused_AndTheLastOneStays(CutProfileTable.Column column, string text)
    {
        var profile = new CutProfileConfig { Kerf = 0.01, Feedrate = 90, HoleFeedrate = 45, PierceSeconds = 1 };

        Assert.NotNull(CutProfileTable.Set(profile, column, text));

        Assert.Equal((0.01, 90d, 45d, 1d), (profile.Kerf, profile.Feedrate, profile.HoleFeedrate, profile.PierceSeconds));
    }

    [Fact]
    public void Problem_NamesRowsNoNestCanPick()
    {
        var rows = new List<CutProfileConfig>
        {
            new() { AssistGas = "O2", Lens = "7.5" },
            new() { Kerf = 0.01 },
            new() { AssistGas = "O2", Lens = "7.5", Kerf = 0.02 },
        };

        var problem = CutProfileTable.Problem(rows)!;

        Assert.Contains("Row 2 names no gas", problem);
        Assert.Contains("Row 3 has the same gas, lens and nozzle as row 1", problem);
        Assert.Null(CutProfileTable.Problem([rows[0], new() { AssistGas = "N2" }]));
    }

    [Fact]
    public void Leads_AreEditedOnACopy_AndShownWhenTheProfileHasItsOwn()
    {
        var profile = new CutProfileConfig { AssistGas = "N2", Kerf = 0.008 };
        var thickness = new ThicknessConfig { Kerf = 0.01, LeadIn = new LeadConfig { Length = 0.05 } };
        Assert.Equal("", CutProfileTable.Text(profile, CutProfileTable.Column.Leads));

        var edited = CutProfileTable.LeadsForEditing(profile, thickness);
        edited.LeadIn.Length = 0.2;

        Assert.Equal((0.008, 0.05), (edited.Kerf, thickness.LeadIn.Length));
        Assert.Null(profile.Leads);
        CutProfileTable.SetLeads(profile, edited);
        Assert.Equal(0.2, profile.Leads!.LeadIn.Length);
        Assert.Equal("Own", CutProfileTable.Text(profile, CutProfileTable.Column.Leads));
        // A second edit starts from the profile's own, still on a copy.
        CutProfileTable.LeadsForEditing(profile, thickness).LeadIn.Length = 0.9;
        Assert.Equal(0.2, profile.Leads.LeadIn.Length);

        CutProfileTable.SetLeads(profile, null);
        Assert.Null(profile.Leads);
    }

    [Fact]
    public void ToStore_IsNullForAnEmptyTable()
    {
        Assert.Null(CutProfileTable.ToStore([]));
        Assert.Single(CutProfileTable.ToStore([new CutProfileConfig { AssistGas = "N2" }])!);
    }
}
