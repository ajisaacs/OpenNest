using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenNest.Data;

/// <summary>
/// The cutting process rates of one thickness, for cut-time estimates, in the machine's
/// <see cref="MachineConfig.Units"/>: feeds in inches per minute on an inch machine and
/// millimeters per second on a metric one (as <c>CutParameters.Feedrate</c> takes them), pierce
/// time in seconds. A null rate is not set and falls back to this PC's cut-time settings; a
/// thickness with none (<see cref="ThicknessConfig.Process"/> null) uses them all.
/// </summary>
public class ProcessConfig
{
    private const double MillimetersPerInch = 25.4;
    private const double SecondsPerMinute = 60;

    /// <summary>The feed of outside cuts (part perimeters), and of holes and etching while theirs are not set.</summary>
    public double? Feedrate { get; set; }

    /// <summary>The feed of inside cuts (cutouts and holes); null uses <see cref="Feedrate"/>.</summary>
    public double? HoleFeedrate { get; set; }

    /// <summary>The feed of scribe and etch moves; null uses <see cref="Feedrate"/>.</summary>
    public double? EtchFeedrate { get; set; }

    /// <summary>The time each pierce takes, in seconds.</summary>
    public double? PierceSeconds { get; set; }

    /// <summary>
    /// <paramref name="rate"/>, a feed in <paramref name="from"/>'s units (inches per minute or
    /// millimeters per second), in <paramref name="to"/>'s: 1 in/min is 25.4/60 mm/s.
    /// </summary>
    public static double ConvertFeed(double rate, UnitSystem from, Units to) => (from, to) switch
    {
        (UnitSystem.Inches, Units.Millimeters) => rate * MillimetersPerInch / SecondsPerMinute,
        (UnitSystem.Millimeters, Units.Inches) => rate * SecondsPerMinute / MillimetersPerInch,
        _ => rate,
    };

    /// <summary>Fields a newer OpenNest wrote, kept so saving here does not drop them.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }

    /// <summary>Whether it sets no rate and carries no field from a newer OpenNest, so it stores as null.</summary>
    [JsonIgnore]
    public bool IsEmpty =>
        Feedrate is null && HoleFeedrate is null && EtchFeedrate is null && PierceSeconds is null
        && (Unknown is null || Unknown.Count == 0);
}
