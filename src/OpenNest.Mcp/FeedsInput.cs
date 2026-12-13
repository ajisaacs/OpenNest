using System.ComponentModel;

namespace OpenNest.Mcp;

/// <summary>
/// Feeds for <c>estimate_nest</c> and <c>estimate_set</c> to time with where the machine has no
/// process rate or rapid speed; each one omitted keeps its built-in default.
/// </summary>
public sealed class FeedsInput
{
    [Description("Outside feed in the nest's or drawings' units (in/min or mm/s); the machine's process rate wins")]
    public double? Feedrate { get; set; }

    [Description("Hole feed in the same units; the machine's process rate wins")]
    public double? HoleFeedrate { get; set; }

    [Description("Etch feed in the same units; the machine's process rate wins")]
    public double? EtchFeedrate { get; set; }

    [Description("Rapid traverse rate in the same units; the machine's rapid speed wins")]
    public double? RapidFeedrate { get; set; }

    [Description("Pierce time in seconds; the machine's process rate wins")]
    public double? PierceSeconds { get; set; }
}
