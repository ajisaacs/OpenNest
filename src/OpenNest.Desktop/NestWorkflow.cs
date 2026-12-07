using System;
using System.Collections.Generic;
using System.Linq;

namespace OpenNest.Desktop;

/// <summary>The steps a nest goes through from parts to cut sheets, in order.</summary>
public enum NestWorkflowStepKind
{
    /// <summary>Every required part is on a plate.</summary>
    Nest,

    /// <summary>Plan Cutting's plan matches every plate with parts.</summary>
    Plan,

    /// <summary>Every plate with parts was posted and has not changed since.</summary>
    Post,

    /// <summary>The nest's status is To Be Cut (or later).</summary>
    ToBeCut,

    /// <summary>The nest's status is Has Been Cut.</summary>
    HasBeenCut,
}

/// <summary>
/// One row of <see cref="NestWorkflow"/>: how much of a step is done (<see cref="Done"/> of
/// <see cref="Total"/>), the wording both desktop apps show and whether it needs attention (a
/// plan or post that no longer matches its plate).
/// </summary>
public sealed record NestWorkflowStep(NestWorkflowStepKind Kind, string Title, int Done, int Total,
    bool NeedsAttention, string ToolTip)
{
    /// <summary>0 to 100; a step with nothing to do reads 0.</summary>
    public int Percent => Total <= 0 ? 0 : (int)System.Math.Floor(100.0 * System.Math.Min(Done, Total) / Total);

    /// <summary>True when every unit of the step is done.</summary>
    public bool IsComplete => Total > 0 && Done >= Total;
}

/// <summary>
/// A nest's progress through the shop workflow: nest all parts, plan cut paths, post files,
/// then the To Be Cut and Has Been Cut statuses. Nesting counts required parts, planning and
/// posting count plates with parts (each layout once, whatever its sheet quantity), and the
/// statuses read <see cref="Nest.Status"/>.
/// </summary>
public static class NestWorkflow
{
    /// <summary>The steps of <paramref name="nest"/>, in workflow order.</summary>
    public static IReadOnlyList<NestWorkflowStep> Of(Nest nest)
    {
        ArgumentNullException.ThrowIfNull(nest);
        var plates = PlatesWithParts(nest);
        return
        [
            NestStep(nest),
            PlanStep(plates),
            PostStep(plates),
            StatusStep(nest.Status, NestStatus.ToBeCut, NestWorkflowStepKind.ToBeCut,
                "Change status to To Be Cut"),
            StatusStep(nest.Status, NestStatus.HasBeenCut, NestWorkflowStepKind.HasBeenCut,
                "Change status to Has Been Cut"),
        ];
    }

    /// <summary>
    /// Records that <paramref name="nest"/> was just posted: every plate with parts remembers its
    /// layout (<see cref="Plate.PostedLayout"/>) and counts as posted until it changes. Posting is
    /// not an undoable edit, so callers record nothing; the stamps are saved with the nest.
    /// </summary>
    /// <returns>Whether any stamp changed, so the nest needs saving.</returns>
    public static bool MarkPosted(Nest nest)
    {
        ArgumentNullException.ThrowIfNull(nest);
        var changed = false;
        foreach (var plate in PlatesWithParts(nest))
        {
            var layout = CNC.CuttingPlanning.CuttingPlanStamp.FingerprintOf(plate);
            if (string.Equals(plate.PostedLayout, layout, StringComparison.Ordinal))
                continue;
            plate.PostedLayout = layout;
            changed = true;
        }
        return changed;
    }

    private static List<Plate> PlatesWithParts(Nest nest) =>
        nest.Plates.Where(plate => plate.Parts.Any(part => part?.BaseDrawing is { IsCutOff: false })).ToList();

    private static NestWorkflowStep NestStep(Nest nest)
    {
        var drawings = nest.Drawings.Where(drawing => !drawing.IsCutOff && drawing.Quantity.Required > 0).ToList();
        var required = drawings.Sum(drawing => drawing.Quantity.Required);
        var nested = drawings.Sum(drawing => System.Math.Min(drawing.Quantity.Nested, drawing.Quantity.Required));
        var shortDrawings = drawings.Count(drawing => drawing.Quantity.Remaining > 0);
        var tip = required == 0
            ? "No drawing has a required quantity."
            : shortDrawings == 0
                ? $"All {required} required {Plural(required, "part", "parts")} are nested."
                : $"{nested} of {required} required parts are nested; "
                    + $"{shortDrawings} {Plural(shortDrawings, "drawing is", "drawings are")} short.";
        return new(NestWorkflowStepKind.Nest, "Nest all parts", nested, required, false, tip);
    }

    private static NestWorkflowStep PlanStep(List<Plate> plates)
    {
        var statuses = plates.Select(PlatePlanStatus.Of).ToList();
        var planned = statuses.Count(status => status.State is PlatePlanState.Ready or PlatePlanState.Unverified);
        var outOfDate = statuses.Count(status => status.State == PlatePlanState.OutOfDate);
        var unverified = statuses.Count(status => status.State == PlatePlanState.Unverified);
        var tip = plates.Count == 0
            ? "No plate has parts to plan."
            : $"{planned} of {plates.Count} {Plural(plates.Count, "plate is", "plates are")} planned.";
        if (unverified > 0)
            tip += $" {unverified} {Plural(unverified, "plan is", "plans are")} unverified: review before posting.";
        if (outOfDate > 0)
            tip += $" {outOfDate} {Plural(outOfDate, "plan is", "plans are")} out of date: run Plan Cutting again.";
        return new(NestWorkflowStepKind.Plan, "Plan cut paths", planned, plates.Count, outOfDate > 0, tip);
    }

    private static NestWorkflowStep PostStep(List<Plate> plates)
    {
        var posted = plates.Count(plate => plate.IsPosted);
        var changed = plates.Count(plate => plate.PostedLayout != null && !plate.IsPosted);
        var tip = plates.Count == 0
            ? "No plate has parts to post."
            : $"{posted} of {plates.Count} {Plural(plates.Count, "plate was", "plates were")} posted.";
        if (changed > 0)
            tip += $" {changed} {Plural(changed, "plate has", "plates have")} changed since posting: post again.";
        return new(NestWorkflowStepKind.Post, "Post files", posted, plates.Count, changed > 0, tip);
    }

    private static NestWorkflowStep StatusStep(NestStatus status, NestStatus target, NestWorkflowStepKind kind, string title)
    {
        var order = Array.IndexOf(NestStatuses.WorkflowOrder, status);
        var done = order >= Array.IndexOf(NestStatuses.WorkflowOrder, target);
        var tip = $"The nest's status is {NestStatuses.DisplayName(status)}. Click to edit Nest Info.";
        return new(kind, title, done ? 1 : 0, 1, false, tip);
    }

    private static string Plural(int count, string one, string many) => count == 1 ? one : many;
}
