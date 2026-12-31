using System.Text.Json;
using System.Text.Json.Serialization;
using OpenNest.Estimating;
using OpenNest.Math;

namespace OpenNest.Data;

public class MachineConfig
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public int SchemaVersion { get; set; } = 1;
    public string Name { get; set; } = "";
    public MachineType Type { get; set; } = MachineType.Laser;
    public UnitSystem Units { get; set; } = UnitSystem.Inches;
    public List<MaterialConfig> Materials { get; set; } = new();

    /// <summary>Acceleration limits; null until entered, when <see cref="GetMotionOrPlaceholder"/> stands in.</summary>
    public MotionConfig? Motion { get; set; }

    /// <summary>
    /// The machine's rapid speed for cut-time estimates, in inches per minute on an inch machine and
    /// millimeters per second on a metric one; null (not set) falls back to each PC's cut-time settings.
    /// </summary>
    public double? RapidFeedrate { get; set; }

    /// <summary>
    /// Seconds one head raise adds to a rapid, the raise and the lowering together, for cut-time
    /// estimates and the heat-aware part order; null (not set) adds none.
    /// </summary>
    public double? HeadRaiseSeconds { get; set; }

    /// <summary>
    /// Whether the head can follow the tread of tread plate lying tread side up; null (not set)
    /// reads as no, and posting such a nest warns.
    /// </summary>
    public bool? CutsTreadUp { get; set; }

    /// <summary>
    /// The support grid nests assigned this machine rest on; null until saved from
    /// Nest &gt; Support Grid, when the legacy shared support-grid.json stands in.
    /// </summary>
    public SupportGridSettings? SupportGrid { get; set; }

    /// <summary>
    /// The edge-clamp rail new nests assigned this machine receive, in <see cref="Units"/>; null
    /// until set (the machine then gives nests no clamps).
    /// </summary>
    public MachineClamps? Clamps { get; set; }

    /// <summary>
    /// The type name of the post processor that writes this machine's programs, e.g.
    /// <c>OpenNest.Posts.CincinnatiCIFiber.CIFiberPostProcessor</c>: the key its shared settings
    /// use, so renaming a post's display name keeps the pick. Null until one is picked.
    /// </summary>
    public string? PostProcessor { get; set; }

    /// <summary>
    /// How the table is fed, for the machine idle in cost estimates: two pallets with a shuttle
    /// (the default) or a single table with no pallet changer. A missing or unknown value reads as
    /// <see cref="MachineTableType.TwoPallet"/>.
    /// </summary>
    [JsonIgnore]
    public MachineTableType TableType
    {
        get => TableTypeValue is { ValueKind: JsonValueKind.String } value
            && Enum.TryParse<MachineTableType>(value.GetString(), ignoreCase: true, out var table)
            && Enum.IsDefined(table)
            && !int.TryParse(value.GetString(), out _)
                ? table
                : MachineTableType.TwoPallet;
        // Two pallets on a machine that never stored a table stays unwritten; once one is stored it
        // is written out, so the shared settings' replace guard never sees the field dropped.
        set => TableTypeValue = value == MachineTableType.TwoPallet && TableTypeValue is null
            ? null
            : JsonSerializer.SerializeToElement(JsonNamingPolicy.CamelCase.ConvertName(value.ToString()));
    }

    // The stored value as read: absent until a table type is set, so older machine files stay as
    // they are, and kept as given when it is a newer OpenNest's table type this version does not know.
    [JsonInclude]
    [JsonPropertyName("tableType")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    private JsonElement? TableTypeValue { get; set; }

    public MotionConfig GetMotionOrPlaceholder() => Motion ?? MotionConfig.Placeholder(Units);

    /// <summary>
    /// A separate machine with every setting of this one, fields a newer OpenNest wrote included,
    /// under a new id and <paramref name="name"/>. Nothing is shared with this machine, so editing
    /// the copy leaves it as it is.
    /// </summary>
    public MachineConfig Copy(string name)
    {
        var json = JsonSerializer.Serialize(this, LocalJsonProvider.JsonOptions);
        var copy = JsonSerializer.Deserialize<MachineConfig>(json, LocalJsonProvider.JsonOptions)!;
        copy.Id = Guid.NewGuid();
        copy.Name = name;
        return copy;
    }

    /// <summary>
    /// The name for a copy of a machine named <paramref name="name"/>: "<c>name</c> (copy)", or
    /// "(copy 2)", "(copy 3)" and on when an existing machine already has that name (compared as
    /// <see cref="SharedListNames.Key"/> does).
    /// </summary>
    public static string CopyName(string name, IEnumerable<string> existingNames)
    {
        var taken = existingNames.Select(SharedListNames.Key).ToHashSet();
        var baseName = string.IsNullOrWhiteSpace(name) ? "Machine" : name.Trim();
        var candidate = $"{baseName} (copy)";
        for (var n = 2; taken.Contains(SharedListNames.Key(candidate)); n++)
            candidate = $"{baseName} (copy {n})";
        return candidate;
    }

    /// <summary>The machine's clamps in its units; off, at the default clamp size, when it has none.</summary>
    public ClampSettings GetClampSettings() =>
        Clamps?.ToSettings(Units) ?? ClampSettings.FromRail(null, MachineClamps.UnitsOf(Units), enabled: false);

    public ThicknessConfig? GetParameters(string material, double thickness) =>
        GetParameters(material, null, thickness);

    public ThicknessConfig? GetParameters(string material, string? grade, double thickness)
    {
        var mat = grade is null ? GetMaterial(material) : GetMaterial(material, grade);
        return mat?.Thicknesses.FirstOrDefault(t => t.Value.IsEqualTo(thickness));
    }

    /// <summary>
    /// Returns the first material matching <paramref name="name"/>, regardless of
    /// grade. Use <see cref="GetMaterial(string, string)"/> when the material may
    /// have more than one grade on file.
    /// </summary>
    public MaterialConfig? GetMaterial(string name) =>
        Materials.FirstOrDefault(m => SharedListNames.Key(m.Name) == SharedListNames.Key(name));

    public MaterialConfig? GetMaterial(string name, string grade) =>
        Materials.FirstOrDefault(m =>
            SharedListNames.Key(m.Name) == SharedListNames.Key(name)
            && SharedListNames.Key(m.Grade) == SharedListNames.Key(grade)
        );

    /// <summary>
    /// Returns every grade on file for the given material name.
    /// </summary>
    public IEnumerable<MaterialConfig> GetGrades(string name) =>
        Materials.Where(m => SharedListNames.Key(m.Name) == SharedListNames.Key(name));

    /// <summary>Fields a newer OpenNest wrote, kept so saving here does not drop them.</summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Unknown { get; set; }
}
