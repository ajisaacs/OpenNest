using OpenNest.CNC.CuttingStrategy;
using OpenNest.CutOffs;
using OpenNest.Data;
using OpenNest.Geometry;

namespace OpenNest.Tests.Data;

public class MachineCuttingDefaultsTests
{
    private static MachineConfig Machine(LeadConfig leadIn, LeadConfig leadOut = null, UnitSystem units = UnitSystem.Inches) => new()
    {
        Name = "Fiber 1",
        Units = units,
        Materials =
        {
            new MaterialConfig
            {
                Name = "Mild Steel",
                Grade = "A36",
                Thicknesses =
                {
                    new ThicknessConfig
                    {
                        Value = 0.25,
                        Kerf = 0.012,
                        LeadIn = leadIn,
                        LeadOut = leadOut ?? new LeadConfig { Type = "Line", Length = 0.0625, Angle = 80 },
                        CutOff = new CutOffConfig { PartClearance = 0.25, Overtravel = 0.125, MinSegmentLength = 0.5, Direction = "TowardOrigin" },
                    },
                },
            },
            new MaterialConfig
            {
                Name = "Mild Steel",
                Grade = "A572",
                Thicknesses = { new ThicknessConfig { Value = 0.25, Kerf = 0.02, LeadIn = new LeadConfig { Type = "None" } } },
            },
        },
    };

    private static Nest NestOf(double thickness, string grade = "", Units units = Units.Inches) =>
        new() { Units = units, Thickness = thickness, Material = new Material("Mild Steel", grade, 0.2836) };

    private static readonly LeadConfig LineArc = new() { Type = "Line + Arc", Length = 0.125, Angle = 90, Radius = 0.0625 };

    private static MachineConfig SpacedMachine(UnitSystem units = UnitSystem.Inches)
    {
        var machine = Machine(LineArc, units: units);
        var thickness = machine.Materials[0].Thicknesses[0];
        thickness.PartSpacing = 0.5;
        thickness.EdgeSpacing = new EdgeSpacingConfig { Left = 1, Bottom = 2, Right = 3, Top = 4 };
        return machine;
    }

    private static Nest SpacedNest(double thickness = 0.25, Units units = Units.Inches)
    {
        var nest = NestOf(thickness, "A36", units);
        nest.PlateDefaults.PartSpacing = 0.1;
        nest.PlateDefaults.EdgeSpacing = new Spacing(0.2, 0.2, 0.2, 0.2);
        return nest;
    }

    [Fact]
    public void ApplySpacingTo_SetsTheMachinesSpacing()
    {
        var nest = SpacedNest();

        Assert.True(MachineCuttingDefaults.ApplySpacingTo(nest, SpacedMachine()));

        Assert.Equal(0.5, nest.PlateDefaults.PartSpacing);
        Assert.Equal(new Spacing(1, 2, 3, 4), nest.PlateDefaults.EdgeSpacing);
    }

    [Fact]
    public void ApplySpacingTo_ConvertsToTheNestsUnits()
    {
        var nest = SpacedNest(6.35, Units.Millimeters);

        Assert.True(MachineCuttingDefaults.ApplySpacingTo(nest, SpacedMachine()));

        Assert.Equal(12.7, nest.PlateDefaults.PartSpacing, 6);
        Assert.Equal(25.4, nest.PlateDefaults.EdgeSpacing.Left, 6);
    }

    [Fact]
    public void ApplySpacingTo_KeepsWhatTheThicknessLeavesUnset()
    {
        var machine = SpacedMachine();
        machine.Materials[0].Thicknesses[0].EdgeSpacing = null;
        var nest = SpacedNest();

        Assert.True(MachineCuttingDefaults.ApplySpacingTo(nest, machine));

        Assert.Equal(0.5, nest.PlateDefaults.PartSpacing);
        Assert.Equal(new Spacing(0.2, 0.2, 0.2, 0.2), nest.PlateDefaults.EdgeSpacing);
    }

    [Fact]
    public void ApplySpacingTo_WithoutSpacingOnFile_ChangesNothing()
    {
        var nest = SpacedNest();

        Assert.False(MachineCuttingDefaults.ApplySpacingTo(nest, Machine(LineArc)));
        Assert.False(MachineCuttingDefaults.ApplySpacingTo(nest, null));
        Assert.False(MachineCuttingDefaults.ApplySpacingTo(SpacedNest(0.5), SpacedMachine()));

        Assert.Equal(0.1, nest.PlateDefaults.PartSpacing);
    }

    [Fact]
    public void ApplySpacingAfter_FollowsAChangedThicknessOnly()
    {
        var nest = SpacedNest(0.5);

        MachineCuttingDefaults.ApplySpacingAfter(nest, SpacedMachine(), () => nest.Customer = "Acme");
        Assert.Equal(0.1, nest.PlateDefaults.PartSpacing);

        MachineCuttingDefaults.ApplySpacingAfter(nest, SpacedMachine(), () => nest.Thickness = 0.25);
        Assert.Equal(0.5, nest.PlateDefaults.PartSpacing);
    }

    [Fact]
    public void ApplySpacingAfter_KeepsSpacingTheEditChanged()
    {
        var nest = SpacedNest(0.5);

        MachineCuttingDefaults.ApplySpacingAfter(nest, SpacedMachine(), () =>
        {
            nest.Thickness = 0.25;
            nest.PlateDefaults.PartSpacing = 0.3;
        });

        Assert.Equal(0.3, nest.PlateDefaults.PartSpacing);
        Assert.Equal(new Spacing(1, 2, 3, 4), nest.PlateDefaults.EdgeSpacing);
    }

    private static MachineConfig SizedMachine(UnitSystem units, params string[] sizes)
    {
        var machine = Machine(LineArc, units: units);
        machine.Materials[0].Thicknesses[0].Value = units == UnitSystem.Millimeters ? 6.35 : 0.25;
        machine.Materials[0].Thicknesses[0].PlateSizes = sizes.ToList();
        return machine;
    }

    [Fact]
    public void PlateOptionsFor_ListsTheThicknessesPlateSizes_ShorterSideFirst()
    {
        var machine = SizedMachine(UnitSystem.Inches, "60x120", "48X96", "100 x 50", "60x120", "120x60", "bogus", "0x10", "");

        var options = MachineCuttingDefaults.PlateOptionsFor(machine, NestOf(0.25, "A36"));

        Assert.Equal(new[] { (60.0, 120.0), (48.0, 96.0), (50.0, 100.0) }, options.Select(o => (o.Width, o.Length)));
        Assert.All(options, o => Assert.Equal((0.0, (int?)null, (string)null), (o.Cost, o.Quantity, o.Id)));
    }

    [Fact]
    public void PlateOptionsFor_StandardSizesAreInches_CustomOnesTheMachinesUnits()
    {
        var machine = SizedMachine(UnitSystem.Millimeters, "48x96", "1500x3000");

        var inches = MachineCuttingDefaults.PlateOptionsFor(machine, NestOf(0.25, "A36"));
        var millimeters = MachineCuttingDefaults.PlateOptionsFor(machine, NestOf(6.35, "A36", Units.Millimeters));

        Assert.Equal(new[] { 48, 96, 1500 / 25.4, 3000 / 25.4 }, inches.SelectMany(o => new[] { o.Width, o.Length }), new DoubleTolerance(1e-9));
        Assert.Equal(new[] { 48 * 25.4, 96 * 25.4, 1500, 3000 }, millimeters.SelectMany(o => new[] { o.Width, o.Length }), new DoubleTolerance(1e-9));
    }

    [Fact]
    public void ApplyPlateSizesTo_ReplacesTheNestsOptions_OnlyWhenTheMachineListsSome()
    {
        var nest = NestOf(0.25, "A36");
        nest.PlateOptions = new List<PlateOption> { new() { Width = 72, Length = 144, Cost = 5 } };

        Assert.False(MachineCuttingDefaults.ApplyPlateSizesTo(nest, SizedMachine(UnitSystem.Inches)));
        Assert.False(MachineCuttingDefaults.ApplyPlateSizesTo(nest, null));
        Assert.False(MachineCuttingDefaults.ApplyPlateSizesTo(NestOf(0.5, "A36"), SizedMachine(UnitSystem.Inches, "60x120")));
        Assert.Equal(72, Assert.Single(nest.PlateOptions).Width);

        Assert.True(MachineCuttingDefaults.ApplyPlateSizesTo(nest, SizedMachine(UnitSystem.Inches, "60x120")));
        var option = Assert.Single(nest.PlateOptions);
        Assert.Equal((60.0, 120.0, 0.0), (option.Width, option.Length, option.Cost));
    }

    private sealed class DoubleTolerance(double tolerance) : IEqualityComparer<double>
    {
        public bool Equals(double x, double y) => System.Math.Abs(x - y) <= tolerance;

        public int GetHashCode(double obj) => 0;
    }

    [Fact]
    public void Spacing_SurvivesTheMachineFile()
    {
        var directory = Path.Combine(Path.GetTempPath(), Path.GetRandomFileName());
        try
        {
            var provider = new LocalJsonProvider(directory);
            var machine = SpacedMachine();
            provider.SaveMachine(machine);

            var thickness = provider.GetMachine(machine.Id)!.Materials[0].Thicknesses[0];

            Assert.Equal(0.5, thickness.PartSpacing);
            Assert.Equal(4, thickness.EdgeSpacing!.Top);
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, true);
        }
    }

    [Fact]
    public void IsRecordedFor_KeepsLeadsEditedAfterTheMachineSettingsWereTaken()
    {
        var parameters = new CuttingParameters();
        Assert.True(MachineCuttingDefaults.ApplyTo(parameters, Machine(LineArc), NestOf(0.25, "A36")));
        parameters.ExternalLeadOut = new NoLeadOut();

        Assert.True(MachineCuttingDefaults.IsRecordedFor(parameters, Machine(LineArc), NestOf(0.2505, "A36")));
        Assert.False(MachineCuttingDefaults.IsRecordedFor(parameters, Machine(LineArc), NestOf(0.25, "A572")));
        Assert.False(MachineCuttingDefaults.IsRecordedFor(parameters, Machine(LineArc), NestOf(0.5, "A36")));
        Assert.False(MachineCuttingDefaults.IsRecordedFor(new CuttingParameters(), Machine(LineArc), NestOf(0.25, "A36")));
    }

    [Fact]
    public void ApplyTo_GivesEveryContourTheMachineLeadsAndStampsTheSource()
    {
        var parameters = new CuttingParameters { PierceClearance = 0.1 };

        Assert.True(MachineCuttingDefaults.ApplyTo(parameters, Machine(LineArc), NestOf(0.25)));

        foreach (var leadIn in new[] { parameters.ExternalLeadIn, parameters.InternalLeadIn })
        {
            var lineArc = Assert.IsType<LineArcLeadIn>(leadIn);
            Assert.Equal(0.125, lineArc.LineLength);
            Assert.Equal(0.0625, lineArc.ArcRadius);
            Assert.Equal(90, lineArc.ApproachAngle);
        }
        foreach (var leadOut in new[] { parameters.ExternalLeadOut, parameters.InternalLeadOut })
        {
            var line = Assert.IsType<LineLeadOut>(leadOut);
            Assert.Equal(0.0625, line.Length);
            Assert.Equal(80, line.ApproachAngle);
        }
        Assert.NotSame(parameters.ExternalLeadIn, parameters.InternalLeadIn);
        Assert.Equal(0.012, parameters.Kerf);
        Assert.Equal("Fiber 1", parameters.MachineName);
        Assert.Equal("Mild Steel", parameters.MaterialName);
        Assert.Equal(0.25, parameters.Thickness);
        Assert.Equal(0.1, parameters.PierceClearance); // Settings the machine does not hold are kept.
    }

    [Fact]
    public void ApplyTo_UsesTheNestsGradeWhenSet()
    {
        var parameters = new CuttingParameters();

        Assert.True(MachineCuttingDefaults.ApplyTo(parameters, Machine(LineArc), NestOf(0.25, "A572")));

        Assert.IsType<NoLeadIn>(parameters.ExternalLeadIn);
        Assert.Equal(0.02, parameters.Kerf);
    }

    [Fact]
    public void ApplyTo_ConvertsBetweenMachineAndNestUnits()
    {
        var parameters = new CuttingParameters();

        Assert.True(MachineCuttingDefaults.ApplyTo(parameters, Machine(LineArc), NestOf(6.35, units: Units.Millimeters)));

        var lineArc = Assert.IsType<LineArcLeadIn>(parameters.ExternalLeadIn);
        Assert.Equal(3.175, lineArc.LineLength, 6);
        Assert.Equal(1.5875, lineArc.ArcRadius, 6);
        Assert.Equal(0.3048, parameters.Kerf, 6);
    }

    [Theory]
    [InlineData(0.2505)] // Off by three-decimal rounding, as PEP's 0.188 is from 3/16 (0.1875).
    [InlineData(0.2495)]
    public void ApplyTo_MatchesAThicknessRoundedToThreeDecimals(double thickness)
    {
        var parameters = new CuttingParameters();

        Assert.True(MachineCuttingDefaults.ApplyTo(parameters, Machine(LineArc), NestOf(thickness)));

        Assert.Equal(0.012, parameters.Kerf);
    }

    [Theory]
    [InlineData(0.1875, "A36")]
    [InlineData(0.252, "A36")]
    [InlineData(0.25, "304")]
    public void ApplyTo_WithoutMachineSettings_ChangesNothing(double thickness, string grade)
    {
        var parameters = new CuttingParameters();
        var internalLeadIn = parameters.InternalLeadIn;

        Assert.False(MachineCuttingDefaults.ApplyTo(parameters, Machine(LineArc), NestOf(thickness, grade)));
        Assert.False(MachineCuttingDefaults.ApplyTo(parameters, null, NestOf(0.25)));

        Assert.Same(internalLeadIn, parameters.InternalLeadIn);
        Assert.Null(parameters.MachineName);
    }

    [Fact]
    public void CleanHoleLeadIn_IsForHolesOnly()
    {
        var parameters = new CuttingParameters { ExternalLeadIn = new LineLeadIn { Length = 0.3 } };
        var cleanHole = new LeadConfig { Type = "Clean Hole", Length = 0.1, Radius = 0.05 };

        Assert.True(MachineCuttingDefaults.ApplyTo(parameters, Machine(cleanHole), NestOf(0.25)));

        Assert.Equal(0.3, Assert.IsType<LineLeadIn>(parameters.ExternalLeadIn).Length);
        Assert.Equal(0.012, Assert.IsType<CleanHoleLeadIn>(parameters.InternalLeadIn).Kerf);
    }

    [Fact]
    public void InsideLeads_GoToInternalContoursOnly()
    {
        var parameters = new CuttingParameters();
        var machine = Machine(LineArc);
        var thickness = machine.Materials[0].Thicknesses[0];
        thickness.InsideLeadIn = new LeadConfig { Type = "Clean Hole", Length = 0.1, Radius = 0.05 };
        thickness.InsideLeadOut = new LeadConfig { Type = "Arc", Radius = 0.04 };

        Assert.True(MachineCuttingDefaults.ApplyTo(parameters, machine, NestOf(0.25)));

        Assert.IsType<LineArcLeadIn>(parameters.ExternalLeadIn);
        Assert.IsType<LineLeadOut>(parameters.ExternalLeadOut);
        Assert.Equal(0.05, Assert.IsType<CleanHoleLeadIn>(parameters.InternalLeadIn).ArcRadius);
        Assert.Equal(0.04, Assert.IsType<ArcLeadOut>(parameters.InternalLeadOut).Radius);
    }

    [Fact]
    public void LineLineLeadIn_KeepsTheLeadInsButStillSetsLeadOuts()
    {
        var parameters = new CuttingParameters();
        var internalLeadIn = parameters.InternalLeadIn;

        Assert.True(MachineCuttingDefaults.ApplyTo(parameters, Machine(new LeadConfig { Type = "Line + Line", Length = 0.1 }), NestOf(0.25)));

        Assert.Same(internalLeadIn, parameters.InternalLeadIn);
        Assert.IsType<LineLeadOut>(parameters.ExternalLeadOut);
    }

    [Fact]
    public void ApplyTo_CutOffSettings_TakesTheMachinesAndKeepsTheHeadLock()
    {
        var settings = new CutOffSettings { LockHeadHeight = true, HeadLockOvercut = 2 };

        Assert.True(MachineCuttingDefaults.ApplyTo(settings, Machine(LineArc), NestOf(6.35, units: Units.Millimeters)));

        Assert.Equal(6.35, settings.PartClearance, 6);
        Assert.Equal(3.175, settings.Overtravel, 6);
        Assert.Equal(12.7, settings.MinSegmentLength, 6);
        Assert.Equal(CutDirection.TowardOrigin, settings.CutDirection);
        Assert.True(settings.LockHeadHeight);
        Assert.Equal(2, settings.HeadLockOvercut);
    }

    [Fact]
    public void ApplyTo_CutOffSettings_WithoutMachineSettings_ChangesNothing()
    {
        var settings = new CutOffSettings();

        Assert.False(MachineCuttingDefaults.ApplyTo(settings, Machine(LineArc), NestOf(0.5)));

        Assert.Equal(new CutOffSettings().PartClearance, settings.PartClearance);
    }

    [Fact]
    public void WriteTo_KeepsTheThicknessProcess()
    {
        var machine = Machine(LineArc);
        var process = new ProcessConfig { Feedrate = 120, HoleFeedrate = 60, EtchFeedrate = 400, PierceSeconds = 0.8 };
        machine.Materials[0].Thicknesses[0].Process = process;
        var nest = NestOf(0.25, "A36");
        var parameters = new CuttingParameters();
        Assert.True(MachineCuttingDefaults.ApplyTo(parameters, machine, nest));
        parameters.SupportTabs = true;
        parameters.PierceDiameter = 0.1;

        Assert.True(MachineCuttingDefaults.WriteTo(machine, nest, parameters));

        var thickness = machine.Materials[0].Thicknesses[0];
        Assert.True(thickness.Cutting!.Tabs);
        Assert.Same(process, thickness.Process);
        Assert.Equal(120, process.Feedrate);
        Assert.Equal(60, process.HoleFeedrate);
        Assert.Equal(400, process.EtchFeedrate);
        Assert.Equal(0.8, process.PierceSeconds);
    }

    [Fact]
    public void WriteTo_ScalingBetweenUnits_KeepsEachLeadsFeed()
    {
        var machine = Machine(LineArc);
        var nest = NestOf(6.35, "A36", Units.Millimeters);
        var parameters = new CuttingParameters
        {
            ExternalLeadIn = new LineArcLeadIn
            {
                LineLength = 3.175,
                ArcRadius = 1.5875,
                ApproachAngle = 90,
                FeedPercent = 40,
            },
            ExternalLeadOut = new LineLeadOut
            {
                Length = 1.5875,
                ApproachAngle = 80,
                FeedPercent = 60,
            },
            InternalLeadIn = new ArcLeadIn { Radius = 1.5875, FeedPercent = 30 },
            InternalLeadOut = new ArcLeadOut { Radius = 1.5875 },
        };

        Assert.True(MachineCuttingDefaults.WriteTo(machine, nest, parameters));

        var thickness = machine.Materials[0].Thicknesses[0];
        Assert.Equal(0.125, thickness.LeadIn!.Length, 6);
        Assert.Equal(40, thickness.LeadIn.FeedPercent);
        Assert.Equal(60, thickness.LeadOut!.FeedPercent);
        Assert.Equal(30, thickness.InsideLeadIn!.FeedPercent);
        Assert.Null(thickness.InsideLeadOut!.FeedPercent); // 100 is the default and not written.

        var applied = new CuttingParameters();
        Assert.True(MachineCuttingDefaults.ApplyTo(applied, machine, nest));
        Assert.Equal(3.175, ((LineArcLeadIn)applied.ExternalLeadIn).LineLength, 6);
        Assert.Equal(40, applied.ExternalLeadIn.FeedPercent);
        Assert.Equal(60, applied.ExternalLeadOut.FeedPercent);
        Assert.Equal(30, applied.InternalLeadIn.FeedPercent);
        Assert.Equal(100, applied.InternalLeadOut.FeedPercent);
    }

    [Fact]
    public void LeadFeed_SurvivesTheMachineJson_AndIsLeftOutAtFull()
    {
        var lead = new LeadConfig { Type = "Line", Length = 0.125, FeedPercent = 25 };
        var machine = Machine(lead);

        var json = SharedMachineProvider.Serialize(machine);
        var read = System.Text.Json.JsonSerializer.Deserialize<MachineConfig>(
            json, new System.Text.Json.JsonSerializerOptions
            {
                PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase,
                Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() },
            })!;

        Assert.Equal(25, read.Materials[0].Thicknesses[0].LeadIn!.FeedPercent);
        Assert.Null(read.Materials[0].Thicknesses[0].LeadOut!.FeedPercent);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(json, "\"feedPercent\""));
    }

    [Theory]
    [InlineData(null)]
    [InlineData(5.0)]
    [InlineData(150.0)]
    public void LeadFeed_MissingOrOutOfRange_ReadsAsFull(double? percent)
    {
        var lead = new LeadConfig { Type = "Line", Length = 0.125, FeedPercent = percent };

        Assert.Equal(LeadFeed.Full, MachineCuttingDefaults.LeadInOf(lead, 0.01)!.FeedPercent);
        Assert.Equal(LeadFeed.Full, MachineCuttingDefaults.LeadOutOf(lead).FeedPercent);
    }

    [Fact]
    public void PostValuesFor_GivesTheThicknessGasAndTheMaterialDensity()
    {
        var machine = Machine(LineArc);
        machine.Materials[0].Density = 0.2836;
        machine.Materials[0].Thicknesses[0].AssistGas = " Air ";
        machine.Materials[1].Thicknesses[0].AssistGas = "O2";

        var values = MachineCuttingDefaults.PostValuesFor(NestOf(0.25, "A36"), machine, null);

        Assert.Equal(new PostMachineValues("Air", 0.2836), values);
        Assert.Equal("O2", MachineCuttingDefaults.PostValuesFor(NestOf(0.25, "A572"), machine, null).AssistGas);
    }

    [Fact]
    public void PostValuesFor_AThicknessNotOnFile_HasNoGasButKeepsTheDensity()
    {
        var machine = Machine(LineArc);
        machine.Materials[0].Density = 0.2836;
        machine.Materials[0].Thicknesses[0].AssistGas = "N2";

        var values = MachineCuttingDefaults.PostValuesFor(NestOf(0.5, "A36"), machine, null);

        Assert.Equal(new PostMachineValues("", 0.2836), values);
    }

    [Fact]
    public void PostValuesFor_NoMachine_TakesTheDensityFromTheCatalog()
    {
        var catalog = new[] { new MaterialConfig { Name = "Mild Steel", Grade = "A36", Density = 0.284 } };

        Assert.Equal(new PostMachineValues("", 0.284), MachineCuttingDefaults.PostValuesFor(NestOf(0.25, "A36"), null, catalog));
        Assert.Equal(PostMachineValues.None, MachineCuttingDefaults.PostValuesFor(NestOf(0.25, "A36"), null, null));
    }
}
