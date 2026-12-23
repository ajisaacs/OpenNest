using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using OpenNest.Posts.HyperthermPhoenix;
using OpenNest.PostSettings;

namespace OpenNest.Tests.HyperthermPhoenix;

public class PhoenixPostConfigTests
{
    private static PhoenixProcess Classed() =>
        new()
        {
            ExternalFeed = 150,
            InternalFeed = 140,
            InternalFeedClasses = new List<PhoenixFeedClass>
            {
                new() { MaxSize = 0.703, Factor = 0.6 },
                new() { MaxSize = 2.03, Factor = 0.8 },
            },
        };

    private static PhoenixProcess WithTrueHole(bool use = true) =>
        new()
        {
            MaterialName = "Mild Steel",
            Thickness = 0.25,
            ThicknessLabel = "1/4",
            Amps = 130,
            MaterialCode = "1",
            GasCode = 2,
            ThicknessCode = 29,
            Kerf = 0.071,
            ArcVoltage = 127,
            PierceTime = 0.3,
            PierceHeightPercent = 200,
            CutHeight = 0.11,
            TransferHeightPercent = 200,
            ExternalFeed = 150,
            InternalFeed = 150,
            EarlyOff = 0.083,
            UseTrueHole = use,
            TrueHole = new PhoenixTrueHole
            {
                MaterialCode = "1.99",
                GasCode = 3,
                Kerf = 0.127,
                ArcVoltage = 128,
                PierceTime = 0.35,
                PierceHeightPercent = 210,
                CutHeight = 0.12,
                TransferHeightPercent = 220,
                Feed = 54,
                MaxDiameter = 0.626,
            },
        };

    [Fact]
    public void ForHole_HoleSmallerThanTheThickness_IsCutAsANormalHole()
    {
        var process = WithTrueHole();

        Assert.Same(process, process.ForHole(true, 0.24));
        Assert.NotSame(process, process.ForHole(true, 0.25));
    }

    [Fact]
    public void ForHole_TrueHoleTurnsHeightOffWithM50NUnlessTheRowSaysM50()
    {
        var process = WithTrueHole();

        Assert.True(new PhoenixTrueHoleRow().WriteM50N);
        Assert.Equal("M50 (HS OFF)", process.HoleHeightOffCode);
        Assert.Equal("M50 N", process.ForHole(true, 0.5).HoleHeightOffCode);
        process.TrueHole.WriteM50N = false;
        Assert.Equal("M50", process.ForHole(true, 0.5).HoleHeightOffCode);
    }

    [Theory]
    [InlineData(0.5, 90)]
    [InlineData(0.703, 90)]
    [InlineData(0.704, 120)]
    [InlineData(2.03, 120)]
    [InlineData(2.031, 150)]
    [InlineData(40, 150)]
    public void InternalFeedFor_UsesTheFirstClassCoveringTheSize(double size, double feed) =>
        Assert.Equal(feed, Classed().InternalFeedFor(size), 9);

    [Fact]
    public void InternalFeedFor_WithNoClasses_UsesTheInternalFeed()
    {
        var process = Classed();
        process.InternalFeedClasses = new List<PhoenixFeedClass>();
        Assert.Equal(140, process.InternalFeedFor(0.5));

        process.InternalFeedClasses = null;
        Assert.Equal(140, process.InternalFeedFor(0.5));
    }

    [Fact]
    public void InternalFeedFor_FirstMatchingClassWinsOverALaterOne()
    {
        var process = Classed();
        process.InternalFeedClasses.Insert(0, new PhoenixFeedClass { MaxSize = 5, Factor = 0.4 });
        Assert.Equal(60, process.InternalFeedFor(0.5), 9);
    }

    [Fact]
    public void ForHole_ACircleAtTheMaxDiameterWithinTolerance_IsATrueHole()
    {
        var process = WithTrueHole();
        Assert.NotSame(process, process.ForHole(true, 0.6265));
        Assert.Same(process, process.ForHole(true, 0.628));
    }

    [Fact]
    public void ForHole_SmallCircle_UsesTheTrueHoleValues()
    {
        var process = WithTrueHole();
        var hole = process.ForHole(true, 0.626);

        Assert.NotSame(process, hole);
        Assert.Equal("1.99", hole.MaterialCode);
        Assert.Equal(3, hole.GasCode);
        Assert.Equal(0.127, hole.Kerf);
        Assert.Equal(128, hole.ArcVoltage);
        Assert.Equal(0.35, hole.PierceTime);
        Assert.Equal(210, hole.PierceHeightPercent);
        Assert.Equal(0.12, hole.CutHeight);
        Assert.Equal(220, hole.TransferHeightPercent);
        Assert.Equal(54, hole.InternalFeed);
        Assert.Equal(54, hole.InternalFeedFor(0.5));
        Assert.True(hole.WriteFeeds);
        Assert.Equal(130, hole.Amps);
        Assert.Equal(29, hole.ThicknessCode);
        Assert.Equal(0.083, hole.EarlyOff);
        Assert.Equal("1", process.MaterialCode);
    }

    [Theory]
    [InlineData(null, 0.083)]
    [InlineData(0.111, 0.111)]
    [InlineData(0.0, 0.0)]
    public void ForHole_EarlyOffIsTheTrueHoleRowsElseTheProcesss(double? row, double expected)
    {
        var process = WithTrueHole();
        process.TrueHole.EarlyOff = row;

        Assert.Equal(expected, process.ForHole(true, 0.5).EarlyOff);
        Assert.Equal(0.083, process.ForHole(true, 1.0).EarlyOff);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void ForHole_TrueHoleFeedIgnoresHoleFeedsWrittenButNotWriteFeeds(
        bool writeFeeds, bool expected)
    {
        var process = WithTrueHole();
        process.WriteHoleFeeds = false;
        process.WriteFeeds = writeFeeds;

        var hole = process.ForHole(true, 0.5);

        Assert.Equal(expected, hole.WriteFeeds && hole.WriteHoleFeeds);
        Assert.False(process.ForHole(true, 1.0).WriteHoleFeeds);
    }

    [Fact]
    public void ShippedTrueHoleRows_CarryTheCutChartsEarlyOff()
    {
        var rows = PhoenixPostConfig.FromJson(ShippedJson()).TrueHoles;

        Assert.Equal(
            new[]
            {
                (0.25, 130.0, 0.083), (0.375, 130.0, 0.083), (0.5, 260.0, 0.111),
                (0.5, 130.0, 0.083), (0.625, 260.0, 0.111), (0.75, 260.0, 0.111),
            },
            rows.Select(r => (r.Thickness, r.Amps, r.EarlyOff ?? -1)));
    }

    [Fact]
    public void ForHole_TrueHoleWithoutFeed_WritesNoFeed()
    {
        var process = WithTrueHole();
        process.TrueHole.Feed = null;
        Assert.False(process.ForHole(true, 0.5).WriteFeeds);
    }

    [Theory]
    [InlineData(true, true, 0.628)]
    [InlineData(true, false, 0.5)]
    [InlineData(false, true, 0.5)]
    public void ForHole_OtherwiseUsesThisProcess(bool use, bool isCircle, double diameter)
    {
        var process = WithTrueHole(use);
        Assert.Same(process, process.ForHole(isCircle, diameter));
    }

    [Fact]
    public void ForHole_WithoutTrueHoleValues_UsesThisProcess()
    {
        var process = WithTrueHole();
        process.TrueHole = null;
        Assert.Same(process, process.ForHole(true, 0.5));
    }

    [Fact]
    public void OldJson_LoadsWithDefaultsThatKeepTodaysOutput()
    {
        const string json =
            "{\"Processes\":[{\"MaterialName\":\"Mild Steel\",\"Thickness\":0.25,"
            + "\"ExternalFeed\":150,\"InternalFeed\":120}]}";

        var process = PhoenixPostConfig.FromJson(json).Processes[0];

        Assert.True(process.WriteFeeds);
        Assert.Null(process.EarlyOff);
        Assert.Empty(process.InternalFeedClasses);
        Assert.Equal(120, process.InternalFeedFor(0.5));
        Assert.False(process.RetractToTransferHeight);
        Assert.False(process.UseTrueHole);
        Assert.Null(process.TrueHole);
        Assert.Same(process, process.ForHole(true, 0.1));
    }

    [Fact]
    public void NewSettings_RoundTripThroughJson()
    {
        var config = new PhoenixPostConfig
        {
            Processes = new List<PhoenixProcess> { WithTrueHole() },
            HoleFeedClasses = new List<PhoenixHoleFeedClass>
            {
                new() { MaterialName = "Mild Steel", Thickness = 0.25, Amps = 130, MaxSize = 0.703, Factor = 0.6 },
                new() { MaterialName = "Mild Steel", Thickness = 0.25, Amps = 130, MaxSize = 2.03, Factor = 0.8 },
            },
            TrueHoles = new List<PhoenixTrueHoleRow>
            {
                new()
                {
                    MaterialName = "Mild Steel",
                    Thickness = 0.25,
                    Amps = 130,
                    MaterialCode = "1.99",
                    CutHeight = 0.12,
                    Feed = 54,
                    MaxDiameter = 0.626,
                },
            },
        };
        var process = config.Processes[0];
        process.WriteFeeds = false;
        process.RetractToTransferHeight = true;

        var json = JsonSerializer.Serialize(config);
        Assert.DoesNotContain("\"TrueHole\"", json);
        Assert.DoesNotContain("InternalFeedClasses", json);
        var back = PhoenixPostConfig.FromJson(json).Find("Mild Steel", 0.25);

        Assert.False(back.WriteFeeds);
        Assert.Equal(0.083, back.EarlyOff);
        Assert.True(back.RetractToTransferHeight);
        Assert.True(back.UseTrueHole);
        Assert.Equal(2, back.InternalFeedClasses.Count);
        Assert.Equal(2.03, back.InternalFeedClasses[1].MaxSize);
        Assert.Equal(0.8, back.InternalFeedClasses[1].Factor);
        Assert.Equal("1.99", back.TrueHole.MaterialCode);
        Assert.Equal(54, back.TrueHole.Feed);
        Assert.Equal(0.626, back.TrueHole.MaxDiameter);
        Assert.Equal(0.12, back.TrueHole.CutHeight);
    }

    [Fact]
    public void Find_FillsHoleFeedsAndTrueHoleByMaterialThicknessAndAmps_OnACopy()
    {
        var config = new PhoenixPostConfig
        {
            Processes = new List<PhoenixProcess>
            {
                new() { MaterialName = "Mild Steel", Thickness = 0.375, Amps = 260 },
                new() { MaterialName = "Mild Steel", Thickness = 0.375, Amps = 130 },
            },
            HoleFeedClasses = new List<PhoenixHoleFeedClass>
            {
                new() { MaterialName = "Mild Steel", Thickness = 0.375, Amps = 130, MaxSize = 1 },
                new() { MaterialName = " mild steel ", Thickness = 0.3755, Amps = 260, MaxSize = 2, Factor = 0.4 },
                new() { MaterialName = "Mild Steel", Thickness = 0.377, Amps = 260, MaxSize = 3 },
                new() { MaterialName = "Mild Steel", Thickness = 0.375, Amps = 260, MaxSize = 4, Factor = 0.6 },
            },
            TrueHoles = new List<PhoenixTrueHoleRow>
            {
                new() { MaterialName = "Mild Steel", Thickness = 0.375, Amps = 130, MaxDiameter = 0.5 },
                new() { MaterialName = "MILD STEEL", Thickness = 0.375, Amps = 260, MaxDiameter = 0.8 },
                new() { MaterialName = "Mild Steel", Thickness = 0.375, Amps = 260, MaxDiameter = 0.9 },
            },
        };

        var process = config.Find("Mild Steel", 0.375);

        Assert.NotSame(config.Processes[0], process);
        Assert.Equal(new[] { 2.0, 4.0 }, process.InternalFeedClasses.Select(c => c.MaxSize));
        Assert.Equal(new[] { 0.4, 0.6 }, process.InternalFeedClasses.Select(c => c.Factor));
        Assert.Equal(0.8, process.TrueHole.MaxDiameter);
        Assert.Empty(config.Processes[0].InternalFeedClasses);
        Assert.Null(config.Processes[0].TrueHole);

        config.TrueHoles.Clear();
        config.HoleFeedClasses = null;
        process = config.Find("Mild Steel", 0.375);
        Assert.Null(process.TrueHole);
        Assert.Empty(process.InternalFeedClasses);
    }

    [Fact]
    public void SettingsSavedBeforeTheTableLimit_LoadWithTheShippedLimit()
    {
        var config = PhoenixPostConfig.FromJson("""{ "MarkFeed": 120 }""");

        Assert.Equal(72, config.MaxTableX);
        Assert.Equal(144, config.MaxTableY);
    }

    [Fact]
    public void Settings_OpenInTheSectionedEditorWithEveryEditableProperty()
    {
        var sections = PostSettingsLayout.TryBuild(typeof(PhoenixPostConfig));

        Assert.NotNull(sections);
        Assert.Equal(
            new[] { "Processes", "Hole feeds", "True Hole", "Marking", "Machine" },
            sections.Select(s => s.Name)
        );
        var fields = sections.SelectMany(s => s.Fields).ToDictionary(f => f.Name);
        Assert.Equal(
            new[] { "MarkFeed", "Processes", "HoleFeedClasses", "TrueHoles", "MaxTableX", "MaxTableY" }.OrderBy(n => n),
            fields.Keys.OrderBy(n => n)
        );
        AssertColumns<PhoenixProcess>(fields["Processes"]);
        AssertColumns<PhoenixHoleFeedClass>(fields["HoleFeedClasses"]);
        AssertColumns<PhoenixTrueHoleRow>(fields["TrueHoles"]);
        Assert.DoesNotContain(fields["Processes"].Columns, c => c.Name is "TrueHole" or "InternalFeedClasses");
        Assert.True(fields["Processes"].Columns.Single(c => c.Name == "EarlyOff").IsOptional);
        Assert.Equal(PostSettingKind.Boolean, fields["Processes"].Columns.Single(c => c.Name == "UseTrueHole").Kind);
        Assert.True(fields["TrueHoles"].Columns.Single(c => c.Name == "Feed").IsOptional);
        Assert.True(fields["TrueHoles"].Columns.Single(c => c.Name == "LeadInFeed").IsOptional);
        Assert.True(fields["TrueHoles"].Columns.Single(c => c.Name == "EarlyOff").IsOptional);
    }

    private static void AssertColumns<TRow>(PostSettingsField field)
    {
        var editable = typeof(TRow)
            .GetProperties()
            .Where(p => p.GetSetMethod() != null)
            .Where(p => p.GetCustomAttribute<System.ComponentModel.BrowsableAttribute>()?.Browsable != false)
            .Select(p => p.Name);
        Assert.Equal(editable, field.Columns.Select(c => c.Name));
    }

    [Fact]
    public void HoleSwitches_DefaultToFeedsWrittenAndNoFreeze()
    {
        var process = new PhoenixProcess();

        Assert.False(process.FreezeHoles);
        Assert.True(process.WriteHoleFeeds);
    }

    [Fact]
    public void ShippedRows_FreezeHolesAndSkipHoleFeedsWhereProductionDoes()
    {
        var shipped = PhoenixPostConfig.FromJson(ShippedJson());
        PhoenixProcess Row(string material, double thickness, double amps) =>
            shipped.Processes.Single(p => p.MaterialName == material
                && p.Thickness == thickness && p.Amps == amps);

        var frozen = shipped.Processes.Where(p => p.FreezeHoles)
            .Select(p => (p.MaterialName, p.Thickness, p.Amps));
        Assert.Equal(
            new[]
            {
                ("Mild Steel", 0.12, 80.0), ("Mild Steel", 0.625, 130.0),
                ("Stainless Steel", 0.75, 130.0),
            },
            frozen);
        var noHoleFeeds = shipped.Processes.Where(p => !p.WriteHoleFeeds)
            .Select(p => (p.MaterialName, p.Thickness, p.Amps));
        Assert.Equal(new[] { ("Mild Steel", 0.12, 80.0), ("Mild Steel", 0.5, 260.0) },
            noHoleFeeds);
        Assert.True(Row("Mild Steel", 0.12, 80).WriteFeeds);
    }

    [Fact]
    public void CodeDefaults_MatchTheShippedJson()
    {
        var shipped = PhoenixPostConfig.FromJson(ShippedJson());

        Assert.Equal(JsonSerializer.Serialize(shipped), JsonSerializer.Serialize(new PhoenixPostConfig()));
        Assert.Equal(35, shipped.Processes.Count);
        Assert.Equal(81, shipped.HoleFeedClasses.Count);
        Assert.Equal(6, shipped.TrueHoles.Count);
    }

    [Theory]
    [InlineData(0.135, 50, 80, 130)]
    [InlineData(0.1875, 130, 80)]
    [InlineData(0.25, 130, 80, 260)]
    [InlineData(0.3125, 130, 80, 260)]
    [InlineData(0.375, 260, 130, 80)]
    [InlineData(0.5, 260, 130, 80)]
    [InlineData(0.625, 130, 260, 80)]
    [InlineData(0.75, 260, 260, 80, 130)]
    public void ShippedMildSteel_OffersTheOtherAmperagesAfterTheDefault(double thickness, params int[] amps)
    {
        var offered = new PhoenixPostConfig().Choices("Mild Steel", thickness);

        Assert.Equal(amps.Select(a => $"{a} A"), offered.Select(choice => choice.Text.Split(" (")[0]));
    }

    [Fact]
    public void Find_ReturnsTheFirstRowForAMaterialAndThickness()
    {
        var config = new PhoenixPostConfig
        {
            Processes = new List<PhoenixProcess>
            {
                new() { MaterialName = "Mild Steel", Thickness = 0.375, Amps = 260 },
                new() { MaterialName = "Mild Steel", Thickness = 0.375, Amps = 130 },
            },
        };

        Assert.Equal(260, config.Find("mild steel", 0.375).Amps);

        config.Processes.Reverse();
        Assert.Equal(130, config.Find("Mild Steel", 0.3755).Amps);
    }

    [Fact]
    public void Choices_ListEachAmperageOnceInTableOrder_NamingTheCodeOnlyWhenAmpsRepeat()
    {
        var config = PhoenixPostConfig.FromJson(ShippedJson());

        Assert.Equal(
            new[]
            {
                new PostProcessChoice("260/1", "260 A"), new PostProcessChoice("130/1.97", "130 A"),
                new PostProcessChoice("80/1", "80 A"),
            },
            config.Choices("mild steel", 0.5));
        Assert.Equal(
            new[]
            {
                new PostProcessChoice("260/1", "260 A (material code 1)"),
                new PostProcessChoice("260/1.97", "260 A (Fine Feature, material code 1.97)"),
                new PostProcessChoice("80/1", "80 A"),
                new PostProcessChoice("130/1", "130 A"),
            },
            config.Choices("Mild Steel", 0.75));
        // Two of its rows share an amperage and code.
        Assert.Equal(new[] { "50/1", "80/1", "130/1" }, config.Choices("Mild Steel", 0.135).Select(c => c.Key));
        Assert.Empty(config.Choices("Mild Steel", 0.4));
    }

    [Fact]
    public void Find_WithAKey_TakesThatRowWithItsOwnHoleSettings()
    {
        var config = PhoenixPostConfig.FromJson(ShippedJson());

        var process = config.Find("Mild Steel", 0.5, "130/1.97");
        Assert.Equal((130.0, 0.109, 70.0), (process.Amps, process.Kerf, process.ExternalFeed));
        Assert.Equal((0.111, 38.0), (process.TrueHole.Kerf, process.TrueHole.Feed));
        Assert.Equal(260, config.Find("Mild Steel", 0.5, "").Amps);
        Assert.Null(config.Find("Mild Steel", 0.5, "120/1"));

        // The key follows the row wherever it is in the table.
        config.Processes.Reverse();
        Assert.Equal(260, config.Find("Mild Steel", 0.5, "260/1").Amps);
    }

    private static string ShippedJson()
    {
        const string name = "OpenNest.Posts.HyperthermPhoenix.json";
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
        {
            var path = Path.Combine(dir.FullName, "src", "Posts", "OpenNest.Posts.HyperthermPhoenix",
                name);
            if (File.Exists(path))
                return File.ReadAllText(path);
        }
        return File.ReadAllText(Path.Combine(AppContext.BaseDirectory, name));
    }

    private static IEnumerable<JsonElement> Strings(JsonElement element)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.String:
                yield return element;
                break;
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                    foreach (var value in Strings(property.Value))
                        yield return value;
                break;
            case JsonValueKind.Array:
                foreach (var item in element.EnumerateArray())
                    foreach (var value in Strings(item))
                        yield return value;
                break;
        }
    }

    [Fact]
    public void ShippedTable_LoadsEveryCorpusProcess()
    {
        var json = ShippedJson();
        var config = PhoenixPostConfig.FromJson(json);

        Assert.Equal(35, config.Processes.Count);
        Assert.Equal(6, config.TrueHoles.Count);
        Assert.All(config.TrueHoles, t => Assert.Contains(config.Processes, p =>
            p.MaterialName == t.MaterialName && p.Thickness == t.Thickness && p.Amps == t.Amps));
        Assert.All(config.HoleFeedClasses, c => Assert.Contains(config.Processes, p =>
            p.MaterialName == c.MaterialName && p.Thickness == c.Thickness && p.Amps == c.Amps));
        Assert.All(
            config.Processes,
            p =>
            {
                Assert.False(string.IsNullOrWhiteSpace(p.MaterialName));
                Assert.False(string.IsNullOrWhiteSpace(p.ThicknessLabel));
                Assert.False(string.IsNullOrWhiteSpace(p.MaterialCode));
                Assert.True(p.GasCode > 0 && p.ThicknessCode > 0 && p.Kerf > 0 && p.Amps > 0);
                // True Hole ships on wherever the process has a True Hole row.
                Assert.Equal(config.TrueHoles.Any(t => p.MaterialName == t.MaterialName
                    && p.Thickness == t.Thickness && p.Amps == t.Amps), p.UseTrueHole);
                Assert.False(p.RetractToTransferHeight);
                Assert.Equal(p.WriteFeeds, p.ExternalFeed > 0);
            }
        );
        using var document = JsonDocument.Parse(json);
        Assert.All(Strings(document.RootElement), s => Assert.NotEqual("", s.GetString()));
    }

    [Fact]
    public void ShippedTable_KeepsTheSliceOneRowsAndSpotValues()
    {
        var config = PhoenixPostConfig.FromJson(ShippedJson());
        var sliceOne = new[]
        {
            ("Mild Steel", 0.25, 130.0, 0.071, 150.0, 150.0),
            ("Mild Steel", 0.1875, 130.0, 0.071, 190.0, 76.0),
            ("Stainless Steel", 0.25, 130.0, 0.072, 75.0, 75.0),
        };
        foreach (var (material, thickness, amps, kerf, external, internalFeed) in sliceOne)
        {
            var row = config.Find(material, thickness);
            Assert.Equal(amps, row.Amps);
            Assert.Equal(kerf, row.Kerf);
            Assert.Equal(external, row.ExternalFeed);
            Assert.Equal(internalFeed, row.InternalFeed);
            Assert.Equal(thickness, row.Thickness);
        }

        // 3/4 260 A posts the chart's standard process (ProNest's choice) by default.
        var standard = config.Find("Mild Steel", 0.75);
        Assert.Equal(
            ("1", 2.0, 36.0, 260.0, 0.135, 159.0, 0.6, 250.0, 0.14, 250.0, 90.0),
            (standard.MaterialCode, standard.GasCode, standard.ThicknessCode, standard.Amps,
                standard.Kerf, standard.ArcVoltage, standard.PierceTime,
                standard.PierceHeightPercent, standard.CutHeight, standard.TransferHeightPercent,
                standard.ExternalFeed));
        Assert.Equal(0.111, standard.EarlyOff);
        Assert.True(standard.UseTrueHole);
        Assert.Equal(54, standard.InternalFeedFor(2.5), 9);
        Assert.Equal(72, standard.InternalFeedFor(4.123), 9);
        Assert.Equal(90, standard.InternalFeedFor(5.11), 9);
        Assert.Equal(0.186, standard.TrueHole.Kerf);
        Assert.Equal(1.648, standard.TrueHole.MaxDiameter);
        Assert.Equal(35, standard.TrueHole.Feed);

        // The Fine Feature row stays in the table; moving it first makes it the one posted.
        var fineRow = config.Processes.Single(p => p.Thickness == 0.75 && p.MaterialCode == "1.97");
        config.Processes.Remove(fineRow);
        config.Processes.Insert(0, fineRow);
        var fine = config.Find("Mild Steel", 0.75);
        Assert.Equal(0.163, fine.Kerf);
        Assert.Equal(48, fine.InternalFeedFor(2.5), 9);
        Assert.Equal(0.186, fine.TrueHole.Kerf);

        Assert.Equal(1.3, config.Find("Stainless Steel", 0.75).PierceTime);

        var thick = config.Find("Mild Steel", 0.5);
        Assert.Equal(260, thick.Amps);
        Assert.Equal(44, thick.TrueHole.Feed);
        Assert.Equal(0.185, thick.TrueHole.Kerf);

        var mild = config.Find("Mild Steel", 0.375);
        Assert.Equal(260, mild.Amps);
        Assert.Null(mild.TrueHole);
        var mild130 = config.TrueHoles.Single(t =>
            t.MaterialName == "Mild Steel" && t.Thickness == 0.375 && t.Amps == 130
        );
        Assert.Equal(0.132, mild130.Kerf);
        Assert.Equal(45, mild130.Feed);

        var plain = config.Find("Mild Steel", 0.12);
        Assert.Equal(80, plain.Amps);
        var cutChart = config.Processes.Single(p => p.Thickness == 0.12 && p.Amps == 50);
        Assert.False(cutChart.WriteFeeds);

        var stainless = config.Processes.Where(p => p.ThicknessLabel == "5/8"
            && p.MaterialName == "Stainless Steel").ToList();
        Assert.Equal(new[] { "2", "2.00" }, stainless.Select(p => p.MaterialCode));
        Assert.Empty(config.Find("Stainless Steel", 0.375).InternalFeedClasses);
        Assert.Equal(40, config.Find("Stainless Steel", 0.375).InternalFeedFor(1.0));
    }
}
