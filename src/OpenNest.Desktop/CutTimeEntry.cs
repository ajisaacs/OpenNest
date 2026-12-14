using System;
using OpenNest.Data;

namespace OpenNest.Desktop;

/// <summary>
/// The cut-time values entered in Calculate Cut Time or the simulator, with the ranges their
/// WinForms boxes take: feeds and rapid from 1 to 9999 per time unit, pierce seconds from 0 to
/// 999 and to 100 in a machine's process rates.
/// </summary>
public static class CutTimeEntry
{
    public const decimal MinimumRate = 1;
    public const decimal MaximumRate = 9999;
    public const decimal ProcessMaximumPierce = 100;
    public const decimal MaximumPierce = 999;

    /// <summary>The longest head raise a machine takes, in seconds.</summary>
    public const double MaximumHeadRaise = 60;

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
    /// <paramref name="machine"/>'s acceleration (null for full speed) and head raise time. Etch has no box:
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
            Motion = Motion(machine, units),
            HeadRaiseTime = HeadRaise(machine),
        };

    /// <summary>The machine a cut-time window times with, marked when its acceleration is a stand-in.</summary>
    public static string MachineText(MachineConfig machine) =>
        machine == null ? "None (full speed)"
        : machine.Motion == null ? $"{machine.Name} (placeholder acceleration)"
        : machine.Name;

    /// <summary>
    /// <paramref name="machine"/>'s acceleration limits (its placeholder without saved ones) in
    /// <paramref name="units"/>, or null for full speed.
    /// </summary>
    public static MotionProfile Motion(MachineConfig machine, Units units) =>
        machine?.GetMotionOrPlaceholder().ToProfile(machine.Units, units);

    /// <summary>
    /// <paramref name="machine"/>'s rapid speed (<see cref="MachineConfig.RapidFeedrate"/>) in
    /// <paramref name="units"/>, held to the rapid box's range, or null when it sets none.
    /// </summary>
    public static double? Rapid(MachineConfig machine, Units units) =>
        machine == null ? null : CutTimeProcess.Convert(machine.RapidFeedrate, machine.Units, units);

    /// <summary>
    /// What <paramref name="machine"/> takes to raise and lower the head for one rapid
    /// (<see cref="MachineConfig.HeadRaiseSeconds"/>), up to <see cref="MaximumHeadRaise"/>, or
    /// null when it sets none.
    /// </summary>
    public static TimeSpan? HeadRaise(MachineConfig machine) =>
        machine?.HeadRaiseSeconds is { } seconds && seconds >= 0 && double.IsFinite(seconds)
            ? TimeSpan.FromSeconds(System.Math.Min(seconds, MaximumHeadRaise))
            : null;
}
