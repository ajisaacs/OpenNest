using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Data;
using OpenNest.Undo;

namespace OpenNest.Desktop;

/// <summary>
/// Changes the process (such as the amperage) a nest is cut with, and says what no longer fits
/// it. Parts, lead-ins and the plan stay as they are: the control applies the new kerf.
/// </summary>
public static class CutProcessSwitch
{
    /// <summary>The undo step's name.</summary>
    public const string ChangeName = "Process";

    /// <summary>Sets the nest's process as one undoable step; false when it already has it or the step is refused.</summary>
    public static bool Apply(Nest nest, string key, Func<string, ChangeScope> beginChange)
    {
        ArgumentNullException.ThrowIfNull(nest);
        ArgumentNullException.ThrowIfNull(beginChange);
        if (nest.CutProcess == (key ?? "").Trim())
            return false;
        using var change = beginChange(ChangeName);
        nest.CutProcess = key;
        change.MarkChanged();
        var refused = change.IsRefused;
        change.Complete();
        return !refused;
    }

    /// <summary>
    /// What to tell the user about cutting the nest as it is laid out with
    /// <paramref name="rates"/>' kerf: common lines placed for another kerf, and parts closer
    /// together than the kerf is wide. Null when it all fits.
    /// </summary>
    public static string Problem(Nest nest, PostProcessRates rates)
    {
        ArgumentNullException.ThrowIfNull(nest);
        if (rates?.Kerf is not { } kerf)
            return null;

        var problems = new List<string>();
        var plates = nest.Plates.ToList();
        var commonLines = Numbers(plates, plate => plate.CommonLines.Any(group => !group.FitsKerf(kerf)));
        if (commonLines.Length > 0)
            problems.Add($"Plate {commonLines}: the common lines were placed for another kerf than this process's "
                + $"{kerf:0.###}, so the parts would be cut to the wrong size. Place them again before posting.");
        var tight = Numbers(plates, plate => plate.Parts.Count(part => !part.BaseDrawing.IsCutOff) > 1 && plate.PartSpacing < kerf);
        if (tight.Length > 0)
            problems.Add($"Plate {tight}: the part spacing is less than this process's {kerf:0.###} kerf. "
                + "Nest the parts farther apart before posting.");
        return problems.Count == 0 ? null : string.Join("\n\n", problems);
    }

    /// <summary>
    /// What to tell the user when plates hold leads recorded for another cut profile than the one
    /// the nest is now cut with on <paramref name="machine"/>; null when none do.
    /// </summary>
    public static string LeadProblem(Nest nest, MachineConfig machine)
    {
        ArgumentNullException.ThrowIfNull(nest);
        var stale = Numbers(nest.Plates.ToList(), plate => plate.CuttingParameters is { } parameters
            && MachineCuttingDefaults.IsRecorded(parameters)
            && !MachineCuttingDefaults.HasLeadsFor(parameters, machine, nest));
        return stale.Length == 0
            ? null
            : $"Plate {stale}: the lead-ins were placed for another process. "
                + "Plan the cutting again before posting.";
    }

    private static string Numbers(List<Plate> plates, Func<Plate, bool> has) =>
        string.Join(", ", Enumerable.Range(0, plates.Count).Where(i => has(plates[i])).Select(i => i + 1));
}
