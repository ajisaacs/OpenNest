namespace OpenNest.Data;

/// <summary>
/// A machine's cut profiles (<see cref="ThicknessConfig.Profiles"/>) as the processes a nest
/// chooses between, the way a plasma post offers amperages: the nest stores the profile's
/// <see cref="CutProfileConfig.Key"/> in <see cref="Nest.CutProcess"/>, blank for the first.
/// </summary>
public sealed class MachineCutProfiles : IPostProcessChoices
{
    private const double MillimetersPerInch = 25.4;

    private readonly MachineConfig machine;
    private readonly string? grade;

    /// <summary>
    /// The profiles of <paramref name="machine"/>, read for <paramref name="grade"/> (the nest's),
    /// or for the material's first grade when it is blank: none when the machine lacks the grade.
    /// </summary>
    public MachineCutProfiles(MachineConfig machine, string? grade = null)
    {
        ArgumentNullException.ThrowIfNull(machine);
        this.machine = machine;
        this.grade = grade;
    }

    /// <summary>
    /// The profiles of <paramref name="thickness"/> a nest can pick, in list order, one per key;
    /// rows that set no gas, lens or nozzle are left out. Empty when it has none.
    /// </summary>
    public static IReadOnlyList<CutProfileConfig> Profiles(ThicknessConfig? thickness) =>
        thickness?.Profiles == null ? [] : thickness.Profiles
            .Where(profile => profile != null && profile.Key.Length > 0)
            .GroupBy(profile => profile.Key)
            .Select(group => group.First())
            .ToList();

    /// <summary>
    /// The profile of <paramref name="thickness"/> with <paramref name="key"/>, the first when it
    /// is blank; null when there is no such profile.
    /// </summary>
    public static CutProfileConfig? Pick(ThicknessConfig? thickness, string? key)
    {
        var profiles = Profiles(thickness);
        key = key?.Trim() ?? "";
        return key.Length == 0
            ? profiles.FirstOrDefault()
            : profiles.FirstOrDefault(profile => profile.Key == key);
    }

    public IReadOnlyList<PostProcessChoice> ProcessChoices(
        string material, double thickness, Units units) =>
        Profiles(Find(material, thickness, units))
            .Select(profile => new PostProcessChoice(profile.Key, profile.Key))
            .ToList();

    public PostProcessRates? ProcessRates(
        string material, double thickness, Units units, string key) =>
        Rates(Find(material, thickness, units), key, units);

    /// <summary>
    /// The rates of <paramref name="thickness"/>'s profile with <paramref name="key"/> (blank for
    /// the first) in <paramref name="units"/>; null when it has no such profile.
    /// </summary>
    public PostProcessRates? Rates(ThicknessConfig? thickness, string? key, Units units)
    {
        if (Pick(thickness, key) is not { } profile)
            return null;
        var scale = (machine.Units, units) switch
        {
            (UnitSystem.Inches, Units.Millimeters) => MillimetersPerInch,
            (UnitSystem.Millimeters, Units.Inches) => 1 / MillimetersPerInch,
            _ => 1,
        };
        return new PostProcessRates(
            profile.Kerf * scale,
            Feed(profile.Feedrate, units),
            Feed(profile.HoleFeedrate, units),
            profile.PierceSeconds);
    }

    private double? Feed(double? rate, Units units) =>
        rate is { } value ? ProcessConfig.ConvertFeed(value, machine.Units, units) : null;

    // The same lookup as the nest's other machine settings (MachineCuttingDefaults.Find(machine,
    // nest)), so the profiles offered are the ones the post reads.
    private ThicknessConfig? Find(string material, double thickness, Units units) =>
        MachineCuttingDefaults.Find(machine, material, grade, thickness, units);
}
