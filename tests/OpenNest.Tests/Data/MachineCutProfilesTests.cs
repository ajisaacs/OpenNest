using OpenNest.CNC;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Data;
using OpenNest.Diagnostics;

namespace OpenNest.Tests.Data;

/// <summary>A laser thickness's cut profiles (lens, nozzle, gas) are the processes a nest picks.</summary>
public class MachineCutProfilesTests
{
    private static CutProfileConfig Oxygen => new()
    {
        AssistGas = "O2",
        Lens = "7.5",
        Nozzle = "2.0",
        Kerf = 0.012,
        Feedrate = 90,
        HoleFeedrate = 60,
        PierceSeconds = 1.5,
        Library = "MS250O2",
    };

    private static CutProfileConfig Nitrogen => new() { AssistGas = "N2", Lens = "5", Nozzle = "1.5", Kerf = 0.008 };

    private static MachineConfig Laser(params CutProfileConfig[] profiles) => new()
    {
        Name = "Laser",
        Units = UnitSystem.Inches,
        Materials =
        [
            new MaterialConfig
            {
                Name = "Mild Steel", Grade = "A36",
                Thicknesses = [new ThicknessConfig { Value = 0.25, Kerf = 0.01, AssistGas = "Air", Profiles = [.. profiles] }],
            },
        ],
    };

    private static Nest NestOn(string process = "") => new("N")
    {
        Units = Units.Inches,
        Thickness = 0.25,
        Material = new Material("Mild Steel", "A36", 0),
        CutProcess = process,
    };

    [Fact]
    public void Key_NamesTheGasLensAndNozzle_LeavingOutBlanks()
    {
        Assert.Equal("O2, 7.5 lens, 2.0 nozzle", Oxygen.Key);
        Assert.Equal("N2, 1.5 nozzle", new CutProfileConfig { AssistGas = " N2 ", Nozzle = "1.5" }.Key);
        Assert.Equal("", new CutProfileConfig { Kerf = 0.01 }.Key);
    }

    [Fact]
    public void Choices_AreTheProfilesInOrder_OncePerKey_WithoutBlankRows()
    {
        var duplicate = Oxygen;
        duplicate.Kerf = 0.5;
        var machine = Laser(Oxygen, new CutProfileConfig { Kerf = 0.02 }, Nitrogen, duplicate);

        var choices = new MachineCutProfiles(machine).ProcessChoices("Mild Steel", 0.25, Units.Inches);

        Assert.Equal(["O2, 7.5 lens, 2.0 nozzle", "N2, 5 lens, 1.5 nozzle"], choices.Select(choice => choice.Key));
        Assert.Empty(new MachineCutProfiles(machine).ProcessChoices("Mild Steel", 0.5, Units.Inches));
        Assert.Empty(new MachineCutProfiles(Laser()).ProcessChoices("Mild Steel", 0.25, Units.Inches));
    }

    [Fact]
    public void Rates_AreThePickedProfiles_InTheAskedUnits()
    {
        var profiles = new MachineCutProfiles(Laser(Oxygen, Nitrogen));

        Assert.Equal(new PostProcessRates(0.012, 90, 60, 1.5), profiles.ProcessRates("Mild Steel", 0.25, Units.Inches, ""));
        Assert.Equal(new PostProcessRates(0.008, null, null, null),
            profiles.ProcessRates("Mild Steel", 0.25, Units.Inches, "N2, 5 lens, 1.5 nozzle"));
        Assert.Null(profiles.ProcessRates("Mild Steel", 0.25, Units.Inches, "Air, 5 lens"));

        var metric = profiles.ProcessRates("Mild Steel", 6.35, Units.Millimeters, "")!;
        Assert.Equal(0.3048, metric.Kerf!.Value, 10);
        Assert.Equal(38.1, metric.Feedrate!.Value, 10);
    }

    [Fact]
    public void Rates_ReadTheNestsGrade_AndNoneForAGradeTheMachineLacks()
    {
        var machine = Laser(Oxygen);
        machine.Materials.Add(new MaterialConfig
        {
            Name = "Mild Steel",
            Grade = "1018",
            Thicknesses = [new ThicknessConfig { Value = 0.25, Profiles = [Nitrogen] }],
        });

        Assert.Equal(0.008, new MachineCutProfiles(machine, "1018").ProcessRates("Mild Steel", 0.25, Units.Inches, "")!.Kerf);
        Assert.Equal(0.012, new MachineCutProfiles(machine).ProcessRates("Mild Steel", 0.25, Units.Inches, "")!.Kerf);
        // As every other machine setting: a grade the machine lacks has none, never another grade's.
        Assert.Null(new MachineCutProfiles(machine, "Other").ProcessRates("Mild Steel", 0.25, Units.Inches, ""));
        Assert.Empty(new MachineCutProfiles(machine, "Other").ProcessChoices("Mild Steel", 0.25, Units.Inches));
    }

    [Fact]
    public void PostValues_RefuseAPickedProfile_WhenTheMachineHasNoSettingsForTheNest()
    {
        var nest = NestOn(" N2, 5 lens, 1.5 nozzle ");
        nest.Material = new Material("Mild Steel", "1018", 0);

        var values = MachineCuttingDefaults.PostValuesFor(nest, Laser(Oxygen, Nitrogen), null);

        Assert.Equal("N2, 5 lens, 1.5 nozzle", values.MissingCutProfile);
        Assert.Null(values.CutProfile);
        // With no profile picked it posts as before.
        nest.CutProcess = "";
        Assert.Equal(new PostMachineValues("", 0), MachineCuttingDefaults.PostValuesFor(nest, Laser(Oxygen), null));
    }

    [Fact]
    public void PostValues_CarryTheNestsProfile_WhoseGasWins()
    {
        var machine = Laser(Oxygen, Nitrogen, new CutProfileConfig { Lens = "10" });

        var chosen = MachineCuttingDefaults.PostValuesFor(NestOn("N2, 5 lens, 1.5 nozzle"), machine, null);
        Assert.Equal("N2", chosen.AssistGas);
        Assert.Equal(new PostCutProfile("N2, 5 lens, 1.5 nozzle", "5", "1.5", "N2", ""), chosen.CutProfile);

        var first = MachineCuttingDefaults.PostValuesFor(NestOn(), machine, null);
        Assert.Equal(("O2", "MS250O2"), (first.AssistGas, first.CutProfile!.Library));

        // A profile with no gas keeps the thickness's.
        Assert.Equal("Air", MachineCuttingDefaults.PostValuesFor(NestOn("10 lens"), machine, null).AssistGas);
    }

    [Fact]
    public void PostValues_NameAProfileTheThicknessLacks_SoThePostRefuses()
    {
        var missing = MachineCuttingDefaults.PostValuesFor(NestOn("Ar, 5 lens"), Laser(Oxygen), null);

        Assert.Equal(("Ar, 5 lens", "Air"), (missing.MissingCutProfile, missing.AssistGas));
        Assert.Null(missing.CutProfile);
        Assert.Contains("\"Ar, 5 lens\"", missing.MissingCutProfileMessage(NestOn()));
        // Without profiles a nest that names none posts as before.
        var plain = MachineCuttingDefaults.PostValuesFor(NestOn(), Laser(), null);
        Assert.Equal(new PostMachineValues("Air", 0), plain);
        Assert.Null(plain.MissingCutProfileMessage(NestOn()));
    }

    private static LeadSetConfig ShortLeads => new()
    {
        LeadIn = new LeadConfig { Length = 0.05, Angle = 60, FeedPercent = 60 },
        LeadOut = new LeadConfig { Type = "None" },
        InsideLeadIn = new LeadConfig { Type = "Arc", Radius = 0.03 },
    };

    // O2 has its own leads; N2 uses the thickness's 0.2 line.
    private static MachineConfig LaserWithOxygenLeads()
    {
        var oxygen = Oxygen;
        oxygen.Leads = ShortLeads;
        var machine = Laser(oxygen, Nitrogen);
        machine.Materials[0].Thicknesses[0].LeadIn = new LeadConfig { Length = 0.2 };
        return machine;
    }

    private static CuttingParameters Applied(MachineConfig machine, Nest nest)
    {
        var parameters = new CuttingParameters();
        Assert.True(MachineCuttingDefaults.ApplyTo(parameters, machine, nest));
        return parameters;
    }

    [Fact]
    public void Leads_AreTheProfilesOwn_ElseTheThicknesss()
    {
        var machine = LaserWithOxygenLeads();
        var metric = NestOn();
        (metric.Units, metric.Thickness) = (Units.Millimeters, 6.35);

        var oxygen = Applied(machine, metric);
        var nitrogen = Applied(machine, NestOn(Nitrogen.Key));

        var outside = Assert.IsType<LineLeadIn>(oxygen.ExternalLeadIn);
        Assert.Equal((1.27, 60d, 60d), (System.Math.Round(outside.Length, 9), outside.ApproachAngle, outside.FeedPercent));
        Assert.Equal(0.762, Assert.IsType<ArcLeadIn>(oxygen.InternalLeadIn).Radius, 9);
        Assert.IsType<NoLeadOut>(oxygen.ExternalLeadOut);
        Assert.Equal(Oxygen.Key, oxygen.CutProcess);
        Assert.Equal(0.2, Assert.IsType<LineLeadIn>(nitrogen.ExternalLeadIn).Length);
        Assert.Equal(0.2, Assert.IsType<LineLeadIn>(nitrogen.InternalLeadIn).Length);
        Assert.Equal(Nitrogen.Key, nitrogen.CutProcess);
    }

    [Fact]
    public void Leads_OfAPlasma_IgnoreItsProfiles()
    {
        var machine = LaserWithOxygenLeads();
        machine.Type = MachineType.Plasma;

        var parameters = Applied(machine, NestOn());

        Assert.Equal(0.2, Assert.IsType<LineLeadIn>(parameters.ExternalLeadIn).Length);
        Assert.Null(parameters.CutProcess);
    }

    [Fact]
    public void Recorded_LeadsAreForOneProfile_OnlyWhenProfilesHaveTheirOwn()
    {
        var machine = LaserWithOxygenLeads();
        var oxygen = Applied(machine, NestOn());

        Assert.True(MachineCuttingDefaults.IsRecordedFor(oxygen, machine, NestOn(Oxygen.Key)));
        Assert.False(MachineCuttingDefaults.IsRecordedFor(oxygen, machine, NestOn(Nitrogen.Key)));

        var shared = Laser(Oxygen, Nitrogen);
        var plain = Applied(shared, NestOn());
        Assert.Null(plain.CutProcess);
        Assert.True(MachineCuttingDefaults.IsRecordedFor(plain, shared, NestOn(Nitrogen.Key)));
        // The profile's own leads were taken away since.
        Assert.False(MachineCuttingDefaults.IsRecordedFor(oxygen, shared, NestOn()));
    }

    [Fact]
    public void WriteTo_StoresLeadsOnTheNestsProfileOnly()
    {
        var machine = LaserWithOxygenLeads();
        var thickness = machine.Materials[0].Thicknesses[0];
        var edited = Applied(machine, NestOn());
        edited.ExternalLeadIn = new LineLeadIn { Length = 0.07, ApproachAngle = 60 };

        Assert.True(MachineCuttingDefaults.WriteTo(machine, NestOn(), edited));

        Assert.Equal((0.07, 0.2), (thickness.Profiles![0].Leads!.LeadIn.Length, thickness.LeadIn.Length));
        Assert.Equal(0.03, thickness.Profiles[0].Leads!.InsideLeadIn!.Radius);

        // Leads recorded for another process are never stored on this one.
        Assert.False(MachineCuttingDefaults.WriteTo(machine, NestOn(Nitrogen.Key), edited));
        Assert.Equal(0.2, thickness.LeadIn.Length);

        edited = Applied(machine, NestOn(Nitrogen.Key));
        edited.ExternalLeadIn = new LineLeadIn { Length = 0.3 };
        // Nor on the shared leads for a profile the machine lacks.
        Assert.False(MachineCuttingDefaults.WriteTo(machine, NestOn("Ar"), new CuttingParameters()));
        Assert.True(MachineCuttingDefaults.WriteTo(machine, NestOn(Nitrogen.Key), edited));

        Assert.Equal((0.07, 0.3), (thickness.Profiles[0].Leads!.LeadIn.Length, thickness.Profiles[1].Leads!.LeadIn.Length));
        Assert.Equal(0.2, thickness.LeadIn.Length);
    }

    [Fact]
    public void WriteTo_ProfilesSharingLeads_ChangesOnlyTheNestsProfile()
    {
        var machine = Laser(Oxygen, Nitrogen);
        var thickness = machine.Materials[0].Thicknesses[0];
        thickness.LeadIn = new LeadConfig { Length = 0.2 };
        var edited = Applied(machine, NestOn(Nitrogen.Key));
        edited.ExternalLeadIn = new LineLeadIn { Length = 0.3 };

        // A nest naming a profile the machine lacks would change the leads of all of them.
        Assert.False(MachineCuttingDefaults.WriteTo(machine, NestOn("Ar"), new CuttingParameters()));
        Assert.True(MachineCuttingDefaults.WriteTo(machine, NestOn(Nitrogen.Key), edited));

        Assert.Equal((0.2, 0.3), (thickness.Profiles![0].Leads!.LeadIn.Length, thickness.Profiles[1].Leads!.LeadIn.Length));
    }

    [Fact]
    public void Complete_CopiesTheThicknesssValues_AndKeepsTheKeyAndWhatIsSet()
    {
        var machine = Laser(Oxygen, new CutProfileConfig { Lens = "10" });
        var thickness = machine.Materials[0].Thicknesses[0];
        thickness.Process = new ProcessConfig { Feedrate = 100, HoleFeedrate = 50, EtchFeedrate = 400, PierceSeconds = 0.5 };
        thickness.LeadIn = new LeadConfig { Length = 0.2 };

        MachineCutProfiles.Complete(thickness);

        var (oxygen, filled) = (thickness.Profiles![0], thickness.Profiles[1]);
        Assert.Equal((0.012, 90d, 60d, 400d, 1.5),
            (oxygen.Kerf, oxygen.Feedrate, oxygen.HoleFeedrate, oxygen.EtchFeedrate, oxygen.PierceSeconds));
        Assert.Equal((0.01, 100d, 50d, 400d, 0.5),
            (filled.Kerf, filled.Feedrate, filled.HoleFeedrate, filled.EtchFeedrate, filled.PierceSeconds));
        Assert.Equal("10 lens", filled.Key);
        Assert.NotSame(oxygen.Leads!.LeadIn, filled.Leads!.LeadIn);

        // Blank now means not set, so the thickness no longer shows through.
        filled.HoleFeedrate = null;
        MachineCutProfiles.Complete(thickness);
        Assert.Null(filled.HoleFeedrate);
        MachineCutProfiles.ApplyRates(thickness, "10 lens");
        Assert.Equal((100d, null), (thickness.Process.Feedrate, thickness.Process.HoleFeedrate));
    }

    [Fact]
    public void Recorded_LeadsFitAnotherProfileWithTheSameLeads()
    {
        var machine = Laser(Oxygen, Nitrogen);
        var thickness = machine.Materials[0].Thicknesses[0];
        var shared = Applied(machine, NestOn());
        MachineCutProfiles.Complete(thickness);
        var oxygen = Applied(machine, NestOn());

        Assert.Equal(Oxygen.Key, oxygen.CutProcess);
        Assert.True(MachineCuttingDefaults.HasLeadsFor(shared, machine, NestOn()));
        Assert.True(MachineCuttingDefaults.HasLeadsFor(oxygen, machine, NestOn(Nitrogen.Key)));

        thickness.Profiles![1].Leads!.InsideLeadOut = new LeadConfig { Length = 0.4 };
        Assert.True(MachineCuttingDefaults.HasLeadsFor(shared, machine, NestOn()));
        Assert.False(MachineCuttingDefaults.HasLeadsFor(shared, machine, NestOn(Nitrogen.Key)));
        Assert.False(MachineCuttingDefaults.HasLeadsFor(oxygen, machine, NestOn(Nitrogen.Key)));
    }

    [Fact]
    public void Recorded_LeadsFit_WhenTheProfileIsGoneButTheMachineGivesTheSameOnes()
    {
        var machine = LaserWithOxygenLeads();
        var metric = NestOn();
        (metric.Units, metric.Thickness) = (Units.Millimeters, 6.35);
        var oxygen = Applied(machine, metric);
        var thickness = machine.Materials[0].Thicknesses[0];
        thickness.Profiles = null;

        Assert.False(MachineCuttingDefaults.HasLeadsFor(oxygen, machine, metric));
        ShortLeads.StoreOn(thickness);
        Assert.True(MachineCuttingDefaults.HasLeadsFor(oxygen, machine, metric));
    }

    [Fact]
    public void Recorded_CleanHoleLeads_FitOnlyAProfileWithTheSameKerf()
    {
        var machine = Laser(Oxygen, Nitrogen);
        var thickness = machine.Materials[0].Thicknesses[0];
        thickness.InsideLeadIn = new LeadConfig { Type = "Clean Hole", Length = 0.1, Radius = 0.05 };
        MachineCutProfiles.Complete(thickness);
        var oxygen = Applied(machine, NestOn());

        Assert.False(MachineCuttingDefaults.HasLeadsFor(oxygen, machine, NestOn(Nitrogen.Key)));
        thickness.Profiles![1].Kerf = Oxygen.Kerf;
        Assert.True(MachineCuttingDefaults.HasLeadsFor(oxygen, machine, NestOn(Nitrogen.Key)));
    }

    [Fact]
    public void Recorded_LeadsFit_AfterAMetricNestSavesThemUnchanged()
    {
        var machine = Laser(Oxygen, Nitrogen);
        machine.Materials[0].Thicknesses[0].LeadIn = new LeadConfig { Length = 0.07, Angle = 60 };
        var planned = Applied(machine, NestOn());
        var metric = NestOn();
        (metric.Units, metric.Thickness) = (Units.Millimeters, 6.35);

        Assert.True(MachineCuttingDefaults.WriteTo(machine, metric, Applied(machine, metric)));
        machine.Materials[0].Thicknesses[0].Profiles![0].Leads!.LeadIn.Length += 1e-9;

        Assert.True(MachineCuttingDefaults.HasLeadsFor(planned, machine, NestOn()));
    }

    [Fact]
    public void AProfileNeverEdited_WritesNoNewFields()
    {
        var machine = Laser(Oxygen);
        var json = System.Text.Json.JsonSerializer.Serialize(machine);
        Assert.DoesNotContain("IsComplete", json);
        Assert.DoesNotContain("EtchFeedrate", json);

        MachineCutProfiles.Complete(machine.Materials[0].Thicknesses[0]);
        var copy = machine.Copy("Copy").Materials[0].Thicknesses[0].Profiles![0];
        Assert.True(copy.IsComplete);
        Assert.Null(copy.Unknown);
    }

    [Fact]
    public void PostChecks_NameThePlatesWhoseLeadsAreForAnotherProfile()
    {
        var machine = LaserWithOxygenLeads();
        var nest = NestOn();
        // Plate 1 lost its parts since it was planned, so it has no lead-ins to warn of.
        nest.CreatePlate().CuttingParameters = Applied(machine, nest);
        var planned = nest.CreatePlate();
        planned.CuttingParameters = Applied(machine, nest);
        planned.Parts.Add(new Part(new Drawing("P", new Program())) { HasManualLeadIns = true });
        Assert.Empty(MachineCuttingDefaults.PostValuesFor(nest, machine, null).PlatesWithOtherLeads);

        nest.CutProcess = Nitrogen.Key;
        var values = MachineCuttingDefaults.PostValuesFor(nest, machine, null);
        var report = PostVerificationAnalyzer.AnalyzeForPost(nest, null, machineValues: values);

        Assert.Equal(2, Assert.Single(report.Findings, f => f.Kind == PostVerificationKind.OtherProcessLeads).PlateNumber);
        Assert.False(report.CanPost(risksAcknowledged: false));
        Assert.Contains("Lead-ins for another process: 1", report.ToDisplayText());
        // Without settings for the nest, planning again could not clear the warning.
        nest.Thickness = 0.5;
        Assert.Empty(MachineCuttingDefaults.PostValuesFor(nest, machine, null).PlatesWithOtherLeads);
        Assert.Empty(MachineCuttingDefaults.PostValuesFor(nest, null, null).PlatesWithOtherLeads);
    }

    [Fact]
    public void ProfileLeads_RoundTripThroughTheMachineFile()
    {
        var copy = LaserWithOxygenLeads().Copy("Copy").Materials[0].Thicknesses[0].Profiles!;

        Assert.Equal((0.05, 60d, 0.03), (copy[0].Leads!.LeadIn.Length, copy[0].Leads!.LeadIn.FeedPercent!.Value,
            copy[0].Leads!.InsideLeadIn!.Radius));
        Assert.Null(copy[0].Leads!.InsideLeadOut);
        Assert.Null(copy[1].Leads);
    }

    [Fact]
    public void Profiles_RoundTripThroughTheMachineFile_AndCopy()
    {
        var machine = Laser(Oxygen, Nitrogen);

        var copy = machine.Copy("Copy").Materials[0].Thicknesses[0].Profiles!;

        Assert.Equal(["O2, 7.5 lens, 2.0 nozzle", "N2, 5 lens, 1.5 nozzle"], copy.Select(profile => profile.Key));
        Assert.Equal((0.012, 90d, 60d, 1.5, "MS250O2"),
            (copy[0].Kerf, copy[0].Feedrate, copy[0].HoleFeedrate, copy[0].PierceSeconds, copy[0].Library));
    }
}
