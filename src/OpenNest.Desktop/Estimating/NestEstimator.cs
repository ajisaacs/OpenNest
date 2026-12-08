using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Data;
using OpenNest.Engine.CuttingPlanning;
using OpenNest.Estimating;
using OpenNest.IO;

namespace OpenNest.Desktop.Estimating;

/// <summary>
/// Times a nest per plate and per drawing for a cost estimate, with no money: machine time by
/// kind and each drawing's share of the sheets. A plate without a current cutting plan is
/// planned headless on an in-memory copy of the nest (<see cref="NestSnapshot"/>), as MCP
/// <c>plan_cutting</c> and <c>apply_cutting_plan</c> plan, so the user's nest is never changed or
/// stamped. See docs/nest-estimates.md.
/// </summary>
public static class NestEstimator
{
    /// <summary>Estimates <paramref name="nest"/>; runs on the caller's thread.</summary>
    /// <exception cref="ArgumentException">
    /// <see cref="NestEstimateOptions.CutParameters"/> are not in the nest's units.
    /// </exception>
    /// <exception cref="ArgumentOutOfRangeException">A plate index is not in the nest.</exception>
    public static NestEstimate Estimate(Nest nest, NestEstimateOptions options = null, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(nest);
        options ??= new NestEstimateOptions();
        var indices = PlateIndices(nest, options.PlateIndices);
        var process = CutTimeProcess.For(options.Machine, nest);
        var parameters = CutParametersFor(nest, options.CutParameters, options.Machine);
        var warnings = new List<string>();

        // Plates needing a plan are planned on one copy of the whole nest; the original is only read.
        Nest copy = null;
        string copyError = null;
        var drawingOf = new Dictionary<Drawing, Drawing>(ReferenceEqualityComparer.Instance);
        var unmatched = new HashSet<int>();
        if (options.PlanUnplanned && indices.Any(i => NeedsPlan(nest.Plates[i])))
        {
            try
            {
                copy = CopyOf(nest, drawingOf, unmatched);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                copyError = $"The nest could not be copied for planning: {ex.Message}";
            }
        }

        var plates = new List<PlateEstimate>(indices.Count);
        foreach (var index in indices)
        {
            token.ThrowIfCancellationRequested();
            var original = nest.Plates[index];
            var timed = original;
            var verified = false;
            string note;
            PlateEstimatePlan plan;
            var status = PlatePlanStatus.Of(original);
            if (status.State is PlatePlanState.Ready or PlatePlanState.Unverified)
            {
                plan = PlateEstimatePlan.Planned;
                verified = status.State == PlatePlanState.Ready;
                note = verified ? null : "The plate's plan is unverified.";
            }
            else if (original.Parts.Count == 0)
            {
                plan = PlateEstimatePlan.Unplanned;
                note = "The plate has no parts.";
            }
            else if (IsSequenced(original))
            {
                // Re-planning would change the order and leads that would be posted.
                var (withLeadIns, count) = LeadIns(original);
                if (withLeadIns == count)
                {
                    plan = PlateEstimatePlan.AsSequenced;
                    note = "Timed as sequenced, not planned: every part has lead-ins but Plan Cutting was not applied.";
                }
                else
                {
                    plan = PlateEstimatePlan.Unplanned;
                    note = $"it has no plan and only {withLeadIns} of {count} parts have lead-ins, so it was timed as "
                        + "sequenced, not re-planned";
                    warnings.Add($"Plate {index + 1}: timed without a cutting plan ({note}), "
                        + "so leads are missing and the time is low.");
                }
            }
            else
            {
                if (!options.PlanUnplanned)
                    note = UnplannedReason(status, "planning was not requested");
                else if (copy == null)
                    note = copyError;
                else if (unmatched.Contains(index))
                    note = "its drawings could not be matched by name to the copy made for planning";
                else
                {
                    var outcome = PlanCopy(copy, copy.Plates[index], index, options, parameters, token);
                    note = outcome.Note;
                    verified = outcome.Verified;
                    if (outcome.Installed)
                        timed = copy.Plates[index];
                }
                plan = ReferenceEquals(timed, original) ? PlateEstimatePlan.Unplanned : PlateEstimatePlan.PlannedForEstimate;
                if (plan == PlateEstimatePlan.Unplanned)
                    warnings.Add($"Plate {index + 1}: timed without a cutting plan ({note.TrimEnd('.')}), "
                        + "so leads are missing and the time is low.");
            }

            PlateTimeBreakdown time = null;
            try
            {
                time = PlateTimeBreakdown.From(CutSimulation.Build(timed, parameters), timed);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                warnings.Add($"Plate {index + 1} could not be timed: {ex.Message}");
            }

            var estimate = new PlateEstimate(index, timed.Quantity, plan, verified, note, time,
                PlateMaterialShare.From(timed));
            plates.Add(estimate);
        }

        var drawings = Drawings(nest, plates, drawingOf, warnings);
        return new NestEstimate(parameters, process, plates, drawings, warnings);
    }

    /// <summary>
    /// The parameters an estimate times <paramref name="nest"/> with: <paramref name="baseParameters"/>
    /// (or <see cref="CutParameters.Default"/>'s values in the nest's units) with
    /// <paramref name="machine"/>'s acceleration and process rates for the nest's thickness, and etch
    /// timed (<see cref="CutParameters.SkipScribe"/> false). Without a machine every other value is
    /// the base's.
    /// </summary>
    /// <exception cref="ArgumentException">The base parameters are not in the nest's units.</exception>
    public static CutParameters CutParametersFor(Nest nest, CutParameters baseParameters, MachineConfig machine)
    {
        ArgumentNullException.ThrowIfNull(nest);
        if (baseParameters != null && baseParameters.Units != nest.Units)
            throw new ArgumentException(
                $"The cut parameters are in {baseParameters.Units}, the nest in {nest.Units}.", nameof(baseParameters));
        var source = baseParameters ?? CutParameters.Default;
        var parameters = new CutParameters
        {
            Feedrate = source.Feedrate,
            HoleFeedrate = source.HoleFeedrate,
            EtchFeedrate = source.EtchFeedrate,
            RapidTravelRate = source.RapidTravelRate,
            PierceTime = source.PierceTime,
            LeadInLength = source.LeadInLength,
            PostProcessor = source.PostProcessor,
            Units = nest.Units,
            Motion = machine == null ? source.Motion : machine.GetMotionOrPlaceholder().ToProfile(machine.Units, nest.Units),
            SkipScribe = false,
        };
        return CutTimeProcess.For(machine, nest) is { } process ? process.Apply(parameters) : parameters;
    }

    private static IReadOnlyList<int> PlateIndices(Nest nest, IReadOnlyList<int> requested)
    {
        if (requested == null)
            return Enumerable.Range(0, nest.Plates.Count).Where(i => nest.Plates[i].Parts.Count > 0).ToList();
        foreach (var index in requested)
        {
            if (index < 0 || index >= nest.Plates.Count)
                throw new ArgumentOutOfRangeException(nameof(requested), index, $"The nest has no plate {index}.");
        }
        return requested.Distinct().Order().ToList();
    }

    private static bool NeedsPlan(Plate plate) =>
        plate.Parts.Count > 0 && !IsSequenced(plate)
        && PlatePlanStatus.Of(plate).State is PlatePlanState.NotPlanned or PlatePlanState.OutOfDate;

    // No plan stamp, but parts already carry lead-ins (imported, older or hand-sequenced): timed as
    // it would be posted. A stamped plate whose lead-ins were all cleared, or that is out of date,
    // is planned instead.
    private static bool IsSequenced(Plate plate) => plate.CuttingPlan == null && LeadIns(plate).WithLeadIns > 0;

    // Lead-ins over the parts PlatePlanStatus counts: every part but the cut-offs.
    private static (int WithLeadIns, int Count) LeadIns(Plate plate)
    {
        var parts = Uncut(plate);
        return (parts.Count(part => part.HasManualLeadIns), parts.Count);
    }

    private static string UnplannedReason(PlatePlanStatus status, string why) =>
        status.State == PlatePlanState.OutOfDate ? $"its plan is out of date and {why}" : $"it has no plan and {why}";

    // A detached copy read back from the nest's own archive, with every plate kept so indexes match.
    // Each copied drawing maps back to the original by name (a nest's drawing names are distinct),
    // not by part position: cut-offs are regenerated on read and may move. A plate whose drawings
    // do not all match one original each, or whose part count differs, goes in unmatched and is
    // not planned.
    private static Nest CopyOf(Nest nest, Dictionary<Drawing, Drawing> drawingOf, HashSet<int> unmatched)
    {
        var copy = NestSnapshot.Capture(nest).Restore();
        if (copy.Plates.Count != nest.Plates.Count)
            throw new InvalidOperationException("The copy has a different number of plates.");

        var byName = new Dictionary<string, Drawing>(StringComparer.Ordinal);
        var ambiguous = new HashSet<string>(StringComparer.Ordinal);
        void Add(Drawing drawing)
        {
            if (drawing == null || drawing.IsCutOff)
                return;
            var name = drawing.Name ?? "";
            if (!byName.TryAdd(name, drawing) && !ReferenceEquals(byName[name], drawing))
                ambiguous.Add(name);
        }
        foreach (var drawing in nest.Drawings)
            Add(drawing);
        foreach (var part in nest.Plates.SelectMany(plate => plate.Parts))
            Add(part?.BaseDrawing);

        for (var i = 0; i < nest.Plates.Count; i++)
        {
            var parts = Uncut(nest.Plates[i]);
            var copied = Uncut(copy.Plates[i]);
            if (parts.Count != copied.Count)
            {
                unmatched.Add(i);
                continue;
            }
            foreach (var part in copied)
            {
                var name = part.BaseDrawing.Name ?? "";
                if (ambiguous.Contains(name) || !byName.TryGetValue(name, out var original))
                {
                    unmatched.Add(i);
                    break;
                }
                drawingOf.TryAdd(part.BaseDrawing, original);
            }
        }
        return copy;
    }

    private static List<Part> Uncut(Plate plate) =>
        plate.Parts.Where(part => part?.BaseDrawing is { IsCutOff: false }).ToList();

    private sealed record PlanOutcome(bool Installed, bool Verified, string Note);

    // Plans one plate of the copy and installs the plan there, accepting its warnings: the copy is
    // only timed, never posted.
    private static PlanOutcome PlanCopy(Nest copy, Plate plate, int index, NestEstimateOptions options,
        CutParameters cutTimes, CancellationToken token)
    {
        var settings = options.CuttingParameters ?? plate.CuttingParameters ?? MachineSettings(options.Machine, copy);
        if (settings == null)
            return new(false, false,
                "no cutting settings: the plate has none saved and the nest's machine has no leads for its thickness");
        try
        {
            var batch = CuttingPlanBatch.Capture([plate], settings, preservePartOrder: false, [index + 1], token,
                units: copy.Units, cutTimes: cutTimes);
            var proposal = batch.Plan(token: token);
            token.ThrowIfCancellationRequested();
            if (!proposal.CanApplyWithWarnings)
                return new(false, false, "Plan Cutting found no usable plan: "
                    + (proposal.DiagnosticRows().FirstOrDefault()?.Message ?? "no reason given"));
            var commit = proposal.Apply(acceptWarnings: true, token);
            if (commit.Status == CuttingCommitStatus.Canceled)
                throw new OperationCanceledException(token);
            if (commit.Status != CuttingCommitStatus.Applied)
                return new(false, false, $"the plan could not be installed ({commit.Status}): {commit.Message}");
            return proposal.CanApply
                ? new(true, true, null)
                : new(true, false, "Planned for the estimate with warnings: the plan is unverified.");
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return new(false, false, $"Plan Cutting failed: {ex.Message}");
        }
    }

    private static CuttingParameters MachineSettings(MachineConfig machine, Nest nest)
    {
        var parameters = new CuttingParameters();
        return MachineCuttingDefaults.ApplyTo(parameters, machine, nest) ? parameters : null;
    }

    private static List<DrawingEstimate> Drawings(Nest nest, List<PlateEstimate> plates,
        Dictionary<Drawing, Drawing> drawingOf, List<string> warnings)
    {
        Drawing Original(Drawing drawing) => drawingOf.TryGetValue(drawing, out var original) ? original : drawing;

        // Placed copies over the whole nest, not only the estimated plates, decide what is unplaced.
        var placed = new Dictionary<Drawing, int>(ReferenceEqualityComparer.Instance);
        foreach (var plate in nest.Plates)
        {
            foreach (var part in plate.Parts)
            {
                if (part.BaseDrawing is { IsCutOff: false } drawing)
                    placed[drawing] = placed.GetValueOrDefault(drawing) + plate.Quantity;
            }
        }

        var totals = new Dictionary<Drawing, Totals>(ReferenceEqualityComparer.Instance);
        var order = new List<Drawing>();
        Totals For(Drawing drawing)
        {
            if (!totals.TryGetValue(drawing, out var total))
            {
                total = new Totals();
                totals.Add(drawing, total);
                order.Add(drawing);
            }
            return total;
        }

        foreach (var estimate in plates)
        {
            var quantity = estimate.Quantity;
            foreach (var share in estimate.Material.Parts)
            {
                var total = For(Original(share.Part.BaseDrawing));
                total.Nested += quantity;
                total.Sheets += share.Share * quantity;
            }
            if (estimate.Time == null)
                continue;
            foreach (var part in estimate.Time.Parts)
            {
                var total = For(Original(part.Part.BaseDrawing));
                total.Cut += part.Cut * quantity;
                total.Pierce += part.Pierce * quantity;
                total.Pierces += part.PierceCount * quantity;
                total.Etch += part.Etch * quantity;
                total.Travel += part.Travel * quantity;
                total.CutOffs += part.CutOffShare * quantity;
                total.Clamps += part.ClampShare * quantity;
            }
        }

        foreach (var drawing in nest.Drawings)
        {
            if (!drawing.IsCutOff && drawing.Quantity.Required > placed.GetValueOrDefault(drawing))
                For(drawing);
        }

        var position = nest.Drawings.Select((drawing, i) => (drawing, i))
            .ToDictionary(x => x.drawing, x => x.i, ReferenceEqualityComparer.Instance);
        var result = new List<DrawingEstimate>(order.Count);
        foreach (var drawing in order.OrderBy(d => position.TryGetValue(d, out var i) ? i : int.MaxValue))
        {
            var total = totals[drawing];
            var required = drawing.Quantity.Required;
            var unplaced = System.Math.Max(0, required - placed.GetValueOrDefault(drawing));
            if (unplaced > 0)
                warnings.Add($"{drawing.Name}: {unplaced} of {required} required not placed.");
            if (!(drawing.Area > 0) || !double.IsFinite(drawing.Area))
                warnings.Add($"{drawing.Name} has no area, so it takes no share of the sheet, cut-offs or clamps.");
            result.Add(new DrawingEstimate(drawing, required, total.Nested, unplaced, total.Cut, total.Pierce,
                total.Pierces, total.Etch, total.Travel, total.CutOffs, total.Clamps, total.Sheets));
        }
        return result;
    }

    private sealed class Totals
    {
        public int Nested;
        public double Sheets;
        public TimeSpan Cut;
        public TimeSpan Pierce;
        public int Pierces;
        public TimeSpan Etch;
        public TimeSpan Travel;
        public TimeSpan CutOffs;
        public TimeSpan Clamps;
    }
}
