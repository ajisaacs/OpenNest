using System;
using OpenNest.Data;

namespace OpenNest.Desktop;

/// <summary>
/// The cut-time values entered in Calculate Cut Time or the simulator, with the ranges their
/// WinForms boxes take: feeds and rapid from 1 to 9999 per time unit, pierce seconds from 0 to
/// 100 in the dialog and to 999 in the simulator.
/// </summary>
public static class CutTimeEntry
{
    public const decimal MinimumRate = 1;
    public const decimal MaximumRate = 9999;
    public const decimal DialogMaximumPierce = 100;
    public const decimal SimulatorMaximumPierce = 999;

    /// <summary>A value shown in a box from <paramref name="minimum"/> to <paramref name="maximum"/>.</summary>
    public static decimal Clamp(double value, decimal minimum, decimal maximum) =>
        System.Math.Clamp((decimal)value, minimum, maximum);

    /// <summary>
    /// The value a box holds, given <paramref name="shown"/>, the exact value it was filled with:
    /// a box with <paramref name="decimals"/> places shows that value rounded, and may read back
    /// the rounded text (40 mm/s is 94.488 in/min, shown as 94), so while the box still holds
    /// <paramref name="shown"/> or its rounding the exact value is kept; any other value is an edit.
    /// </summary>
    public static decimal Entered(decimal boxValue, decimal shown, int decimals) =>
        boxValue == shown
        || boxValue == System.Math.Round(shown, decimals, MidpointRounding.AwayFromZero)
        || boxValue == System.Math.Round(shown, decimals, MidpointRounding.ToEven)
            ? shown
            : boxValue;

    /// <summary>
    /// The parameters the entered values time with in <paramref name="units"/>, with
    /// <paramref name="machine"/>'s acceleration (null for full speed). Etch has no box:
    /// <paramref name="etchFeed"/> is the nest's process etch feed, or null to etch at the feed.
    /// </summary>
    public static CutParameters Parameters(
        decimal feed, decimal holeFeed, decimal rapid, decimal pierceSeconds, bool skipEtch,
        Units units, MachineConfig machine, double? etchFeed = null) =>
        new()
        {
            Feedrate = (double)feed,
            HoleFeedrate = (double)holeFeed,
            EtchFeedrate = etchFeed,
            RapidTravelRate = (double)rapid,
            PierceTime = TimeSpan.FromSeconds((double)pierceSeconds),
            SkipScribe = skipEtch,
            Units = units,
            Motion = CutTimeMachineChoice.Motion(machine, units),
        };
}
