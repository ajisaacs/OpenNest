using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.CNC.Thermal;
using OpenNest.CutOffs;
using OpenNest.Data;
using OpenNest.Forms;
using OpenNest.IO;
using OpenNest.Math;

namespace OpenNest.Desktop;

/// <summary>
/// The two per-user settings the machine entry points read: the legacy default unit, used
/// when the nest defaults give none, and this PC's last cutting settings (saving one persists it).
/// </summary>
public interface IMachineUserSettings
{
    /// <summary>The DefaultUnit setting.</summary>
    Units DefaultUnit { get; }

    /// <summary>The CuttingParametersJson setting; setting it saves it.</summary>
    string CuttingParametersJson { get; set; }
}

/// <summary>
/// The desktop entry points for the persisted machines (with their clamps) and nest defaults.
/// In Database mode each comes from the nest server once it holds a shared copy
/// (<see cref="SharedSettingsSource"/>), otherwise from this PC's files. Nothing here shows UI:
/// the warning texts it returns are shown by the front end, at most once per session where
/// noted.
/// </summary>
public sealed class MachineSettingsSource
{
    private readonly IMachineUserSettings user;
    private readonly string machinesDirectory;
    private readonly string nestDefaultsPath;
    private readonly string legacyClampsPath;
    private readonly string legacySupportGridPath;
    private readonly string shopRatesPath;
    private bool defaultsWarned;
    private bool clampMigrationAsked;

    /// <param name="shared">Where shared copies come from.</param>
    /// <param name="user">The per-user settings this reads and saves.</param>
    /// <param name="machinesDirectory">This PC's machines; defaults to %APPDATA%\OpenNest\Machines.</param>
    /// <param name="nestDefaultsPath">This PC's nest defaults; defaults to <see cref="NestDefaults.DefaultPath"/>.</param>
    /// <param name="legacyClampsPath">The pre-machine clamps.json; defaults to <see cref="ClampSettings.DefaultPath"/>.</param>
    /// <param name="legacySupportGridPath">The pre-machine support-grid.json; defaults to <see cref="SupportGridSettings.DefaultPath"/>.</param>
    /// <param name="shopRatesPath">This PC's shop rates; defaults to <see cref="ShopRates.DefaultPath"/>.</param>
    public MachineSettingsSource(
        SharedSettingsSource shared,
        IMachineUserSettings user,
        string machinesDirectory = null,
        string nestDefaultsPath = null,
        string legacyClampsPath = null,
        string legacySupportGridPath = null,
        string shopRatesPath = null)
    {
        Shared = shared ?? throw new ArgumentNullException(nameof(shared));
        this.user = user ?? throw new ArgumentNullException(nameof(user));
        this.machinesDirectory = machinesDirectory ?? DefaultMachinesDirectory;
        this.nestDefaultsPath = nestDefaultsPath ?? NestDefaults.DefaultPath;
        this.legacyClampsPath = legacyClampsPath ?? ClampSettings.DefaultPath;
        this.legacySupportGridPath = legacySupportGridPath ?? SupportGridSettings.DefaultPath;
        this.shopRatesPath = shopRatesPath ?? ShopRates.DefaultPath;
    }

    /// <summary>%APPDATA%\OpenNest\Machines.</summary>
    public static string DefaultMachinesDirectory => AppDataDirectory.Combine("Machines");

    /// <summary>Where shared copies come from.</summary>
    public SharedSettingsSource Shared { get; }

    /// <summary>
    /// The loaded posts, whose processes give nests their kerf, feeds and pierce time
    /// (<see cref="LinkedMachine"/>). A front end that loads posts sets it.
    /// </summary>
    public IReadOnlyList<IPostProcessor> Posts { get; set; } = [];

    /// <summary>This PC's nest defaults file.</summary>
    public string NestDefaultsPath => nestDefaultsPath;

    /// <summary>This PC's shop rates file.</summary>
    public string ShopRatesPath => shopRatesPath;

    /// <summary>
    /// The machine configurations edited in Tools > Machine Configuration: the server's when
    /// it holds any, otherwise this PC's. <paramref name="refresh"/> re-reads the server first.
    /// </summary>
    public IDataProvider CreateMachineProvider(bool refresh = false) =>
        Shared.Holding(SharedSettingKinds.Machine, refresh) is { } shared
            ? new SharedMachineProvider(shared)
            : CreateLocalMachineProvider();

    /// <summary>This PC's machine configurations, with the built-in ones written on first use.</summary>
    public LocalJsonProvider CreateLocalMachineProvider()
    {
        var provider = new LocalJsonProvider(machinesDirectory);
        provider.EnsureDefaults();
        return provider;
    }

    /// <summary>Every readable machine configuration, for choosing acceleration limits.</summary>
    public List<MachineConfig> LoadMachines() => ReadMachines(() => CreateMachineProvider());

    /// <summary>Every readable machine configuration on this PC, shared or not, for uploading.</summary>
    public List<MachineConfig> LoadLocalMachines() => ReadMachines(CreateLocalMachineProvider);

    private static List<MachineConfig> ReadMachines(Func<IDataProvider> createProvider)
    {
        var machines = new List<MachineConfig>();
        try
        {
            var provider = createProvider();
            foreach (var summary in provider.GetMachines())
            {
                if (provider.GetMachine(summary.Id) is { } machine)
                    machines.Add(machine);
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return machines;
    }

    /// <summary>Every material and grade on file across the readable machine configurations.</summary>
    public IEnumerable<MaterialConfig> LoadMaterials() =>
        LoadMachines().SelectMany(machine => machine.Materials);

    /// <summary>
    /// The thermal properties heat estimates use for <paramref name="nest"/>'s material: its
    /// machine's settings, else any machine's, else the preset (<see cref="ThermalMaterialLookup"/>).
    /// </summary>
    public ThermalMaterial ThermalMaterialFor(Nest nest) =>
        ThermalMaterialLookup.Resolve(nest?.Material?.Name, nest?.Material?.Grade,
            FindMachine(nest?.Machine), LoadMaterials());

    /// <summary>
    /// The clamps new nests assigned <paramref name="machine"/> receive (New, BOM import, Load
    /// Machine Defaults); off when there is no machine or it has no clamps.
    /// </summary>
    public static ClampSettings LoadClampSettings(MachineConfig machine) =>
        machine?.GetClampSettings() ?? ClampSettings.Fallback;

    /// <summary>Saves <paramref name="settings"/> as the clamps of the machine with <paramref name="machineId"/>.</summary>
    public void SaveClampSettings(Guid machineId, ClampSettings settings)
    {
        var provider = CreateMachineProvider();
        var machine = provider.GetMachine(machineId)
            ?? throw new IOException("The machine configuration is no longer on file.");
        machine.Clamps = MachineClamps.FromSettings(settings, machine.Units);
        provider.SaveMachine(machine);
    }

    /// <summary>
    /// Copies the legacy clamps.json (or the server's shared copy) onto a machine once, while
    /// no machine has clamps of its own: the nest defaults' machine, or the only machine. With
    /// several machines and no default <paramref name="askMachine"/> picks one (null for not
    /// now), asked once per session. Returns what to tell the user when the copy failed, or null.
    /// </summary>
    public string MigrateLegacyClamps(Func<IReadOnlyList<MachineConfig>, MachineConfig> askMachine)
    {
        try
        {
            var legacy = LoadLegacyClampSettings();
            var provider = CreateMachineProvider();
            var machines = ReadMachines(() => provider)
                .OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
            if (!LegacyClampMigration.IsNeeded(legacy, machines))
                return null;

            var target = LegacyClampMigration.Target(machines, LoadSavedNestDefaults(out _).MachineId);
            if (target == null)
            {
                if (clampMigrationAsked)
                    return null;
                clampMigrationAsked = true;
                target = askMachine?.Invoke(machines);
                if (target == null)
                    return null;
            }

            LegacyClampMigration.Apply(legacy, target);
            provider.SaveMachine(target);
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"The clamp settings could not be copied to a machine:\n\n{ex.Message}\n\n"
                + "New nests get no clamps until a machine has them (Tools > Machine Configuration).";
        }
    }

    // The pre-machine clamp settings: the server's shared copy once it holds one, otherwise
    // this PC's clamps.json; null when neither exists.
    private ClampSettings LoadLegacyClampSettings()
    {
        if (Shared.Find(SharedSettingKinds.Clamps, SharedSettingKinds.DefaultKey) is { } shared)
            return ClampSettings.Parse(shared.Json, out _);
        return File.Exists(legacyClampsPath) ? ClampSettings.Load(legacyClampsPath) : null;
    }

    /// <summary>
    /// The machine new nests are assigned: the nest defaults' machine when it is on file,
    /// otherwise the first by name, or null when there are none.
    /// </summary>
    public static MachineConfig DefaultMachine(NestDefaults defaults, IEnumerable<MachineConfig> machines)
    {
        var sorted = machines.OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        return sorted.FirstOrDefault(m => m.Id == defaults?.MachineId) ?? sorted.FirstOrDefault();
    }

    /// <summary>The configuration of <paramref name="machine"/>, or null when none is assigned or it is not on file.</summary>
    public MachineConfig FindMachine(NestMachine machine)
    {
        if (machine == null)
            return null;
        try
        {
            return CreateMachineProvider().GetMachine(machine.Id);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }

    /// <summary>
    /// <see cref="FindMachine"/> that writes no machine: this PC's machines are read from their
    /// files, so a PC with none is not given the built-in one and no Machines folder is created.
    /// For front ends that only read, such as estimates. <paramref name="cachedOnly"/> reads the
    /// shared copy as last read (<see cref="SharedSettingsSource.Cached"/>), never waiting on the
    /// server.
    /// </summary>
    public MachineConfig FindSavedMachine(NestMachine machine, bool cachedOnly = false)
    {
        if (machine == null)
            return null;
        try
        {
            return SharedHolding(SharedSettingKinds.Machine, cachedOnly) is { } shared
                ? new SharedMachineProvider(shared).GetMachine(machine.Id)
                : LocalJsonProvider.ReadMachine(machinesDirectory, machine.Id);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return null;
    }

    /// <summary>
    /// What a post reads from <paramref name="nest"/>'s machine: its assist gas for the nest's
    /// material and thickness, and the material's density (<see cref="MachineCuttingDefaults.PostValuesFor"/>).
    /// Hand it to an <see cref="IPostProcessorMachineAware"/> post before each post.
    /// </summary>
    public PostMachineValues PostValuesFor(Nest nest)
    {
        ArgumentNullException.ThrowIfNull(nest);
        return MachineCuttingDefaults.PostValuesFor(nest, FindMachine(nest.Machine), LoadMaterials());
    }

    /// <summary>
    /// <see cref="PostValuesFor"/> that writes no machine (as <see cref="FindSavedMachine"/>),
    /// for front ends that only read.
    /// </summary>
    public PostMachineValues SavedPostValuesFor(Nest nest)
    {
        ArgumentNullException.ThrowIfNull(nest);
        return MachineCuttingDefaults.PostValuesFor(nest, FindSavedMachine(nest.Machine), LoadSavedMaterials());
    }

    /// <summary>The post <paramref name="nest"/>'s machine is posted with, among <paramref name="posts"/>.</summary>
    public MachinePost PostFor(Nest nest, IEnumerable<IPostProcessor> posts)
    {
        ArgumentNullException.ThrowIfNull(nest);
        return MachinePost.Find(nest.Machine, FindSavedMachine(nest.Machine), posts);
    }

    /// <summary>
    /// What <paramref name="nest"/> chooses its process from: the post of its machine when it
    /// offers processes, with the settings it posts with (the server's when it holds them), else
    /// the machine's own cut profiles (<see cref="MachineCutProfiles"/>). Null when the machine is
    /// not on file, or its post offers processes but its settings cannot be read.
    /// </summary>
    public IPostProcessChoices ProcessPostFor(Nest nest, IEnumerable<IPostProcessor> posts)
    {
        ArgumentNullException.ThrowIfNull(nest);
        var machine = FindSavedMachine(nest.Machine);
        if (MachinePost.Find(nest.Machine, machine, posts).Post is not IPostProcessChoices choices)
            return ProfileChoices(machine, nest);
        return choices is IJsonConfigPostProcessor json && Shared.LoadPostSettings(json) != null ? null : choices;
    }

    /// <summary>
    /// <paramref name="machine"/>'s cut profiles read for <paramref name="nest"/>'s grade; null for
    /// no machine, a plasma machine (whose amperages come from its post, installed or not) and a
    /// machine that lists no profiles, so those behave as they did before profiles.
    /// </summary>
    private static IPostProcessChoices ProfileChoices(MachineConfig machine, Nest nest) =>
        machine == null
        || machine.Type == MachineType.Plasma
        || !machine.Materials.SelectMany(m => m.Thicknesses).Any(t => t.Profiles is { Count: > 0 })
            ? null
            : new MachineCutProfiles(machine, nest.Material?.Grade);

    /// <summary>
    /// <see cref="ProcessPostFor(Nest, IEnumerable{IPostProcessor})"/> among <see cref="Posts"/>.
    /// </summary>
    public IPostProcessChoices ProcessPostFor(Nest nest) => ProcessPostFor(nest, Posts);

    /// <summary>
    /// <paramref name="machine"/>, the nest's own, with the kerf, feeds and pierce time of the
    /// process the nest is cut with (<see cref="MachineProcessRates.Link"/>); as it is when its
    /// post has no processes. For planning and cut times only: never save it.
    /// </summary>
    public MachineConfig LinkedMachine(MachineConfig machine, Nest nest) =>
        machine == null
            ? null
            : MachineProcessRates.Link(machine, nest, LinkedChoices(machine, nest));

    /// <summary>
    /// What <see cref="LinkedMachine"/> links <paramref name="machine"/> to for
    /// <paramref name="nest"/>: its post's processes, else its own cut profiles.
    /// </summary>
    private IPostProcessChoices LinkedChoices(MachineConfig machine, Nest nest)
    {
        var choices = Posts.Count == 0 ? null : ProcessPostFor(nest);
        // The machine handed in holds the profiles, which may be newer than the saved copy.
        return choices == null || choices is MachineCutProfiles
            ? ProfileChoices(machine, nest)
            : choices;
    }

    /// <summary><paramref name="machines"/> with the nest's own as <see cref="LinkedMachine"/> gives it.</summary>
    public IReadOnlyList<MachineConfig> LinkedMachines(IEnumerable<MachineConfig> machines, Nest nest)
    {
        ArgumentNullException.ThrowIfNull(nest);
        return machines.Select(machine => machine.Id == nest.Machine?.Id ? LinkedMachine(machine, nest) : machine).ToList();
    }

    /// <summary>
    /// The status bar's process label for <paramref name="nest"/>, from the settings last read:
    /// it runs on every plate change, so it never waits on the server.
    /// </summary>
    public CutProcessStatus ProcessStatusFor(Nest nest)
    {
        if (nest?.Machine == null)
            return CutProcessStatus.Hidden;
        var machine = FindSavedMachine(nest.Machine, cachedOnly: true);
        var post = MachinePost.Find(nest.Machine, machine, Posts).Post as IPostProcessChoices;
        if (post is IJsonConfigPostProcessor json)
            Shared.LoadCachedPostSettings(json);
        return CutProcessStatus.For(nest, machine, post ?? ProfileChoices(machine, nest));
    }

    /// <summary>
    /// What no longer fits the process the nest is now cut with
    /// (<see cref="CutProcessSwitch.Problem"/> and <see cref="CutProcessSwitch.LeadProblem"/>), or null.
    /// </summary>
    public string ProcessProblem(Nest nest)
    {
        ArgumentNullException.ThrowIfNull(nest);
        var rates = ProcessPostFor(nest)?.ProcessRates(
            nest.Material?.Name ?? "", nest.Thickness, nest.Units, nest.CutProcess);
        var problems = new[]
        {
            CutProcessSwitch.Problem(nest, rates),
            CutProcessSwitch.LeadProblem(nest, FindSavedMachine(nest.Machine)),
        }.Where(problem => problem != null).ToList();
        return problems.Count == 0 ? null : string.Join("\n\n", problems);
    }

    /// <summary>
    /// <see cref="LoadMaterials"/> that writes no machine (as <see cref="FindSavedMachine"/>):
    /// every material and grade of the saved machines. <paramref name="cachedOnly"/> reads the
    /// shared copy as last read, never waiting on the server.
    /// </summary>
    public List<MaterialConfig> LoadSavedMaterials(bool cachedOnly = false) =>
        LoadSavedMachines(cachedOnly).SelectMany(machine => machine.Materials).ToList();

    /// <summary>
    /// <see cref="LoadMachines"/> that writes no machine (as <see cref="FindSavedMachine"/>):
    /// every readable saved machine, the server's when it holds any, else this PC's files, so a
    /// PC with none gets an empty list rather than the built-in machine. <paramref name="cachedOnly"/>
    /// reads the shared copy as last read, never waiting on the server.
    /// </summary>
    public List<MachineConfig> LoadSavedMachines(bool cachedOnly = false)
    {
        try
        {
            return SharedHolding(SharedSettingKinds.Machine, cachedOnly) is { } shared
                ? ReadMachines(() => new SharedMachineProvider(shared))
                : LocalJsonProvider.ReadMachines(machinesDirectory);
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
        return new List<MachineConfig>();
    }

    // The store when the server holds documents of kind: re-read when stale, or as last read.
    private SharedSettingsStore SharedHolding(string kind, bool cachedOnly)
    {
        if (!cachedOnly)
            return Shared.Holding(kind);
        return Shared.Cached() is { } cached && cached.List(kind).Count > 0 ? cached : null;
    }

    /// <summary>
    /// Assigns <paramref name="machine"/> to <paramref name="nest"/> (null for none) and gives
    /// every sheet that machine's support grid, or none when the machine gives nests no grid.
    /// </summary>
    public void AssignMachine(Nest nest, MachineConfig machine) =>
        AssignMachine(nest, machine, LoadSupportGridSettings(machine));

    /// <summary>
    /// Assigns <paramref name="machine"/> to <paramref name="nest"/> (null for none) and gives
    /// every sheet <paramref name="grid"/> as its support bed, or none when it is null or off.
    /// </summary>
    public static void AssignMachine(Nest nest, MachineConfig machine, SupportGridSettings grid)
    {
        ArgumentNullException.ThrowIfNull(nest);
        nest.Machine = machine == null ? null : new NestMachine(machine.Id, machine.Name);
        nest.SetSupportBed(grid is { Enabled: true } ? grid.BedFor(nest.Units) : null);
    }

    /// <summary>
    /// Nest &gt; Machine: assigns <paramref name="machine"/> with its support grid
    /// (<see cref="AssignMachine"/>), gives each of <paramref name="cutOffSettings"/> (the nest's
    /// views) its cut-off defaults and the nest its spacing. Plates' own cutting parameters are
    /// kept, and of the sheets only an untouched trailing one takes the spacing. The caller
    /// records it as one nest edit.
    /// </summary>
    public void ApplyMachine(Nest nest, MachineConfig machine, PlateManager plates, IEnumerable<CutOffSettings> cutOffSettings)
    {
        ArgumentNullException.ThrowIfNull(nest);
        ArgumentNullException.ThrowIfNull(plates);
        AssignMachine(nest, machine);
        foreach (var settings in cutOffSettings ?? Enumerable.Empty<CutOffSettings>())
            ApplyCutOffDefaults(settings, nest);
        plates.ChangePlateDefaults(() => MachineCuttingDefaults.ApplySpacingTo(nest, machine));
    }

    /// <summary>
    /// The cutting parameters a plate of <paramref name="nest"/> without its own starts from:
    /// the last ones applied (or the built-in defaults), with the lead-ins, lead-outs and kerf
    /// of the nest's machine for its material and thickness when the machine has them. Last
    /// parameters already taken from that machine, material and thickness keep the user's
    /// edits to them.
    /// </summary>
    public CuttingParameters DefaultCuttingParameters(Nest nest) =>
        DefaultCuttingParameters(nest, FindMachine(nest.Machine));

    private CuttingParameters DefaultCuttingParameters(Nest nest, MachineConfig saved)
    {
        var parameters = ReadLastCuttingParameters() ?? MachineCuttingDefaults.BuiltIn(nest.Units);
        var choices = saved == null ? null : LinkedChoices(saved, nest);
        var machine = MachineProcessRates.Link(saved, nest, choices);
        if (!MachineCuttingDefaults.IsRecordedFor(parameters, machine, nest))
            MachineCuttingDefaults.ApplyTo(parameters, machine, nest);
        else
            // The user's own lead edits stay, but the kerf follows the process: the last one's is
            // not a setting to keep, even when this one leaves the kerf to the machine.
            parameters.Kerf = ProcessKerf(saved, nest) ?? parameters.Kerf;
        return parameters;
    }

    /// <summary>
    /// <see cref="DefaultCuttingParameters(Nest)"/> for a front end that cannot show them before
    /// they are used: only when the nest's saved machine has its material and thickness, and with
    /// what the machine does not set named. Null, with the cause in <paramref name="missing"/>,
    /// when it has not. Writes no machine (as <see cref="FindSavedMachine"/>).
    /// </summary>
    public MachineCuttingSettings SavedMachineCuttingSettings(Nest nest, out string missing)
    {
        ArgumentNullException.ThrowIfNull(nest);
        var saved = FindSavedMachine(nest.Machine);
        missing = MissingCuttingSettings(nest, saved);
        return missing != null
            ? null
            : new MachineCuttingSettings(DefaultCuttingParameters(nest, saved), CuttingSourceName(nest, saved),
                NotFromMachine(nest, saved));
    }

    /// <summary>
    /// Why cutting settings saved with a plate of <paramref name="nest"/> are not for the job it is
    /// now, continuing "the settings were not used:": they were recorded for another machine, material
    /// or thickness, hold another cut profile's leads, or hold a kerf other than the process's (the machine's, for a process that gives
    /// none). Null when they fit, and when they do not say what they were recorded for. Writes no
    /// machine.
    /// </summary>
    public string CuttingSettingsMismatch(CuttingParameters parameters, Nest nest)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        ArgumentNullException.ThrowIfNull(nest);
        if (!MachineCuttingDefaults.IsRecorded(parameters))
            return null;
        var saved = FindSavedMachine(nest.Machine);
        if (!MachineCuttingDefaults.IsRecordedFor(parameters, saved?.Name ?? nest.Machine?.Name, nest))
            return $"they were recorded for {parameters.MachineName ?? "no machine"} · "
                + CuttingJobName(parameters.MaterialName, parameters.Grade, parameters.Thickness, nest.Units);
        if (!MachineCuttingDefaults.HasLeadsFor(parameters, saved, nest))
            return $"their lead-ins are for {parameters.CutProcess ?? "no named process"}, not "
                + (MachineCuttingDefaults.LeadProcess(saved, nest) ?? "the process the nest is cut with now");
        if (ProcessKerf(saved, nest) is not { } kerf || kerf.IsEqualTo(parameters.Kerf))
            return null;
        var owner = MachineProcessRates.NestRates(saved, nest, LinkedChoices(saved, nest))?.Kerf == null ? "machine" : "process";
        return $"their kerf {parameters.Kerf:0.####} is not the {owner}'s {kerf:0.####}";
    }

    // The kerf the nest's process is cut with, in the nest's units: the process's own, else the one
    // the machine has for the thickness. Null when there are no processes to choose from for it (a
    // kerf edited by the user is then kept) or the machine has no settings for the nest.
    private double? ProcessKerf(MachineConfig saved, Nest nest)
    {
        var choices = saved == null ? null : LinkedChoices(saved, nest);
        var hasProcess = MachineProcessRates.NestRates(saved, nest, choices)?.Kerf != null
            || choices?.ProcessChoices(nest.Material?.Name ?? "", nest.Thickness, nest.Units).Count > 0;
        return !hasProcess
            ? null
            : MachineCuttingDefaults.KerfFor(MachineProcessRates.Link(saved, nest, choices), nest);
    }

    // The settings DefaultCuttingParameters takes from this PC although the machine has the thickness.
    private string NotFromMachine(Nest nest, MachineConfig machine)
    {
        var last = ReadLastCuttingParameters();
        if (last != null && MachineCuttingDefaults.IsRecordedFor(last, machine, nest))
            return ProcessKerf(machine, nest) == null
                ? "every setting is as last edited on this PC for this job"
                : "every setting but the kerf is as last edited on this PC for this job";

        var thickness = MachineCuttingDefaults.Find(machine, nest);
        var leads = MachineCuttingDefaults.LeadsFor(machine, nest);
        var unset = new List<string>();
        if (MachineCuttingDefaults.LeadInOf(leads.LeadIn, thickness.Kerf) is null or CleanHoleLeadIn)
            unset.Add("the outside lead-in");
        if (MachineCuttingDefaults.LeadInOf(leads.InsideLeadIn ?? leads.LeadIn, thickness.Kerf) == null)
            unset.Add("the inside lead-in");
        if (thickness.Cutting == null)
            unset.Add("tabs, pierce, labels and lead-in rounding");
        if (unset.Count == 0)
            return null;
        var source = last == null ? "the built-in defaults" : "this PC's last cutting settings";
        return $"the machine does not set {string.Join(" or ", unset)}, taken from {source}";
    }

    /// <summary>
    /// The cutting parameters to plan or place lead-ins on <paramref name="plate"/> with: the
    /// user's (see <see cref="DefaultCuttingParameters"/>), so an edit reaches nests already
    /// planned. The plate's own are used only when no user settings are saved or readable, with
    /// the machine's leads and kerf when theirs were recorded for another cut profile.
    /// </summary>
    public CuttingParameters CuttingParametersFor(Plate plate, Nest nest)
    {
        if (plate?.CuttingParameters is not { } own || ReadLastCuttingParameters() != null)
            return DefaultCuttingParameters(nest);
        var saved = FindSavedMachine(nest.Machine);
        if (!MachineCuttingDefaults.IsRecorded(own) || MachineCuttingDefaults.HasLeadsFor(own, saved, nest))
            return own;
        var parameters = CuttingSettingsValues.Copy(own);
        MachineCuttingDefaults.ApplyTo(parameters, LinkedMachine(saved, nest), nest);
        return parameters;
    }

    /// <summary>Whether the cutting settings of <paramref name="nest"/> are kept on its machine's thickness.</summary>
    public bool HasMachineThickness(Nest nest) =>
        nest != null && MachineCuttingDefaults.Find(FindMachine(nest.Machine), nest) != null;

    /// <summary>
    /// Where the cutting settings of <paramref name="nest"/> are kept, for the settings
    /// dialogs: the machine's thickness, or why this PC's settings are used instead.
    /// </summary>
    public string DescribeCuttingSource(Nest nest)
    {
        var machine = FindMachine(nest?.Machine);
        return MissingCuttingSettings(nest, machine) is { } missing
            ? $"This PC's settings: {missing}"
            : $"Saved for {CuttingSourceName(nest, machine)}";
    }

    /// <summary>
    /// Why <paramref name="machine"/>, the configuration of <paramref name="nest"/>'s machine (null
    /// for none), has no cutting settings for the nest's material and thickness; null when it has them.
    /// </summary>
    public static string MissingCuttingSettings(Nest nest, MachineConfig machine)
    {
        if (machine == null && nest?.Machine is { } assigned)
            return $"the nest's machine {assigned.Name} is not on file.";
        if (nest == null || machine == null)
            return "the nest has no machine.";
        if (string.IsNullOrWhiteSpace(nest.Material?.Name) || !double.IsFinite(nest.Thickness) || nest.Thickness <= 0)
            return "the nest has no material and thickness.";
        return MachineCuttingDefaults.Find(machine, nest) == null
            ? $"{machine.Name} has no {CuttingJobName(nest)}."
            : null;
    }

    /// <summary>
    /// The machine, material and thickness cutting settings are kept for, "Fiber 1 · Mild Steel A36
    /// 0.25 in", and the cut profile when the leads are its own.
    /// </summary>
    public static string CuttingSourceName(Nest nest, MachineConfig machine) =>
        $"{machine.Name} · {CuttingJobName(nest)}"
            + (MachineCuttingDefaults.LeadProcess(machine, nest) is { } process ? $" · {process}" : "");

    private static string CuttingJobName(Nest nest) =>
        CuttingJobName(nest.Material.Name, nest.Material.Grade, nest.Thickness, nest.Units);

    private static string CuttingJobName(string material, string grade, double thickness, Units units) =>
        $"{NestMaterialChoices.Text(material, grade)} {thickness:0.####} {UnitsHelper.GetShortString(units)}";

    /// <summary>
    /// Saves cutting settings edited for <paramref name="nest"/>: on the machine's thickness
    /// when it has one, otherwise as this PC's settings. When the machine cannot be saved
    /// (the nest server is offline, or someone else changed the machine), the settings are
    /// kept on this PC for this job and <paramref name="warn"/> is told why. Returns whether
    /// they reached the machine.
    /// </summary>
    public bool SaveCuttingParameters(Nest nest, CuttingParameters parameters, Action<string> warn) =>
        SaveCuttingParameters(nest, parameters, CreateMachineProvider(), warn);

    /// <summary>
    /// <see cref="SaveCuttingParameters(Nest, CuttingParameters, Action{string})"/> with the
    /// machines of <paramref name="provider"/>.
    /// </summary>
    public bool SaveCuttingParameters(Nest nest, CuttingParameters parameters, IDataProvider provider, Action<string> warn)
    {
        MachineConfig machine = null;
        // The process this PC's copy is for if the machine cannot be saved: the one the machine
        // still on file has leads for, not the edited copy's.
        string savedProcess = null;
        string error;
        try
        {
            machine = nest?.Machine == null ? null : provider.GetMachine(nest.Machine.Id);
            savedProcess = machine == null ? null : MachineCuttingDefaults.LeadProcess(machine, nest);
            if (machine == null || !MachineCuttingDefaults.WriteTo(machine, nest, parameters))
            {
                SaveLastCuttingParameters(parameters);
                if (MachineCuttingDefaults.Find(machine, nest) != null)
                    warn?.Invoke($"The cutting settings were not saved to {machine.Name}: their lead-ins are not for "
                        + "the process the nest is cut with now. They are kept on this PC.");
                return false;
            }
            provider.SaveMachine(machine);
            // Saving gave the nest's profile these leads as its own, so they are recorded for it.
            if (MachineCuttingDefaults.IsRecorded(parameters))
                parameters.CutProcess = MachineCuttingDefaults.LeadProcess(machine, nest);
            // A copy kept on this PC for this job would hide the machine's from now on.
            var last = ReadLastCuttingParameters();
            if (last != null && MachineCuttingDefaults.IsRecordedFor(last, machine, nest))
            {
                last.MachineName = null;
                SaveLastCuttingParameters(last);
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            error = ex.Message;
        }

        // Stamped for this job, so the edit sticks on this PC until the machine takes it.
        var kept = CuttingParametersSerializer.Deserialize(CuttingParametersSerializer.Serialize(parameters));
        kept.MachineName = machine?.Name ?? nest.Machine.Name;
        kept.MaterialName = nest.Material?.Name;
        kept.Grade = nest.Material?.Grade;
        kept.Thickness = nest.Thickness;
        kept.CutProcess = savedProcess;
        SaveLastCuttingParameters(kept);
        warn?.Invoke($"The cutting settings could not be saved to {kept.MachineName}:\n\n{error}\n\n"
            + "They are kept on this PC for this material and thickness.");
        return false;
    }

    /// <summary>Saves <paramref name="parameters"/> as this PC's last cutting settings.</summary>
    public void SaveLastCuttingParameters(CuttingParameters parameters) =>
        user.CuttingParametersJson = CuttingParametersSerializer.Serialize(parameters);

    /// <summary>The cutting parameters last applied, or the built-in defaults when none are saved or readable.</summary>
    public CuttingParameters LastCuttingParameters() =>
        ReadLastCuttingParameters() ?? new CuttingParameters();

    private CuttingParameters ReadLastCuttingParameters()
    {
        var json = user.CuttingParametersJson;
        if (!string.IsNullOrEmpty(json))
        {
            try
            {
                // Settings saved with the retired "Tab every part" read as tabs by size over
                // every width. A plate's recorded parameters are never migrated.
                var parameters = CuttingParametersSerializer.Deserialize(json);
                Support.SupportTabSettings.MigrateTabEveryPart(parameters);
                return parameters;
            }
            catch
            { /* fall through */
            }
        }
        return null;
    }

    /// <summary>
    /// Gives <paramref name="settings"/> the cut-off clearance, overtravel, minimum segment and
    /// direction of the nest's machine for its material and thickness, when the machine has
    /// them; otherwise they are left as they are.
    /// </summary>
    public void ApplyCutOffDefaults(CutOffSettings settings, Nest nest) =>
        MachineCuttingDefaults.ApplyTo(settings, FindMachine(nest.Machine), nest);

    /// <summary>
    /// The support grid of <paramref name="machine"/>; a machine without one saved yet, or no
    /// machine, uses the legacy shared support-grid.json. Never throws, and loads as off when unreadable.
    /// </summary>
    public SupportGridSettings LoadSupportGridSettings(MachineConfig machine) =>
        machine?.SupportGrid ?? SupportGridSettings.Load(legacySupportGridPath);

    /// <summary>Saves <paramref name="settings"/> as the support grid of the machine with <paramref name="machineId"/>.</summary>
    public void SaveSupportGridSettings(Guid machineId, SupportGridSettings settings)
    {
        var provider = CreateMachineProvider();
        var machine = provider.GetMachine(machineId)
            ?? throw new IOException("The machine configuration is no longer on file.");
        machine.SupportGrid = settings;
        provider.SaveMachine(machine);
    }

    /// <summary>
    /// Loads the persisted nest defaults (see <see cref="LoadSavedNestDefaults"/>).
    /// <paramref name="warning"/> says, the first time in a session, that they could not be
    /// read and the built-in defaults are used; it is null otherwise.
    /// </summary>
    public NestDefaults LoadNestDefaults(out string warning)
    {
        var defaults = LoadSavedNestDefaults(out var status);
        warning = null;
        if (status == NestDefaultsStatus.Invalid && !defaultsWarned)
        {
            defaultsWarned = true;
            var source = SharedNestDefaults() != null ? "on the nest server" : nestDefaultsPath;
            warning = $"The nest defaults could not be read:\n{source}\n\nBuilt-in defaults will be used. Re-save your defaults from Tools > Nest Defaults.";
        }
        return defaults;
    }

    /// <summary>
    /// The single desktop entry point for persisted nest defaults. Units
    /// fall back to the legacy DefaultUnit setting whenever the file is
    /// missing or unusable or has no valid unit, so New, BOM import and
    /// the defaults dialog always agree.
    /// </summary>
    public NestDefaults LoadSavedNestDefaults(out NestDefaultsStatus status) =>
        SharedNestDefaults() is { } shared
            ? NestDefaults.Parse(shared.Json, user.DefaultUnit, out status)
            : NestDefaults.Load(nestDefaultsPath, user.DefaultUnit, out status);

    /// <summary>This PC's own nest defaults, shared or not, for uploading.</summary>
    public NestDefaults LoadLocalNestDefaults() =>
        NestDefaults.Load(nestDefaultsPath, user.DefaultUnit, out _);

    /// <summary>
    /// Saves the nest defaults where they are read: the server once it holds them, otherwise
    /// this PC's file. Throws <see cref="IOException"/> when the server cannot take them.
    /// </summary>
    public void SaveNestDefaults(NestDefaults defaults)
    {
        if (Shared.Current() is { } current
            && current.Get(SharedSettingKinds.NestDefaults, SharedSettingKinds.DefaultKey) != null)
            current.Save(SharedSettingKinds.NestDefaults, SharedSettingKinds.DefaultKey, defaults.ToJson());
        else
            defaults.Save(nestDefaultsPath);
    }

    /// <summary>
    /// This PC's machines, <paramref name="postProcessors"/>' settings and nest defaults that
    /// <paramref name="current"/> does not hold yet (see <see cref="SharedSettingsSource.PendingUploads"/>).
    /// </summary>
    public IReadOnlyList<SharedSettingUpload> PendingUploads(SharedSettingsStore current, IEnumerable<IPostProcessor> postProcessors) =>
        SharedSettingsSource.PendingUploads(current, LoadLocalMachines, postProcessors,
            () => File.Exists(nestDefaultsPath) ? LoadLocalNestDefaults().ToJson() : null,
            LocalShopRatesJson);

    private SharedSettingRecord SharedNestDefaults() =>
        Shared.Find(SharedSettingKinds.NestDefaults, SharedSettingKinds.DefaultKey);

    /// <summary>
    /// The shop rates cost estimates use: the server's once it holds them (in Database mode;
    /// the last copy read while it cannot be reached), otherwise this PC's file. Read only: a
    /// missing file is never created. <paramref name="status"/> says whether they were read,
    /// missing (no rates set) or unreadable (no rates set). <paramref name="cachedOnly"/> reads the
    /// shared copy as last read (<see cref="SharedSettingsSource.Cached"/>), never waiting on the server.
    /// </summary>
    public ShopRates LoadShopRates(out ShopRatesStatus status, bool cachedOnly = false)
    {
        var shared = cachedOnly
            ? Shared.Cached()?.Get(SharedSettingKinds.ShopRates, SharedSettingKinds.DefaultKey)
            : SharedShopRates();
        return shared != null
            ? ShopRates.Parse(shared.Json, out status)
            : ShopRates.Load(shopRatesPath, out status);
    }

    /// <summary>This PC's own shop rates, shared or not, for uploading.</summary>
    public ShopRates LoadLocalShopRates() => ShopRates.Load(shopRatesPath, out _);

    /// <summary>
    /// Saves the shop rates where they are read: the server once it holds them, otherwise this
    /// PC's file. Throws <see cref="IOException"/> when the server cannot take them (offline,
    /// a conflict); the shared copy is read-only while the server cannot be reached.
    /// </summary>
    public void SaveShopRates(ShopRates rates)
    {
        ArgumentNullException.ThrowIfNull(rates);
        if (Shared.Current() is { } current
            && current.Get(SharedSettingKinds.ShopRates, SharedSettingKinds.DefaultKey) != null)
            current.Save(SharedSettingKinds.ShopRates, SharedSettingKinds.DefaultKey, rates.ToJson());
        else
            rates.Save(shopRatesPath);
    }

    // The file as it is: rates that cannot be read are not offered for upload.
    private string LocalShopRatesJson()
    {
        if (!File.Exists(shopRatesPath))
            return null;
        var rates = ShopRates.Load(shopRatesPath, out var status);
        return status == ShopRatesStatus.Ok ? rates.ToJson() : null;
    }

    private SharedSettingRecord SharedShopRates() =>
        Shared.Find(SharedSettingKinds.ShopRates, SharedSettingKinds.DefaultKey);
}

/// <summary>
/// Cutting parameters from a machine's thickness: the machine, material and thickness they are for
/// (<see cref="MachineSettingsSource.CuttingSourceName"/>), and what in them the machine did not
/// give, null when it gave everything.
/// </summary>
public sealed record MachineCuttingSettings(CuttingParameters Parameters, string Source, string NotFromMachine);

/// <summary>
/// <see cref="IMachineUserSettings"/> kept in the desktop user-settings file
/// (<see cref="UserSettingsFile"/>) under the WinForms names and text: DefaultUnit as the unit's
/// name ("Inches" when missing or unreadable) and CuttingParametersJson as JSON text.
/// </summary>
public sealed class MachineUserSettingsFile(string path) : IMachineUserSettings
{
    public const string DefaultUnitName = "DefaultUnit";
    public const string CuttingParametersName = "CuttingParametersJson";

    public Units DefaultUnit =>
        UserSettingsFile.Read(path).TryGetValue(DefaultUnitName, out var text)
        && Enum.TryParse<Units>(text?.Trim(), ignoreCase: false, out var units)
        && Enum.IsDefined(units)
            ? units
            : Units.Inches;

    public string CuttingParametersJson
    {
        get => UserSettingText.ReadString(UserSettingsFile.Read(path), CuttingParametersName, "");
        set => UserSettingsFile.Update(path, values => values[CuttingParametersName] = value ?? "");
    }
}
