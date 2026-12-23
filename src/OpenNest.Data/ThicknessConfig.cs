using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenNest.Data;

public class ThicknessConfig
{
    public double Value { get; set; }

    /// <summary>Optional display name for the thickness, such as a gauge ("16 ga").</summary>
    public string Name { get; set; } = "";

    public double Kerf { get; set; }
    public string AssistGas { get; set; } = "";

    /// <summary>The lead-in of outside cuts (part perimeters), and of inside cuts while <see cref="InsideLeadIn"/> is null.</summary>
    public LeadConfig LeadIn { get; set; } = new();

    /// <summary>The lead-out of outside cuts, and of inside cuts while <see cref="InsideLeadOut"/> is null.</summary>
    public LeadConfig LeadOut { get; set; } = new();

    /// <summary>The lead-in of inside cuts (cutouts and holes); null uses <see cref="LeadIn"/>.</summary>
    public LeadConfig? InsideLeadIn { get; set; }

    /// <summary>The lead-out of inside cuts; null uses <see cref="LeadOut"/>.</summary>
    public LeadConfig? InsideLeadOut { get; set; }

    public CutOffConfig CutOff { get; set; } = new();
    public List<string> PlateSizes { get; set; } = new();

    /// <summary>The part spacing of nests in this thickness; null keeps the nest defaults'.</summary>
    public double? PartSpacing { get; set; }

    /// <summary>The edge spacing of nests in this thickness; null keeps the nest defaults'.</summary>
    public EdgeSpacingConfig? EdgeSpacing { get; set; }

    /// <summary>
    /// Lead-in angle rounding, tabs and pierce for this thickness; null takes this PC's last
    /// cutting settings.
    /// </summary>
    public ThicknessCuttingConfig? Cutting { get; set; }

    /// <summary>
    /// Feeds and pierce time for cut-time estimates in this thickness, in the machine's units;
    /// null uses this PC's cut-time settings. Kept apart from <see cref="Cutting"/>, which the
    /// Cutting Parameters dialog rebuilds on each save.
    /// </summary>
    public ProcessConfig? Process { get; set; }

    /// <summary>
    /// The ways a laser cuts this thickness (lens, nozzle, gas), the default first; a nest picks
    /// one (<see cref="MachineCutProfiles"/>). Null or empty when there is one way, set by the
    /// values above.
    /// </summary>
    public List<CutProfileConfig>? Profiles { get; set; }

    /// <summary>Fields a newer OpenNest wrote, kept so saving here does not drop them.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}
