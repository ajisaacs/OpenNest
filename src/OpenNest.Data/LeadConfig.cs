namespace OpenNest.Data;

public class LeadConfig
{
    public string Type { get; set; } = "Line";
    public double Length { get; set; }
    public double Angle { get; set; } = 90.0;
    public double Radius { get; set; }

    /// <summary>
    /// The lead's feed, in percent of the cut feed (10-100); null, and left out of the JSON, at
    /// the default 100.
    /// </summary>
    [System.Text.Json.Serialization.JsonIgnore(
        Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public double? FeedPercent { get; set; }

    /// <summary>Fields a newer OpenNest wrote, kept so saving here does not drop them.</summary>
    [System.Text.Json.Serialization.JsonExtensionData]
    public Dictionary<string, System.Text.Json.JsonElement>? Unknown { get; set; }
}
