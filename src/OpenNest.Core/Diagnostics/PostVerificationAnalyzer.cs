using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenNest.Clamps;
using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CutOffs;
using OpenNest.Geometry;
using OpenNest.Labels;

namespace OpenNest.Diagnostics;

/// <summary>
/// Read-only pre-post diagnostics. The caller must keep the nest stable for the entire call.
/// Placed programs are already rotated; only their placement translation is applied here.
/// This intentionally does not invoke a post or promise machine collision avoidance.
/// </summary>
public static class PostVerificationAnalyzer
{
    /// <summary>
    /// The checks of <paramref name="nest"/> and what <paramref name="postProcessor"/> changes.
    /// <paramref name="machineValues"/>, those given to the post, add what only the machine knows.
    /// </summary>
    public static PostVerificationReport AnalyzeForPost(Nest nest, IPostProcessor postProcessor,
        CancellationToken cancellationToken = default, PostMachineValues machineValues = null)
    {
        var leavesOutMarks = postProcessor is IPostVerificationSupport { LeavesOutMarks: true };
        var etchesGrain = postProcessor is IPostVerificationSupport { WritesGrainMarks: true };
        var report = Analyze(nest, Vector.Zero, leavesOutMarks, etchesGrain, cancellationToken);
        var change = postProcessor is IPostVerificationSupport support
            ? support.PlacedProgramOrderChange(nest)
            : "does not declare that it preserves placed part/contour order and pierce positions";
        var skipped = postProcessor is IPostVerificationSupport { WritesHeadHeightLock: false }
            ? SkippedHeadLocks(nest, postProcessor.Name,
                postProcessor is IPostVerificationSupport { ReversesFarEdgeStarts: true }, cancellationToken)
            : [];
        var otherLeads = OtherProcessLeads(machineValues);
        var treadUp = TreadSideReview.TreadUp(nest, machineValues).ToList();
        if (change == null && skipped.Count == 0 && otherLeads.Count == 0 && treadUp.Count == 0)
            return report;
        var findings = report.Findings.ToList();
        findings.AddRange(skipped);
        findings.AddRange(otherLeads);
        findings.AddRange(treadUp);
        if (change == null)
            return new PostVerificationReport(findings);
        findings.Add(new(PostVerificationKind.Incomplete, 0, null, null,
            $"Post '{postProcessor?.Name ?? "unknown"}' {change}. " +
            "Nest-level checks ran, but the final rapid sequence requires manual review."));
        return new PostVerificationReport(findings);
    }

    private static List<PostVerificationFinding> OtherProcessLeads(PostMachineValues machineValues) =>
        (machineValues?.PlatesWithOtherLeads ?? []).Select(plate => new PostVerificationFinding(
            PostVerificationKind.OtherProcessLeads, plate, null, null,
            "The lead-ins are not recorded for the process the nest is cut with now. "
                + "Plan the cutting again to use this process's.")).ToList();

    /// <summary>
    /// One finding per head-locked cut-off a post with no lock codes will post without its overcut:
    /// the cut stops at the nominal far edge, so oversize stock leaves a bridge to break off.
    /// A segment started at the far edge cannot be shortened: the post cuts it the other way
    /// (<paramref name="reversesFarEdgeStarts"/>) or refuses it.
    /// </summary>
    private static List<PostVerificationFinding> SkippedHeadLocks(Nest nest, string postName,
        bool reversesFarEdgeStarts, CancellationToken cancellationToken)
    {
        var findings = new List<PostVerificationFinding>();
        for (var plateIndex = 0; plateIndex < (nest.Plates?.Count ?? 0); plateIndex++)
        {
            var parts = nest.Plates[plateIndex]?.Parts;
            for (var partIndex = 0; partIndex < (parts?.Count ?? 0); partIndex++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var program = parts[partIndex]?.Program;
                if (!HeadHeightLock.IsMarked(program))
                    continue;
                findings.Add(new(PostVerificationKind.HeadLockSkipped, plateIndex + 1, partIndex + 1, null,
                    HeadHeightLock.CanSkipLockedLeg(program)
                        ? $"The {postName} post has no head-height lock and unlock codes, so this cut-off "
                            + "stops at the nominal far sheet edge instead of overcutting past it. Stock "
                            + "wider than nominal leaves its oversize attached there to break off by hand."
                        : reversesFarEdgeStarts && CutOff.CanCutTowardFarEdge(program)
                        ? $"This cut-off was planned from the far sheet edge with the head height locked. The "
                            + $"{postName} post has no lock codes, so it cuts it toward the far edge and stops "
                            + "at the nominal edge. The head's moves to and from this cut are not the planned "
                            + "ones; check them. Stock wider than nominal leaves its oversize attached."
                        : $"This cut-off starts at the far sheet edge with the head height locked, but the "
                            + $"{postName} post has no lock codes; it cannot be posted. Enter the codes or "
                            + "plan the cut-off again."));
            }
        }
        return findings;
    }

    public static PostVerificationReport Analyze(Nest nest, CancellationToken cancellationToken = default) =>
        Analyze(nest, Vector.Zero, cancellationToken);

    public static PostVerificationReport Analyze(Nest nest, Vector startPoint,
        CancellationToken cancellationToken = default) => Analyze(nest, startPoint, false, true, cancellationToken);

    /// <summary>
    /// <see cref="Analyze(Nest, CancellationToken)"/> for the plate at <paramref name="plateIndex"/>
    /// alone; findings number it as they do in the whole nest.
    /// </summary>
    public static PostVerificationReport AnalyzePlate(Nest nest, int plateIndex,
        CancellationToken cancellationToken = default) => Analyze(nest, Vector.Zero, false, true, cancellationToken, plateIndex);

    // With leavesOutMarks, rapids are checked as a post that skips etch marks makes them; with
    // etchesGrain, the route starts with the drops' grain marks (docs/grain-marks.md).
    private static PostVerificationReport Analyze(Nest nest, Vector startPoint, bool leavesOutMarks,
        bool etchesGrain, CancellationToken cancellationToken, int? onlyPlate = null)
    {
        ArgumentNullException.ThrowIfNull(nest);
        PostVerificationGeometry.Validate(startPoint);
        cancellationToken.ThrowIfCancellationRequested();
        var findings = new List<PostVerificationFinding>();
        if (nest.Plates == null)
        {
            findings.Add(new(PostVerificationKind.Incomplete, 1, null, null, "Nest has no plate collection."));
            return new PostVerificationReport(findings);
        }
        var sideMatters = TreadPlate.RememberSideMatters(nest.Units);
        var first = onlyPlate ?? 0;
        var end = onlyPlate + 1 ?? nest.Plates.Count;
        for (var plateIndex = first; plateIndex < end; plateIndex++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var plate = nest.Plates[plateIndex];
            var plateNumber = plateIndex + 1;
            if (plate?.Parts == null)
            {
                findings.Add(new(PostVerificationKind.Incomplete, plateNumber, null, null,
                    "Plate has no part collection."));
                continue;
            }
            var materialParts = new List<Part>();
            var indices = new List<int>();
            // Stored zones use the sheet's lower-left frame; motions and parts are signed.
            // Validate them before any early exit: zone bounds are publicly mutable.
            IReadOnlyList<ClampZone> clamps;
            try
            {
                clamps = ClampZoneFrame.ToPlacement(plate);
            }
            catch (Exception exception) when (IsInvalid(exception))
            {
                clamps = null;
                findings.Add(new(PostVerificationKind.Incomplete, plateNumber, null, null,
                    "Clamp check: " + exception.Message));
            }
            // One clamp warning per cut-off part and clamp: the placed-program check below
            // reports only what the nominal definition check has not already reported.
            var cutOffClampContacts = new HashSet<(int PartNumber, string ClampId)>();
            if (clamps != null)
            {
                try
                {
                    foreach (var contact in ClampCutDiagnostics.Find(plate))
                    {
                        var cut = plate.CutOffs[contact.CutOffIndex];
                        var partIndex = -1;
                        for (var partSlot = 0; partSlot < plate.Parts.Count; partSlot++)
                            if (ReferenceEquals(plate.Parts[partSlot]?.BaseDrawing, cut.Drawing))
                            {
                                partIndex = partSlot;
                                break;
                            }
                        if (partIndex >= 0)
                            cutOffClampContacts.Add((partIndex + 1, contact.ClampId));
                        findings.Add(new(PostVerificationKind.Overlap, plateNumber,
                            partIndex < 0 ? null : partIndex + 1, null,
                            $"Manual cut-off {contact.CutOffIndex + 1} crosses active clamp '{contact.ClampId}'. "
                            + "Review the clamp and cut before posting; this warning is not a repair.")
                        { Location = contact.Location, ClampId = contact.ClampId });
                    }
                }
                catch (Exception exception) when (IsInvalid(exception))
                {
                    findings.Add(new(PostVerificationKind.Incomplete, plateNumber, null, null,
                        "Clamp/cut-off check: " + exception.Message));
                }
            }
            // A common-line member cut once ends in open remainder pieces that cut it free.
            var members = (plate.CommonLines ?? [])
                .SelectMany(group => group.Members)
                .Select(member => plate.Parts.IndexOf(member) + 1)
                .Where(number => number > 0)
                .ToHashSet();
            var obstacles = new ReleasedContourState(true, null, members.Count == 0 ? null : members.Contains);
            Vector? position = startPoint;
            var route = leavesOutMarks ? new MarksLeftOutRoute(startPoint, LongRapidRaiseDistance(plate)) : null;
            // The drops' grain marks are etched before anything is cut (docs/grain-marks.md): the
            // route starts with them, so their rapids meet the clamp check and the first part's
            // arrival is checked from where they end. Nothing is cut yet for a rapid to cross.
            if (etchesGrain && GrainMarks.PostPart(plate) is { } grain)
            {
                try
                {
                    var moves = ExecutionMotionReader.Read(grain.Program, grain.Location, position, cancellationToken).Motions;
                    position = moves[^1].End;
                    ReportClampRapids(moves, clamps, findings, plateNumber, null, cancellationToken);
                    ReportClampEtches(moves, clamps, findings, plateNumber, cancellationToken);
                }
                catch (Exception exception) when (IsInvalid(exception))
                {
                    findings.Add(new(PostVerificationKind.Incomplete, plateNumber, null, null,
                        "Grain mark check: " + exception.Message));
                    position = null;
                }
            }
            for (var index = 0; index < plate.Parts.Count; index++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                var part = plate.Parts[index];
                var partNumber = index + 1;
                var cutoff = part?.BaseDrawing?.IsCutOff == true;
                var expectsCuts = cutoff;
                // Preflight even clean programs before calling the overlap converter: malformed
                // recursive graphs must never reach Program.Clone or unguarded conversion.
                if (!cutoff)
                {
                    try
                    {
                        var clean = ExecutionMotionReader.Read(part?.BaseDrawing?.Program, Vector.Zero, null, cancellationToken).Motions;
                        expectsCuts = clean.Any(move => !move.Rapid && move.Layer != LayerType.Scribe);
                        if (!clean.Any(move => move.Layer == LayerType.Scribe)
                            || expectsCuts)
                        {
                            materialParts.Add(part);
                            indices.Add(partNumber);
                        }
                    }
                    catch (Exception exception) when (IsInvalid(exception))
                    {
                        Incomplete("Overlap check: " + exception.Message);
                    }
                }
                // A display-only part is material the others must clear, but posts never cut it.
                if (part?.DisplayOnly == true)
                    continue;
                try
                {
                    if (part == null || !double.IsFinite(part.Rotation))
                        throw new ArgumentException("Missing part or invalid rotation.");
                    var moves = ExecutionMotionReader.Read(part.Program, part.Location, position, cancellationToken).Motions;
                    position = moves[^1].End;
                    // Executed reads stop at an applied program's display tail, so any display
                    // perimeter left is an unplanned blank whose outline a post would refuse.
                    if (moves.Any(move => move.Layer == LayerType.DisplayPerimeter))
                        Incomplete("This part has a display perimeter (a supplied blank's outline that is never cut) "
                            + "but no cutting plan; posts refuse it. Plan cutting first (Plate > Plan Cutting..., or --plan-cutting) so only its cutouts are cut.");
                    if (expectsCuts && !moves.Any(move => !move.Rapid
                        && move.Layer is LayerType.Cut or LayerType.Display
                        && move.Curve.Length > PostVerificationGeometry.Epsilon))
                        Incomplete("Placed program has no cutting contour motions for this drawing.");
                    var joined = new List<JoinedRapid>();
                    if (route != null)
                        (moves, joined) = route.Next(moves);
                    var checkedBefore = findings.Count;
                    obstacles.AnalyzeMoves(moves, cutoff, new(findings), plateNumber, partNumber, cancellationToken);
                    ReportClampRapids(moves, clamps, findings, plateNumber, partNumber, cancellationToken);
                    // The placed program is what posts: a definition edited without
                    // regenerating it can still cut through a clamp its nominal line misses.
                    if (cutoff && clamps is { Count: > 0 })
                        foreach (var move in moves)
                        {
                            cancellationToken.ThrowIfCancellationRequested();
                            if (move.Rapid || move.Start is not { } from)
                                continue;
                            foreach (var zone in clamps)
                                if (!cutOffClampContacts.Contains((partNumber, zone.Id))
                                    && CutTouches(move, from, zone.Bounds, out var contact))
                                {
                                    cutOffClampContacts.Add((partNumber, zone.Id));
                                    findings.Add(new(PostVerificationKind.Overlap, plateNumber, partNumber, null,
                                        $"The placed cut-off program crosses active clamp '{zone.Id}'. "
                                        + "Regenerate or move the cut-off before posting; this warning is not a repair.")
                                    { Location = contact, ClampId = zone.Id });
                                }
                        }
                    ReportJoinedRapids(joined, findings, checkedBefore, plateNumber, partNumber);
                }
                catch (Exception exception) when (IsInvalid(exception))
                {
                    Incomplete("Lead-in/rapid check: " + exception.Message);
                    // Subsequent internal moves can still be checked, but the incoming segment
                    // cannot be reconstructed after an invalid program.
                    position = null;
                    route?.Lose();
                }

                void Incomplete(string message) => findings.Add(new(PostVerificationKind.Incomplete,
                    plateNumber, partNumber, null, message));
            }
            cancellationToken.ThrowIfCancellationRequested();
            // Leads Plan Cutting accepted as given (locked and drawing-pinned) are checked again here.
            var fixedMotions = new Dictionary<int, Func<int, bool>>();
            FixedLeadReview.Add(plate, plateNumber, findings, clamps, cancellationToken, fixedMotions);
            // Parts nested in cutouts: inner-before-host order and leads across the pair.
            var reportedLeads = new HashSet<(int Part, int Motion)>();
            NestedPartReview.Add(plate, plateNumber, findings, fixedMotions, reportedLeads, cancellationToken);
            // Lead-in pierces from any source keep the pierce diameter's zone clear of material.
            PierceZoneReview.Add(plate, plateNumber, findings, cancellationToken);
            var overlap = PlateOverlapAnalyzer.Analyze(
                PlateOverlapAnalyzer.Capture(materialParts, (clamps ?? Array.Empty<ClampZone>()).ToArray(),
                    cancellationToken),
                cancellationToken);
            foreach (var pair in overlap.Pairs)
                findings.Add(new(PostVerificationKind.Overlap, plateNumber, indices[pair.PartAId],
                    indices[pair.PartBId], "Clean drawing material overlaps (holes subtracted).")
                { Location = pair.Marker, Overlap = pair });
            foreach (var pair in overlap.ClampFindings)
                findings.Add(new(PostVerificationKind.Overlap, plateNumber, indices[pair.PartAId],
                    null, $"Clean drawing material overlaps {pair.PartBName} (holes subtracted).")
                { Location = pair.Marker, Overlap = pair });
            foreach (var issue in overlap.Issues)
                findings.Add(new(PostVerificationKind.Incomplete, plateNumber, indices[issue.PartAId],
                    issue.PartBId is { } other ? indices[other] : null, "Overlap check: " + issue.Message));
            // A cut-off not trimmed since parts were added or moved would cut through them.
            CutOffCrossingReview.Add(plate, plateNumber, materialParts, indices,
                overlap.Issues.Where(issue => issue.PartBId == null).Select(issue => indices[issue.PartAId]).ToHashSet(),
                findings, cancellationToken);
            // A grain mark placed by hand is etched before anything is cut, so a part laid over it
            // comes off the sheet etched. Auto Nest and the hand tools keep parts off the marks,
            // but a mark placed over parts, or parts moved onto one, still can be.
            if (etchesGrain)
                ReportEtchedParts(plate, plateNumber, materialParts, indices, findings, cancellationToken);
            // Parts that do not overlap may still be closer than the plate's part spacing.
            PartSpacingReview.Add(plate, plateNumber, materialParts, indices, overlap, findings, cancellationToken);
            // Parts must stay on the sheet and keep its edge spacing.
            PlateEdgeReview.Add(plate, plateNumber, findings, cancellationToken);
            // Parts the support bed cannot hold level need a tab that keeps them level.
            PartSupportReview.Add(plate, plateNumber, findings, cancellationToken);
            // Common-line groups still share their spans at the kerf, and no lead cuts a partner.
            CommonLineReview.Add(plate, plateNumber, findings, reportedLeads, cancellationToken);
            // Every other lead: a part moved since planning can leave one in a neighbor.
            PlacedLeadReview.Add(plate, plateNumber, findings, fixedMotions, reportedLeads, cancellationToken);
            // Tread plate cut from the wrong side comes out mirrored.
            TreadSideReview.Add(nest, plate, plateNumber, sideMatters, findings);
        }
        cancellationToken.ThrowIfCancellationRequested();
        return new PostVerificationReport(findings);
    }

    // Each rapid of moves that crosses an active clamp, which head height is not modeled for.
    private static void ReportClampRapids(IReadOnlyList<ExecutionMotion> moves, IReadOnlyList<ClampZone> clamps,
        List<PostVerificationFinding> findings, int plateNumber, int? partNumber, CancellationToken cancellationToken)
    {
        if (clamps is not { Count: > 0 })
            return;
        foreach (var move in moves)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (!move.Rapid || move.Start is not { } from
                || from.X == move.End.X && from.Y == move.End.Y)
                continue;
            foreach (var zone in clamps)
                if (ClampCutDiagnostics.Intersects(from, move.End, zone.Bounds, out var contact))
                    findings.Add(new(PostVerificationKind.RapidCrossing, plateNumber,
                        partNumber, null,
                        $"Direct XY rapid crosses active clamp '{zone.Id}'. "
                        + "Head height is not modeled; review the posted route and clamp setup.")
                    {
                        Location = (from + move.End) * 0.5,
                        RapidStart = from,
                        RapidEnd = move.End,
                        ContactPoints = new[] { contact },
                        ClampId = zone.Id
                    });
        }
    }

    // Each part whose material lies under a grain mark placed by hand, judged against the mark's
    // upright box (GrainMarks.KeepOuts) as the overlap check judges a clamp. Only parts reaching a
    // box are captured, so the part-to-part pairs it also finds stay few; those are reported above.
    private static void ReportEtchedParts(Plate plate, int plateNumber, List<Part> parts, List<int> indices,
        List<PostVerificationFinding> findings, CancellationToken cancellationToken)
    {
        var marks = GrainMarks.KeepOuts(plate);
        if (marks.Count == 0)
            return;
        var near = new List<Part>();
        var numbers = new List<int>();
        for (var i = 0; i < parts.Count; i++)
            if (parts[i].BoundingBox is { } bounds && marks.Any(mark => Reaches(bounds, mark.Bounds)))
            {
                near.Add(parts[i]);
                numbers.Add(indices[i]);
            }
        if (near.Count == 0)
            return;
        var report = PlateOverlapAnalyzer.Analyze(
            PlateOverlapAnalyzer.Capture(near, marks.ToArray(), cancellationToken), cancellationToken);
        foreach (var pair in report.ClampFindings)
        {
            var mark = marks[ClampFindingSlot.OrdinalOf(pair.PartBId)];
            findings.Add(new(PostVerificationKind.Overlap, plateNumber, numbers[pair.PartAId], null,
                $"Grain mark {mark.Id[GrainMarks.KeepOutIdPrefix.Length..]} placed by hand is etched over this part. "
                + "Move the mark (Plate > Grain Mark) or the part before posting.")
            { Location = pair.Marker, Overlap = pair });
        }
        // A part whose material cannot be read is already reported by the overlap check above.

        static bool Reaches(Box a, Box b) =>
            a.Right > b.Left && a.Left < b.Right && a.Top > b.Bottom && a.Bottom < b.Top;
    }

    // A grain mark etched over an active clamp: hand-placed marks sit where they were put, so their
    // strokes, not only the rapids to them, are checked. One finding per clamp.
    private static void ReportClampEtches(IReadOnlyList<ExecutionMotion> moves, IReadOnlyList<ClampZone> clamps,
        List<PostVerificationFinding> findings, int plateNumber, CancellationToken cancellationToken)
    {
        if (clamps is not { Count: > 0 })
            return;
        foreach (var zone in clamps)
            foreach (var move in moves)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (move.Rapid || move.Start is not { } from
                    || !ClampCutDiagnostics.Intersects(from, move.End, zone.Bounds, out var contact))
                    continue;
                findings.Add(new(PostVerificationKind.Overlap, plateNumber, null, null,
                    $"A grain mark is etched over active clamp '{zone.Id}'. "
                    + "Move or remove the mark (Plate > Grain Mark) before posting.")
                { Location = contact, ClampId = zone.Id });
                break;
            }
    }

    // The length over which the plate's applied plan raises its rapids. Without a plan none is raised
    // for its length, so a joined one is no worse than the rest.
    private static double LongRapidRaiseDistance(Plate plate) =>
        plate.CuttingPlan == null ? 0 : plate.CuttingParameters?.LongRapidRaiseDistance ?? 0;

    /// <summary>
    /// Says of each crossing found from <paramref name="first"/> on that its rapid replaces skipped etch
    /// marks, since the nest shows no such rapid, and reports the joined rapids that got too long.
    /// </summary>
    private static void ReportJoinedRapids(List<JoinedRapid> joined, List<PostVerificationFinding> findings,
        int first, int plateNumber, int partNumber)
    {
        foreach (var (rapid, tooLong) in joined)
        {
            for (var i = first; i < findings.Count; i++)
                if (findings[i].Kind == PostVerificationKind.RapidCrossing && findings[i].RapidStart == rapid.Start
                    && findings[i].RapidEnd == rapid.End)
                    findings[i] = findings[i] with
                    {
                        Message = findings[i].Message + " The post leaves etch marks out, so the head travels "
                            + "straight here instead of by way of the marks."
                    };
            if (tooLong && rapid.Start is { } start)
                findings.Add(new(PostVerificationKind.LongRapid, plateNumber, partNumber, null,
                    $"Direct XY rapid is {start.DistanceTo(rapid.End):0.###} long, over the plate's safety raise "
                    + "distance, with the head down. The post leaves etch marks out, so the head travels straight "
                    + "here; the plan's shorter rapids by way of the marks needed no raise.")
                {
                    Location = (start + rapid.End) * 0.5,
                    RapidStart = start,
                    RapidEnd = rapid.End
                });
        }
    }

    // Lines are tested exactly; an arc conservatively by its whole supporting extent.
    internal static bool CutTouches(ExecutionMotion move, Vector from, Box zone, out Vector contact)
    {
        if (move.Curve == null || move.Curve.IsLine)
            return ClampCutDiagnostics.Intersects(from, move.End, zone, out contact);
        var extent = move.Curve.Extent;
        contact = new Vector(
            System.Math.Clamp(move.Curve.Midpoint.X, zone.Left, zone.Right),
            System.Math.Clamp(move.Curve.Midpoint.Y, zone.Bottom, zone.Top));
        return !(extent.MinX > zone.Right || extent.MaxX < zone.Left
            || extent.MinY > zone.Top || extent.MaxY < zone.Bottom);
    }

    private static bool IsInvalid(Exception exception) => exception is
        ArgumentException or InvalidOperationException or NotSupportedException or ArithmeticException;

}
