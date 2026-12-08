using System.Text.Json;
using OpenNest.Data;

namespace OpenNest.Desktop.Tests;

/// <summary>Cut-time estimates take the rates the nest's machine sets for its thickness.</summary>
public class CutTimeProcessTests
{
    private static readonly SavedCutTimeSettings Saved = new(250, 120, 1000, 0.75m, false, SavedCutTimeSettings.FullSpeed);

    private static MachineConfig Machine(ProcessConfig process, UnitSystem units = UnitSystem.Inches, double thickness = 0.25) =>
        new()
        {
            Name = "Laser 1",
            Units = units,
            Materials =
            {
                new MaterialConfig
                {
                    Name = "Mild Steel",
                    Grade = "A36",
                    Thicknesses = { new ThicknessConfig { Value = thickness, Process = process } },
                },
            },
        };

    private static Nest NestOf(MachineConfig machine, double thickness = 0.25, Units units = Units.Inches) =>
        new()
        {
            Units = units,
            Thickness = thickness,
            Material = new Material("Mild Steel", "A36"),
            Machine = new NestMachine(machine.Id, machine.Name),
        };

    private static string Json(CutParameters parameters) => JsonSerializer.Serialize(parameters);

    [Theory]
    [InlineData(UnitSystem.Inches, Units.Millimeters, 60, 25.4)]
    [InlineData(UnitSystem.Millimeters, Units.Inches, 25.4, 60)]
    [InlineData(UnitSystem.Inches, Units.Inches, 120, 120)]
    [InlineData(UnitSystem.Millimeters, Units.Millimeters, 40, 40)]
    public void ConvertFeed_UsesInchesPerMinuteAndMillimetersPerSecond(UnitSystem from, Units to, double rate, double expected) =>
        Assert.Equal(expected, ProcessConfig.ConvertFeed(rate, from, to), 9);

    [Fact]
    public void For_IsNullWithoutAMachineThicknessOrRates()
    {
        var withRates = Machine(new ProcessConfig { Feedrate = 80 });

        Assert.Null(CutTimeProcess.For(null, NestOf(withRates)));
        Assert.Null(CutTimeProcess.For(Machine(null), NestOf(withRates)));
        Assert.Null(CutTimeProcess.For(Machine(new ProcessConfig()), NestOf(withRates)));
        Assert.Null(CutTimeProcess.For(withRates, NestOf(withRates, thickness: 0.5)));
        Assert.NotNull(CutTimeProcess.For(withRates, NestOf(withRates)));
    }

    [Fact]
    public void For_MatchesTheThicknessWithinTolerance_AndConvertsToTheNestsUnits()
    {
        var machine = Machine(new ProcessConfig { Feedrate = 60, HoleFeedrate = 30, EtchFeedrate = 600, PierceSeconds = 0.8 });
        // 6.35 mm is the machine's 0.25 in thickness.
        var process = CutTimeProcess.For(machine, NestOf(machine, 6.35, Units.Millimeters));

        Assert.NotNull(process);
        Assert.Equal(25.4, process.Feedrate!.Value, 9);
        Assert.Equal(12.7, process.HoleFeedrate!.Value, 9);
        Assert.Equal(254, process.EtchFeedrate!.Value, 9);
        Assert.Equal(0.8, process.PierceSeconds);
        Assert.Equal("Process rates from Laser 1 for Mild Steel A36 6.35 mm", process.Note);
    }

    [Fact]
    public void ToCutParameters_WithoutAProcess_IsExactlyTheSavedParameters()
    {
        var machine = Machine(null);
        machine.Motion = new MotionConfig { CutAcceleration = 100, RapidAcceleration = 200, CornerDeviation = 0.002 };
        var nest = NestOf(machine);

        foreach (var saved in new[] { Saved, SavedCutTimeSettings.Unsaved })
        {
            var expected = Json(saved.ToCutParameters(Units.Inches, machine));
            Assert.Equal(expected, Json(saved.ToCutParameters(Units.Inches, machine, CutTimeProcess.For(machine, nest))));
            Assert.Equal(expected, Json(saved.ToCutParameters(Units.Inches, machine, null)));
        }
    }

    [Fact]
    public void ToCutParameters_ASetProcessRateWins_FieldByField()
    {
        var feedOnly = Machine(new ProcessConfig { Feedrate = 80 });
        var parameters = Saved.ToCutParameters(Units.Inches, null, CutTimeProcess.For(feedOnly, NestOf(feedOnly)));

        Assert.Equal(80, parameters.Feedrate);
        Assert.Equal(80, parameters.HoleFeedrate); // a blank hole feed is the thickness's feed
        Assert.Null(parameters.EtchFeedrate);
        Assert.Equal(1000, parameters.RapidTravelRate);
        Assert.Equal(TimeSpan.FromSeconds(0.75), parameters.PierceTime);
        Assert.False(parameters.SkipScribe);

        var holeEtchPierce = Machine(new ProcessConfig { HoleFeedrate = 40, EtchFeedrate = 500, PierceSeconds = 2 });
        parameters = Saved.ToCutParameters(Units.Inches, null, CutTimeProcess.For(holeEtchPierce, NestOf(holeEtchPierce)));

        Assert.Equal(250, parameters.Feedrate);
        Assert.Equal(40, parameters.HoleFeedrate);
        Assert.Equal(500, parameters.EtchFeedrate);
        Assert.Equal(TimeSpan.FromSeconds(2), parameters.PierceTime);
    }

    [Fact]
    public void Remember_KeepsTheSavedValuesOfRatesTheProcessFilled()
    {
        var machine = Machine(new ProcessConfig { Feedrate = 80, PierceSeconds = 2 });
        var process = CutTimeProcess.For(machine, NestOf(machine));
        // The dialog closed with the process feeds (one edited) and a new rapid and etch choice.
        var entered = CutTimeEntry.Parameters(90, 80, 1500, 2, true, Units.Inches, null, process.EtchFeedrate);

        var remembered = Saved.Remember(entered, process);

        Assert.Equal(Saved with { RapidFeedrate = 1500, SkipEtch = true }, remembered);
        Assert.Equal(Saved.With(entered), Saved.Remember(entered, null));
    }

    [Fact]
    public void Remember_NeverSaved_KeepsTheBuiltInDefaultsForProcessRates()
    {
        var machine = Machine(new ProcessConfig { Feedrate = 80 });
        var process = CutTimeProcess.For(machine, NestOf(machine));
        var entered = CutTimeEntry.Parameters(80, 80, 300, 0.5m, true, Units.Inches, null);

        var remembered = SavedCutTimeSettings.Unsaved.Remember(entered, process);

        Assert.Equal((decimal)CutParameters.Default.Feedrate, remembered.Feedrate);
        Assert.Equal((decimal)CutParameters.Default.Feedrate, remembered.HoleFeedrate);
        Assert.Equal(0.5m, remembered.PierceSeconds);
        Assert.False(remembered.IsUnset);
    }

    [Fact]
    public void Parameters_PassTheProcessEtchFeedThrough()
    {
        Assert.Equal(400, CutTimeEntry.Parameters(100, 50, 300, 1, false, Units.Inches, null, 400).EtchFeedrate);
        Assert.Null(CutTimeEntry.Parameters(100, 50, 300, 1, false, Units.Inches, null).EtchFeedrate);
    }

    [Fact]
    public void NestReport_TimesWithTheNestsThicknessRates()
    {
        var nest = PlateExportTests.CreateJob();
        nest.Thickness = 0.25;
        nest.Material = new Material("Mild Steel", "A36");
        var settings = new Dictionary<string, string>
        {
            ["LastFeedrate"] = "1000",
            ["LastRapidFeedrate"] = "1000",
            ["LastPierceTime"] = "0",
            ["CutTimeMachine"] = SavedCutTimeSettings.FullSpeed,
        };
        var plain = Machine(null);
        var slow = Machine(new ProcessConfig { Feedrate = 10 });

        nest.Machine = new NestMachine(plain.Id, plain.Name);
        var saved = NestReportExport.Capture(nest, DateTimeOffset.UnixEpoch, new[] { plain }, settings);
        nest.Machine = new NestMachine(slow.Id, slow.Name);
        var process = NestReportExport.Capture(nest, DateTimeOffset.UnixEpoch, new[] { slow }, settings);

        Assert.True(process.Plates.Single().CutTime > saved.Plates.Single().CutTime);
    }
}
