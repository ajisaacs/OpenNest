using System.Text.Json;
using System.Text.Json.Serialization;
using OpenNest.CNC.CuttingStrategy;

namespace OpenNest.Data;

/// <summary>
/// The Cutting Parameters dialog's settings beyond leads for one thickness: lead-in angle
/// rounding, tabs and pierce. Lengths are in the machine's units. A thickness without them
/// (<see cref="ThicknessConfig.Cutting"/> null) takes this PC's last cutting settings.
/// </summary>
public class ThicknessCuttingConfig
{
    public bool RoundLeadInAngles { get; set; }
    public double LeadInAngleIncrement { get; set; } = 5;

    /// <summary>Whether parts are tabbed at all: by the support grid, or by size with <see cref="TabBySize"/>.</summary>
    public bool Tabs { get; set; }

    /// <summary>With <see cref="Tabs"/>, ignore the support grid and tab parts whose narrow side is in the size range.</summary>
    public bool TabBySize { get; set; }

    public double TabSize { get; set; } = 0.03;

    public double TabSizeMinWidth { get; set; }

    /// <summary>The widest part tabbed by size; 0 tabs nothing by size.</summary>
    public double TabSizeMaxWidth { get; set; }

    /// <summary>Whether cutouts the support grid can't hold level have their slugs sliced; written only when on.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool SliceTippingSlugs { get; set; }

    /// <summary>What Plan Cutting etches in each part's label box; written only when not off.</summary>
    [JsonConverter(typeof(JsonStringEnumConverter))]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public PartLabelMode LabelMode { get; set; }

    /// <summary>
    /// The largest circle a bend group letter is etched in; 0 tries the standard half inch
    /// (12 mm) first. Written only when set.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double BendLabelHeight { get; set; }

    /// <summary>Whether Plan Cutting's plates etch the grain on their drops; written only when on.</summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool EtchGrainMarks { get; set; }

    /// <summary>
    /// Read only: the old on/off part label option, which meant the number with its bend
    /// groups. Never written; files saved with it load as <see cref="PartLabelMode.PartNumberAndBendGroups"/>.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool EtchPartLabels { get; set; }

    /// <summary>
    /// <see cref="LabelMode"/>, or the full label when only the old on/off option is set. A number
    /// that names no mode (the reader accepts numbers) loads as the old option, so as Off without it.
    /// </summary>
    [JsonIgnore]
    public PartLabelMode ResolvedLabelMode =>
        LabelMode != PartLabelMode.Off && System.Enum.IsDefined(LabelMode) ? LabelMode
        : EtchPartLabels ? PartLabelMode.PartNumberAndBendGroups
        : PartLabelMode.Off;

    /// <summary>
    /// The estimated temperature rise, in °C, above which Plan Cutting's order does not start the
    /// next part or grid line (docs/plate-heat-map.md#sequencing); 0 orders by travel alone.
    /// Written only when set.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public double HeatStartLimit { get; set; }

    /// <summary>
    /// Rapids longer than this, in the machine's units, get the safety head raise
    /// (CuttingParameters.LongRapidRaiseDistance); 0 turns it off. Null, as saved before the
    /// setting existed, means 12 in.
    /// </summary>
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    public double? LongRapidRaiseDistance { get; set; }

    public double PierceClearance { get; set; } = 0.0625;

    /// <summary>The pierce zone's diameter; 0 turns it off.</summary>
    public double PierceDiameter { get; set; }

    /// <summary>Fields a newer OpenNest wrote, kept so saving here does not drop them.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }
}
