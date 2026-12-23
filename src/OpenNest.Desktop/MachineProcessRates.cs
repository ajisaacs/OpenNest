using System;
using OpenNest.Data;

namespace OpenNest.Desktop;

/// <summary>
/// Links a machine's thicknesses to the processes (such as amperages) of its post: the kerf,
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
                if (post.ProcessRates(material.Name, thickness.Value, units, key) is { } rates)
                    Apply(thickness, rates);
            }
        }
        return linked;
    }

    private static void Apply(ThicknessConfig thickness, PostProcessRates rates)
    {
        thickness.Kerf = rates.Kerf ?? thickness.Kerf;
        var process = thickness.Process ??= new ProcessConfig();
        process.Feedrate = rates.Feedrate ?? process.Feedrate;
        process.HoleFeedrate = rates.HoleFeedrate ?? process.HoleFeedrate;
        process.PierceSeconds = rates.PierceSeconds ?? process.PierceSeconds;
    }
}
