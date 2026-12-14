using System.Reflection;
using System.Text.Json;
using OpenNest.Data;

namespace OpenNest.Desktop.Tests;

/// <summary>Cut-time estimates take the rates the nest's machine sets for its thickness.</summary>
public class CutTimeProcessTests
{
    private static readonly SavedCutTimeSettings Saved = new(250, 120, 1000, 0.75m, false);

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

    [Theory]
    [InlineData(null, null)]
    [InlineData(0.0, 0.0)]
    [InlineData(1.5, 1.5)]
    [InlineData(500.0, CutTimeEntry.MaximumHeadRaise)]
    [InlineData(-1.0, null)]
    [InlineData(double.NaN, null)]
    public void HeadRaiseTime_ComesFromTheMachineEverywhere(double? seconds, double? expected)
    {
        var machine = Machine(new ProcessConfig { Feedrate = 80 });
        machine.HeadRaiseSeconds = seconds;
        var nest = NestOf(machine);

        Assert.Equal(expected, CutTimeEntry.HeadRaise(machine)?.TotalSeconds);
        Assert.Equal(expected, Saved.ToCutParameters(nest, machine).HeadRaiseTime?.TotalSeconds);
        Assert.Equal(expected, CutTimeEntry.Parameters(90, 80, 1500, 2, true, Units.Inches, machine).HeadRaiseTime?.TotalSeconds);
        Assert.Null(CutTimeEntry.HeadRaise(null));
    }

    [Fact]
    public void Remember_KeepsTheSavedValuesOfRatesTheProcessFilled()
    {
        var machine = Machine(new ProcessConfig { Feedrate = 80, PierceSeconds = 2 });
        var process = CutTimeProcess.For(machine, NestOf(machine));
        // The dialog closed with the process feeds (one edited) and a new rapid and etch choice.
        var entered = CutTimeEntry.Parameters(90, 80, 1500, 2, true, Units.Inches, null, process.EtchFeedrate);

        var remembered = Saved.Remember(entered, process, machine);

        Assert.Equal(Saved with { RapidFeedrate = 1500, SkipEtch = true }, remembered);
        Assert.Equal(Saved.With(entered), Saved.Remember(entered, null, null));
    }

    [Fact]
    public void Remember_NeverSaved_KeepsTheBuiltInDefaultsForProcessRates()
    {
        var machine = Machine(new ProcessConfig { Feedrate = 80 });
        var process = CutTimeProcess.For(machine, NestOf(machine));
        var entered = CutTimeEntry.Parameters(80, 80, 300, 0.5m, true, Units.Inches, null);

        var remembered = SavedCutTimeSettings.Unsaved.Remember(entered, process, machine);

        Assert.Equal((decimal)CutParameters.Default.Feedrate, remembered.Feedrate);
        Assert.Equal((decimal)CutParameters.Default.Feedrate, remembered.HoleFeedrate);
        Assert.Equal(0.5m, remembered.PierceSeconds);
        Assert.False(remembered.IsUnset);
    }

    // The machine's rapid needs no thickness on file, and is this PC's saved rapid only when blank.
    [Fact]
    public void RapidSpeed_ComesFromTheMachine_AndIsNotRemembered()
    {
        var machine = Machine(null);
        Assert.Equal(1000, Saved.ToCutParameters(NestOf(machine), machine).RapidTravelRate);

        machine.RapidFeedrate = 2500;
        var loaded = Saved.ToCutParameters(NestOf(machine), machine);
        Assert.Equal(2500, loaded.RapidTravelRate);
        Assert.Equal((double)Saved.Feedrate, loaded.Feedrate);
        Assert.Equal(2500, SavedCutTimeSettings.Unsaved.ToCutParameters(NestOf(machine), machine).RapidTravelRate);

        var entered = CutTimeEntry.Parameters(90, 80, 700, 2, true, Units.Inches, machine);
        Assert.Equal(Saved.With(entered) with { RapidFeedrate = Saved.RapidFeedrate }, Saved.Remember(entered, null, machine));
        var first = SavedCutTimeSettings.Unsaved.Remember(entered, null, machine);
        Assert.Equal((decimal)CutParameters.Default.RapidTravelRate, first.RapidFeedrate);
        Assert.Equal(90, first.Feedrate);
    }

    [Theory]
    [InlineData(UnitSystem.Millimeters, 1000, Units.Inches, 1000 * 60 / 25.4)]
    [InlineData(UnitSystem.Inches, 3000, Units.Millimeters, 3000 * 25.4 / 60)]
    [InlineData(UnitSystem.Millimeters, 9000, Units.Inches, 9999)] // held to the box's range
    public void RapidSpeed_IsInTheNestsUnits(UnitSystem from, double rapid, Units to, double expected) =>
        Assert.Equal(expected, CutTimeEntry.Rapid(new MachineConfig { Units = from, RapidFeedrate = rapid }, to)!.Value, 6);

    [Theory]
    [InlineData(null)]
    [InlineData(0d)]
    [InlineData(-5d)]
    [InlineData(double.NaN)]
    public void RapidSpeed_NotSetOrNotANumber_IsNull(double? rapid)
    {
        Assert.Null(CutTimeEntry.Rapid(new MachineConfig { RapidFeedrate = rapid }, Units.Inches));
        Assert.Null(CutTimeEntry.Rapid(null, Units.Inches));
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
        };
        var plain = Machine(null);
        var slow = Machine(new ProcessConfig { Feedrate = 10 });

        nest.Machine = new NestMachine(plain.Id, plain.Name);
        var saved = NestReportExport.Capture(nest, DateTimeOffset.UnixEpoch, new[] { plain }, settings);
        nest.Machine = new NestMachine(slow.Id, slow.Name);
        var process = NestReportExport.Capture(nest, DateTimeOffset.UnixEpoch, new[] { slow }, settings);

        Assert.True(process.Plates.Single().CutTime > saved.Plates.Single().CutTime);
    }

    [Fact]
    public void For_ClampsRatesToTheCutTimeBoxRange_AfterConversion()
    {
        var fast = Machine(new ProcessConfig { Feedrate = 9000, HoleFeedrate = 0.2, EtchFeedrate = 50, PierceSeconds = 500 },
            UnitSystem.Millimeters, 6.35);
        // 9000 mm/s is about 21260 in/min; 0.2 mm/s is under 1 in/min.
        var process = CutTimeProcess.For(fast, NestOf(fast, 0.25, Units.Inches));

        Assert.Equal((double)CutTimeEntry.MaximumRate, process.Feedrate);
        Assert.Equal((double)CutTimeEntry.MinimumRate, process.HoleFeedrate);
        Assert.Equal(50 * 60 / 25.4, process.EtchFeedrate!.Value, 9);
        Assert.Equal((double)CutTimeEntry.ProcessMaximumPierce, process.PierceSeconds);

        // 1 in/min is 0.42 mm/s, below the boxes' minimum.
        var slow = Machine(new ProcessConfig { Feedrate = 1 });
        Assert.Equal((double)CutTimeEntry.MinimumRate, CutTimeProcess.For(slow, NestOf(slow, 6.35, Units.Millimeters)).Feedrate);
    }

    [Theory]
    [InlineData(94, 94.488, 0, 94.488)]   // the box shows the converted rate rounded
    [InlineData(94.488, 94.488, 0, 94.488)]
    [InlineData(95, 94.5, 0, 94.5)]       // rounded away from zero
    [InlineData(94, 94.5, 0, 94.5)]       // or to even
    [InlineData(104.488, 94.488, 0, 104.488)] // edited with the arrows
    [InlineData(120, 94.488, 0, 120)]     // typed
    [InlineData(0.8, 0.75, 1, 0.75)]
    [InlineData(0.7, 0.75, 1, 0.7)]
    public void Entered_KeepsTheExactValueWhileTheBoxShowsItRounded(double box, double shown, int decimals, double expected) =>
        Assert.Equal((decimal)expected, CutTimeEntry.Entered((decimal)box, (decimal)shown, decimals));

    [Fact]
    public void MetricMachine_InchNest_EndToEnd()
    {
        var machine = Machine(new ProcessConfig { Feedrate = 40, PierceSeconds = 1.25 }, UnitSystem.Millimeters, 6.35);
        var process = CutTimeProcess.For(machine, NestOf(machine, 0.25, Units.Inches));
        Assert.NotNull(process);
        Assert.Equal(Units.Inches, process.Units);
        Assert.Equal("Process rates from Laser 1 for Mild Steel A36 0.25 in", process.Note);

        // 40 mm/s is 94.488 in/min: the feed and blank hole feed take it; rapid stays saved.
        var loaded = Saved.ToCutParameters(Units.Inches, null, process);
        Assert.Equal(40 * 60 / 25.4, loaded.Feedrate, 9);
        Assert.Equal(40 * 60 / 25.4, loaded.HoleFeedrate!.Value, 9);
        Assert.Null(loaded.EtchFeedrate);
        Assert.Equal(1000, loaded.RapidTravelRate);
        Assert.Equal(TimeSpan.FromSeconds(1.25), loaded.PierceTime);
        Assert.Equal(Units.Inches, loaded.Units);

        // The dialog fills 0-decimal boxes (showing 94) and closes with a new rapid.
        var feed = CutTimeEntry.Clamp(loaded.Feedrate, CutTimeEntry.MinimumRate, CutTimeEntry.MaximumRate);
        var pierce = CutTimeEntry.Clamp(loaded.PierceTime.TotalSeconds, 0, CutTimeEntry.ProcessMaximumPierce);
        var entered = CutTimeEntry.Parameters(
            CutTimeEntry.Entered(94, feed, 0), CutTimeEntry.Entered(94, feed, 0), 1200,
            CutTimeEntry.Entered(1.3m, pierce, 1), false, Units.Inches, null, process.EtchFeedrate);
        Assert.Equal(loaded.Feedrate, entered.Feedrate, 9);
        Assert.Equal(loaded.HoleFeedrate!.Value, entered.HoleFeedrate!.Value, 9);
        Assert.Equal(1.25, entered.PierceTime.TotalSeconds, 9);

        // Only the rapid, which the process does not set, is remembered.
        Assert.Equal(Saved with { RapidFeedrate = 1200 }, Saved.Remember(entered, process, machine));
    }

    [Fact]
    public void Apply_CarriesEveryPropertyItDoesNotSet()
    {
        // The rates the process sets; every other public settable property must pass through.
        var overridden = new[]
        {
            nameof(CutParameters.Feedrate),
            nameof(CutParameters.HoleFeedrate),
            nameof(CutParameters.EtchFeedrate),
            nameof(CutParameters.PierceTime),
        };
        var machine = Machine(new ProcessConfig { Feedrate = 80, HoleFeedrate = 40, EtchFeedrate = 500, PierceSeconds = 2 });
        var process = CutTimeProcess.For(machine, NestOf(machine));
        var properties = typeof(CutParameters).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanWrite && p.SetMethod!.IsPublic)
            .ToList();
        Assert.All(overridden, name => Assert.Contains(properties, p => p.Name == name));

        var source = new CutParameters();
        var index = 0;
        foreach (var property in properties)
            property.SetValue(source, Sentinel(property, ++index));

        var applied = process.Apply(source);

        foreach (var property in properties.Where(p => !overridden.Contains(p.Name)))
        {
            var expected = property.GetValue(source);
            var actual = property.GetValue(applied);
            if (property.PropertyType.IsValueType || property.PropertyType == typeof(string))
                Assert.True(Equals(expected, actual), $"Apply resets CutParameters.{property.Name}.");
            else
                Assert.True(ReferenceEquals(expected, actual), $"Apply resets CutParameters.{property.Name}.");
        }
    }

    // A value unlike the property's default, so a property Apply forgets shows up.
    private static object Sentinel(PropertyInfo property, int index)
    {
        var type = Nullable.GetUnderlyingType(property.PropertyType) ?? property.PropertyType;
        if (type == typeof(double))
            return 1000.5 + index;
        if (type == typeof(TimeSpan))
            return TimeSpan.FromSeconds(10 + index);
        if (type == typeof(string))
            return $"value {index}";
        if (type == typeof(bool))
            return true;
        if (type.IsEnum)
            return Enum.GetValues(type).Cast<object>().Last();
        if (type == typeof(MotionProfile))
            return new MotionProfile { CutAcceleration = index, RapidAcceleration = index, CornerDeviation = index };
        throw new Xunit.Sdk.XunitException(
            $"No sentinel for CutParameters.{property.Name} ({type.Name}); add one so Apply is checked to carry it.");
    }
}
