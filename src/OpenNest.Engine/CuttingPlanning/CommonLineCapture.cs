using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.CommonLines;
using OpenNest.Diagnostics;
using OpenNest.Geometry;

namespace OpenNest.Engine.CuttingPlanning;

/// <summary>
/// Capture of a plate's common-line groups cut once (docs/common-line-cutting.md). Each group is
/// cut member by member in <see cref="CommonLineCutting.Order"/>'s order: a member's holes, then
/// its outside. A member no earlier member shares with cuts its whole perimeter from one of its
/// common lines; any other cuts its remainder pieces, which end in kerf an earlier member opened.
/// The owner of a shared cut therefore precedes its partner. Shared spans are derived from the placed geometry at capture; a broken group refuses.
/// Pockets, scrap closed off between two members, are cut as holes of the member cut first, which
/// then cuts its common lines first, its holes and pockets next, and its outside's remainder last.
/// </summary>
internal sealed class CommonLineCapture
{
    private readonly Dictionary<Part, Member> members = new(ReferenceEqualityComparer.Instance);

    private CommonLineCapture()
    {
    }

    /// <summary>Null when the request's plate cuts no common line once.</summary>
    /// <param name="clean">A part's clean program as planning reads it, to find the pockets
    /// between members; null cuts no pocket.</param>
    /// <exception cref="NotSupportedException">A group is broken.</exception>
    internal static CommonLineCapture Of(CuttingPlanRequest request, Func<Part, Program> clean = null)
    {
        var plate = request?.Plate;
        if (plate == null || !plate.CutsCommonLinesOnce)
            return null;
        var capture = new CommonLineCapture();
        foreach (var group in plate.CommonLines)
        {
            var check = CommonLineGeometry.Check(group);
            if (!check.IsIntact)
            {
                var problem = check.Problems[0];
                throw new NotSupportedException(
                    $"Part {IndexOf(request.Parts, problem.Part) + 1} {problem.Message} Rejoin its common line, "
                    + "remove it, or cut the plate's common lines twice, then replan.");
            }
            var order = CommonLineCutting.Order(group, check);
            var pockets = clean == null || request.ConfirmedParameters == null
                ? []
                : CommonLinePockets.Find(order, clean, request.Parts);
            for (var i = 0; i < order.Members.Count; i++)
            {
                var part = order.Members[i];
                if (IndexOf(request.Parts, part) < 0)
                    throw new ArgumentException("A common-line member is not among the planned parts.");
                capture.members[part] = new Member(order, part, order.PathsCutBefore(part).ToArray(),
                    order.CutsOwnedBy(part).ToArray(),
                    pockets.Where(pocket => ReferenceEquals(pocket.Owner, part)).ToArray(),
                    pockets.SelectMany(pocket => pocket.Edges).Where(edge => ReferenceEquals(edge.Member, part)).ToArray());
            }
        }
        return capture;
    }

    /// <summary>Whether any member cuts a pocket.</summary>
    internal bool HasPockets => members.Values.Any(member => member.Pockets.Count > 0);

    /// <summary>How many pockets <paramref name="part"/> cuts, as its last holes.</summary>
    internal int PocketCount(Part part) => members.TryGetValue(part, out var member) ? member.Pockets.Count : 0;

    /// <summary>The boundaries of the pockets <paramref name="part"/> cuts (plate coordinates), or null.</summary>
    internal IReadOnlyList<PostVerificationGeometry.Curve[]> ScrapRings(Part part, Vector location, CancellationToken token)
    {
        var member = members[part];
        if (member.Pockets.Count == 0)
            return null;
        return member.Pockets.Select(pocket => ExecutionMotionReader
                .ReadSupported(pocket.ToProgram(location), location, null, token).Motions
                .Where(motion => !motion.Rapid).Select(motion => motion.Curve).ToArray())
            .ToArray();
    }

    /// <summary>
    /// The program <paramref name="part"/>'s contours are prepared from: <paramref name="marked"/>
    /// (as <see cref="Mark"/> made it) for a member that cuts no pocket. A member that cuts one
    /// also leaves its own common lines (cut first, from the scrap before each) to its opening and
    /// cuts its pockets as its last holes: <paramref name="unmarked"/> (its clean program) with
    /// every shared span and pocket edge on the Tab layer, the pockets appended.
    /// </summary>
    internal Program Prepared(Part part, Program marked, Program unmarked, Vector location, int ordinal)
    {
        var member = members[part];
        if (member.Pockets.Count == 0)
            return marked;
        var kerf = member.Order.Group.Kerf;
        var fit = member.Order.Group.Tolerances;
        var owned = member.Owned.Select(cut => cut.Path).ToArray();
        try
        {
            member.SharedFirst = TabRuns(
                CommonLineCutting.MarkSharedSpans(unmarked, location, owned, kerf, fit));
            var program = CommonLinePockets.MarkEdges(CommonLineCutting.MarkSharedSpans(unmarked, location,
                member.Paths.Concat(owned).ToArray(), kerf, fit), location, member.PocketEdges);
            foreach (var pocket in member.Pockets)
                program.Codes.AddRange(pocket.ToProgram(location).Codes);
            return program;
        }
        catch (ArgumentException exception)
        {
            throw new NotSupportedException($"Part {ordinal + 1} cannot cut its pockets: {exception.Message}");
        }
    }

    // Each run of Tab moves of an absolute program's closed chains as its points, in travel order
    // from the end of the chain's longest stretch of other moves (the member's outside).
    private static IReadOnlyList<IReadOnlyList<Vector>> TabRuns(Program program)
    {
        var chains = new List<List<(Vector Start, Vector End, bool Tab)>>();
        List<(Vector Start, Vector End, bool Tab)> chain = null;
        Vector? position = null;
        foreach (var code in program.Codes)
        {
            if (code is LinearMove or ArcMove && position is { } from)
            {
                if (chain == null)
                    chains.Add(chain = []);
                chain.Add((from, ((Motion)code).EndPoint, code is LinearMove { Layer: LayerType.Tab }));
            }
            else if (code is Motion or SubProgramCall)
                chain = null;
            position = code switch
            {
                Motion motion => motion.EndPoint,
                SubProgramCall => null,
                _ => position,
            };
        }
        var runs = new List<IReadOnlyList<Vector>>();
        foreach (var moves in chains)
        {
            var count = moves.Count;
            if (!moves.Exists(m => m.Tab) || !moves.Exists(m => !m.Tab))
                continue;
            // The run after the longest stretch of other moves comes first.
            var first = 0;
            var longest = -1.0;
            for (var i = 0; i < count; i++)
            {
                if (!moves[i].Tab || moves[(i + count - 1) % count].Tab)
                    continue;
                var gap = 0.0;
                for (var k = 1; k < count && !moves[(i + count - k) % count].Tab; k++)
                    gap += moves[(i + count - k) % count].Start.DistanceTo(moves[(i + count - k) % count].End);
                if (gap > longest)
                {
                    longest = gap;
                    first = i;
                }
            }
            List<Vector> run = null;
            for (var k = 0; k < count; k++)
            {
                var move = moves[(first + k) % count];
                if (!move.Tab)
                {
                    run = null;
                    continue;
                }
                if (run == null)
                    runs.Add(run = [move.Start]);
                run.Add(move.End);
            }
        }
        return runs;
    }

    /// <summary>Source ordinals of every member, for the rapid checker.</summary>
    internal IReadOnlySet<int> MemberNumbers(IReadOnlyList<Part> parts) =>
        members.Keys.Select(part => IndexOf(parts, part) + 1).ToHashSet();

    /// <summary>(part, prerequisite) source ordinals: each shared cut's owner precedes its partner.</summary>
    internal IReadOnlyList<(int Part, int Prerequisite)> Order(IReadOnlyList<Part> parts) =>
        members.Values.SelectMany(member => member.Owned)
            .Select(cut => (IndexOf(parts, cut.Partner), IndexOf(parts, cut.Owner)))
            .Distinct()
            .ToArray();

    internal bool IsMember(Part part) => members.ContainsKey(part);

    /// <summary>The member's owned clean program with the spans earlier members cut on the Tab layer.</summary>
    /// <exception cref="NotSupportedException">A span does not lie along the program's edges.</exception>
    internal Program Mark(Part part, Program ownedClean, Vector location, int ordinal)
    {
        var member = members[part];
        try
        {
            // The edges of the pockets cut as holes are never cut along its outside either.
            return CommonLinePockets.MarkEdges(
                CommonLineCutting.MarkSharedSpans(ownedClean, location, member.Paths,
                    member.Order.Group.Kerf, member.Order.Group.Tolerances),
                location, member.PocketEdges);
        }
        catch (ArgumentException exception)
        {
            throw new NotSupportedException($"Part {ordinal + 1} cannot be cut on its common line: {exception.Message}");
        }
    }

    /// <summary>
    /// How the member's outside is cut once. A member that cuts a common line itself starts its
    /// outside where its travel enters one, with a straight lead-in along that edge from the scrap:
    /// the first whose lead-in touches no material and keeps the pierce zone. Leads are never
    /// shortened: when none fits, planning refuses, naming the common line. A member that cuts none
    /// cuts its remainder from the kerf earlier members opened.
    /// </summary>
    /// <exception cref="NotSupportedException">No lead fits the start of any of its common lines.</exception>
    internal CommonLinePerimeter Perimeter(Part part, int ordinal, IReadOnlyList<Part> parts, Program clean,
        LeadMaterialSnapshot own, IReadOnlyList<LeadMaterialSnapshot> materials, CuttingParameters parameters,
        double pierceRadius, CancellationToken token)
    {
        var member = members[part];
        var kerf = member.Order.Group.Kerf;
        if (member.Pockets.Count > 0)
            return new CommonLinePerimeter(kerf) { SharedFirst = member.SharedFirst, Pockets = member.Pockets.Count };
        if (member.Owned.Count == 0)
            return new CommonLinePerimeter(kerf);
        var reach = ContourCuttingStrategy.CommonLineLeadInReach(parameters.ExternalLeadIn ?? new NoLeadIn());
        if (reach <= Math.Tolerance.Epsilon)
            throw new NotSupportedException($"Part {ordinal + 1} starts its perimeter on its common line, which "
                + "needs an external lead-in with length to reach it from the scrap. Choose an external lead-in "
                + "with length, or cut the plate's common lines twice.");
        var location = part.Location;
        var owned = member.Owned.Select(cut => cut.Path).ToArray();
        string reason = null;
        var entries = CommonLineCutting.PerimeterEntries(clean, location, owned, kerf, reach,
            member.Order.Group.Tolerances);
        foreach (var (entry, pierce, next) in entries)
        {
            token.ThrowIfCancellationRequested();
            var program = new Program(Mode.Absolute);
            program.Codes.Add(new RapidMove(pierce));
            program.Codes.Add(new LinearMove(entry) { Layer = LayerType.Leadin });
            program.Codes.Add(new LinearMove(next) { Layer = LayerType.Display });
            var execution = ExecutionMotionReader.ReadSupported(program, location, null, token);
            var result = LeadPathValidator.Check(execution, own, materials, pierceRadius, token);
            if (result.IsComplete && result.IsClear)
                return new CommonLinePerimeter(kerf, entry, pierce);
            reason ??= result.Reason;
        }
        var first = member.Owned[0];
        throw new NotSupportedException(FormattableString.Invariant(
            $"No lead fits the start of the common line between parts {ordinal + 1} and {IndexOf(parts, first.Partner) + 1} from ({first.Path.Start.X:0.####}, {first.Path.Start.Y:0.####}) to ({first.Path.End.X:0.####}, {first.Path.End.Y:0.####}): ")
            + (reason ?? "it does not run along a straight edge of the part's program.")
            + " Shorten the external lead-in, or cut the plate's common lines twice.");
    }

    private static int IndexOf(IReadOnlyList<Part> parts, Part part)
    {
        for (var i = 0; i < parts.Count; i++)
            if (ReferenceEquals(parts[i], part))
                return i;
        return -1;
    }

    private sealed record Member(CommonLineCutOrder Order, Part Part, IReadOnlyList<CommonLinePath> Paths,
        IReadOnlyList<CommonLineSharedCut> Owned, IReadOnlyList<CommonLinePocket> Pockets,
        IReadOnlyList<CommonLinePocketEdge> PocketEdges)
    {
        // A pocket owner's own common lines, cut first: set when its contours are prepared.
        public IReadOnlyList<IReadOnlyList<Vector>> SharedFirst { get; set; }
    }
}
