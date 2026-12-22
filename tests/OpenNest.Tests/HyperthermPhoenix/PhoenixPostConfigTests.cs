using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using OpenNest.Posts.HyperthermPhoenix;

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

    [Fact]
    public void ForHole_TrueHoleWithoutFeed_WritesNoFeed()
    {
        var process = WithTrueHole();
        process.TrueHole.Feed = null;
        Assert.False(process.ForHole(true, 0.5).WriteFeeds);
    }

    [Theory]
    [InlineData(true, true, 0.627)]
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
        };
        var process = config.Processes[0];
        process.WriteFeeds = false;
        process.RetractToTransferHeight = true;
        process.InternalFeedClasses = Classed().InternalFeedClasses;

        var back = PhoenixPostConfig.FromJson(JsonSerializer.Serialize(config)).Processes[0];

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

        Assert.Equal(23, config.Processes.Count);
        Assert.Equal(6, config.Processes.Count(p => p.TrueHole != null));
        Assert.All(
            config.Processes,
            p =>
            {
                Assert.False(string.IsNullOrWhiteSpace(p.MaterialName));
                Assert.False(string.IsNullOrWhiteSpace(p.ThicknessLabel));
                Assert.False(string.IsNullOrWhiteSpace(p.MaterialCode));
                Assert.True(p.GasCode > 0 && p.ThicknessCode > 0 && p.Kerf > 0 && p.Amps > 0);
                Assert.False(p.UseTrueHole);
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
        var defaults = new PhoenixPostConfig();
        foreach (var expected in defaults.Processes)
        {
            var row = config.Find(expected.MaterialName, expected.Thickness);
            Assert.Equal(expected.Amps, row.Amps);
            Assert.Equal(expected.MaterialCode, row.MaterialCode);
            Assert.Equal(expected.Kerf, row.Kerf);
            Assert.Equal(expected.ArcVoltage, row.ArcVoltage);
            Assert.Equal(expected.PierceTime, row.PierceTime);
            Assert.Equal(expected.ExternalFeed, row.ExternalFeed);
            Assert.Equal(expected.InternalFeed, row.InternalFeed);
            Assert.Equal(expected.Thickness, row.Thickness);
        }

        var fine = config.Find("Mild Steel", 0.75);
        Assert.Equal("1.97", fine.MaterialCode);
        Assert.Equal(260, fine.Amps);
        Assert.Equal(0.163, fine.Kerf);
        Assert.Equal(0.111, fine.EarlyOff);
        Assert.Equal(48, fine.InternalFeedFor(2.5), 9);
        Assert.Equal(64, fine.InternalFeedFor(4.123), 9);
        Assert.Equal(80, fine.InternalFeedFor(5.11), 9);
        Assert.Equal(0.186, fine.TrueHole.Kerf);
        Assert.Equal(1.648, fine.TrueHole.MaxDiameter);
        Assert.Equal(35, fine.TrueHole.Feed);

        var thick = config.Find("Mild Steel", 0.5);
        Assert.Equal(260, thick.Amps);
        Assert.Null(thick.TrueHole.Feed);
        Assert.Equal(0.185, thick.TrueHole.Kerf);

        var mild = config.Find("Mild Steel", 0.375);
        Assert.Equal(260, mild.Amps);
        Assert.Null(mild.TrueHole);
        var mild130 = config.Processes.Single(p =>
            p.MaterialName == "Mild Steel" && p.Thickness == 0.375 && p.Amps == 130
        );
        Assert.Equal(0.132, mild130.TrueHole.Kerf);
        Assert.Equal(45, mild130.TrueHole.Feed);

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
