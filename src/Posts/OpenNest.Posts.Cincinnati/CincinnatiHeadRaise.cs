using OpenNest.CNC;

namespace OpenNest.Posts.Cincinnati;

/// <summary>
/// Chooses the M47 head raise (§3.47) written before the rapid that leaves a feature.
/// </summary>
internal static class CincinnatiHeadRaise
{
    /// <param name="isExterior">True when the feature just cut is a part exterior.</param>
    /// <param name="rapidDistance">Travel to the next pierce, for the Auto M47 mode; null when unknown.</param>
    /// <param name="raised">
    /// True when Plan Cutting marked the rapid to raise the head (<see cref="HeadRaise"/>): it
    /// always gets a raise the operator cannot skip.
    /// </param>
    /// <param name="safety">
    /// True when the mark is a <see cref="HeadRaise.SafetyMarker"/> (a long rapid): it gets the
    /// safety head raise when one is set.
    /// </param>
    /// <returns>The block to write, or null for no head raise.</returns>
    internal static string Line(CincinnatiPostConfig config, bool isExterior, double? rapidDistance,
        bool raised = false, bool safety = false)
    {
        if (safety)
            return SafetyLine(config);
        if (raised)
            return "M47";

        var mode = isExterior ? config.ExteriorM47 : config.InteriorM47;
        return mode switch
        {
            M47Mode.Always => "M47",
            M47Mode.BlockDelete => "/M47",
            M47Mode.Auto => IsLongRapid(config, rapidDistance) ? "M47" : "/M47",
            _ => null,
        };
    }

    /// <summary>
    /// The raise before a rapid Plan Cutting marked as long (<see cref="HeadRaise.SafetyMarker"/>):
    /// the safety head raise, or a plain M47 when no safety distance is set.
    /// </summary>
    internal static string SafetyLine(CincinnatiPostConfig config) =>
        config.SafetyHeadraiseDistance is { } distance ? $"M47 P{distance} (Safety Headraise)" : "M47";

    // Unknown travel, or no threshold configured, always gets the full raise.
    private static bool IsLongRapid(CincinnatiPostConfig config, double? rapidDistance) =>
        config.M47OverrideDistanceThreshold is not { } threshold
        || rapidDistance is not { } distance
        || distance > threshold;
}
