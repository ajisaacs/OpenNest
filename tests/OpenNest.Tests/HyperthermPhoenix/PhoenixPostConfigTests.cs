using System.Collections.Generic;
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
}
