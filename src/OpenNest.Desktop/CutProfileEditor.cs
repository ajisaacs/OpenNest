using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Data;

namespace OpenNest.Desktop;

/// <summary>
/// The Cut Profiles tab of a machine thickness: the profiles by name, and every value of the
/// selected one. A thickness without profiles shows its own values as one named
/// <see cref="StandardName"/>. The first edit gives each profile its own copy of the values it took
/// from the thickness (<see cref="MachineCutProfiles.Complete"/>), so an edit reaches one profile only;
/// looking changes nothing.
/// </summary>
public sealed class CutProfileEditor
{
    /// <summary>What a thickness without profiles calls its own values.</summary>
    public const string StandardName = "Standard";

    private readonly ThicknessConfig thickness;
    private readonly Action changed;

    /// <param name="thickness">The thickness to edit.</param>
    /// <param name="usesProfiles">
    /// Whether its machine reads profiles (<see cref="UsesProfiles"/>); without them the thickness's
    /// own values are edited, whatever profiles it holds.
    /// </param>
    /// <param name="changed">Told of each change to the thickness.</param>
    public CutProfileEditor(ThicknessConfig thickness, bool usesProfiles = true, Action changed = null)
    {
        ArgumentNullException.ThrowIfNull(thickness);
        this.thickness = thickness;
        this.changed = changed;
        HasProfileList = usesProfiles;
        LoadLeads();
    }

    /// <summary>Whether machines of <paramref name="type"/> read profiles; a plasma's processes are its post's.</summary>
    public static bool UsesProfiles(MachineType type) => type != MachineType.Plasma;

    /// <summary>Whether there is a list of profiles to pick from and add to.</summary>
    public bool HasProfileList { get; }

    /// <summary>The selected profile's place in <see cref="Names"/>.</summary>
    public int SelectedIndex { get; private set; }

    /// <summary>The profiles as the list shows them, the one nests get when they pick none marked.</summary>
    public IReadOnlyList<string> Names
    {
        get
        {
            var profiles = Profiles;
            if (profiles.Count == 0)
                return [StandardName];
            var first = MachineCutProfiles.Pick(thickness, "");
            return profiles
                .Select(profile => (profile.Key.Length == 0 ? "Unnamed" : profile.Key)
                    + (ReferenceEquals(profile, first) ? " (default)" : ""))
                .ToList();
        }
    }

    public string Gas
    {
        get => Selected?.AssistGas ?? thickness.AssistGas;
        set => Edit(profile => profile.AssistGas = value, () => thickness.AssistGas = value);
    }

    public string Lens
    {
        get => Selected?.Lens ?? "";
        set => EditProfile(profile => profile.Lens = value);
    }

    public string Nozzle
    {
        get => Selected?.Nozzle ?? "";
        set => EditProfile(profile => profile.Nozzle = value);
    }

    public string Library
    {
        get => Selected?.Library ?? "";
        set => EditProfile(profile => profile.Library = value);
    }

    public double Kerf
    {
        get => Selected?.Kerf ?? thickness.Kerf;
        set => Edit(profile => profile.Kerf = value, () => thickness.Kerf = value);
    }

    public double? Feedrate
    {
        get => Rate(profile => profile.Feedrate, process => process.Feedrate);
        set => Edit(profile => profile.Feedrate = value, () => EditProcess(process => process.Feedrate = value));
    }

    public double? HoleFeedrate
    {
        get => Rate(profile => profile.HoleFeedrate, process => process.HoleFeedrate);
        set => Edit(profile => profile.HoleFeedrate = value, () => EditProcess(process => process.HoleFeedrate = value));
    }

    public double? EtchFeedrate
    {
        get => Rate(profile => profile.EtchFeedrate, process => process.EtchFeedrate);
        set => Edit(profile => profile.EtchFeedrate = value, () => EditProcess(process => process.EtchFeedrate = value));
    }

    public double? PierceSeconds
    {
        get => Rate(profile => profile.PierceSeconds, process => process.PierceSeconds);
        set => Edit(profile => profile.PierceSeconds = value, () => EditProcess(process => process.PierceSeconds = value));
    }

    /// <summary>The selected profile's leads: a copy to edit, stored by <see cref="StoreLeads"/>.</summary>
    public LeadSetConfig Leads { get; private set; }

    /// <summary>Stores <see cref="Leads"/> as the selected profile's.</summary>
    public void StoreLeads() =>
        Edit(profile => profile.Leads = Leads.Copy(), () => Leads.Copy().StoreOn(thickness));

    /// <summary>
    /// What to tell the user about the selected profile: why no nest can pick it, that it has no
    /// kerf, or where its gas comes from when it names none. Null when there is nothing to say.
    /// </summary>
    public string Problem
    {
        get
        {
            if (Selected is not { } profile)
                return HasProfileList && !CanAdd ? "Set the assist gas before adding a profile." : null;
            if (profile.Key.Length == 0)
                return UnnamedProblem();
            if (!ReferenceEquals(MachineCutProfiles.Pick(thickness, profile.Key), profile))
                return "An earlier profile has the same gas, lens and nozzle, so nests get that one. Change one of them here.";
            if (Kerf <= 0)
                return "This profile has no kerf.";
            if (SelectedIndex > 0 && ReferenceEquals(MachineCutProfiles.Pick(thickness, ""), profile))
                return "The first profile has no gas, lens or nozzle, so nests that pick none are cut with this one.";
            return string.IsNullOrWhiteSpace(profile.AssistGas) && !string.IsNullOrWhiteSpace(thickness.AssistGas)
                ? $"This profile names no gas, so it is cut with {thickness.AssistGas.Trim()}."
                : null;
        }
    }

    /// <summary>
    /// Whether another profile can be added: not before the ones there have a name, or nests that
    /// pick none would be cut with the new one.
    /// </summary>
    public bool CanAdd => Selected == null
        ? HasProfileList && !string.IsNullOrWhiteSpace(thickness.AssistGas)
        : MachineCutProfiles.Pick(thickness, "") != null;

    /// <summary>Whether <see cref="Remove"/> has a profile to remove.</summary>
    public bool CanRemove => Selected != null;

    /// <summary>Whether <see cref="MakeDefault"/> would change what nests that pick no profile are cut with.</summary>
    public bool CanMakeDefault =>
        Selected is { Key.Length: > 0 } profile
        && !ReferenceEquals(MachineCutProfiles.Pick(thickness, ""), profile)
        && ReferenceEquals(MachineCutProfiles.Pick(thickness, profile.Key), profile);

    /// <summary>Shows the profile at <paramref name="index"/> of <see cref="Names"/>.</summary>
    public void Select(int index)
    {
        SelectedIndex = System.Math.Clamp(index, 0, System.Math.Max(0, Profiles.Count - 1));
        LoadLeads();
    }

    /// <summary>
    /// Shows the profile a nest storing <paramref name="key"/> (<see cref="Nest.CutProcess"/>, blank
    /// for the default) is cut with; the selection stays when there is none.
    /// </summary>
    public void SelectFor(string key)
    {
        var profile = MachineCutProfiles.Pick(thickness, key);
        var index = Profiles.TakeWhile(other => !ReferenceEquals(other, profile)).Count();
        if (index < Profiles.Count)
            Select(index);
    }

    /// <summary>Adds an empty profile at the end and selects it, when <see cref="CanAdd"/>.</summary>
    public void Add() => Append(() => new CutProfileConfig { IsComplete = true, Kerf = 0, Leads = new LeadSetConfig() });

    /// <summary>Adds a copy of the selected profile at the end and selects it, when <see cref="CanAdd"/>.</summary>
    public void Copy() => Append(() => Selected.Copy());

    /// <summary>
    /// Removes the selected profile. The last one leaves its values to the thickness, which is then
    /// cut as before with nothing to pick.
    /// </summary>
    public void Remove()
    {
        if (Selected is not { } profile)
            return;
        MachineCutProfiles.Complete(thickness);
        if (thickness.Profiles.Count(other => other != null) == 1)
        {
            StoreOnThickness(profile);
            thickness.Profiles = null;
        }
        else
        {
            thickness.Profiles.Remove(profile);
        }
        Select(SelectedIndex);
        changed?.Invoke();
    }

    /// <summary>Puts the selected profile first, so nests that pick none are cut with it.</summary>
    public void MakeDefault()
    {
        if (!CanMakeDefault)
            return;
        var profile = Selected;
        MachineCutProfiles.Complete(thickness);
        thickness.Profiles.Remove(profile);
        thickness.Profiles.Insert(0, profile);
        Select(0);
        changed?.Invoke();
    }

    /// <summary>
    /// The profiles nests may have picked on <paramref name="saved"/> that <paramref name="edited"/>
    /// no longer has, each with its material and thickness ("Mild Steel A36 0.25: O2, 7.5 lens"): a
    /// nest that picked one is not posted until it gets another. Thicknesses removed whole are left out.
    /// </summary>
    public static IReadOnlyList<string> LostProfiles(MachineConfig saved, MachineConfig edited)
    {
        if (saved == null || edited == null || !UsesProfiles(edited.Type))
            return [];
        return saved.Materials
            .SelectMany(material => material.Thicknesses, (material, before) => (material, before))
            .Select(row => (row.material, row.before, after: edited.GetParameters(row.material.Name, row.material.Grade, row.before.Value)))
            .Where(row => row.after != null)
            .SelectMany(row => MachineCutProfiles.Profiles(row.before)
                .Where(profile => MachineCutProfiles.Pick(row.after, profile.Key) == null)
                .Select(profile => $"{NestMaterialChoices.Text(row.material.Name, row.material.Grade)} "
                    + $"{row.before.Value:0.####}: {profile.Key}"))
            .ToList();
    }

    private IReadOnlyList<CutProfileConfig> Profiles =>
        HasProfileList ? thickness.Profiles?.Where(profile => profile != null).ToList() ?? [] : [];

    private CutProfileConfig Selected => Profiles.ElementAtOrDefault(SelectedIndex);

    private void LoadLeads() =>
        Leads = (Selected?.Leads ?? LeadSetConfig.Of(thickness)).Copy();

    private double? Rate(Func<CutProfileConfig, double?> own, Func<ProcessConfig, double?> shared)
    {
        var fallback = thickness.Process == null ? null : shared(thickness.Process);
        return Selected is not { } profile
            ? fallback
            : profile.IsComplete ? own(profile) : own(profile) ?? fallback;
    }

    // Changes the selected profile, or the thickness when it has none.
    private void Edit(Action<CutProfileConfig> editProfile, Action editThickness)
    {
        if (Selected == null)
        {
            editThickness();
        }
        else
        {
            MachineCutProfiles.Complete(thickness);
            editProfile(Selected);
            // Nests cannot get an only profile without a name, so the thickness has its values too.
            if (Profiles.Count == 1 && Selected.Key.Length == 0)
            {
                StoreOnThickness(Selected);
                thickness.AssistGas = "";
            }
        }
        changed?.Invoke();
    }

    // A thickness cannot hold a lens, nozzle or library, so naming one makes its values a profile.
    private void EditProfile(Action<CutProfileConfig> edit)
    {
        if (!HasProfileList)
            return;
        EnsureProfiles();
        Edit(edit, () => { });
    }

    private void EnsureProfiles()
    {
        if (Selected == null)
            thickness.Profiles = [new CutProfileConfig { AssistGas = thickness.AssistGas }];
        MachineCutProfiles.Complete(thickness);
    }

    private void EditProcess(Action<ProcessConfig> edit)
    {
        var process = thickness.Process ?? new ProcessConfig();
        edit(process);
        thickness.Process = process.IsEmpty ? null : process;
    }

    private string UnnamedProblem()
    {
        const string unnamed = "No nest can pick this profile until it has a gas, lens or nozzle.";
        return MachineCutProfiles.Pick(thickness, "") is { } first && SelectedIndex == 0
            ? $"{unnamed} Nests that pick none are cut with {first.Key}."
            : unnamed;
    }

    private void Append(Func<CutProfileConfig> create)
    {
        if (!CanAdd)
            return;
        EnsureProfiles();
        thickness.Profiles.Add(create());
        Select(Profiles.Count - 1);
        changed?.Invoke();
    }

    private void StoreOnThickness(CutProfileConfig profile)
    {
        if (!string.IsNullOrWhiteSpace(profile.AssistGas))
            thickness.AssistGas = profile.AssistGas;
        thickness.Kerf = profile.Kerf ?? thickness.Kerf;
        EditProcess(process =>
        {
            process.Feedrate = profile.Feedrate;
            process.HoleFeedrate = profile.HoleFeedrate;
            process.EtchFeedrate = profile.EtchFeedrate;
            process.PierceSeconds = profile.PierceSeconds;
        });
        profile.Leads?.Copy().StoreOn(thickness);
    }
}
