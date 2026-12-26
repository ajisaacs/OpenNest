using System.Text.Json;
using System.Text.Json.Serialization;

namespace OpenNest.Data;

/// <summary>
/// The lead-ins and lead-outs of outside and inside cuts, in the machine's units: a cut profile's
/// own (<see cref="CutProfileConfig.Leads"/>), or a thickness's (<see cref="Of"/>).
/// </summary>
public class LeadSetConfig
{
    public LeadConfig LeadIn { get; set; } = new();
    public LeadConfig LeadOut { get; set; } = new();

    /// <summary>The lead-in of inside cuts (cutouts and holes); null uses <see cref="LeadIn"/>.</summary>
    public LeadConfig? InsideLeadIn { get; set; }

    /// <summary>The lead-out of inside cuts; null uses <see cref="LeadOut"/>.</summary>
    public LeadConfig? InsideLeadOut { get; set; }

    /// <summary>Fields a newer OpenNest wrote, kept so saving here does not drop them.</summary>
    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Unknown { get; set; }

    /// <summary>The leads of <paramref name="thickness"/> itself, sharing its lead objects.</summary>
    public static LeadSetConfig Of(ThicknessConfig thickness)
    {
        ArgumentNullException.ThrowIfNull(thickness);
        return new LeadSetConfig
        {
            LeadIn = thickness.LeadIn,
            LeadOut = thickness.LeadOut,
            InsideLeadIn = thickness.InsideLeadIn,
            InsideLeadOut = thickness.InsideLeadOut,
        };
    }

    /// <summary>Makes these the leads of <paramref name="thickness"/>, sharing the lead objects.</summary>
    public void StoreOn(ThicknessConfig thickness)
    {
        ArgumentNullException.ThrowIfNull(thickness);
        thickness.LeadIn = LeadIn;
        thickness.LeadOut = LeadOut;
        thickness.InsideLeadIn = InsideLeadIn;
        thickness.InsideLeadOut = InsideLeadOut;
    }

    /// <summary>The same leads sharing nothing with these, fields a newer OpenNest wrote included.</summary>
    public LeadSetConfig Copy() =>
        JsonSerializer.Deserialize<LeadSetConfig>(
            JsonSerializer.Serialize(this, LocalJsonProvider.JsonOptions), LocalJsonProvider.JsonOptions)!;
}
