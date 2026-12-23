using OpenNest.Data;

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