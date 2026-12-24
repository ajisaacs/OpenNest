using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Desktop;
using OpenNest.Diagnostics;
using OpenNest.Engine.CuttingPlanning;

namespace OpenNest.Forms;

/// <summary>
/// What Plan Cutting tells the operator about a cutting plan, shared by both desktops: the
/// running phase, the headline for a whole proposal, one line per planned plate, why a plate is
/// blocked and what fixes it.
/// </summary>
public static class CuttingPlanText
{
    /// <summary>The hint shown under a headline while the plan lists issues.</summary>
    public const string SelectIssueHint = "Select an issue below to see it on the plate.";

    /// <summary>How long a plan has run: "12s", or "3m 05s" from a minute on.</summary>
    public static string FormatElapsed(TimeSpan elapsed) => elapsed.TotalMinutes >= 1
        ? $"{(int)elapsed.TotalMinutes}m {elapsed.Seconds:00}s"
        : $"{elapsed.Seconds}s";

    /// <summary>What the planner is doing, in the running headline.</summary>
    public static string PhaseText(CuttingPlanPhase phase) => phase switch
    {
        CuttingPlanPhase.Reordering => "finding a part order",
        CuttingPlanPhase.KeepingOrder => "keeping the current order",
        CuttingPlanPhase.SafestRoute => "finding the safest route",
        CuttingPlanPhase.CheckingOverlap => "checking for overlaps",
        _ => phase.ToString(),
    };

    /// <summary>The running headline for one progress report.</summary>
    public static string Planning(CuttingPlanProgress progress, int plateCount) =>
        (plateCount > 1 ? $"Planning plate {progress.PlateNumber}: " : "Planning: ")
        + PhaseText(progress.Phase) + "…";

    /// <summary>"1 part", "2 parts".</summary>
    public static string Count(int count, string noun) =>
        $"{count} {noun}{(count == 1 ? string.Empty : "s")}";

    /// <summary>
    /// One headline for a whole proposal: ready, unverified (accept to apply), blocked or canceled.
    /// The detail is the issue hint when the plan lists issues, else null.
    /// </summary>
    public static (CuttingPlanTone Tone, string Text, string Detail) Headline(
        CuttingPlanProposal proposal, int plateCount, int issueCount)
    {
        var hint = issueCount > 0 ? SelectIssueHint : null;
        if (proposal.IsCanceled)
            return (CuttingPlanTone.Neutral, "Planning canceled. Nothing changed.", null);
        if (proposal.CanApply)
        {
            var ready = plateCount > 1
                ? $"Ready to apply to {Count(plateCount, "plate")}."
                : "Ready to apply.";
            return (CuttingPlanTone.Good, ready, null);
        }
        if (proposal.RequiresWarningAcceptance)
            return (CuttingPlanTone.Warning,
                $"Unverified plan: review {Count(issueCount, "issue")}, then accept it to apply.",
                hint);
        var blocked = proposal.Plates.Count(p => !p.CanApplyWithWarnings);
        return (CuttingPlanTone.Bad, plateCount > 1
            ? $"Can't apply: {blocked} of {Count(plateCount, "plate")} blocked."
            : "Can't apply: the plate is blocked.", hint);
    }

    /// <summary>What the operator needs to know about one planned plate, in one line.</summary>
    /// <param name="name">The plate as named on the line ("Plate 2", "Plate 2 (1 of 3)").</param>
    /// <param name="units">The nest's units, for the rapid distance.</param>
    public static string DescribePlate(CuttingPlanPlateResult planned, string name, Units units)
    {
        if (planned.IsReady)
        {
            var order = planned.KeptCurrentOrder ? "current order kept (no better order found)"
                : planned.OrderChanged ? "new part order" : "part order unchanged";
            var rapid = planned.Result.RapidDistance.ToString("0.#", CultureInfo.CurrentCulture);
            return $"{name}: {Count(planned.PartCount, "part")}, {order}, "
                + $"{rapid} {UnitsHelper.GetShortString(units)} of rapids."
                + RaiseNotes(planned.Result);
        }
        if (planned.CanApplyWithWarnings)
            return $"{name}: UNVERIFIED. Check its lead-ins and cut order before applying.";
        return $"{name}: blocked — {BlockReason(planned, units)}.";
    }

    // The rapids a ready plate makes with the head raised, each kind in its own sentence.
    private static string RaiseNotes(CuttingPlanResult result)
    {
        var notes = "";
        if (result.HeadRaises != 0)
            notes += $" {Count(result.HeadRaises, "rapid")} must raise the head over cut parts"
                + " (listed below).";
        if (result.HeatRaises != 0)
            notes += $" {Count(result.HeatRaises, "rapid")}"
                + $" {(result.HeatRaises == 1 ? "raises" : "raise")}"
                + " the head to jump to a cooler area (listed below).";
        if (result.LongRapidRaises != 0)
            notes += $" {Count(result.LongRapidRaises, "long rapid")}"
                + $" {(result.LongRapidRaises == 1 ? "takes" : "take")} the safety head raise.";
        return notes;
    }

    /// <summary>Why a plate cannot be applied, in a few words.</summary>
    public static string BlockReason(CuttingPlanPlateResult plate, Units units)
    {
        if (plate.Overlap is { } overlap && overlap.Pairs.Count > 0)
            return "parts overlap";
        if (plate.IsRouteReady)
            return "the overlap check could not finish";
        if (HasMissingLeadIn(plate))
            return "missing or zero-length lead-in";
        if (OpenDrawings(plate, units) is { Count: > 0 } open)
            return open.Count == 1
                ? $"the outline of {open[0].Name} is open"
                : $"the outlines of {open[0].Name} and {Count(open.Count - 1, "more drawing")} are open";
        return plate.Result.Status switch
        {
            CuttingPlanStatus.Ready => "the plan could not be verified",
            CuttingPlanStatus.ConstraintConflict => "the required cut order conflicts",
            CuttingPlanStatus.UnsupportedGeometry => "unsupported geometry",
            CuttingPlanStatus.InvalidInput => "invalid input",
            CuttingPlanStatus.NoSolutionWithinBudget => "no plan found within the search limit",
            CuttingPlanStatus.Canceled => "canceled",
            var status => status.ToString(),
        };
    }

    /// <summary>
    /// The fix for a blocked plate's main problem, or null when there is no simple one.
    /// </summary>
    public static string Remedy(CuttingPlanPlateResult plate, Units units)
    {
        if (plate.CanApplyWithWarnings)
            return null;
        if (plate.Overlap is { } overlap && overlap.Pairs.Count > 0)
            return "Move the overlapping parts apart, then Replan.";
        if (!plate.IsRouteReady && HasMissingLeadIn(plate))
            return "In Leads & Tabs, choose a lead-in with a nonzero length (or unlock the part),"
                + " then Replan.";
        if (OpenDrawings(plate, units) is { Count: > 0 } open)
            return open.Any(drawing => CanFix(drawing, units))
                ? $"Choose {OutlineGapText.FixCommand} to close the gap."
                : "The gap is too wide to close here. Fix the drawing in CAD.";
        if (plate.SearchLimitReached)
            return "Raise Cut planning effort in Tools > Options to search further, then Replan;"
                + " it may still find no plan.";
        return null;
    }

    /// <summary>
    /// The drawings whose open outlines block <paramref name="plate"/>, each once; none when the plate
    /// is not blocked by its geometry.
    /// </summary>
    public static IReadOnlyList<Drawing> OpenDrawings(CuttingPlanPlateResult plate, Units units)
    {
        if (plate.CanApplyWithWarnings || plate.Result.Status != CuttingPlanStatus.UnsupportedGeometry)
            return [];
        return plate.Plate.Parts.Select(part => part.BaseDrawing)
            .Distinct<Drawing>(ReferenceEqualityComparer.Instance)
            .Where(drawing => OutlineGaps.Find(drawing, units).Count > 0)
            .ToList();
    }

    /// <summary>The drawings Fix Drawing can repair for <paramref name="proposal"/>, each once.</summary>
    public static IReadOnlyList<Drawing> FixableDrawings(CuttingPlanProposal proposal, Units units) =>
        proposal.Plates.SelectMany(plate => OpenDrawings(plate, units))
            .Distinct<Drawing>(ReferenceEqualityComparer.Instance)
            .Where(drawing => CanFix(drawing, units))
            .ToList();

    private static bool CanFix(Drawing drawing, Units units) =>
        OutlineGaps.Find(drawing, units).Any(gap => gap.CanFix);

    private static bool HasMissingLeadIn(CuttingPlanPlateResult plate) =>
        plate.Result.Findings.Any(f => f.Kind == PostVerificationKind.MissingLeadIn);

    /// <summary>
    /// The cutting settings in one line, beside Plan Cutting's Leads &amp; Tabs button: each
    /// contour type's lead-in and how parts are tabbed.
    /// </summary>
    public static string Settings(CuttingParameters parameters) =>
        $"Outside: {DescribeLeadIn(parameters.ExternalLeadIn)} · "
        + $"Holes: {DescribeLeadIn(parameters.InternalLeadIn)} · "
        + $"Tabs: {DescribeTabs(parameters)}";

    private static string DescribeTabs(CuttingParameters parameters) =>
        !parameters.SupportTabs ? "off" : parameters.TabBySize ? "by size" : "support grid";

    /// <summary>A lead-in's type in lower case words ("line arc"); "none" for no lead-in.</summary>
    public static string DescribeLeadIn(LeadIn leadIn) => leadIn switch
    {
        LineLeadIn => "line",
        ArcLeadIn => "arc",
        LineArcLeadIn => "line arc",
        CleanHoleLeadIn => "clean hole",
        LineLineLeadIn => "line line",
        _ => "none",
    };
}

/// <summary>How a Plan Cutting headline is colored.</summary>
public enum CuttingPlanTone
{
    Neutral,
    Good,
    Warning,
    Bad,
}
