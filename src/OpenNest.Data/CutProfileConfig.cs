using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenNest.Data;

/// <summary>
/// One way a laser cuts a thickness: the lens and nozzle loaded, the assist gas, and the kerf,
/// feeds, pierce time and leads they cut with, in the machine's <see cref="MachineConfig.Units"/> (feeds as
/// <see cref="ProcessConfig"/> holds them). A nest picks one by its <see cref="Key"/>
/// (<see cref="Nest.CutProcess"/>). A null value keeps the thickness's own, unless the profile
/// <see cref="IsComplete"/>.
/// </summary>
public class CutProfileConfig
{
    public string Lens { get; set; } = "";
    public string Nozzle { get; set; } = "";
    public string AssistGas { get; set; } = "";
    public double? Kerf { get; set; }
    public double? Feedrate { get; set; }
    public double? HoleFeedrate { get; set; }

    /// <summary>The feed of scribe and etch moves; left out of the JSON when not set.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? EtchFeedrate { get; set; }
    public double? PierceSeconds { get; set; }

    /// <summary>The leads cut with this profile, all of them; null uses the thickness's.</summary>
    public LeadSetConfig? Leads { get; set; }

    /// <summary>
    /// Whether the profile holds every value it cuts with, as Machine Configuration stores one it
    /// edited (<see cref="MachineCutProfiles.Complete"/>): a null feed or pierce time is then not
    /// set, rather than the thickness's. Left out of the JSON when false.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool IsComplete { get; set; }

    /// <summary>
    /// The control's cut library for this profile, for posts that call one by name; blank looks
    /// it up.
    /// </summary>
    public string Library { get; set; } = "";

    /// <summary>Fields a newer OpenNest wrote, kept so saving here does not drop them.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }

    /// <summary>
    /// What a nest stores and the user picks, from the gas, lens and nozzle ("O2, 7.5 lens, 2.0
    /// nozzle"), so reordering the list never changes what a saved nest cuts with; blank when
    /// none is set.
    /// </summary>
    [JsonIgnore]
    public string Key => Describe(AssistGas, Lens, Nozzle);

    /// <summary>The same profile sharing nothing with this one, fields a newer OpenNest wrote included.</summary>
    public CutProfileConfig Copy() =>
        JsonSerializer.Deserialize<CutProfileConfig>(
            JsonSerializer.Serialize(this, LocalJsonProvider.JsonOptions), LocalJsonProvider.JsonOptions)!;

    /// <summary>
    /// The key of a profile with <paramref name="gas"/>, <paramref name="lens"/> and
    /// <paramref name="nozzle"/>.
    /// </summary>
    public static string Describe(string? gas, string? lens, string? nozzle)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(gas))
            parts.Add(gas.Trim());
        if (!string.IsNullOrWhiteSpace(lens))
            parts.Add($"{lens.Trim()} lens");
        if (!string.IsNullOrWhiteSpace(nozzle))
            parts.Add($"{nozzle.Trim()} nozzle");
        return string.Join(", ", parts);
    }
}
