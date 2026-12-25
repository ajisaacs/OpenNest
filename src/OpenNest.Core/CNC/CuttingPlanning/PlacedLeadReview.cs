using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenNest.Diagnostics;
using OpenNest.Geometry;

namespace OpenNest.CNC.CuttingPlanning;

/// <summary>
/// Pre-post review of every lead the other lead checks do not own: a lead-in or lead-out of an
/// unlocked part against the clean material of every part on the plate, its own included. Plan
/// Cutting clears these leads when it plans, but a part moved, added or led afterwards can put one
/// into a part. Leads another check has reported are not reported again. Reports only; a lead that
/// cannot be checked is never a clear result.
/// </summary>
internal static class PlacedLeadReview
{
    /// <param name="fixedMotions">The motions <see cref="FixedLeadReview"/> owns, by part index.</param>
    /// <param name="reported">Leads other checks have reported, as part index and motion.</param>
    internal static void Add(Plate plate, int plateNumber, List<PostVerificationFinding> findings,
        IReadOnlyDictionary<int, Func<int, bool>> fixedMotions, IReadOnlySet<(int Part, int Motion)> reported,
        CancellationToken token)
    {
        var parts = plate.Parts;
        var executions = Enumerable.Range(0, parts.Count).Select(index => LedExecution(parts[index], token)).ToArray();
        if (executions.All(execution => execution == null))
            return;

        var materials = new LeadMaterialSnapshot[parts.Count];
        for (var index = 0; index < parts.Count; index++)
            materials[index] = Material(parts[index], token);
        var captured = Enumerable.Range(0, parts.Count).Where(index => materials[index] is { IsComplete: true }).ToArray();
        var others = new LeadMaterialSet(captured.Select(index => materials[index]));
        ReportUncaptured(parts, plateNumber, executions, materials, findings, token);

        for (var index = 0; index < parts.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            if (executions[index] is not { } execution || materials[index] is not { IsComplete: true })
                continue;
            try
            {
                Review(index, execution);
            }
            catch (Exception exception) when (IsInvalid(exception))
            {
                findings.Add(Incomplete(plateNumber, index, exception.Message));
            }
        }

        void Review(int index, OwnedExecution execution)
        {
            var failures = new List<FixedLeadFailure>();
            var result = LeadPathValidator.Check(execution, materials[index], others, _ => true, failures, token);
            if (!result.IsComplete)
                findings.Add(Incomplete(plateNumber, index, result.Reason));
            var isFixed = fixedMotions.TryGetValue(index, out var owner) ? owner : null;
            // One finding per lead and part it meets: a lead of several moves is still one lead.
            var seen = new HashSet<(int Contour, LayerType Layer, int? Other)>();
            foreach (var failure in failures)
            {
                var move = execution.Motions[failure.Motion];
                if (!IsLead(move))
                    continue; // A shared cut is the common-line check's.
                if (isFixed?.Invoke(failure.Motion) == true || reported.Contains((index, failure.Motion)))
                    continue;
                var met = failure.Obstacle is int obstacle ? captured[obstacle] : index;
                if (failure.Result.Reason == LeadPathValidator.NoJoint)
                {
                    // The program does not follow the drawing, so the check stopped short of what the lead meets.
                    if (PartMet(move.Curve, index, materials, token) is not { } part)
                        continue;
                    met = part;
                }
                var other = met == index ? (int?)null : met + 1;
                var contour = FixedLeadReview.ContourAt(execution, failure.Motion);
                if (!seen.Add((contour, move.Layer, other)))
                    continue;
                findings.Add(Finding(plateNumber, index, contour, other, move, failure.Result));
            }
        }
    }

    // The part whose material a lead that joins no contour meets, or null when it stays clear. Its
    // own part counts only when the lead runs inside it: where it should join is not known.
    private static int? PartMet(PostVerificationGeometry.Curve lead, int own, LeadMaterialSnapshot[] materials,
        CancellationToken token)
    {
        if (lead == null)
            return null;
        if (materials[own].ContainsMaterial(lead.Midpoint, token))
            return own;
        var budget = 1000000;
        for (var index = 0; index < materials.Length; index++)
        {
            token.ThrowIfCancellationRequested();
            if (index != own && materials[index] is { IsComplete: true } material
                && !lead.Extent.IsClearOfQueriesFrom(material.Extent)
                && LeadPathValidator.MaterialContact(lead, material, null, ref budget, token) != null)
                return index;
        }
        return null;
    }

    // The placed program of a part that is cut and has a lead; null for any other part.
    private static OwnedExecution LedExecution(Part part, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (part is not { IsProduced: true, Program: not null })
            return null;
        try
        {
            var execution = ExecutionMotionReader.Read(part.Program, part.Location, null, token);
            return execution.Motions.Any(IsLead) ? execution : null;
        }
        catch (Exception exception) when (IsInvalid(exception))
        {
            return null; // The rapid check reports the unreadable program.
        }
    }

    // The part's clean material, or null for a cut-off, a mark or an unreadable program.
    private static LeadMaterialSnapshot Material(Part part, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (part?.BaseDrawing?.Program == null || part.BaseDrawing.IsCutOff)
            return null;
        try
        {
            var clean = ExecutionMotionReader.Read(part.BaseDrawing.Program, Vector.Zero, null, token);
            return clean.Motions.Any(move => !move.Rapid && move.Layer is LayerType.Cut or LayerType.Display)
                ? LeadMaterialSnapshot.Capture(FixedLeadReview.Clean(part), part.Location, token)
                : null;
        }
        catch (Exception exception) when (IsInvalid(exception))
        {
            return null; // The overlap and rapid checks already report unreadable programs.
        }
    }

    // A part whose material cannot be read is not checked: said once, and only when it has leads
    // or a lead comes near it. A part already reported as not checked is not repeated.
    private static void ReportUncaptured(IList<Part> parts, int plateNumber, OwnedExecution[] executions,
        LeadMaterialSnapshot[] materials, List<PostVerificationFinding> findings, CancellationToken token)
    {
        for (var index = 0; index < parts.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            if (materials[index] is not { IsComplete: false } material
                || findings.Any(finding => finding.Kind == PostVerificationKind.Incomplete
                    && finding.PlateNumber == plateNumber && finding.PartNumber == index + 1))
                continue;
            var bounds = parts[index].BoundingBox;
            if (executions[index] != null || executions.Any(execution => execution?.Motions.Any(move =>
                    IsLead(move) && move.Curve != null && bounds.Intersects(move.Curve.ToEntity().BoundingBox)) == true))
                findings.Add(Incomplete(plateNumber, index, material.Reason + " Leads in or near this part are not checked."));
        }
    }

    private static PostVerificationFinding Finding(int plateNumber, int index, int contour, int? other,
        ExecutionMotion move, LeadPathValidationResult result)
    {
        var lead = move.Layer == LayerType.Leadout ? "Lead-out" : "Lead-in";
        var what = !result.IsComplete ? $"could not be checked ({result.Reason})"
            : other != null ? $"contacts or enters the material of part {other}"
            : "contacts or enters its own part's material";
        return new(result.IsComplete ? PostVerificationKind.LeadContact : PostVerificationKind.Incomplete,
            plateNumber, index + 1, other,
            $"{lead} on cutting contour {contour} {what}. Replan cutting or edit the lead before posting.")
        { Location = move.Curve?.Midpoint ?? move.End };
    }

    private static PostVerificationFinding Incomplete(int plateNumber, int index, string reason) =>
        new(PostVerificationKind.Incomplete, plateNumber, index + 1, null, "Lead check: " + reason);

    private static bool IsLead(ExecutionMotion move) =>
        !move.Rapid && move.Layer is LayerType.Leadin or LayerType.Leadout;

    private static bool IsInvalid(Exception exception) => exception is
        ArgumentException or InvalidOperationException or NotSupportedException or ArithmeticException;
}
