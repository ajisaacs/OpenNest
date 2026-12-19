using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.Diagnostics;
using OpenNest.Geometry;

namespace OpenNest.Engine.CuttingPlanning;

/// <summary>
/// A deliberately uncertified fallback, not a relaxed safety checker. Reuses closed native
/// contour preparation and emission, retaining source part order except for proven
/// prerequisites; each part's holes follow a proposed tour, its perimeter last.
/// Unknown program semantics, invalid motions and unrepresentable contours still refuse.
/// </summary>
internal static class BestEffortCuttingPlan
{
    internal static CuttingPlanResult Plan(CuttingPlanSnapshot snapshot, CancellationToken token)
    {
        if (snapshot.Failure is { } failure)
            return new(failure, findings: snapshot.Findings);
        if (!snapshot.Regeneration || snapshot.OwnedParameters == null)
            return new(CuttingPlanStatus.InvalidInput);
        var findings = snapshot.Findings.ToList();
        findings.Add(new(null, null, null, null, PostVerificationKind.Incomplete,
            "Best-effort plan: review lead clearance, rapid travel, material containment and source "
            + "contours as part of a complete review before cutting."));
        var order = new List<FixedProgramPlacement>();
        var done = new HashSet<int>();
        var position = snapshot.StartPoint;
        var distance = 0.0;
        var checker = snapshot.NewReleasedState();
        try
        {
            while (order.Count < snapshot.Placements.Count)
            {
                token.ThrowIfCancellationRequested();
                var source = snapshot.PreservePartOrder ? snapshot.Placements[order.Count]
                    : snapshot.Placements.FirstOrDefault(p => !done.Contains(p.SourceOrdinal)
                        && snapshot.Dependencies.IsReady(p.SourceOrdinal, done));
                if (source == null || !snapshot.Dependencies.IsReady(source.SourceOrdinal, done))
                    return new(CuttingPlanStatus.ConstraintConflict, findings: findings);
                var proposal = source;
                if (source.Prepared is { } prepared)
                {
                    var choices = new List<ContourChoice>();
                    // The part's scribes and open cuts come first: the holes start where they end.
                    var arriving = position - source.Location;
                    var approach = prepared.OpeningDeparture(arriving, token) ?? arriving;
                    // Source order is not a route: tour the holes from the arrival (the same
                    // nearest-neighbor + 2-opt proposal the search uses) so the rapids between
                    // them do not double back across each other. The perimeter is still last.
                    var holes = Enumerable.Range(0, prepared.PerimeterOrdinal).ToArray();
                    var route = CuttingHoleOrder.Plan(holes, CuttingHoleOrder.Centers(prepared, approach, token),
                        approach, null, token);
                    int[] contours = prepared.HasCutPerimeter ? [.. route, prepared.PerimeterOrdinal] : [.. route];
                    foreach (var contour in contours)
                    {
                        token.ThrowIfCancellationRequested();
                        choices.Add(prepared.ClosestEntry(contour, approach));
                        // Nothing is entered after the last contour; the whole program is read below.
                        if (choices.Count < contours.Length)
                            approach = Departure(source, prepared, choices, position, token) - source.Location;
                    }
                    var program = prepared.Emit(choices, arriving);
                    var emitted = ExecutionMotionReader.ReadSupported(program, source.Location, position, token);
                    proposal = source.Propose(program, emitted, choices, arriving, token);
                }
                // Read the owned payload again; malformed/nonfinite output never reaches Apply.
                var execution = ExecutionMotionReader.ReadSupported(proposal.CopyProgram(), source.Location, position, token);
                if (!execution.HasCuttingContour)
                    throw new ArgumentException("Best-effort output has no cutting contour.");
                findings.AddRange(checker.Check(execution, position, source.SourceOrdinal + 1, source.IsCutOff, token)
                    .Select(f => new CuttingPlanFinding(f.PartNumber is int part ? part - 1 : null,
                        f.PartNumber is int ordinal ? snapshot.Placements[ordinal - 1].SourcePart : null,
                        f.OtherPartNumber is int other ? other - 1 : null,
                        f.OtherPartNumber is int otherOrdinal ? snapshot.Placements[otherOrdinal - 1].SourcePart : null,
                        f.Kind, f.Message)
                    { Witness = f }));
                if (SupportTabCapture.Review(source, proposal.ContourChoices) is { } unsteady)
                    findings.Add(unsteady);
                findings.AddRange(SupportTabCapture.Notes(proposal));
                distance += execution.RapidDistanceFrom(position);
                if (!double.IsFinite(distance))
                    throw new ArgumentException("Best-effort travel is not finite.");
                position = execution.DeparturePoint;
                done.Add(source.SourceOrdinal);
                order.Add(proposal);
            }
            token.ThrowIfCancellationRequested();
            findings.AddRange(SupportTabCapture.Skipped(snapshot));
            return new(CuttingPlanStatus.BestEffort, order, findings, rapidDistance: distance)
            { Snapshot = snapshot };
        }
        catch (OperationCanceledException)
        {
            return new(CuttingPlanStatus.Canceled);
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException
            or InvalidOperationException or ArithmeticException)
        {
            findings.Add(new(null, null, null, null, PostVerificationKind.Incomplete, exception.Message));
            return new(CuttingPlanStatus.UnsupportedGeometry, findings: findings);
        }
    }

    // Where the head leaves the last of choices, in plate coordinates. A many-holed part reads
    // that contour alone, as the search does (JointCuttingPlanSearch.ContinuedContours): contour
    // emission never reads other choices, and emitting every prefix whole costs the square of the
    // contour count. The two readings differ only by the rounding of summing incremental moves.
    // Smaller parts, and a contour whose isolated emission is refused, read the whole prefix, as
    // they always have.
    private static Vector Departure(FixedProgramPlacement source, PreparedContours prepared,
        List<ContourChoice> choices, Vector position, CancellationToken token)
    {
        if (prepared.Count >= JointCuttingPlanSearch.ContinuedContours)
        {
            try
            {
                return ExecutionMotionReader.ReadSupported(prepared.EmitCandidateForValidation(choices[^1]),
                    source.Location, null, token).DeparturePoint;
            }
            catch (Exception exception) when (exception is ArgumentException or NotSupportedException
                or InvalidOperationException or ArithmeticException)
            {
            }
        }
        // Prefixes are standalone programs, not relative to the prior prefix.
        return ExecutionMotionReader.ReadSupported(prepared.EmitPrefix(choices, position - source.Location),
                source.Location, position, token)
            .DeparturePoint;
    }
}
