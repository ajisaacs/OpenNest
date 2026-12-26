using System;
using OpenNest.Data;

namespace OpenNest.Desktop;

/// <summary>
/// Links a machine's thicknesses to the processes (such as amperages) of its post, or to its own
/// cut profiles (<see cref="MachineCutProfiles"/>): the kerf,
/// feeds and pierce time come from the process the nest is cut with, so they are kept once, in
/// the post's settings, and changing the process changes them all. A value the process leaves to
/// the control stays the machine's.
/// </summary>
public static class MachineProcessRates
{
    /// <summary>
    /// A copy of <paramref name="machine"/> for reading <paramref name="nest"/>'s settings from:
    /// the nest's material and thickness with its own process, every other with the post's
    /// default. The machine itself when it or <paramref name="post"/> is null. Never save the
    /// copy: its rates belong to the post.
    /// </summary>
    public static MachineConfig Link(MachineConfig machine, Nest nest, IPostProcessChoices post)
    {
        ArgumentNullException.ThrowIfNull(nest);
        if (machine == null || post == null)
            return machine;

        var linked = machine.Copy(machine.Name);
        linked.Id = machine.Id;
        var own = MachineCuttingDefaults.Find(linked, nest);
        var units = machine.Units == UnitSystem.Millimeters ? Units.Millimeters : Units.Inches;
        foreach (var material in linked.Materials)
        {
            foreach (var thickness in material.Thicknesses)
            {
                var key = ReferenceEquals(thickness, own) ? nest.CutProcess : "";
                if (post is MachineCutProfiles)
                    MachineCutProfiles.ApplyRates(thickness, key);
                else if (Rates(post, material.Name, thickness, key, units) is { } rates)
                    Apply(thickness, rates);
            }
        }
        return linked;
    }

    /// <summary>
    /// The rates <paramref name="post"/> gives <paramref name="nest"/>'s own thickness on
    /// <paramref name="machine"/>, in the machine's units; null when either is missing, the
    /// machine has no settings for the nest, or the process gives none.
    /// </summary>
    public static PostProcessRates? NestRates(
        MachineConfig machine, Nest nest, IPostProcessChoices post)
    {
        ArgumentNullException.ThrowIfNull(nest);
        if (machine == null || post == null)
            return null;
        if (MachineCuttingDefaults.Find(machine, nest) is not { } own)
            return null;
        var units = machine.Units == UnitSystem.Millimeters ? Units.Millimeters : Units.Inches;
        return Rates(post, nest.Material?.Name, own, nest.CutProcess, units);
    }

    // Machine profiles belong to this grade's thickness, not to the first grade's.
    private static PostProcessRates? Rates(
        IPostProcessChoices post,
        string? material,
        ThicknessConfig thickness,
        string? key,
        Units units) =>
        post is MachineCutProfiles profiles
            ? profiles.Rates(thickness, key, units)
            : post.ProcessRates(material ?? "", thickness.Value, units, key ?? "");

    private static void Apply(ThicknessConfig thickness, PostProcessRates rates)
    {
        thickness.Kerf = rates.Kerf ?? thickness.Kerf;
        var process = thickness.Process ??= new ProcessConfig();
        process.Feedrate = rates.Feedrate ?? process.Feedrate;
        process.HoleFeedrate = rates.HoleFeedrate ?? process.HoleFeedrate;
        process.PierceSeconds = rates.PierceSeconds ?? process.PierceSeconds;
    }
}
