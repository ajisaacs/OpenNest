using System;
using System.Linq;

namespace OpenNest.Desktop;

/// <summary>Whether Plan Cutting's result still describes a plate.</summary>
public enum PlatePlanState
{
    /// <summary>No plan applied, or none of its lead-ins are left (cleared, or no parts).</summary>
    NotPlanned,

    /// <summary>A verified plan was applied and the layout has not changed since.</summary>
    Ready,

    /// <summary>A best-effort plan was accepted with warnings and the layout has not changed since.</summary>
    Unverified,

    /// <summary>A plan was applied, then parts or cut-offs changed: replan before posting.</summary>
    OutOfDate,
}

/// <summary>
/// A plate's cutting-plan status, derived from the stamp Plan Cutting's Apply leaves
/// (<see cref="Plate.CuttingPlan"/>) and the plate as it stands, with the wording both desktop
/// apps show: <see cref="Text"/> for the status bar, <see cref="Badge"/> for a plate list row
/// (empty when not planned) and <see cref="ToolTip"/>.
/// </summary>
public sealed record PlatePlanStatus(PlatePlanState State, string Text, string Badge, string ToolTip)
{
    /// <summary>True when the status warns: the plan no longer matches the plate.</summary>
    public bool NeedsAttention => State == PlatePlanState.OutOfDate;

    /// <summary>The status of <paramref name="plate"/>; null reads as not planned.</summary>
    public static PlatePlanStatus Of(Plate plate)
    {
        var parts = plate?.Parts.Where(part => part?.BaseDrawing is { IsCutOff: false }).ToList() ?? [];
        var withLeadIns = parts.Count(part => part.HasManualLeadIns);
        // Clearing every lead-in removes the plan, whatever the stamp says.
        if (plate?.CuttingPlan is not { } stamp || withLeadIns == 0)
            return NotPlanned(parts.Count, withLeadIns);
        if (!stamp.Matches(plate))
            return new(PlatePlanState.OutOfDate, "Plan: out of date", "Out of date",
                "Parts were moved, rotated, added, removed or re-sequenced, lead-ins were removed, or the sheet, "
                + "cut-offs or common lines changed after Plan Cutting. Run Plan Cutting again before posting.");
        return stamp.Verified
            ? new(PlatePlanState.Ready, "Plan: ready", "Planned",
                "Plan Cutting's verified plan matches this plate's layout.")
            : new(PlatePlanState.Unverified, "Plan: unverified", "Unverified",
                "A best-effort plan was accepted with warnings and matches this plate's layout. Review it before posting.");
    }

    private static PlatePlanStatus NotPlanned(int parts, int withLeadIns)
    {
        var tip = withLeadIns == 0
            ? "Plan Cutting has not been applied to this plate."
            : $"{withLeadIns} of {parts} {(parts == 1 ? "part" : "parts")} {(withLeadIns == 1 ? "has" : "have")} lead-ins, "
                + "but Plan Cutting has not been applied to this plate.";
        return new(PlatePlanState.NotPlanned, "Plan: none", string.Empty, tip);
    }
}
