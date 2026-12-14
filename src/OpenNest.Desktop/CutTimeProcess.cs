using System;
using OpenNest.Data;

namespace OpenNest.Desktop;

/// <summary>
/// The process rates a nest's machine keeps for its material and thickness
/// (<see cref="ThicknessConfig.Process"/>), converted to the nest's units, as Calculate
/// Cut Time, the simulators, the cost estimate and the nest report use them. A rate that is set wins over this PC's saved
/// cut-time value; an unset one leaves the saved value. The rates are never saved as this PC's
/// values: they belong to the thickness, so one thick nest does not change every other's times.
/// Feeds are clamped to the cut-time boxes' range (<see cref="CutTimeEntry.MinimumRate"/> to
/// <see cref="CutTimeEntry.MaximumRate"/>) after conversion and pierce to
/// <see cref="CutTimeEntry.ProcessMaximumPierce"/>, so Calculate Cut Time, the simulators, Plan Cutting and
/// the nest report time a nest with the same values.
/// </summary>
public sealed class CutTimeProcess
{
    private CutTimeProcess(string machineName, string job, ProcessConfig process, UnitSystem from, Units units)
    {
        MachineName = machineName;
        Job = job;
        Units = units;
        Feedrate = Convert(process.Feedrate, from, units);
        HoleFeedrate = Convert(process.HoleFeedrate, from, units);
        EtchFeedrate = Convert(process.EtchFeedrate, from, units);
        PierceSeconds = process.PierceSeconds is double pierce && pierce >= 0 && double.IsFinite(pierce)
            ? System.Math.Min(pierce, (double)CutTimeEntry.ProcessMaximumPierce)
            : null;
    }

    /// <summary>The machine the rates come from.</summary>
    public string MachineName { get; }

    /// <summary>The material, grade and thickness the rates are for, as "Mild Steel A36 0.25 in".</summary>
    public string Job { get; }

    /// <summary>The nest's units, which the feeds are in.</summary>
    public Units Units { get; }

    /// <summary>The outside feed, or null when the thickness sets none.</summary>
    public double? Feedrate { get; }

    /// <summary>The hole feed the thickness sets, or null.</summary>
    public double? HoleFeedrate { get; }

    /// <summary>The etch feed the thickness sets, or null.</summary>
    public double? EtchFeedrate { get; }

    /// <summary>The pierce time in seconds, or null when the thickness sets none.</summary>
    public double? PierceSeconds { get; }

    /// <summary>Whether the process sets the outside feed.</summary>
    public bool SuppliesFeed => Feedrate != null;

    /// <summary>Whether the process sets the hole feed: its own, or the thickness's feed in its place.</summary>
    public bool SuppliesHoleFeed => HoleFeedrate != null || Feedrate != null;

    /// <summary>Whether the process sets the pierce time.</summary>
    public bool SuppliesPierce => PierceSeconds != null;

    /// <summary>The note the cut-time windows show while these rates are in use.</summary>
    public string Note => $"Process rates from {MachineName} for {Job}";

    /// <summary>
    /// The process rates <paramref name="machine"/> (the nest's machine) keeps for the nest's
    /// material and thickness (<see cref="MachineCuttingDefaults.Find(MachineConfig, Nest)"/>),
    /// in the nest's units, or null when it sets none.
    /// </summary>
    public static CutTimeProcess For(MachineConfig machine, Nest nest)
    {
        if (nest == null || machine == null)
            return null;
        if (MachineCuttingDefaults.Find(machine, nest)?.Process is not { } process)
            return null;
        var job = $"{nest.Material.Name}{(string.IsNullOrWhiteSpace(nest.Material.Grade) ? "" : " " + nest.Material.Grade)} "
            + $"{nest.Thickness:0.####} {(nest.Units == Units.Millimeters ? "mm" : "in")}";
        var rates = new CutTimeProcess(machine.Name, job, process, machine.Units, nest.Units);
        return rates.Feedrate == null && rates.HoleFeedrate == null && rates.EtchFeedrate == null
            && rates.PierceSeconds == null
            ? null
            : rates;
    }

    /// <summary>
    /// <paramref name="parameters"/> (this PC's values, in <see cref="Units"/>) with every rate
    /// the process sets: feed, hole feed (the process feed when it sets no hole feed), etch feed
    /// and pierce time. Rapid, acceleration, head raise time and the etch choice stay as they are.
    /// </summary>
    public CutParameters Apply(CutParameters parameters)
    {
        ArgumentNullException.ThrowIfNull(parameters);
        return new CutParameters
        {
            Feedrate = Feedrate ?? parameters.Feedrate,
            HoleFeedrate = HoleFeedrate ?? Feedrate ?? parameters.HoleFeedrate,
            EtchFeedrate = EtchFeedrate ?? parameters.EtchFeedrate,
            RapidTravelRate = parameters.RapidTravelRate,
            PierceTime = PierceSeconds is { } pierce ? TimeSpan.FromSeconds(pierce) : parameters.PierceTime,
            LeadInLength = parameters.LeadInLength,
            PostProcessor = parameters.PostProcessor,
            Units = parameters.Units,
            Motion = parameters.Motion,
            HeadRaiseTime = parameters.HeadRaiseTime,
            SkipScribe = parameters.SkipScribe,
        };
    }

    /// <summary>
    /// A machine's <paramref name="rate"/> in the nest's units, held to the cut-time boxes' range,
    /// or null when it is not set (or not a positive number).
    /// </summary>
    internal static double? Convert(double? rate, UnitSystem from, Units to) =>
        rate is double value && value > 0 && double.IsFinite(value)
            ? System.Math.Clamp(ProcessConfig.ConvertFeed(value, from, to),
                (double)CutTimeEntry.MinimumRate, (double)CutTimeEntry.MaximumRate)
            : null;
}
