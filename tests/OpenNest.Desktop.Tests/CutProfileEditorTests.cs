using OpenNest.Data;

namespace OpenNest.Desktop.Tests;

/// <summary>The Cut Profiles tab of a machine thickness, as Machine Configuration edits it.</summary>
public class CutProfileEditorTests
{
    private static ThicknessConfig Thickness(params CutProfileConfig[] profiles) => new()
    {
        Value = 0.25,
        Kerf = 0.01,
        AssistGas = "N2",
        Process = new ProcessConfig { Feedrate = 200, HoleFeedrate = 80, PierceSeconds = 0.3 },
        LeadIn = new LeadConfig { Length = 0.2 },
        Profiles = profiles.Length == 0 ? null : [.. profiles],
    };

    private static CutProfileConfig Nitrogen => new() { AssistGas = "N2", Nozzle = "100" };

    private static CutProfileConfig Oxygen => new() { AssistGas = "O2", Nozzle = "060", Kerf = 0.034, Feedrate = 125 };

    [Fact]
    public void Selecting_ShowsWhatEachProfileCutsWith_AndChangesNothing()
    {
        var changes = 0;
        var thickness = Thickness(Nitrogen, Oxygen);
        var editor = new CutProfileEditor(thickness, changed: () => changes++);

        Assert.Equal(["N2, 100 nozzle (default)", "O2, 060 nozzle"], editor.Names);
        Assert.Equal((0.01, 200d, 80d, 0.3), (editor.Kerf, editor.Feedrate, editor.HoleFeedrate, editor.PierceSeconds));
        editor.Select(1);
        Assert.Equal((0.034, 125d, 80d, 0.3), (editor.Kerf, editor.Feedrate, editor.HoleFeedrate, editor.PierceSeconds));
        Assert.Equal(0.2, editor.Leads.LeadIn.Length);

        Assert.Equal(0, changes);
        Assert.All(thickness.Profiles!, profile => Assert.False(profile.IsComplete));
        Assert.Null(thickness.Profiles![0].Kerf);
    }

    [Fact]
    public void AnEdit_ReachesOnlyTheSelectedProfile()
    {
        var thickness = Thickness(Nitrogen, Oxygen);
        var editor = new CutProfileEditor(thickness);

        editor.Kerf = 0.02;
        editor.HoleFeedrate = null;
        editor.EtchFeedrate = 400;
        editor.Leads.LeadIn.Length = 0.5;
        editor.StoreLeads();

        Assert.Equal((0.02, null, 400d, 0.5), (editor.Kerf, editor.HoleFeedrate, editor.EtchFeedrate, editor.Leads.LeadIn.Length));
        editor.Select(1);
        Assert.Equal((0.034, 80d, null, 0.2), (editor.Kerf, editor.HoleFeedrate, editor.EtchFeedrate, editor.Leads.LeadIn.Length));
        Assert.Equal((0.01, 0.2), (thickness.Kerf, thickness.LeadIn.Length));
        // Leads being edited are not stored until StoreLeads.
        editor.Leads.LeadIn.Length = 0.9;
        Assert.Equal(0.2, thickness.Profiles![1].Leads!.LeadIn.Length);
    }

    [Fact]
    public void WithoutProfiles_StandardIsTheThicknesssOwnValues()
    {
        var thickness = Thickness();
        var editor = new CutProfileEditor(thickness);

        Assert.Equal(["Standard"], editor.Names);
        Assert.False(editor.CanRemove);
        Assert.False(editor.CanMakeDefault);
        editor.Gas = "O2";
        editor.Kerf = 0.03;
        editor.Feedrate = editor.HoleFeedrate = editor.PierceSeconds = null;
        editor.Leads.LeadIn.Length = 0.4;
        editor.StoreLeads();

        Assert.Equal(("O2", 0.03, 0.4), (thickness.AssistGas, thickness.Kerf, thickness.LeadIn.Length));
        Assert.Null(thickness.Process);
        Assert.Null(thickness.Profiles);

        // Only a profile can hold a nozzle, and a nest that picks none is still cut with these values.
        editor.Nozzle = "060";
        Assert.Equal(["O2, 060 nozzle (default)"], editor.Names);
        Assert.Equal((0.03, 0.4), (thickness.Profiles![0].Kerf, thickness.Profiles[0].Leads!.LeadIn.Length));
    }

    [Fact]
    public void Plasma_EditsTheThickness_WhateverProfilesItHolds()
    {
        var thickness = Thickness(Nitrogen);
        var editor = new CutProfileEditor(thickness, CutProfileEditor.UsesProfiles(MachineType.Plasma));

        Assert.False(editor.HasProfileList);
        editor.Kerf = 0.09;

        Assert.Equal(0.09, thickness.Kerf);
        Assert.False(thickness.Profiles![0].IsComplete);
        Assert.True(CutProfileEditor.UsesProfiles(MachineType.Laser));
    }

    [Fact]
    public void Copy_StartsFromTheSelectedProfile_AndAsksForAnotherName()
    {
        var thickness = Thickness(Nitrogen, Oxygen);
        var editor = new CutProfileEditor(thickness);
        editor.Select(1);

        editor.Copy();

        Assert.Equal((2, 0.034, "060"), (editor.SelectedIndex, editor.Kerf, editor.Nozzle));
        Assert.Contains("same gas, lens and nozzle", editor.Problem);
        Assert.False(editor.CanMakeDefault);
        editor.Nozzle = "080";
        Assert.Null(editor.Problem);
        editor.Kerf = 0.05;
        Assert.Equal(0.034, thickness.Profiles![1].Kerf);
    }

    [Fact]
    public void Add_StartsEmpty_AndKeepsAThicknesssOwnValuesAsTheDefault()
    {
        var thickness = Thickness();
        var editor = new CutProfileEditor(thickness);

        editor.Add();

        Assert.Equal(["N2 (default)", "Unnamed"], editor.Names);
        Assert.Contains("No nest can pick", editor.Problem);
        Assert.Null(editor.Feedrate);
        editor.Gas = "Air";
        Assert.Contains("no kerf", editor.Problem);
        Assert.Equal((0.01, 200d), (thickness.Profiles![0].Kerf, thickness.Profiles[0].Feedrate));
    }

    [Fact]
    public void MakeDefault_PutsTheProfileFirst_AndRemovingTheLastLeavesItsValues()
    {
        var thickness = Thickness(Nitrogen, Oxygen);
        var editor = new CutProfileEditor(thickness);
        Assert.False(editor.CanMakeDefault);
        editor.Select(1);
        Assert.True(editor.CanMakeDefault);

        editor.MakeDefault();
        Assert.Equal(["O2, 060 nozzle (default)", "N2, 100 nozzle"], editor.Names);
        Assert.Equal(0, editor.SelectedIndex);

        editor.Select(1);
        editor.Remove();
        Assert.Equal("O2", editor.Gas);
        editor.HoleFeedrate = null;
        editor.Remove();

        Assert.Equal(["Standard"], editor.Names);
        Assert.Equal(("O2", 0.034, 125d, null),
            (thickness.AssistGas, thickness.Kerf, thickness.Process!.Feedrate, thickness.Process.HoleFeedrate));
        Assert.Null(thickness.Profiles);
    }

    [Fact]
    public void AnUnnamedOnlyProfile_IsStillWhatNestsAreCutWith_AndNoOtherCanBeAdded()
    {
        var thickness = Thickness();
        thickness.AssistGas = "";
        var editor = new CutProfileEditor(thickness);
        Assert.False(editor.CanAdd);
        Assert.Contains("assist gas", editor.Problem);

        editor.Library = "MS250";
        editor.Kerf = 0.012;
        editor.Feedrate = 90;
        editor.Leads.LeadIn.Length = 0.3;
        editor.StoreLeads();

        Assert.Equal((0.012, 90d, 0.3), (thickness.Kerf, thickness.Process!.Feedrate, thickness.LeadIn.Length));
        Assert.False(editor.CanAdd);
        editor.Add();
        editor.Copy();
        Assert.Single(thickness.Profiles!);

        editor.Gas = "N2";
        Assert.True(editor.CanAdd);
        Assert.Equal(("MS250", 0.012), (thickness.Profiles![0].Library, thickness.Profiles[0].Kerf));

        // The thickness's own gas must not come back when the profile's is cleared.
        thickness.AssistGas = "O2";
        editor.Gas = "";
        Assert.Equal("", thickness.AssistGas);
    }

    [Theory]
    [InlineData("O2, 060 nozzle", 2)]
    [InlineData("", 1)]
    [InlineData("Air", 0)]
    public void SelectFor_ShowsTheProfileTheNestIsCutWith_AndChangesNothing(string key, int expected)
    {
        var changes = 0;
        var editor = new CutProfileEditor(
            Thickness(new CutProfileConfig(), new CutProfileConfig { AssistGas = "N2" }, Oxygen), changed: () => changes++);

        editor.SelectFor(key);

        Assert.Equal((expected, 0), (editor.SelectedIndex, changes));
    }

    [Fact]
    public void ClearingTheDefaultsName_SaysWhichProfileNestsGetInstead()
    {
        var editor = new CutProfileEditor(Thickness(new CutProfileConfig { AssistGas = "N2" }, Oxygen));

        editor.Gas = "";

        Assert.Contains("cut with O2, 060 nozzle", editor.Problem);
    }

    [Fact]
    public void Remove_TheLastProfile_WhenAnOlderVersionClearedItsLeads()
    {
        var thickness = Thickness(new CutProfileConfig { AssistGas = "O2", IsComplete = true, Kerf = 0.03 });

        new CutProfileEditor(thickness).Remove();

        Assert.Equal((0.03, 0.2), (thickness.Kerf, thickness.LeadIn.Length));
    }

    [Fact]
    public void Problem_SaysWhichGasAProfileWithoutOneIsCutWith()
    {
        var editor = new CutProfileEditor(Thickness(new CutProfileConfig { Lens = "7.5" }));

        Assert.Equal("This profile names no gas, so it is cut with N2.", editor.Problem);
    }

    [Fact]
    public void LostProfiles_NamesRenamedAndRemovedOnes()
    {
        MachineConfig Machine() => new()
        {
            Materials = [new MaterialConfig { Name = "Mild Steel", Grade = "A36", Thicknesses = [Thickness(Nitrogen, Oxygen)] }],
        };
        var (saved, edited) = (Machine(), Machine());
        var editor = new CutProfileEditor(edited.Materials[0].Thicknesses[0]);
        editor.Kerf = 0.5;
        editor.Select(1);
        editor.MakeDefault();
        Assert.Empty(CutProfileEditor.LostProfiles(saved, edited));

        editor.Nozzle = "080";
        Assert.Equal(["Mild Steel A36 0.25: O2, 060 nozzle"], CutProfileEditor.LostProfiles(saved, edited));

        Assert.Empty(CutProfileEditor.LostProfiles(null, edited));
        edited.Materials[0].Thicknesses.Clear();
        Assert.Empty(CutProfileEditor.LostProfiles(saved, edited));
    }
}
