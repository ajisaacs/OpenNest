using OpenNest.Data;
using OpenNest.Desktop.Rendering;
using OpenNest.Engine.Fill;
using OpenNest.Engine.Strategies;
using OpenNest.Reporting;

namespace OpenNest.Desktop.Tests;

public class DesktopOptionsTests
{
    // As the WinForms app stores them in user-settings.json.
    private static Dictionary<string, string> WinFormsSaved() => new()
    {
        ["CreateNewNestOnOpen"] = "False",
        ["AutoSizePlateFactor"] = "0.25",
        ["CuttingPlanEffort"] = "2.5",
        ["ActiveColorScheme"] = "Dark",
        ["ClonePlacementOrder"] = "VerticalFirst",
        ["TemperatureUnit"] = "Fahrenheit",
        ["PrintoutBendAngle"] = "Included",
        ["DimensionTextSize"] = "14",
        ["DisabledStrategies"] = "Pairs,Extents",
        ["UpdateIncludeDevBuilds"] = "True",
        ["UpdateDevBuildInterval"] = "Weekly",
        ["UpdateFeedUrl"] = "http://feed.example/releases",
        ["LastFeedrate"] = "250",
    };

    [Fact]
    public void Read_TheWinFormsValues()
    {
        var options = DesktopOptions.Read(WinFormsSaved());

        Assert.False(options.CreateNewNestOnOpen);
        Assert.Equal(0.25, options.AutoSizePlateFactor);
        Assert.Equal(2.5, options.CuttingPlanEffort);
        Assert.Equal("Dark", options.ColorScheme);
        Assert.Equal(SettleOrder.VerticalFirst, options.ClonePlacementOrder);
        Assert.Equal(TemperatureUnit.Fahrenheit, options.TemperatureUnit);
        Assert.Equal(PrintoutBendAngle.Included, options.PrintoutBendAngle);
        Assert.Equal(14, options.DimensionTextSize);
        Assert.Equal(new[] { "Extents", "Pairs" }, options.DisabledStrategies.OrderBy(n => n));
        Assert.Equal(UpdateChannel.DevWeekly, options.UpdateChannel);
        Assert.True(options.UpdateIncludeDevBuilds);
    }

    [Fact]
    public void Read_NothingSaved_IsTheWinFormsDefaults()
    {
        var options = DesktopOptions.Read(new Dictionary<string, string>());

        Assert.True(options.CreateNewNestOnOpen);
        Assert.Equal(0.5, options.AutoSizePlateFactor);
        Assert.Equal(1.0, options.CuttingPlanEffort);
        Assert.Equal("Classic", options.ColorScheme);
        Assert.Equal(SettleOrder.ClosestToCorner, options.ClonePlacementOrder);
        Assert.Equal(TemperatureUnit.Celsius, options.TemperatureUnit);
        Assert.Equal(PrintoutBendAngle.Both, options.PrintoutBendAngle);
        Assert.Equal(11, options.DimensionTextSize);
        Assert.Empty(options.DisabledStrategies);
        Assert.Equal(UpdateChannel.Stable, options.UpdateChannel);
        Assert.False(options.UpdateIncludeDevBuilds);
    }

    [Fact]
    public void Read_UnreadableValues_AreTheWinFormsDefaults()
    {
        var options = DesktopOptions.Read(new Dictionary<string, string>
        {
            ["CreateNewNestOnOpen"] = "maybe",
            ["AutoSizePlateFactor"] = "half",
            ["CuttingPlanEffort"] = "",
            ["ClonePlacementOrder"] = "Sideways",
            ["TemperatureUnit"] = "Kelvin",
            ["DisabledStrategies"] = " , ,",
            ["UpdateIncludeDevBuilds"] = "1",
            ["UpdateDevBuildInterval"] = "Weekly",
        });

        Assert.Equal(DesktopOptions.Defaults with { DisabledStrategies = options.DisabledStrategies }, options);
        Assert.Empty(options.DisabledStrategies);
    }

    [Fact]
    public void WriteTo_GivesBackTheWinFormsTextUnchanged_AndKeepsOtherSettings()
    {
        var stored = WinFormsSaved();

        var written = new Dictionary<string, string>(stored);
        DesktopOptions.Read(stored).WriteTo(written);

        // The set is written back in its own order; the rest is the stored text.
        Assert.Equal(
            FillStrategyOptions.ParseDisabled(stored["DisabledStrategies"]),
            FillStrategyOptions.ParseDisabled(written["DisabledStrategies"]));
        written["DisabledStrategies"] = stored["DisabledStrategies"];
        Assert.Equal(stored, written);
    }

    [Fact]
    public void WriteTo_TheWinFormsTextForms_AndNeverTheFeedUrl()
    {
        var written = new Dictionary<string, string>();

        new DesktopOptions
        {
            AutoSizePlateFactor = 0.1,
            CuttingPlanEffort = 3,
            ColorScheme = "",
            DisabledStrategies = new[] { "Row" },
        }.WriteTo(written);

        Assert.Equal("True", written["CreateNewNestOnOpen"]);
        Assert.Equal("False", written["UpdateIncludeDevBuilds"]);
        Assert.Equal("0.1", written["AutoSizePlateFactor"]);
        Assert.Equal("3", written["CuttingPlanEffort"]);
        Assert.Equal("Classic", written["ActiveColorScheme"]);
        Assert.Equal("ClosestToCorner", written["ClonePlacementOrder"]);
        Assert.Equal("Celsius", written["TemperatureUnit"]);
        Assert.Equal("Both", written["PrintoutBendAngle"]);
        Assert.Equal("11", written["DimensionTextSize"]);
        Assert.Equal("Row", written["DisabledStrategies"]);
        Assert.False(written.ContainsKey("UpdateFeedUrl"));
    }

    [Theory]
    [InlineData(0.1, 0.5)]
    [InlineData(25.0, 10.0)]
    [InlineData(double.NaN, 1.0)]
    [InlineData(4.0, 4.0)]
    public void CuttingPlanEffortForEditing_IsTheValuePlanCuttingUses(double saved, double shown)
    {
        Assert.Equal(shown, new DesktopOptions { CuttingPlanEffort = saved }.CuttingPlanEffortForEditing);
    }

    [Theory]
    [InlineData(2.0, 6.0)]
    [InlineData(40.0, 24.0)]
    [InlineData(double.NaN, 11.0)]
    [InlineData(13.0, 13.0)]
    public void DimensionTextSize_IsClampedForEditing_SavingAndUse(double saved, double used)
    {
        var options = new DesktopOptions { DimensionTextSize = saved };
        var written = new Dictionary<string, string>();
        options.WriteTo(written);

        Assert.Equal(used, options.DimensionTextSizeForEditing);
        Assert.Equal(used, DesktopOptions.Read(written).DimensionTextSize);
    }

    [Theory]
    [InlineData(-1.0, 0.0)]
    [InlineData(250.0, 100.0)]
    [InlineData(double.PositiveInfinity, 0.5)]
    [InlineData(0.375, 0.375)]
    public void AutoSizePlateFactorForEditing_IsWithinTheBoxRange(double saved, double shown)
    {
        Assert.Equal(shown, new DesktopOptions { AutoSizePlateFactor = saved }.AutoSizePlateFactorForEditing);
    }

    [Fact]
    public void ColorSchemeIndex_ExactName_ElseTheFirst()
    {
        var names = new[] { "Classic", "Pastel", "Dark" };

        Assert.Equal(2, new DesktopOptions { ColorScheme = "Dark" }.ColorSchemeIndex(names));
        Assert.Equal(0, new DesktopOptions { ColorScheme = "dark" }.ColorSchemeIndex(names));
        Assert.Equal(0, new DesktopOptions { ColorScheme = "Gone" }.ColorSchemeIndex(names));
    }

    [Fact]
    public void ClonePlacement_ChoicesInComboOrder()
    {
        Assert.Equal(
            new[] { SettleOrder.ClosestToCorner, SettleOrder.HorizontalFirst, SettleOrder.VerticalFirst },
            ClonePlacement.Choices.Select(c => c.Order));
        Assert.Equal(1, ClonePlacement.IndexOf(SettleOrder.HorizontalFirst));
        Assert.Equal(SettleOrder.VerticalFirst, ClonePlacement.At(2));
        Assert.Equal(SettleOrder.ClosestToCorner, ClonePlacement.At(-1));
    }

    [Theory]
    [InlineData("HorizontalFirst", SettleOrder.HorizontalFirst)]
    [InlineData("7", SettleOrder.ClosestToCorner)]
    [InlineData(null, SettleOrder.ClosestToCorner)]
    [InlineData("", SettleOrder.ClosestToCorner)]
    public void ClonePlacement_Parse_UnknownIsClosestToOrigin(string? stored, SettleOrder expected)
    {
        Assert.Equal(expected, ClonePlacement.Parse(stored!));
    }

    [Fact]
    public void FillStrategyOptions_ParseIgnoresCaseAndBlanks()
    {
        var names = FillStrategyOptions.ParseDisabled(" pairs , ,Row,ROW");

        Assert.Equal(2, names.Count);
        Assert.Contains("Pairs", names);
        Assert.Contains("row", names);
        Assert.Empty(FillStrategyOptions.ParseDisabled(null!));
    }

    [Fact]
    public void FillStrategyOptions_RowsListEveryStrategyInPipelineOrder()
    {
        Assert.Equal(
            FillStrategyRegistry.AllStrategies.Select(s => (s.Name, s.Phase, s.Order)),
            FillStrategyOptions.Rows.Select(r => (r.Name, r.Phase, r.Order)));
    }

    [Fact]
    public void UpdateFeed_SavesTheNormalizedUrl()
    {
        string? saved = null;

        var (notice, url) = UpdateFeedOption.Save("  https://feed.example/opennest/  ", u => saved = u);

        Assert.Equal("https://feed.example/opennest", url);
        Assert.Equal(url, saved);
        Assert.Equal(OptionNoticeKind.Information, notice.Kind);
        Assert.Contains("Restart OpenNest", notice.Text);
    }

    [Fact]
    public void UpdateFeed_BlankClearsIt()
    {
        string? saved = null;

        var (notice, url) = UpdateFeedOption.Save("   ", u => saved = u);

        Assert.Equal("", url);
        Assert.Equal("", saved);
        Assert.StartsWith("Update feed URL cleared.", notice.Text);
    }

    [Theory]
    [InlineData("ftp://feed.example")]
    [InlineData("not a url")]
    public void UpdateFeed_RefusesAnythingButHttp(string text)
    {
        var called = false;

        var (notice, url) = UpdateFeedOption.Save(text, _ => called = true);

        Assert.Null(url);
        Assert.False(called);
        Assert.Equal(OptionNoticeKind.Warning, notice.Kind);
    }

    [Fact]
    public void UpdateFeed_AFailedWriteIsReported()
    {
        var (notice, url) = UpdateFeedOption.Save("http://feed", _ => throw new IOException("disk full"));

        Assert.Null(url);
        Assert.Equal(OptionNoticeKind.Error, notice.Kind);
        Assert.Contains("disk full", notice.Text);
    }

    [Fact]
    public void UpdateFeed_ReadsTheSavedUrl()
    {
        Assert.Equal("http://feed.example/releases", UpdateFeedOption.Read(WinFormsSaved()));
        Assert.Equal("", UpdateFeedOption.Read(new Dictionary<string, string>()));
    }

    [Fact]
    public void ServerUrl_RefusesAnInvalidUrl()
    {
        var (notice, url) = NestServerUrlOption.Save("", _ => throw new InvalidOperationException());

        Assert.Null(url);
        Assert.Equal(OptionNoticeKind.Warning, notice.Kind);
        Assert.Equal("Enter a valid http or https server URL.", notice.Text);
    }

    [Fact]
    public void ServerUrl_AFailedWriteIsReported()
    {
        var (notice, url) = NestServerUrlOption.Save("http://nest:8080", _ => throw new IOException("locked"));

        Assert.Null(url);
        Assert.Equal(OptionNoticeKind.Error, notice.Kind);
        Assert.Equal("Could not save the server URL: locked", notice.Text);
    }

    [Fact]
    public void ServerUrl_SaveToFileKeepsTheStorageMode()
    {
        var directory = Path.Combine(Path.GetTempPath(), "opennest-options-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "storage.json");
        try
        {
            new NestStorageSettings { Mode = NestStorageMode.Database, ServerUrl = "http://old:8080" }.Save(path);

            var (notice, url) = NestServerUrlOption.Save(" http://nest.lan:8080/ ",
                u => NestServerUrlOption.SaveToFile(path, u));

            Assert.Equal(OptionNoticeKind.Information, notice.Kind);
            Assert.Equal("http://nest.lan:8080", url);
            var saved = NestStorageSettings.Load(path);
            Assert.Equal(NestStorageMode.Database, saved.Mode);
            Assert.Equal("http://nest.lan:8080", saved.ServerUrl);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void ServerList_NormalizesRowsDropsBlankOnesAndFindsTheActiveServer()
    {
        var (problem, servers, active) = NestServerListOption.Validate(new[]
        {
            (" Shop ", " http://shop:8090/ "),
            ("", ""),
            ((string)null, "https://Test.lan:8092"),
        }, activeIndex: 2);

        Assert.Null(problem);
        Assert.Equal(new[] { new SavedNestServer("Shop", "http://shop:8090"), new SavedNestServer("", "https://Test.lan:8092") },
            servers);
        Assert.Equal("https://Test.lan:8092", active);
    }

    [Fact]
    public void ServerList_NoActiveRowLeavesTheActiveAddressBlank()
    {
        var (problem, servers, active) = NestServerListOption.Validate(new[] { ("Shop", "http://shop:8090") }, -1);

        Assert.Null(problem);
        Assert.Single(servers);
        Assert.Equal("", active);
    }

    [Theory]
    [InlineData("Two", "not a url", 0, "Row 2: enter a valid http or https server URL.")]
    [InlineData("Two", "", 0, "Row 2: enter a valid http or https server URL.")]
    [InlineData("", "HTTP://ONE:1/", 0, "Row 2: HTTP://ONE:1 is already in the list.")]
    [InlineData("", "", 1, "The active server has no address.")]
    public void ServerList_WarnsOfTheFirstBadRow(string name, string url, int activeIndex, string text)
    {
        var (problem, servers, active) = NestServerListOption.Validate(
            new[] { ("One", "http://one:1"), (name, url) }, activeIndex);

        Assert.Null(servers);
        Assert.Null(active);
        Assert.Equal(OptionNoticeKind.Warning, problem.Kind);
        Assert.Equal(text, problem.Text);
    }

    [Fact]
    public void ServerUrl_SaveToFileWithNoFileIsFileMode()
    {
        var directory = Path.Combine(Path.GetTempPath(), "opennest-options-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(directory, "storage.json");
        try
        {
            var saved = NestServerUrlOption.SaveToFile(path, "http://nest:8080");

            Assert.Equal(NestStorageMode.File, saved.Mode);
            Assert.Equal("http://nest:8080", NestStorageSettings.Load(path).ServerUrl);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, true);
        }
    }
}

// Applying options changes the process-wide strategy set and colour scheme.
[Collection(ColorSchemeState.Collection)]
public class DesktopOptionsApplyTests : IDisposable
{
    private readonly ColorSchemeState saved = new();
    private readonly string[] disabledBefore = FillStrategyRegistry.DisabledNames.ToArray();
    private readonly double textPointsBefore = PlateDimensionText.Points;

    public void Dispose()
    {
        FillStrategyOptions.Apply(disabledBefore);
        PlateDimensionText.Apply(textPointsBefore);
        saved.Restore();
    }

    [Fact]
    public void Apply_DisablesExactlyTheSavedStrategies_AndUsesTheScheme()
    {
        var all = FillStrategyRegistry.AllStrategies.Select(s => s.Name).ToArray();
        FillStrategyRegistry.Disable(all[0]);

        new DesktopOptions
        {
            ColorScheme = "Dark",
            DisabledStrategies = new[] { all[1].ToUpperInvariant() },
            DimensionTextSize = 40,
        }.Apply();

        Assert.Equal(all.Where(n => n != all[1]), FillStrategyRegistry.Strategies.Select(s => s.Name));
        Assert.Equal("Dark", ColorScheme.Default.Name);
        Assert.Equal(PlateDimensionText.MaximumPoints, PlateDimensionText.Points);
    }

    [Fact]
    public void ApplySaved_TheDimensionTextSize_OrTheDefault()
    {
        PlateDimensionText.ApplySaved(
            new Dictionary<string, string> { ["DimensionTextSize"] = "13" });
        Assert.Equal(13, PlateDimensionText.Points);

        PlateDimensionText.ApplySaved(new Dictionary<string, string>());
        Assert.Equal(PlateDimensionText.DefaultPoints, PlateDimensionText.Points);
    }

    [Fact]
    public void ApplySaved_NoneSavedEnablesEveryStrategy()
    {
        FillStrategyRegistry.Disable(FillStrategyRegistry.AllStrategies[0].Name);

        FillStrategyOptions.ApplySaved(new Dictionary<string, string>());

        Assert.Equal(FillStrategyRegistry.AllStrategies, FillStrategyRegistry.Strategies);
    }
}
