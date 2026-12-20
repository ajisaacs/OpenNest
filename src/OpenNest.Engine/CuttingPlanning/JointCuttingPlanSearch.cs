using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenNest.CNC;
using OpenNest.CNC.CuttingPlanning;
using OpenNest.Diagnostics;
using OpenNest.Geometry;

namespace OpenNest.Engine.CuttingPlanning;

/// <summary>
/// Plans whole parts and their emitted contour prefixes along a part order. Multi-part holed
/// requests first try one ranked hole chain per endpoint, then retain full backtracking.
/// A preserved order stays fixed. Otherwise the order comes from <see cref="CuttingPartOrder"/>;
/// when a part on it cannot be reached without crossing parts already cut, the search learns
/// "cut this part before those", keeps the parts cut before them and re-plans the rest. Once
/// nothing new can be learned, the remaining budget goes to a full search over every ready part.
/// Cut-off segments that must precede parts are left out of that search and placed into its
/// plan afterwards (<see cref="CutOffInsertion"/>); only when one fits nowhere are they searched
/// along with the parts.
/// </summary>
internal static class JointCuttingPlanSearch
{
    /// <summary>
    /// Expansions per entry and contour that a reordering attempt may spend without getting further
    /// along its order before it gives up and learns from the part that blocked it. Along an order
    /// the contours are those of the blocked part and of the part cut just before it.
    /// </summary>
    internal const int StallExpansionsPerEntry = 8;

    /// <summary>
    /// Stalls' worth of expansions each search that backtracks without a stall limit (the full
    /// pass along a kept order, and the sequence-free recovery and full passes once an order
    /// teaches nothing) may spend before it ends. Beyond that they only retry entry combinations
    /// of parts already cut, so the budget they would take goes to the lighter fallbacks instead.
    /// </summary>
    internal const int FallbackStalls = 2;

    /// <summary>
    /// Contours from which a part's middle steps are read one contour at a time instead of as a
    /// whole prefix. Parts with fewer always read the whole prefix, as they always have.
    /// </summary>
    internal const int ContinuedContours = 64;
    private const int MaximumRecoveryHoles = 30;
    // The most holes recovery's search alone served; parts with more try the reading-order sweep first.
    private const int SearchedRecoveryHoles = 16;

    /// <summary>LeadPrechecks counts S07 adapter evaluations — bounded work tracked separately from expansions.</summary>
    internal sealed record Outcome(CuttingPlanStatus Status, IReadOnlyList<FixedProgramPlacement> Order,
        IReadOnlyList<CuttingPlanFinding> Findings, int Expansions, int LeadPrechecks = 0);

    internal static Outcome Run(CuttingPlanSnapshot snapshot, CancellationToken token)
    {
        if (snapshot.PreservePartOrder)
            return Run(snapshot, token, new Walk(snapshot, token, []), []);
        // The parts are planned first, as if the attached cut-off segments were not there, and
        // the segments are placed into that plan. Only when one fits in no gap before its first
        // part is the whole plate searched again with the segments among the parts.
        var attached = CutOffInsertion.Attached(snapshot);
        var walk = new Walk(snapshot, token, attached);
        var outcome = Run(snapshot, token, walk, attached);
        if (attached.Length == 0 || outcome.Status != CuttingPlanStatus.Ready)
            return outcome;
        try
        {
            var inserted = CutOffInsertion.Insert(snapshot, outcome.Order, attached, walk.CountExpansion, token);
            if (inserted != null)
                return walk.Ready(walk.FollowSegments(inserted));
        }
        catch (BudgetExceededException)
        {
            return new(CuttingPlanStatus.NoSolutionWithinBudget, [], walk.Rejected, walk.Expansions, walk.LeadPrechecks);
        }
        catch (OperationCanceledException)
        {
            return new(CuttingPlanStatus.Canceled, [], [], walk.Expansions, walk.LeadPrechecks);
        }
        return Run(snapshot, token, new Walk(snapshot, token, [], walk.Expansions, walk.LeadPrechecks), []);
    }

    // Plans every placement but the excluded cut-offs, which count as cut from the start.
    private static Outcome Run(CuttingPlanSnapshot snapshot, CancellationToken token, Walk walk, int[] excluded)
    {
        var count = snapshot.Placements.Count;
        var maxContours = snapshot.Placements.Max(p => p.Prepared?.Count ?? 1);
        var stall = StallExpansionsPerEntry * snapshot.MaxEntries * maxContours;
        // Fixed programs have no entries to retry, so their search space is small and running
        // it out is a genuine refusal; only a search that regenerates programs is bounded.
        int? FallbackLimit() => snapshot.Placements.Any(p => p.Prepared != null)
            ? (int)System.Math.Min(int.MaxValue, walk.Expansions + (long)FallbackStalls * stall) : null;
        var preferEndpoints = count > 1 && maxContours > 1;
        // A supplied blank alone on its sheet (its holes are the whole part) goes to contour
        // recovery first; any other lone part keeps the plain search, whose routes are shorter.
        var doorAlone = count == 1 && maxContours > 1
            && snapshot.Placements[0].Material is { IsComplete: true, HasDisplayPerimeter: true };
        var planned = Enumerable.Range(0, count).Except(excluded).ToArray();
        try
        {
            if (snapshot.PreservePartOrder)
            {
                var keptSequence = Enumerable.Range(0, count).ToArray();
                // The order is fixed, so a tabbed part an approach cannot get around is passed over:
                // each pass that stops at one goes on from there with that part crossable.
                Node keptResume = null;
                while (true)
                {
                    var stopped = new List<Attempt>();
                    if (preferEndpoints)
                    {
                        var preferred = walk.Follow(keptSequence, stall, keptResume, preferredOnly: true);
                        if (preferred.Order != null)
                            return walk.Ready(preferred.Order);
                        var recovered = walk.Follow(keptSequence, stall, keptResume, contourRecovery: true);
                        if (recovered.Order != null)
                            return walk.Ready(recovered.Order);
                        stopped.AddRange([preferred, recovered]);
                    }
                    else
                    {
                        // The full pass below never stalls; this one only finds where a tabbed part blocks.
                        var plain = snapshot.AvoidsTabbedParts ? walk.Follow(keptSequence, stall, keptResume) : null;
                        if (plain?.Order != null)
                            return walk.Ready(plain.Order);
                        if (plain != null)
                            stopped.Add(plain);
                    }
                    if (PassOver(snapshot, stopped) is not { } onward)
                        break;
                    keptResume = onward;
                }
                var kept = walk.Follow(keptSequence, null, keptResume, expansionLimit: FallbackLimit());
                return kept.Order != null ? walk.Ready(kept.Order) : walk.Exhausted();
            }

            var centers = snapshot.Placements.Select(Arrival).ToArray();
            var prerequisites = Enumerable.Range(0, count)
                .Select(i => new HashSet<int>(snapshot.Dependencies.PrerequisitesOf(i).Except(excluded))).ToArray();

            var nesting = NestedOrder(snapshot, centers, prerequisites, token);
            // A large aligned grid with no required order is toured row by row; anything else,
            // and every replan after a learned rule, gets the general order.
            var extents = snapshot.Placements.Select(CutExtent).ToArray();
            var sequence = ClusterOrder(snapshot, extents, prerequisites, nesting, token)
                ?? (prerequisites.All(p => p.Count == 0) && extents.All(e => e != null)
                    && !snapshot.Placements.Any(p => p.IsCutOff)
                    ? GridOrder(snapshot, extents, nesting, token) : null)
                ?? Tour(snapshot, planned, snapshot.StartPoint, nesting);
            Node resume = null;
            // Swaps learned so far, newest last, and swaps taken back: a swap is a guess, and a
            // stall after it can mean the swapped pair is what blocks now.
            var swaps = new List<(Attempt Attempt, int[] Sequence, int First, int Then)>();
            var revoked = new HashSet<(int, int)>();
            // Where a part is cut can block a later approach without being crossed by it: the
            // part cut just before the crossed ones decides where the tool arrives from, and so
            // how they are entered and left. Order rules only move the crossed parts, so when a
            // swap is taken back, each part still to be cut after the blocked one is tried in
            // front of the earliest crossed part, nearest first: one stall-bounded pass each, from
            // the part before (if any), which is planned again facing the part now following it.
            IReadOnlyList<FixedProgramPlacement> PullForward(Attempt stopped, int[] stoppedSequence)
            {
                if (stopped.Blocked is not int blocked || stopped.Crossed.Count == 0)
                    return null;
                var back = stopped.Crossed.Min(part => Array.IndexOf(stoppedSequence, part));
                var kept = stoppedSequence.Take(back).ToHashSet();
                var arrival = stopped.BoundaryAt(back).Position;
                var resumeAt = stopped.BoundaryAt(back > 0 ? back - 1 : back);
                var later = stoppedSequence.Skip(Array.IndexOf(stoppedSequence, blocked) + 1);
                foreach (var part in later
                    .Where(part => prerequisites[part].All(kept.Contains))
                    .OrderBy(part => centers[part].DistanceTo(arrival)).ThenBy(part => part))
                {
                    int[] pulled = [.. stoppedSequence.Take(back), part,
                        .. stoppedSequence.Skip(back).Where(p => p != part)];
                    var pass = walk.Follow(pulled, stall, resumeAt, preferEndpoints,
                        prerequisites: prerequisites);
                    if (pass.Order != null)
                        return pass.Order;
                }
                return null;
            }
            while (true)
            {
                // A pass that teaches an order rule ends the round: the heavier passes would
                // only repeat the same blocked approach along the same order.
                Attempt attempt = null;
                Node onward = null;
                foreach (var (preferredOnly, contourRecovery) in preferEndpoints
                    ? new[] { (true, false), (false, true), (false, false) }
                    : doorAlone ? [(false, true), (false, false)] : [(false, false)])
                {
                    var pass = walk.Follow(sequence, stall, resume, preferredOnly, contourRecovery, prerequisites);
                    if (pass.Order != null)
                        return walk.Ready(pass.Order);
                    // Stopped at a tabbed part still avoided, after trying the entries that might
                    // clear it: pass over it and go on from there along the same order. It teaches
                    // no order rule, and the heavier passes are not tried first: on a plate of
                    // tabbed parts either costs far more search than it saves crossings.
                    onward = PassOver(snapshot, [pass]);
                    if (onward != null)
                        break;
                    if (Learn(pass, sequence, prerequisites, revoked, swaps))
                    {
                        attempt = pass;
                        break;
                    }
                }
                if (onward != null)
                {
                    resume = onward;
                    continue;
                }
                // Nothing new to learn after a swap: take back the newest swap, try pulling a
                // later part in front of the parts its attempt crossed, and otherwise learn the
                // plain rule that attempt would have taught instead, backing up from it.
                while (attempt == null && swaps.Count != 0)
                {
                    var (swapped, swappedSequence, first, then) = swaps[^1];
                    swaps.RemoveAt(swaps.Count - 1);
                    prerequisites[then].Remove(first);
                    revoked.Add((first, then));
                    if (PullForward(swapped, swappedSequence) is { } pulled)
                        return walk.Ready(pulled);
                    if (Learn(swapped, swappedSequence, prerequisites, revoked, swaps))
                    {
                        attempt = swapped;
                        sequence = swappedSequence;
                    }
                }
                if (attempt == null)
                {
                    // "Cut before" rules are a heuristic: a part blocked straight after another can
                    // still be reachable via a third. Search every order with what budget remains.
                    // A lone holed part has no part order to learn: its holes still get recovery.
                    if (preferEndpoints || maxContours > 1)
                    {
                        var recovery = walk.Follow(null, stall, null, contourRecovery: true,
                            expansionLimit: FallbackLimit());
                        if (recovery.Order != null)
                            return walk.Ready(recovery.Order);
                    }
                    var full = walk.Follow(null, null, null, expansionLimit: FallbackLimit());
                    return full.Order != null ? walk.Ready(full.Order) : walk.Exhausted();
                }
                // Back up to just before the earliest part the blocked approach crossed, keep the
                // parts cut before it, and re-plan the rest from where the tool is at that point.
                // The last kept part was planned facing the part that followed it in the old
                // order; when another part follows it now, it is planned again, in the same
                // place, facing that one.
                var back = attempt.Crossed.Min(part => Array.IndexOf(sequence, part));
                var rest = Tour(snapshot, sequence[back..], attempt.BoundaryAt(back).Position, nesting, sequence[..back]);
                var replan = back > 0 && rest.Length != 0 && rest[0] != sequence[back] ? back - 1 : back;
                resume = attempt.BoundaryAt(replan);
                sequence = [.. sequence.Take(back), .. rest];
            }
        }
        catch (BudgetExceededException)
        {
            return new(CuttingPlanStatus.NoSolutionWithinBudget, [], walk.Rejected, walk.Expansions, walk.LeadPrechecks);
        }
        catch (OperationCanceledException)
        {
            return new(CuttingPlanStatus.Canceled, [], [], walk.Expansions, walk.LeadPrechecks);
        }
    }

    /// <summary>
    /// The safest complete route a greedy walk finds, for when the strict search ran out of budget.
    /// From the start point it cuts, each step, the dependency-ready part whose own route breaks the
    /// fewest checks (most severe first), then the nearest. It ranks violating motions rather than
    /// refusing them, so the route needs the full replay before anyone sees it. It has one search
    /// budget of its own; null when that runs out or a part cannot be emitted at all.
    /// </summary>
    internal static IReadOnlyList<FixedProgramPlacement> SafestRoute(CuttingPlanSnapshot snapshot, CancellationToken token)
    {
        var walk = new Walk(snapshot, token, []);
        try
        {
            return walk.SafestRoute();
        }
        catch (BudgetExceededException)
        {
            return null;
        }
    }

    /// <summary>
    /// Plans windows of a safest route again along a changed part order (see
    /// <see cref="Walk.Resequence"/>), every call drawing on one search budget.
    /// </summary>
    internal sealed class Resequencer(CuttingPlanSnapshot snapshot, CancellationToken token)
    {
        private readonly Walk walk = new(snapshot, token, []);

        /// <summary>True once the budget ran out; every later call returns null.</summary>
        internal bool Exhausted { get; private set; }

        internal IReadOnlyList<FixedProgramPlacement> Cut(IReadOnlyList<FixedProgramPlacement> order,
            int[] sequence, int from, int to)
        {
            if (Exhausted)
                return null;
            try
            {
                return walk.Resequence(order, sequence, from, to);
            }
            catch (BudgetExceededException)
            {
                Exhausted = true;
                return null;
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException)
            {
                return null;
            }
        }
    }

    // The proposed order of these parts. A head-locked far-edge cut-off may be cut from either end,
    // and the walk tries the nearer end first, so the tour may reach it at either: each such
    // cut-off in turn is costed from its other end too, and keeps that end when the tour is
    // shorter. The parts before a sheet separator then finish beside the end it can be cut from,
    // rather than beside its origin-side start when that start lies beyond parts already cut.
    // When the rest of the plate is planned again, the parts cut before it count for the heat order.
    private static int[] Tour(CuttingPlanSnapshot snapshot, IReadOnlyList<int> parts, Vector start,
        CuttingNestedOrder.Context nesting, IReadOnlyList<int> cutBefore = null) =>
        Heated(snapshot, parts, start, nesting, TravelTour(snapshot, parts, start, nesting), cutBefore);

    // A large aligned grid's serpentine; with a heat start limit, its lines reordered so none
    // starts where the sheet is hot (CuttingHeatOrder.PlanPieces).
    private static int[] GridOrder(CuttingPlanSnapshot snapshot, Box[] extents, CuttingNestedOrder.Context nesting,
        CancellationToken token)
    {
        if (CuttingGridOrder.Lines(extents, snapshot.StartPoint, token) is not { } lines)
            return null;
        if (snapshot.Heat == null)
            return lines.SelectMany(line => line).ToArray();
        // The stride spreads the lines in passes (CuttingGridStride).
        var stride = CuttingGridStride.Current;
        var planned = !stride.IsPlain;
        if (planned)
            lines = CuttingGridStride.Pieces(lines, stride);
        var job = new CuttingHeatJob(snapshot.StartPoint, HeatItems(snapshot, nesting), null, snapshot.Heat, token);
        var (order, jumps, moved) = CuttingHeatOrder.PlanPieces(lines, job, planned);
        snapshot.HeatMoved = moved;
        snapshot.HeatJumps.Clear();
        snapshot.HeatJumps.UnionWith(jumps);
        return order;
    }

    // With a heat start limit (CuttingGridStride.Clusters), the parts of the plate's most common
    // size, when they form a grid and other parts remain, are cut as lattice lines (strided by
    // CuttingGridStride.Current) and the rest as single parts along their travel tour, all in one
    // heat walk, so odd parts do not decide whether the lattice gets the line order. Null when the plate has no such lattice, has cut-offs or nested parts outside
    // it, or a lattice part takes part in a required order.
    private static int[] ClusterOrder(CuttingPlanSnapshot snapshot, Box[] extents, HashSet<int>[] prerequisites,
        CuttingNestedOrder.Context nesting, CancellationToken token)
    {
        if (!CuttingGridStride.Clusters || snapshot.Heat == null || extents.Any(e => e == null)
            || snapshot.Placements.Any(p => p.IsCutOff))
            return null;
        var count = extents.Length;
        var lattice = Enumerable.Range(0, count)
            .GroupBy(part => (System.Math.Round(extents[part].Width, 2), System.Math.Round(extents[part].Length, 2)))
            .MaxBy(group => group.Count())?.ToArray();
        if (lattice == null || lattice.Length < CuttingGridOrder.MinimumParts || lattice.Length == count)
            return null;
        var inLattice = lattice.ToHashSet();
        var rest = Enumerable.Range(0, count).Where(part => !inLattice.Contains(part)).ToArray();
        if (lattice.Any(part => prerequisites[part].Count != 0)
            || rest.Any(part => prerequisites[part].Any(inLattice.Contains) || nesting.Inside[part].Count != 0))
            return null;
        if (CuttingGridOrder.Lines(lattice.Select(part => extents[part]).ToArray(), snapshot.StartPoint, token)
            is not { } local)
            return null;
        var lines = local.Select(line => line.Select(index => lattice[index]).ToArray()).ToArray();
        var stride = CuttingGridStride.Current;
        var planned = !stride.IsPlain;
        if (planned)
            lines = CuttingGridStride.Pieces(lines, stride);
        var singles = TravelTour(snapshot, rest, snapshot.StartPoint, nesting).Select(part => new[] { part });
        var job = new CuttingHeatJob(snapshot.StartPoint, HeatItems(snapshot, nesting), nesting.Prerequisites,
            snapshot.Heat, token);
        var (order, jumps, moved) = CuttingHeatOrder.PlanPieces([.. singles, .. lines], job, planned);
        snapshot.HeatMoved = moved;
        snapshot.HeatJumps.Clear();
        snapshot.HeatJumps.UnionWith(jumps);
        return order;
    }

    private static CuttingHeatItem[] HeatItems(CuttingPlanSnapshot snapshot, CuttingNestedOrder.Context nesting) =>
        snapshot.HeatItems ??= snapshot.Placements.Select((placement, part) =>
            HeatItem(placement, nesting.Centers[part], (nesting.Exits ?? nesting.Centers)[part])).ToArray();

    // With a heat start limit, the order leaves the tour for the nearest part the heat estimate
    // puts under the limit whenever the tour's next part is hotter (CuttingHeatOrder); the parts
    // it jumps to across cut parts are reached with the head raised. Parts nested in other parts keep the travel
    // tour, which keeps each host's group together.
    private static int[] Heated(CuttingPlanSnapshot snapshot, IReadOnlyList<int> parts, Vector start,
        CuttingNestedOrder.Context nesting, int[] order, IReadOnlyList<int> cutBefore)
    {
        if (snapshot.Heat == null || parts.Any(part => nesting.Inside[part].Count != 0))
            return order;
        var items = HeatItems(snapshot, nesting);
        var job = new CuttingHeatJob(start, items, nesting.Prerequisites, snapshot.Heat, nesting.Token);
        var replan = cutBefore == null ? null
            : new CuttingHeatReplan(cutBefore, snapshot.StartPoint, snapshot.HeatMoved, snapshot.HeatJumps);
        var (heated, jumps, moved) = CuttingHeatOrder.Plan(order, job, replan);
        snapshot.HeatMoved = moved || cutBefore != null && snapshot.HeatMoved;
        // A replan keeps the jumps of the parts already cut and decides those of the rest anew.
        snapshot.HeatJumps.ExceptWith(parts);
        snapshot.HeatJumps.UnionWith(jumps);
        return heated;
    }

    // A part's cut extent, cut length and pierces as its program stands, for the heat estimate.
    private static CuttingHeatItem HeatItem(FixedProgramPlacement placement, Vector arrival, Vector exit)
    {
        var length = 0.0;
        var pierces = 0;
        var torchOn = false;
        foreach (var motion in placement.Execution.Motions)
        {
            var cuts = !motion.Rapid && motion.Layer is LayerType.Cut or LayerType.Display or LayerType.Leadin
                or LayerType.Leadout or LayerType.Break;
            if (cuts)
            {
                length += motion.Length;
                if (!torchOn)
                    pierces++;
            }
            torchOn = cuts;
        }
        var extent = CutExtent(placement) ?? new Box(arrival.X, arrival.Y, 0, 0);
        return new(arrival, exit, extent, length, pierces, placement.Prepared != null && !placement.IsCutOff,
            TakesSafetyRaise: placement.Prepared != null || placement.IsCutOff);
    }

    private static int[] TravelTour(CuttingPlanSnapshot snapshot, IReadOnlyList<int> parts, Vector start,
        CuttingNestedOrder.Context nesting)
    {
        var order = CuttingNestedOrder.Plan(parts, start, nesting);
        if (nesting.Exits == null)
            return order;
        var length = Length(order, start, nesting);
        foreach (var cut in parts.Where(part => snapshot.Placements[part].Reversed != null).Order())
        {
            var reversed = snapshot.Placements[cut].Reversed;
            var arrivals = nesting.Centers.ToArray();
            var exits = nesting.Exits.ToArray();
            arrivals[cut] = Arrival(reversed);
            exits[cut] = Exit(reversed);
            var flipped = nesting with { Centers = arrivals, Exits = exits };
            var candidate = CuttingNestedOrder.Plan(parts, start, flipped);
            var candidateLength = Length(candidate, start, flipped);
            if (candidateLength >= length - 1e-9)
                continue;
            (order, length, nesting) = (candidate, candidateLength, flipped);
        }
        return order;
    }

    // The tour's modeled travel: from the start to each part's arrival, then from its exit onward.
    private static double Length(IReadOnlyList<int> order, Vector start, CuttingNestedOrder.Context nesting)
    {
        var length = 0.0;
        var position = start;
        foreach (var part in order)
        {
            length += position.DistanceTo(nesting.Centers[part]);
            position = (nesting.Exits ?? nesting.Centers)[part];
        }
        return length;
    }

    // Captured containment (never learned rules) and each host's placed cut contours.
    private static CuttingNestedOrder.Context NestedOrder(CuttingPlanSnapshot snapshot, Vector[] centers,
        HashSet<int>[] prerequisites, CancellationToken token)
    {
        var exits = snapshot.Placements.Any(IsFixed) ? snapshot.Placements.Select(Exit).ToArray() : null;
        var visits = snapshot.Placements.Select(p => Visits(p, token)).ToArray();
        var inside = snapshot.Placements.Select((placement, host) => placement.IsCutOff ? []
            : snapshot.Dependencies.PrerequisitesOf(host).Where(p => !snapshot.Placements[p].IsCutOff).ToArray()).ToArray();
        var contours = new Dictionary<int, Entity[]>();
        return new(centers, prerequisites, inside, (host, position) =>
        {
            if (!contours.TryGetValue(host, out var entities))
                contours[host] = entities = snapshot.Placements[host].Execution.Motions
                    .Where(m => !m.Rapid && m.Layer is LayerType.Cut or LayerType.Display && m.Curve != null)
                    .Select(m => m.Curve.ToEntity()).ToArray();
            return entities.Length == 0 ? centers[host]
                : entities.Select(e => e.ClosestPointTo(position)).MinBy(point => point.DistanceTo(position));
        }, token, exits, visits.Any(v => v != null) ? visits : null);
    }

    // Whether the pass stopped at a part whose approach crossed a tabbed part the capture still
    // avoids (see CuttingPlanSnapshot.AvoidsTabbedParts) and may pass over. A capture that never
    // passes over them learns an order rule from that stall instead.
    private static bool StoppedAtTabbed(CuttingPlanSnapshot snapshot, Attempt pass) =>
        snapshot is { AvoidsTabbedParts: true, PassesOverTabbedParts: true } && pass.Blocked != null
        && pass.CrossedTabbed.Any(part => !snapshot.CrossableTabbedParts.Contains(part + 1));

    // Lets rapids pass over the tabbed parts still avoided that the heaviest of these stopped
    // passes crossed on its blocked approach. Returns the part boundary that pass was blocked at,
    // to go on from; null when no pass stopped at a tabbed part still avoided.
    private static Node PassOver(CuttingPlanSnapshot snapshot, IReadOnlyList<Attempt> stopped)
    {
        for (var index = stopped.Count - 1; index >= 0; index--)
        {
            var pass = stopped[index];
            if (!StoppedAtTabbed(snapshot, pass))
                continue;
            foreach (var part in pass.CrossedTabbed.Order())
                snapshot.AllowCrossing(part + 1);
            return pass.Boundary;
        }
        return null;
    }

    // When the approach crossed the part cut just before the one it left from, and no part but
    // those two, the tool went on past that part and came back across it: "cut those two the
    // other way round", so the tool leaves from the nearer one (two stacked strips, cut far one
    // first). An approach that crosses other parts too would still cross them. Otherwise "cut the
    // blocked part before every part whose cut contour its approach crossed", unless that
    // would contradict an order already required. When every such rule would (a sheet separator
    // is cut after everything), the blocked part cannot come earlier, so the tool must arrive
    // from beyond those parts instead: "cut the part it left from before them". False when
    // nothing new was learned.
    // A swap is recorded in 'swaps' so a later stall can take it back; swaps in 'revoked' are
    // never learned again.
    private static bool Learn(Attempt attempt, int[] sequence, HashSet<int>[] prerequisites,
        HashSet<(int, int)> revoked,
        List<(Attempt Attempt, int[] Sequence, int First, int Then)> swaps)
    {
        if (Swap(attempt, prerequisites, revoked) is var (last, previous))
        {
            prerequisites[previous].Add(last);
            swaps.Add((attempt, sequence, last, previous));
            return true;
        }
        var rules = Rules(attempt, prerequisites).ToArray();
        foreach (var (first, then) in rules)
            prerequisites[then].Add(first);
        return rules.Length != 0;
    }

    // True when a crossing of the blocked part's approach would teach a new order rule.
    private static bool CanLearn(Attempt attempt, HashSet<int>[] prerequisites) =>
        Swap(attempt, prerequisites, []) != null || Rules(attempt, prerequisites).Any();

    // The swap Learn would try first, as (cut first, cut then), unless it was taken back.
    private static (int First, int Then)? Swap(Attempt attempt, HashSet<int>[] prerequisites,
        HashSet<(int, int)> revoked) =>
        attempt.Blocked is int && attempt.LastCut?.SourceOrdinal is int last
            && attempt.CutBeforeLast?.SourceOrdinal is int previous
            && attempt.Crossed.Contains(previous)
            && attempt.Crossed.All(crossed => crossed == previous || crossed == last)
            && !prerequisites[previous].Contains(last)
            && !Precedes(previous, last, prerequisites) && !revoked.Contains((last, previous))
            ? (last, previous) : null;

    // The plain rules Learn adds when there is no swap to try, as (cut first, cut then) pairs.
    private static IEnumerable<(int First, int Then)> Rules(Attempt attempt, HashSet<int>[] prerequisites)
    {
        if (attempt.Blocked is not int blocked)
            return [];
        var before = New(blocked);
        return before.Length != 0 || attempt.LastCut?.SourceOrdinal is not int departed ? before : New(departed);

        (int, int)[] New(int first) => attempt.Crossed.Order()
            .Where(crossed => crossed != blocked && crossed != first && !prerequisites[crossed].Contains(first)
                && !Precedes(crossed, first, prerequisites))
            .Select(crossed => (first, crossed)).ToArray();
    }

    // True when 'first' must already come before 'second' through the prerequisite chain.
    private static bool Precedes(int first, int second, HashSet<int>[] prerequisites)
    {
        var seen = new HashSet<int>();
        var pending = new Stack<int>(prerequisites[second]);
        while (pending.Count != 0)
        {
            var part = pending.Pop();
            if (part == first)
                return true;
            if (seen.Add(part))
                foreach (var prerequisite in prerequisites[part])
                    pending.Push(prerequisite);
        }
        return false;
    }

    // Where the tool reaches a part, for ordering only: the center of its placed cut material,
    // or a cut-off's start. A cut-off runs from a fixed edge, so it is entered at its start and
    // left at its far end (Exit); its middle is neither.
    private static Vector Center(FixedProgramPlacement placement) =>
        placement.IsCutOff && placement.Execution.Motions.FirstOrDefault(m => !m.Rapid) is { Start: { } start }
            ? start
            : CutExtent(placement)?.Center ?? placement.Execution.DeparturePoint;

    // A program the planner keeps as given (a locked part or a cut-off): its pierce and departure
    // are known, so the order is costed from them rather than from its center.
    private static bool IsFixed(FixedProgramPlacement placement) =>
        placement.Prepared == null && placement.Execution.Motions.Any(m => !m.Rapid);

    // Where the tool reaches a part, for ordering only: a fixed program's first cut, otherwise its center.
    private static Vector Arrival(FixedProgramPlacement placement) =>
        IsFixed(placement) && placement.Execution.Motions.First(m => !m.Rapid) is { Start: { } start }
            ? start
            : Center(placement);

    // Where the tool leaves a part, for ordering only: a fixed program's departure, otherwise its center.
    private static Vector Exit(FixedProgramPlacement placement) =>
        IsFixed(placement) ? placement.Execution.DeparturePoint : Center(placement);

    /// <summary>Cut extents at least this many times longer than wide make a part slender.</summary>
    internal const double SlenderAspect = 3;

    // Where the order may reach and leave a slender regenerated part with holes: its holes are cut
    // first and its outside entry then leaves beside them toward the next part, so the tool is at a
    // hole, possibly at one end of a long strip. Null for any other part, which keeps its center: a
    // hole-less part's entry faces whatever comes next, so no point of it is likelier than another.
    private static Vector[] Visits(FixedProgramPlacement placement, CancellationToken token)
    {
        if (placement.Prepared is not { HasCutPerimeter: true, PerimeterOrdinal: > 0 } prepared
            || CutExtent(placement) is not { } box)
            return null;
        var across = box.Right - box.Left;
        var up = box.Top - box.Bottom;
        if (System.Math.Min(across, up) <= 0 || System.Math.Max(across, up) < SlenderAspect * System.Math.Min(across, up))
            return null;
        var holes = prepared.HoleCenters(token).Take(prepared.PerimeterOrdinal)
            .Where(c => c != null).Select(c => c!.Value + placement.Location).ToArray();
        if (holes.Length <= MaxVisitPoints)
            return holes.Length == 0 ? null : holes;
        // Evenly spread, the first and last included.
        return Enumerable.Range(0, MaxVisitPoints)
            .Select(i => holes[(int)System.Math.Round(i * (holes.Length - 1) / (double)(MaxVisitPoints - 1))]).ToArray();
    }

    private const int MaxVisitPoints = 12;

    // The extent of the part's placed cut material, or null when it has none.
    private static Box CutExtent(FixedProgramPlacement placement)
    {
        var cuts = placement.Execution.Motions
            .Where(m => !m.Rapid && m.Layer is LayerType.Cut or LayerType.Display && m.Curve != null)
            .Select(m => m.Curve.ToEntity().BoundingBox).ToList();
        return cuts.Count == 0 ? null : cuts.GetBoundingBox();
    }

    internal static CuttingPlanFinding Finding(FixedProgramPlacement source, PostVerificationKind? kind, string message) =>
        new(source.SourceOrdinal, source.SourcePart, null, null, kind, message);

    internal static IEnumerable<CuttingPlanFinding> Map(CuttingPlanSnapshot snapshot, IEnumerable<PostVerificationFinding> findings) =>
        findings.Select(f =>
        {
            var source = f.PartNumber is { } p ? snapshot.Placements[p - 1] : null;
            var other = f.OtherPartNumber is { } o ? snapshot.Placements[o - 1] : null;
            return new CuttingPlanFinding(source?.SourceOrdinal, source?.SourcePart,
                other?.SourceOrdinal, other?.SourcePart, f.Kind, f.Message)
            { Witness = f };
        });

    /// <summary>
    /// The forward DFS over the next part on a given order and its emitted contour prefixes.
    /// Attempts share one expansion budget and one list of rejected findings.
    /// </summary>
    private sealed class Walk(CuttingPlanSnapshot snapshot, CancellationToken token, int[] excluded,
        int expansions = 0, int leadPrechecks = 0)
    {
        private readonly List<CuttingPlanFinding> rejected = [];
        // Placements this walk never cuts and counts as cut from the start (attached cut-offs).
        private readonly HashSet<int> excluded = [.. excluded];
        private readonly LeadMaterialSet materials =
            new(snapshot.Placements.Where(p => !p.IsCutOff).Select(p => p.Material));
        // One feasibility adapter per source part per captured planning attempt: verdicts
        // memoize per owned choice for the attempt, never statically or across attempts.
        private readonly Dictionary<int, ContourEntryFeasibility> feasibility = [];
        // Lead/material verdicts for exact curves, shared by prechecks and prefix checks of this
        // walk: each prefix repeats its earlier contours' leads. Replay never uses it.
        private readonly LeadContactMemo leadContacts = new();
        private readonly HashSet<int> reportedNoFit = [];
        // Finished's last order and its flags.
        private FixedProgramPlacement[] finishedOrder;
        private bool[] finishedFlags;
        private readonly HashSet<int> reportedNoScrap = [];
        // The perimeter pierce-zone fallback's scrap geometry, built on first use.
        private ScrapPierceSearch scrapPierces;
        private readonly Dictionary<int, Entity[]> hostContours = [];

        internal int Expansions { get; private set; } = expansions;

        /// <summary>Lead precheck evaluations, tracked apart from DFS expansions: they are work, not free.</summary>
        internal int LeadPrechecks { get; private set; } = leadPrechecks;

        internal IReadOnlyList<CuttingPlanFinding> Rejected => rejected.Distinct().ToArray();

        internal Outcome Ready(IReadOnlyList<FixedProgramPlacement> order) =>
            new(CuttingPlanStatus.Ready, order, [], Expansions, LeadPrechecks);

        // Entries are capped; exhaustion is not a proof over all possible entries.
        internal Outcome Exhausted()
        {
            var status = snapshot.Placements.Any(p => p.Prepared != null)
                ? CuttingPlanStatus.NoSolutionWithinBudget
                : rejected.Any(f => f.Kind == PostVerificationKind.Incomplete)
                    ? CuttingPlanStatus.UnsupportedGeometry : CuttingPlanStatus.ConstraintConflict;
            return new(status, [], Rejected, Expansions, LeadPrechecks);
        }

        /// <summary>
        /// Follows <paramref name="sequence"/> from <paramref name="resume"/> (or the start point);
        /// a null sequence tries every dependency-ready part, nearest first.
        /// With a stall limit the attempt ends once that many expansions pass without getting
        /// further along the order; it never backtracks behind its starting node.
        /// With <paramref name="prerequisites"/>, an approach into a cutoff that crosses parts
        /// already cut ends the attempt at once when that teaches "cut it before them".
        /// With <paramref name="expansionLimit"/>, the attempt ends once the walk's expansions reach it.
        /// </summary>
        internal Attempt Follow(int[] sequence, int? stall, Node resume, bool preferredOnly = false, bool contourRecovery = false,
            HashSet<int>[] prerequisites = null, int? expansionLimit = null)
        {
            var root = resume ?? new Node([], snapshot.StartPoint, snapshot.NewReleasedState(planning: true), null, null);
            var attempt = new Attempt(sequence);
            var progressExpansions = Expansions;
            var stack = new Stack<Frame>();
            stack.Push(new(root));
            try
            {
                while (stack.Count != 0)
                {
                    token.ThrowIfCancellationRequested();
                    var frame = stack.Peek();
                    var node = frame.Node;
                    if (node.Order.Length == snapshot.Placements.Count - excluded.Count)
                    {
                        attempt.Order = node.Order;
                        return attempt;
                    }
                    // A pass held to a share of the budget ends there, as a stalled one does.
                    if (expansionLimit is int end && Expansions >= end)
                        return attempt;
                    // A cutoff is a fixed program cut the same way wherever it goes, so replanning
                    // the parts before it can only change where its approach starts. Cutting it
                    // earlier never makes its own cut harder, and a sheet separator that cannot come
                    // earlier needs the approach from elsewhere; learn that rather than stall here.
                    if (prerequisites != null && sequence != null && attempt.Blocked is int blocked
                        && snapshot.Placements[blocked].IsCutOff && CanLearn(attempt, prerequisites))
                        return attempt;
                    if (attempt.Advance(node))
                        progressExpansions = Expansions;
                    else if (stall is int limit && Expansions - progressExpansions > StallLimit(limit, attempt))
                    {
                        if (sequence != null || !contourRecovery)
                            return attempt;
                        // Diversify the first whole part rather than spending the remainder
                        // on endpoints of a stalled root's already completed prefix.
                        while (stack.Count > 1)
                            stack.Pop().Children?.Dispose();
                        attempt.Restart();
                        progressExpansions = Expansions;
                        continue;
                    }
                    frame.Children ??= OrderedChildren(node, sequence, attempt, preferredOnly, contourRecovery).GetEnumerator();
                    if (!frame.Children.MoveNext())
                    {
                        stack.Pop().Children.Dispose();
                        continue;
                    }
                    stack.Push(new(frame.Children.Current.Node));
                }
                return attempt;
            }
            finally
            {
                // Ready, stalled, canceled and budget-exhausted searches can all leave
                // suspended siblings. Release their captured prefixes on every exit.
                foreach (var frame in stack)
                    frame.Children?.Dispose();
            }
        }

        // Along an order, the stall scales with the part the attempt cannot get past and the part
        // cut just before it, whose departure a retry changes: one many-holed part elsewhere on the
        // plate must not let every blocked part replay its predecessors' entries for that long.
        private int StallLimit(int limit, Attempt attempt)
        {
            if (attempt.Blocked is not int blocked)
                return limit;
            var contours = snapshot.Placements[blocked].Prepared?.Count ?? 1;
            if (attempt.LastCut is { } last)
                contours = System.Math.Max(contours, last.Prepared?.Count ?? 1);
            return (int)System.Math.Min(limit, (long)StallExpansionsPerEntry * snapshot.MaxEntries * contours);
        }

        /// <summary>
        /// The NEXT cut's center that the outside entry should face, or null for the last
        /// part. Supplied order: the next not-yet-finished part in that order (the sequence
        /// is re-read after every learned-order replan). Sequence-free fallback: nearest
        /// dependency-ready remaining part once the current part counts as finished, stable
        /// ordinal ties. Never the current or a finished part, and never a cut-off segment: a
        /// segment is a short fixed cut on the way to the part after it, which the entry
        /// should face, so a kept order with segments gets the entries planned without them.
        /// Global coordinates.
        /// </summary>
        private Vector? LookAheadCenter(Node node, int[] sequence, FixedProgramPlacement source) =>
            NextCut(node, sequence, source) is { } next ? Facing(source, next) : null;

        private FixedProgramPlacement NextCut(Node node, int[] sequence, FixedProgramPlacement source)
        {
            var cut = Finished(node);
            bool Done(int ordinal) => ordinal == source.SourceOrdinal || Cut(node, cut, ordinal);
            if (sequence != null)
                for (var i = node.Order.Length + 1; i < sequence.Length; i++)
                    if (!Done(sequence[i]) && !IsSegment(snapshot.Placements[sequence[i]]))
                        return snapshot.Placements[sequence[i]];
            var from = Exit(source);
            FixedProgramPlacement best = null;
            var bestDistance = double.PositiveInfinity;
            foreach (var candidate in snapshot.Placements
                         .Where(p => !Done(p.SourceOrdinal) && !IsSegment(p)
                             && snapshot.Dependencies.IsReady(p.SourceOrdinal, Done))
                         .OrderBy(p => p.SourceOrdinal))
            {
                var distance = Center(candidate).DistanceTo(from);
                if (distance < bestDistance - 1e-9)
                {
                    bestDistance = distance;
                    best = candidate;
                }
            }
            return best;
        }

        // A non-separating cut-off: one trimmed segment of a line, never a look-ahead target.
        private static bool IsSegment(FixedProgramPlacement placement) =>
            placement is { IsCutOff: true, SeparatesSheet: false };

        // Where the tool may have to go next, in global coordinates: the look-ahead point and,
        // for an ordinary next part, the corners of its cut extent. Its pierce can be anywhere
        // on it, so an outside entry that sees all of them leaves the most ways open.
        private Vector[] SightTargets(Node node, int[] sequence, FixedProgramPlacement source)
        {
            if (NextCut(node, sequence, source) is not { } next)
                return [];
            var facing = Facing(source, next);
            var cuts = next.Execution.Motions
                .Where(m => !m.Rapid && m.Layer is LayerType.Cut or LayerType.Display && m.Curve != null)
                .Select(m => m.Curve.ToEntity().BoundingBox).ToList();
            if (cuts.Count == 0 || facing != Center(next))
                return [facing];
            var box = cuts.GetBoundingBox();
            return [facing, new(box.Left, box.Bottom), new(box.Right, box.Bottom), new(box.Left, box.Top), new(box.Right, box.Top)];
        }

        // The next cut as seen from the current part. A host's center lies in the middle of
        // its cutout, among the parts nested there; a part inside it leaves toward the
        // nearest of the host's own contours instead.
        private Vector Facing(FixedProgramPlacement source, FixedProgramPlacement next)
        {
            if (next.IsCutOff && !source.IsCutOff)
                return CutOffArrival(source, next);
            if (source.IsCutOff || next.IsCutOff
                || !snapshot.Dependencies.PrerequisitesOf(next.SourceOrdinal).Contains(source.SourceOrdinal))
                return Center(next);
            if (!hostContours.TryGetValue(next.SourceOrdinal, out var contours))
                hostContours[next.SourceOrdinal] = contours = next.Execution.Motions
                    .Where(m => !m.Rapid && m.Layer is LayerType.Cut or LayerType.Display && m.Curve != null)
                    .Select(m => m.Curve.ToEntity()).ToArray();
            var from = Center(source);
            return contours.Length == 0 ? Center(next)
                : contours.Select(c => c.ClosestPointTo(from)).MinBy(point => point.DistanceTo(from));
        }

        // A cut-off is entered at its start. A head-locked far-edge segment may be cut from either
        // end and the search tries the nearer first, so the part before it faces that end: facing
        // the origin-side start from beside the far edge leaves the part on the wrong side, and
        // the rapid back to the far edge then runs over the part just cut.
        private static Vector CutOffArrival(FixedProgramPlacement source, FixedProgramPlacement cutOff)
        {
            var start = Center(cutOff);
            if (cutOff.Reversed is not { } reversed)
                return start;
            var from = Center(source);
            var reversedStart = Center(reversed);
            return reversedStart.DistanceTo(from) < start.DistanceTo(from) ? reversedStart : start;
        }

        /// <summary>
        /// Nearest-first BETWEEN source parts (fallback search keeps its tour), but inside
        /// one part and contour stage the automatic rank leads — OrderBy(Distance) alone
        /// would undo the look-ahead facing. Legacy (unranked) children keep distance order.
        /// </summary>
        private IEnumerable<Edge> OrderedChildren(Node node, int[] sequence, Attempt attempt, bool preferredOnly, bool contourRecovery)
        {
            // A prescribed next part (or an active part's next contour) has a single
            // source. Expand already yields its contour/entry rank order, so emit and
            // validate a sibling only when DFS reaches it. Free whole-part selection
            // still needs every source's distances before it can rank them. Recovery
            // instead visits dependency-ready sources lazily by their material centers.
            if (sequence != null || node.Active != null || contourRecovery)
                return Expand(node, sequence, attempt, preferredOnly, contourRecovery);
            var edges = Expand(node, sequence, attempt, preferredOnly, contourRecovery).ToList();
            if (edges.Count <= 1)
                return edges.ToArray();
            // Stable source order: the minimum incremental rapid per source, ties ordinal.
            var sourceOrder = edges.GroupBy(e => e.Ordinal)
                .OrderBy(g => g.Min(e => e.Distance)).ThenBy(g => g.Key)
                .SelectMany((g, rank) => g.Select(e => (Edge: e, Rank: rank)))
                .ToDictionary(x => x.Edge, x => x.Rank);
            return edges
                .OrderBy(e => sourceOrder[e])
                .ThenBy(e => e.ContourRank)
                .ThenBy(e => e.Contour)
                .ThenBy(e => e.Rank)
                .ThenBy(e => e.Distance)
                .ThenBy(e => e.Entry)
                .ToArray();
        }

        private IEnumerable<Edge> Expand(Node node, int[] sequence, Attempt attempt, bool preferredOnly, bool contourRecovery)
        {
            IEnumerable<FixedProgramPlacement> sources;
            if (node.Active is { } active)
                sources = [active.Source];
            else
            {
                var cut = Finished(node);
                bool Done(int ordinal) => Cut(node, cut, ordinal);
                sources = sequence == null
                    ? snapshot.Placements.Where(p => !Done(p.SourceOrdinal)
                        && snapshot.Dependencies.IsReady(p.SourceOrdinal, Done))
                    : snapshot.Dependencies.IsReady(sequence[node.Order.Length], Done)
                        ? [snapshot.Placements[sequence[node.Order.Length]]] : [];
            }
            if (contourRecovery)
                sources = sources.OrderBy(p => Center(p).DistanceTo(node.Position)).ThenBy(p => p.SourceOrdinal);
            foreach (var source in sources)
            {
                token.ThrowIfCancellationRequested();
                if (source.Prepared == null)
                {
                    // A head-locked far-edge cutoff segment may be cut from either end: nearer first.
                    var variants = source.Reversed == null ? [source]
                        : new[] { source, source.Reversed }.OrderBy(v => v.Execution.RapidDistanceFrom(node.Position)).ToArray();
                    foreach (var cut in variants)
                    {
                        CountExpansion(source);
                        var checker = node.Checker.Copy();
                        if (Check(cut, cut.Execution, node.Position, checker, attempt))
                            // A segment is transparent to the part after it: that part ranks its outside entry
                            // from where the tool was before the segment, as planned without it. Its hole
                            // route starts where the tool is, the segment's end, as FollowSegments plans it.
                            yield return new(new([.. node.Order, cut], cut.Execution.DeparturePoint, checker, null, node,
                                    IsSegment(cut) ? node.RoutePosition : null),
                                cut.Execution.RapidDistanceFrom(node.Position), cut.SourceOrdinal, -1, -1);
                    }
                    continue;
                }
                var prepared = source.Prepared;
                // Recovery solves the part's hole transitions, its outside last. A supplied blank's
                // display perimeter is never cut, so its holes alone are the part.
                if (contourRecovery && HasRecoverableHoles(source) && prepared.Count > 1
                    && prepared.PerimeterOrdinal <= MaximumRecoveryHoles && node.Active == null)
                {
                    foreach (var edge in RecoverPart(node, sequence, source, attempt))
                        yield return edge;
                    continue;
                }
                if (prepared.HasCutPerimeter && prepared.Count > 1 && node.Active == null)
                {
                    // Selecting an endpoint does not cut it. Each endpoint owns a separate
                    // branch, whose holes are still emitted first and checked normally.
                    CountExpansion(source);
                    var perimeters = AutomaticEntries(node, sequence, source, prepared.PerimeterOrdinal);
                    for (var index = 0; index < perimeters.Count; index++)
                    {
                        CountExpansion(source);
                        var state = new ActivePart(source, [], node.Position, node.Checker, 0, node,
                            perimeters[index]);
                        yield return new(new(node.Order, node.Position, node.Checker, state, null),
                            Center(source).DistanceTo(node.Position), source.SourceOrdinal, -1, index, index);
                    }
                    continue;
                }
                var preference = node.Active?.Preference;
                if (node.Active?.Perimeter is { } outside && preference == null)
                    preference = PlanHoles(node.Active.Source, node.Active.Boundary.Position, outside);
                var choices = node.Active?.Choices ?? [];
                var arrival = node.Active?.Arrival ?? node.Position;
                // The part's scribes are toured from where the head arrives at the part.
                var approach = arrival - source.Location;
                var before = node.Active?.Before ?? node.Checker;
                var boundary = node.Active?.Boundary ?? node;
                var chosen = choices.Select(e => e.ContourOrdinal).ToHashSet();
                var contours = prepared.HasCutPerimeter && choices.Length == prepared.Count - 1 ? new[] { prepared.PerimeterOrdinal }
                    : Enumerable.Range(0, prepared.PerimeterOrdinal).Where(c => !chosen.Contains(c));
                // First try one ranked hole chain per endpoint. A later-part failure then
                // changes the endpoint before replaying all earlier hole combinations.
                // The retained pass below still searches every entry and hole order.
                if (preference != null)
                    contours = contours.OrderBy(preference.RankOf).ThenBy(c => c);
                if (preferredOnly && preference != null)
                    contours = contours.Take(1);
                foreach (var contour in contours)
                {
                    token.ThrowIfCancellationRequested();
                    IReadOnlyList<ContourChoice> entries;
                    var contourRank = 0;
                    if (node.Active?.Perimeter is { } perimeter)
                    {
                        if (contour == prepared.PerimeterOrdinal)
                            entries = [preference.RaisesPerimeter && !perimeter.RaisesArrival
                                ? perimeter with { RaisesArrival = true } : perimeter];
                        else
                        {
                            contourRank = preference.RankOf(contour);
                            var downstream = preference.Route.Skip(contourRank + 1)
                                .FirstOrDefault(c => !chosen.Contains(c), -1);
                            var target = downstream < 0 ? preference.PerimeterPierce
                                : preference.Pierces[downstream];
                            // The coarse pass already checked one owned, lead-feasible entry
                            // for this hole. Do not prepare every alternate before trying it.
                            // The subsequent full pass still enumerates and checks them all.
                            if (preferredOnly && preference.Entries.TryGetValue(contour, out var first))
                                entries = [first];
                            else
                            {
                                // The first hole is entered from the end of the part's scribes and open cuts.
                                var local = choices.Length == 0 && prepared.OpeningDeparture(approach, token) is { } opened
                                    ? opened : node.Position - source.Location;
                                entries = SelectEntries(source, contour, target, local);
                                if (preference.Entries.TryGetValue(contour, out var preferred))
                                    entries = entries.OrderBy(e => e.Point.DistanceTo(preferred.Point)
                                        <= PostVerificationGeometry.Epsilon ? 0 : 1).ToArray();
                                if (preference.Jumps.Contains(contour))
                                    entries = entries.Select(e => Raised(e, preference.Jumps)).ToArray();
                            }
                        }
                    }
                    else
                    {
                        CountExpansion(source);
                        entries = AutomaticEntries(node, sequence, source, contour);
                    }
                    if (entries.Count == 0)
                        continue;
                    var entryCount = preferredOnly && node.Active?.Perimeter != null ? System.Math.Min(1, entries.Count) : entries.Count;
                    for (var entry = 0; entry < entryCount; entry++)
                    {
                        CountExpansion(source); // Before emission/native queries, including rejected candidates.
                        var prefix = choices.Append(entries[entry]).ToArray();
                        // A many-holed part's middle steps check only the contour they add; the full
                        // prefix runs when that cannot be done exactly, and always for the last contour.
                        if (Continues(source, choices, prefix)
                            && ContinueContour(source, entries[entry], node, attempt) is { } step)
                        {
                            if (step.Checker == null) continue;
                            var added = node.Active.Distance + step.Execution.RapidDistanceFrom(node.Position);
                            yield return new(new Node(node.Order, step.Execution.DeparturePoint, step.Checker,
                                    new(source, prefix, arrival, before, added, boundary,
                                        node.Active.Perimeter, preference), null),
                                added - node.Active.Distance, source.SourceOrdinal, contour, entry, entry, contourRank);
                            continue;
                        }
                        Program program;
                        OwnedExecution execution;
                        try
                        {
                            program = prefix.Length == prepared.Count ? prepared.Emit(prefix, approach)
                                : prepared.EmitPrefix(prefix, approach);
                            execution = ExecutionMotionReader.Read(program, source.Location, arrival, token);
                        }
                        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or ArithmeticException or NotSupportedException)
                        {
                            rejected.Add(Finding(source, PostVerificationKind.Incomplete,
                                $"Contour {contour}, entry {entry} emission refused: {ex.Message}"));
                            continue; // Retain emitter semantics, never repair/shorten invalid lead styles.
                        }
                        // Prefix includes all earlier cuts and scribes. Replay from BEFORE the whole part.
                        var checker = before.Copy();
                        if (!Check(source, execution, arrival, checker, attempt, prefix)) continue;
                        var distance = execution.RapidDistanceFrom(arrival);
                        var next = prefix.Length == prepared.Count
                            ? new Node([.. node.Order, source.Propose(program, execution, prefix, approach, token)],
                                execution.DeparturePoint, checker, null, boundary)
                            : new Node(node.Order, execution.DeparturePoint, checker,
                                new(source, prefix, arrival, before, distance, boundary,
                                    node.Active?.Perimeter, preference), null);
                        yield return new(next, distance - (node.Active?.Distance ?? 0), source.SourceOrdinal,
                            contour, entry, entry, contourRank);
                    }
                }
            }
        }

        // A part whose holes recovery can order: one with a cut perimeter, which it cuts last, or
        // a supplied blank whose display perimeter is never cut.
        private static bool HasRecoverableHoles(FixedProgramPlacement source) =>
            source.Prepared.HasCutPerimeter || source.Material is { IsComplete: true, HasDisplayPerimeter: true };

        // Recovery only: solve directed contour transitions rather than assuming
        // that a center-to-center hole tour can cross the already released material.
        // One complete checked chain per outside endpoint; original DFS remains fallback.
        // arrivalMayCross (safest route only): the rapid onto the part may cross cut contours;
        // every other motion of the part stays strict.
        private IEnumerable<Edge> RecoverPart(Node node, int[] sequence,
            FixedProgramPlacement source, Attempt attempt, bool arrivalMayCross = false)
        {
            var heldBack = new List<Edge>();
            foreach (var edge in RecoverPart(node, sequence, source, attempt, arrivalMayCross, heldBack))
                yield return edge;
            foreach (var edge in heldBack)
                yield return edge;
        }

        // heldBack receives the routes that end facing away from the next cut. The search follows
        // the first edge it is given, so those go last, after the widened tries below.
        private IEnumerable<Edge> RecoverPart(Node node, int[] sequence, FixedProgramPlacement source,
            Attempt attempt, bool arrivalMayCross, List<Edge> heldBack)
        {
            var prepared = source.Prepared;
            var target = LookAheadCenter(node, sequence, source) - source.Location;
            ContourChoice[] perimeters;
            if (prepared.HasCutPerimeter)
            {
                // Placement origins are authored program coordinates, not a downstream cut.
                // Use the same material-center look-ahead as the retained entry search.
                var toward = target ?? node.RoutePosition - source.Location;
                var ranked = prepared.AutomaticEntryCandidatesWithFallbacks(prepared.PerimeterOrdinal, token: token)
                    .OrderBy(c => c.Choice.Point.DistanceTo(toward)).ToArray();
                // As in SelectEntries, the entry on the shortest way from the cutouts to the next cut leads.
                if (ShortestPathExit(node, sequence, source) is { } exit
                    && prepared.ShortestPathEntry(exit - source.Location) is { } shortest)
                    ranked = [shortest, .. ranked.Where(c =>
                        c.Choice.Point.DistanceTo(shortest.Choice.Point) > OpenNest.Math.Tolerance.Epsilon)];
                perimeters = ranked.Where(c => Evaluate(source, c).Status == ContourFeasibilityStatus.Clear)
                    .Select(c => c.Choice).ToArray();
                if (perimeters.Length == 0)
                    perimeters = [.. ScrapPierceEntries(source, ranked, out _)];
            }
            else
                // No outside to cut: one pass, complete once every hole is cut.
                perimeters = [null];
            // Every hole's fitting entries, for the search; the sweep needs only a few of them.
            ContourChoice[][] holes = null;
            // Set for the last tries below: entries that fit can all sit on the wrong side.
            var widened = false;
            ContourChoice[][] Holes() => holes ??= Enumerable.Range(0, prepared.PerimeterOrdinal)
                .Select(c =>
                {
                    var catalog = prepared.AutomaticEntryCandidatesWithFallbacks(c, token: token);
                    var clear = catalog.Where(e => Evaluate(source, e).Status == ContourFeasibilityStatus.Clear).ToArray();
                    // No configured lead-in fits the cutout: pierce where eroding it leaves room.
                    // A widened try adds those pierces to a cutout that refused some of its leads.
                    if (clear.Length == 0 || widened && clear.Length < catalog.Count)
                        clear = [.. clear, .. PreferredContourEntries.ErodedPierces(prepared, c, catalog, snapshot.MaxEntries, token)
                            .Where(e => Evaluate(source, e).Status == ContourFeasibilityStatus.Clear)];
                    return clear.Select(e => e.Choice).ToArray();
                }).ToArray();
            var motions = new Dictionary<ContourChoice, OwnedExecution>();
            var stop = Expansions + (long)StallExpansionsPerEntry * snapshot.MaxEntries * prepared.Count;
            // The part's scribes and other open cuts come once, before every contour; check
            // them from the arrival, then each contour from where the one before it left off.
            var approach = node.Position - source.Location;
            var openingProgram = prepared.EmitPrefix([], approach);
            var start = node.Position;
            var released = node.Checker;
            if (openingProgram.Length != 0)
            {
                CountExpansion(source);
                var opening = ExecutionMotionReader.Read(openingProgram, source.Location, node.Position, token);
                released = node.Checker.Copy();
                var findings = released.Check(opening, node.Position, source.SourceOrdinal + 1, token);
                rejected.AddRange(Map(snapshot, findings));
                attempt.NoteCrossings(source.SourceOrdinal, findings);
                if (findings.Count != 0 && !(arrivalMayCross && OnlyCrossings(findings))) yield break;
                start = opening.DeparturePoint;
            }
            OwnedExecution Motion(ContourChoice choice)
            {
                if (motions.TryGetValue(choice, out var known)) return known;
                CountExpansion(source);
                return motions[choice] = WithoutScribes(ExecutionMotionReader.Read(
                    prepared.EmitCandidateForValidation(choice), source.Location, null, token));
            }
            PostVerificationGeometry.Curve[] CutCurves(ContourChoice choice) => Motion(choice).Motions
                .Where(m => !m.Rapid && m.Layer is LayerType.Cut or LayerType.Display).Select(m => m.Curve).ToArray();
            var centers = prepared.HoleCenters(token);
            var bounds = Enumerable.Range(0, prepared.PerimeterOrdinal).Select(prepared.ContourBounds).ToArray();
            var sweepEntries = new Dictionary<(int Hole, int Next, Vector Direction), ContourChoice[]>();
            // A hole's sweep entries: at its far side, its far corners and facing the next hole, each with the
            // configured lead-in or pierced by erosion, in the order the sweep leaves it.
            ContourChoice[] SweepEntries(int hole, int next, Vector direction)
            {
                if (sweepEntries.TryGetValue((hole, next, direction), out var known))
                    return known;
                var box = bounds[hole];
                var reach = box.Width + box.Length + 1;
                var toward = next < 0 ? direction : Unit(bounds[next].Center - box.Center, direction);
                var across = new Vector(-direction.Y, direction.X) * reach;
                var catalog = new[] { direction * reach, toward * reach, direction * reach + across, direction * reach - across }
                    .Select(offset => prepared.ClosestEntry(hole, box.Center + offset)).Distinct()
                    .Select(c => new ContourEntryCandidate(c, AutomaticEntryKind.TargetFacing)).ToArray();
                var extra = catalog.Concat(PreferredContourEntries.ErodedPierces(prepared, hole, catalog, catalog.Length, token))
                    .Where(e => Evaluate(source, e).Status == ContourFeasibilityStatus.Clear).Select(e => e.Choice);
                // Stencil pieces overlap along the direction: leave toward the next piece.
                var stacked = next >= 0 && Near(bounds[next], direction) < Far(box, direction) - OpenNest.Math.Tolerance.Epsilon;
                double Leaving(ContourChoice c) => Dot(Motion(c).DeparturePoint - source.Location - box.Center, toward);
                return sweepEntries[(hole, next, direction)] = extra.Distinct()
                    .OrderByDescending(c => stacked ? Leaving(c)
                        : System.Math.Round(Dot(Motion(c).DeparturePoint - source.Location, direction) / SweepRounding))
                    .ThenByDescending(Leaving).Take(SweepEntriesPerHole).ToArray();
            }
            // Reading order: it needs no search when the holes are rows of text. A sweep ends at
            // the outside, so each runs to the first fitting outside entry beyond every hole, along
            // the way the holes spread furthest first and, of its two ways, toward the next cut.
            // Each outside entry also gets the search. Parts with more holes than the search was
            // built for sweep first; the others keep the search first and sweep only after it.
            var sweeps = new List<(int Endpoint, Vector? Sweep)>();
            var onward = target ?? node.RoutePosition - source.Location;
            foreach (var direction in SweepDirections
                .OrderByDescending(d => bounds.Length == 0 ? 0 : bounds.Max(b => Far(b, d)) + bounds.Max(b => Far(b, -1 * d)))
                .ThenByDescending(d => Dot(onward, d)))
            {
                var ahead = Array.FindIndex(perimeters, p => p == null || bounds.All(b => Dot(p.Point, direction) >= Far(b, direction)));
                if (ahead >= 0)
                    sweeps.Add((ahead, direction));
            }
            var searches = Enumerable.Range(0, perimeters.Length).Select(e => (e, (Vector?)null)).ToArray();
            List<(int Endpoint, Vector? Sweep)> tries = prepared.PerimeterOrdinal > SearchedRecoveryHoles
                ? [.. sweeps, .. searches] : [.. searches, .. sweeps];
            // Last, the same search with every cutout's eroded pierces, for the outside entries
            // ranked ahead of the first that was reached: a letter whose one fitting lead faces
            // away can then be left the way the route goes, and the part need not end on a side
            // the next rapid must cross it from. A plan reached from its best entry keeps its entries.
            var firstWidened = tries.Count;
            tries.AddRange(searches);
            var firstReached = int.MaxValue;
            for (var attemptIndex = 0; attemptIndex < tries.Count; attemptIndex++)
            {
                token.ThrowIfCancellationRequested();
                // The allowance can run out on the outside entries before any hole tour settles.
                // The reading-order sweeps still get their few expansions per hole: one visits
                // each hole about once, and it is often the route the searched entries ran out
                // looking for, as on a frame left from inside its own cutout.
                if (attemptIndex < firstWidened && Expansions >= stop)
                {
                    var nextSweep = tries.FindIndex(attemptIndex, firstWidened - attemptIndex, t => t.Sweep != null);
                    attemptIndex = nextSweep >= 0 ? nextSweep : firstWidened;
                }
                var (endpoint, sweep) = tries[attemptIndex];
                if (attemptIndex >= firstWidened && endpoint >= firstReached)
                    yield break;
                if (attemptIndex == firstWidened && !widened)
                {
                    widened = true;
                    holes = null;
                    // The pierces are built whatever they cost: the allowance is for routing them.
                    foreach (var entry in Holes().SelectMany(entries => entries))
                        Motion(entry);
                    stop = Expansions + (long)StallExpansionsPerEntry * snapshot.MaxEntries * prepared.Count;
                }
                if (Expansions >= stop && sweep == null) yield break;
                var outside = perimeters[endpoint];
                // Share what is left between the outside entries still to try: one that no hole
                // tour can reach must not spend the allowance of the entries after it. One sweep
                // visits each hole about once: it gets a few expansions per hole instead, whether
                // or not the allowance is spent; the whole budget still bounds it.
                var limit = sweep != null ? Expansions + (long)SweepExpansionsPerHole * prepared.Count
                    : System.Math.Min(stop, Expansions + System.Math.Max((stop - Expansions) / (perimeters.Length - endpoint),
                        (long)StallExpansionsPerEntry * prepared.Count));
                var chain = new List<ContourChoice>();
                // This dominance heuristic is confined to recovery: emitted
                // seams can differ for the same released subset. Never prune full DFS.
                var failed = new HashSet<(int Mask, long X, long Y)>();
                // Learned order, as for whole parts: a hop onto a hole that crosses holes already cut
                // teaches "cut it before them" (never a rule that closes a cycle). Each new rule
                // restarts the chain, so the order changes before entry combinations are retried.
                // Rules only order candidates (a hole still waiting for one goes last); no hole is
                // ever skipped. Until the first rule the chain is nearest-first, as before.
                var prerequisites = Enumerable.Range(0, prepared.PerimeterOrdinal).Select(_ => new HashSet<int>()).ToArray();
                var learnedNew = false;
                var solved = sweep is { } sweepDirection && Sweep(sweepDirection);
                if (sweep != null && !solved)
                    continue;
                if (!solved && holes == null)
                {
                    // Ranking hops reads every hole entry's motion: build them before the outside
                    // entries share what is left of the allowance.
                    foreach (var entry in Holes().SelectMany(entries => entries))
                    {
                        if (Expansions >= stop) yield break;
                        Motion(entry);
                    }
                    limit = System.Math.Min(stop, Expansions + System.Math.Max(
                        (stop - Expansions) / (perimeters.Length - endpoint), (long)StallExpansionsPerEntry * prepared.Count));
                }
                while (!solved)
                {
                    learnedNew = false;
                    chain.Clear();
                    solved = Solve(0, start, released);
                    if (!learnedNew || Expansions >= limit)
                        break;
                }
                if (!solved) continue;
                var program = prepared.Emit(chain, approach);
                var execution = ExecutionMotionReader.Read(program, source.Location, node.Position, token);
                var checker = node.Checker.Copy();
                CountExpansion(source);
                if (arrivalMayCross ? Score(source, execution, node.Position, checker, chain) is not { Severe: 0, Minor: 0 }
                    : !Check(source, execution, node.Position, checker, attempt, chain))
                {
                    // The search would only rebuild this chain: try again without what refused it.
                    if (attemptIndex >= firstWidened && DropTouchingLeads(execution))
                        attemptIndex--;
                    continue;
                }
                var proposal = source.Propose(program, execution, chain, approach, token);
                if (!widened)
                    firstReached = System.Math.Min(firstReached, endpoint);
                var reached = new Edge(new([.. node.Order, proposal], execution.DeparturePoint, checker, null, node),
                    execution.RapidDistanceFrom(node.Position), source.SourceOrdinal, -1, endpoint, endpoint);
                if (!widened && outside != null && target is { } next && PostVerificationGeometry.Crosses(
                    execution.DeparturePoint, next + source.Location, CutCurves(outside), token))
                    heldBack.Add(reached);
                else
                    yield return reached;

                // A lead tangent to a wall of its own cutout can check clear alone and touch in the
                // whole part, where rounding moves it by 1e-15. True when such entries were dropped.
                bool DropTouchingLeads(OwnedExecution emitted)
                {
                    var dropped = false;
                    foreach (var choice in chain.Where(c => c.ContourOrdinal < holes.Length))
                    {
                        var joint = choice.Point + source.Location;
                        var lead = emitted.Motions.FirstOrDefault(m => !m.Rapid && m.Layer == LayerType.Leadin
                            && m.End.DistanceTo(joint) <= PostVerificationGeometry.Epsilon);
                        if (lead?.Curve == null || !Touches(lead))
                            continue;
                        holes[choice.ContourOrdinal] = holes[choice.ContourOrdinal].Where(e => e != choice).ToArray();
                        dropped = true;
                    }
                    return dropped;

                    bool Touches(ExecutionMotion lead)
                    {
                        var budget = 1000000;
                        try
                        {
                            return LeadPathValidator.MaterialContact(lead.Curve, source.Material, lead.End, ref budget, token) != null;
                        }
                        catch (NotSupportedException)
                        {
                            return true;
                        }
                    }
                }

                bool Solve(int mask, Vector position, ReleasedContourState released)
                {
                    token.ThrowIfCancellationRequested();
                    if (Expansions >= limit) return false;
                    var key = (mask, BitConverter.DoubleToInt64Bits(position.X),
                        BitConverter.DoubleToInt64Bits(position.Y));
                    if (failed.Contains(key)) return false;
                    if (mask == (1 << prepared.PerimeterOrdinal) - 1)
                    {
                        if (outside == null)
                            return true;
                        CountExpansion(source);
                        var findings = released.Copy().Check(Motion(outside), position, source.SourceOrdinal + 1, token);
                        rejected.AddRange(Map(snapshot, findings));
                        attempt.NoteCrossings(source.SourceOrdinal, findings);
                        if (findings.Count != 0) { failed.Add(key); return false; }
                        chain.Add(outside);
                        return true;
                    }
                    var remaining = Enumerable.Range(0, holes.Length).Where(c => (mask & (1 << c)) == 0).ToArray();
                    // Nearest hole first, and its entries that leave toward the holes still to
                    // cut first: a hop must not run back across the hole just cut.
                    var candidates = remaining
                        .Where(c => holes[c].Length != 0)
                        // A hole still waiting for a learned prerequisite goes last.
                        .OrderBy(c => prerequisites[c].Any(p => (mask & (1 << p)) == 0))
                        .ThenBy(c => holes[c].Min(e => Motion(e).Motions[0].End.DistanceTo(position)))
                        .ThenBy(c => c)
                        .SelectMany(c => holes[c]
                            .OrderBy(e => Onward(Motion(e).DeparturePoint, c, remaining))
                            .ThenBy(e => Motion(e).Motions[0].End.DistanceTo(position)));
                    foreach (var choice in candidates)
                    {
                        token.ThrowIfCancellationRequested();
                        if (Expansions >= limit) return false;
                        CountExpansion(source);
                        var execution = Motion(choice);
                        var after = released.Copy();
                        var findings = after.Check(execution, position, source.SourceOrdinal + 1, token);
                        rejected.AddRange(Map(snapshot, findings));
                        attempt.NoteCrossings(source.SourceOrdinal, findings);
                        // The first contour's rapid is the arrival unless the part opens with scribes.
                        if (findings.Count != 0 && !(arrivalMayCross && mask == 0 && openingProgram.Length == 0
                            && OnlyCrossings(findings)))
                        {
                            if (Learn(choice.ContourOrdinal, position, execution)) return false;
                            continue;
                        }
                        chain.Add(choice);
                        if (Solve(mask | (1 << choice.ContourOrdinal), execution.DeparturePoint, after)) return true;
                        chain.RemoveAt(chain.Count - 1);
                        // A new rule restarts the chain from the part's first hole.
                        if (learnedNew) return false;
                    }
                    if (!learnedNew)
                        failed.Add(key);
                    return false;
                }

                // Reading order along direction: the holes by their far side, each left from its
                // far side, so every hop runs on past the holes already cut; a hole whose next
                // overlaps it along the direction (a stencil letter's pieces) is left facing that
                // next hole instead. Entries are tried in that order with backtracking, every hop
                // checked as usual; a hole with no fitting entry there is pierced by erosion there.
                bool Sweep(Vector direction)
                {
                    token.ThrowIfCancellationRequested();
                    var across = new Vector(-direction.Y, direction.X);
                    var order = Enumerable.Range(0, prepared.PerimeterOrdinal)
                        .OrderBy(c => Far(bounds[c], direction)).ThenBy(c => Dot(bounds[c].Center, across)).ToArray();
                    chain.Clear();
                    var blocked = false;
                    return Step(0, start, released);

                    bool Step(int index, Vector position, ReleasedContourState state)
                    {
                        token.ThrowIfCancellationRequested();
                        if (Expansions >= limit)
                            return false;
                        if (index == order.Length)
                        {
                            if (outside != null)
                            {
                                CountExpansion(source);
                                // Other entries of the holes before cannot clear the way back
                                // over them: this sweep is done.
                                if (state.Copy().Check(Motion(outside), position, source.SourceOrdinal + 1, token).Count != 0)
                                {
                                    blocked = true;
                                    return false;
                                }
                                chain.Add(outside);
                            }
                            return true;
                        }
                        var hole = order[index];
                        var next = index + 1 < order.Length ? order[index + 1] : -1;
                        foreach (var choice in SweepEntries(hole, next, direction))
                        {
                            if (Expansions >= limit)
                                return false;
                            CountExpansion(source);
                            var after = state.Copy();
                            if (after.Check(Motion(choice), position, source.SourceOrdinal + 1, token).Count != 0)
                                continue;
                            chain.Add(choice);
                            if (Step(index + 1, Motion(choice).DeparturePoint, after))
                                return true;
                            chain.RemoveAt(chain.Count - 1);
                            if (blocked)
                                return false;
                        }
                        return false;
                    }
                }

                // Rules from a hop that crossed holes of this chain; true when one is new.
                bool Learn(int hole, Vector position, OwnedExecution execution)
                {
                    if (execution.Motions.Count == 0 || !execution.Motions[0].Rapid)
                        return false;
                    var pierce = execution.Motions[0].End;
                    foreach (var cut in chain)
                    {
                        var curves = CutCurves(cut);
                        if (curves.Length == 0 || !PostVerificationGeometry.Crosses(position, pierce, curves, token))
                            continue;
                        var crossed = cut.ContourOrdinal;
                        if (prerequisites[crossed].Contains(hole) || Precedes(crossed, hole, prerequisites))
                            continue;
                        prerequisites[crossed].Add(hole);
                        learnedNew = true;
                    }
                    return learnedNew;
                }

                // How far a departure is from the nearest hole still to cut, or else the outside entry.
                double Onward(Vector departure, int hole, int[] remaining)
                {
                    var onward = double.PositiveInfinity;
                    foreach (var other in remaining)
                        if (other != hole && centers[other] is { } center)
                            onward = System.Math.Min(onward, departure.DistanceTo(center + source.Location));
                    if (!double.IsPositiveInfinity(onward))
                        return onward;
                    // The last hole: toward the outside entry, or with none, toward the next part.
                    return outside != null ? departure.DistanceTo(Motion(outside).Motions[0].End)
                        : target is { } next ? departure.DistanceTo(next + source.Location) : 0;
                }
            }
        }

        // The reading-order sweeps recovery tries first, and how many entries of a hole each tries.
        private static readonly Vector[] SweepDirections = [new(1, 0), new(-1, 0), new(0, 1), new(0, -1)];
        private const int SweepEntriesPerHole = 4;
        // A sweep's allowance per contour: building and checking its entries, with a little backtracking.
        private const int SweepExpansionsPerHole = 40;
        // Far sides within this along the sweep count as level: the hop's direction then decides.
        private const double SweepRounding = 1e-3;

        private static double Dot(Vector a, Vector b) => a.X * b.X + a.Y * b.Y;

        private static double Far(Box box, Vector direction) =>
            System.Math.Max(box.Left * direction.X, box.Right * direction.X)
            + System.Math.Max(box.Bottom * direction.Y, box.Top * direction.Y);

        private static double Near(Box box, Vector direction) =>
            System.Math.Min(box.Left * direction.X, box.Right * direction.X)
            + System.Math.Min(box.Bottom * direction.Y, box.Top * direction.Y);

        // The unit vector of offset, or fallback when it has no length.
        private static Vector Unit(Vector offset, Vector fallback)
        {
            var length = System.Math.Sqrt(Dot(offset, offset));
            return length > OpenNest.Math.Tolerance.Epsilon ? offset * (1 / length) : fallback;
        }

        private static bool OnlyCrossings(IReadOnlyList<PostVerificationFinding> findings) =>
            findings.All(f => f.Kind == PostVerificationKind.RapidCrossing);

        // An isolated contour probe repeats the part's scribes first; keep the contour alone.
        private static OwnedExecution WithoutScribes(OwnedExecution execution)
        {
            var last = -1;
            for (var index = 0; index < execution.Motions.Count; index++)
                if (execution.Motions[index].Layer == LayerType.Scribe)
                    last = index;
            return last < 0 ? execution : new(execution.Motions.Skip(last + 1));
        }


        /// <summary>
        /// The S03-S08 pipeline for one outside contour, in prepared LOCAL coordinates
        /// converted exactly once: rank the (fallback-complemented) catalog toward the
        /// next cut, lazily filter through the shared validator adapter, cap at MaxEntries
        /// with side coverage. Empty ONLY when the finite catalog was fully evaluated and
        /// nothing fits — then the honest part/contour finding is recorded once.
        /// </summary>
        private IReadOnlyList<ContourChoice> AutomaticEntries(Node node, int[] sequence,
            FixedProgramPlacement source, int contour)
        {
            var arrival = node.RoutePosition - source.Location;
            // One global->local conversion of target and arrival; geometry is already rotated.
            Vector? local = LookAheadCenter(node, sequence, source) is { } target
                ? target - source.Location : null;
            return SelectEntries(source, contour, local, arrival, SightTargets(node, sequence, source),
                ShortestPathExit(node, sequence, source));
        }

        /// <summary>
        /// Where the straight line from a holed part's cutouts to the next cut leaves the part
        /// (global), or null. The line runs between the closest pair of this part's cutout centers
        /// and the next part's (its look-ahead point when it has no cutouts, or holds this part): the
        /// tool leaves the cutout cut last and next cuts one of those, so an outside entry there makes
        /// the way between them as short as it can be. Of several crossings, the one nearest the
        /// cutout. A routing preference only: the lead and rapid checks still decide.
        /// </summary>
        private Vector? ShortestPathExit(Node node, int[] sequence, FixedProgramPlacement source)
        {
            var prepared = source.Prepared;
            if (prepared is not { HasCutPerimeter: true } || prepared.PerimeterOrdinal == 0
                || source.Material is not { IsComplete: true } material
                || NextCut(node, sequence, source) is not { } next)
                return null;
            var from = OutsideApproaches(prepared, prepared.PerimeterOrdinal, node.RoutePosition - source.Location)
                .Select(point => point + source.Location).ToArray();
            var to = next.Prepared is { HasCutPerimeter: true, PerimeterOrdinal: > 0 } following
                && !snapshot.Dependencies.PrerequisitesOf(next.SourceOrdinal).Contains(source.SourceOrdinal)
                    ? following.HoleCenters(token).Take(following.PerimeterOrdinal)
                        .Select(center => center!.Value + next.Location).ToArray()
                    : [Facing(source, next)];
            var (start, end) = from.SelectMany(a => to.Select(b => (A: a, B: b)))
                .MinBy(pair => pair.A.DistanceTo(pair.B));
            var crossings = PostVerificationGeometry.ContactPoints(start, end, material.Rings[0], token);
            return crossings.Count == 0 ? null : crossings[0];
        }

        private ContourEntryFeasibility Adapter(FixedProgramPlacement source) =>
            feasibility.TryGetValue(source.SourceOrdinal, out var known) ? known
                : feasibility[source.SourceOrdinal] = new ContourEntryFeasibility(
                    source.Prepared, source.Location, source.Material, materials, leadContacts);

        // With a pierce diameter, a lead can also fail because its pierce is too close to material.
        private string PierceZoneHint() => snapshot.PierceZoneRadius <= 0 ? ""
            : FormattableString.Invariant($" Each lead-in pierce must also keep {snapshot.PierceZoneRadius:0.####} ")
                + FormattableString.Invariant($"from all part material for the {snapshot.PierceZoneRadius * 2:0.####} ")
                + "pierce diameter: lengthen the lead-in or reduce the pierce diameter.";

        private ContourFeasibilityVerdict Evaluate(FixedProgramPlacement source, ContourEntryCandidate candidate) =>
            Evaluate(source, candidate.Choice);

        private ContourFeasibilityVerdict Evaluate(FixedProgramPlacement source, ContourChoice choice)
        {
            CountExpansion(source);
            var adapter = Adapter(source);
            var before = adapter.EvaluationCount;
            var verdict = adapter.Check(choice, token: token);
            LeadPrechecks += adapter.EvaluationCount - before;
            return verdict;
        }

        /// <summary>
        /// The pierce-zone fallback for a perimeter none of whose configured lead-ins fits: clear
        /// entries pierced in open scrap near the part's ranked entries (see
        /// <see cref="ScrapPierceSearch"/>), each checked by the lead validator like any other
        /// planner-chosen entry. Nothing without a pierce diameter or for a pinned perimeter.
        /// When no scrap near the part keeps the zone, the shortfall is reported once, with the
        /// clearest point found. <paramref name="reason"/> is the first refusal of a tried pierce.
        /// </summary>
        private IReadOnlyList<ContourChoice> ScrapPierceEntries(FixedProgramPlacement source,
            IReadOnlyList<ContourEntryCandidate> ranked, out string reason)
        {
            reason = null;
            var prepared = source.Prepared;
            if (snapshot.PierceZoneRadius <= 0 || !prepared.HasCutPerimeter || prepared.IsPinned(prepared.PerimeterOrdinal)
                || prepared.IsCommonLinePerimeter
                || source.Material is not { IsComplete: true })
                return [];
            CountExpansion(source);
            scrapPierces ??= new ScrapPierceSearch(materials, snapshot.PierceZoneRadius);
            var targets = ranked.Take(snapshot.MaxEntries).Select(c => c.Choice.Point + source.Location).ToArray();
            var found = scrapPierces.Find(source.Material, targets, snapshot.MaxEntries, token);
            var entries = new List<ContourChoice>();
            foreach (var pierce in found.BestEffort is { } best ? [best] : found.Pierces)
            {
                ContourChoice choice;
                try
                {
                    choice = prepared.ScrapPierceEntry(pierce - source.Location);
                }
                catch (ArgumentException ex)
                {
                    reason ??= ex.Message;
                    continue;
                }
                var verdict = Evaluate(source, choice);
                if (verdict.IsClear)
                    entries.Add(choice);
                else
                    reason ??= verdict.Reason;
            }
            if (entries.Count == 0 && found.BestEffort is { } shortfall
                && reportedNoScrap.Add(source.SourceOrdinal))
                rejected.Add(Finding(source, null, FormattableString.Invariant(
                        $"No open scrap within {ScrapPierceSearch.WindowMargin * snapshot.PierceZoneRadius:0.####} of the part ")
                    + FormattableString.Invariant(
                        $"keeps the {snapshot.PierceZoneRadius * 2:0.####} pierce diameter clear of part material: ")
                    + FormattableString.Invariant(
                        $"the clearest pierce, at ({shortfall.X:0.####}, {shortfall.Y:0.####}), keeps {found.Clearance:0.####} ")
                    + FormattableString.Invariant($"of the {snapshot.PierceZoneRadius:0.####} needed. ")
                    + "Space the parts farther apart or reduce the pierce diameter, then replan."));
            return entries;
        }

        private IReadOnlyList<ContourChoice> SelectEntries(FixedProgramPlacement source, int contour,
            Vector? target, Vector arrival, Vector[] sightTargets = null, Vector? shortestExit = null)
        {
            // A support-tabbed perimeter's catalog is every entry clear of inside corners, ranked
            // toward the next cut like any other part's: the route matters more than the tab.
            var ordered = RankedEntries(source, contour, target, arrival, sightTargets, SupportEntries.ClearOfInsideCorners);
            // The outside entry on the shortest way from the cutout cut last to the next cut is tried first.
            if (contour == source.Prepared.PerimeterOrdinal && shortestExit is { } exit
                && source.Prepared.ShortestPathEntry(exit - source.Location) is { } shortest)
                ordered = [shortest, .. ordered.Where(c =>
                    c.Choice.Point.DistanceTo(shortest.Choice.Point) > OpenNest.Math.Tolerance.Epsilon)];
            var selection = ContourEntrySelection.Select(ordered,
                candidate => Evaluate(source, candidate), snapshot.MaxEntries, token);
            // No entry of a support-tabbed perimeter clear of inside corners has a lead-in that
            // fits: it is still tabbed, where a lead-in fits and the tab steadies it most.
            if (contour == source.Prepared.PerimeterOrdinal && source.Prepared.HasSupportTab
                && selection.Choices.Count == 0 && selection.UncertainChoices.Count == 0)
            {
                ordered = RankedEntries(source, contour, target, arrival, sightTargets, SupportEntries.Any);
                selection = Steadiest(source.Prepared, ContourEntrySelection.Select(ordered,
                    candidate => Evaluate(source, candidate), snapshot.MaxEntries, token));
            }
            // No configured lead-in fits a cutout: pierce where eroding it leaves room.
            string erodedReason = null;
            // Entries the check could not settle are no fit either: a clear pierce outranks them.
            if (contour != source.Prepared.PerimeterOrdinal && selection.Choices.Count == 0
                && selection.Shortfall is ContourSelectionShortfall.Exhausted or ContourSelectionShortfall.Incomplete)
            {
                var eroded = ContourEntrySelection.Select(
                    PreferredContourEntries.ErodedPierces(source.Prepared, contour, ordered, snapshot.MaxEntries, token),
                    candidate => Evaluate(source, candidate), snapshot.MaxEntries, token);
                if (eroded.Choices.Count != 0 || eroded.UncertainChoices.Count != 0 && selection.UncertainChoices.Count == 0)
                    selection = eroded;
                else if (selection.UncertainChoices.Count == 0)
                    erodedReason = eroded.Reason ?? "eroding the cutout leaves no room to pierce.";
            }
            // No configured lead-in fits the perimeter: with a pierce diameter, try open scrap.
            string scrapReason = null;
            if (contour == source.Prepared.PerimeterOrdinal && selection.Choices.Count == 0
                && selection.UncertainChoices.Count == 0 && selection.Shortfall == ContourSelectionShortfall.Exhausted)
            {
                var scrap = ScrapPierceEntries(source, ordered, out scrapReason);
                if (scrap.Count != 0)
                    return scrap;
            }
            if (selection.Shortfall == ContourSelectionShortfall.Incomplete && selection.UncertainChoices.Count == 0)
                rejected.Add(Finding(source, PostVerificationKind.Incomplete,
                    $"Contour {contour}: {selection.Reason}"));
            else if (selection.Choices.Count == 0 && selection.UncertainChoices.Count == 0
                && reportedNoFit.Add(source.SourceOrdinal * 1000 + contour))
                rejected.Add(Finding(source, null,
                    $"No tested lead-in fits on cutting contour {contour + 1}: {selection.Reason} "
                    + "Try reducing the lead-in length in Leads & Tabs...; if nearby parts obstruct the lead-in, "
                    + "space the parts farther apart." + PierceZoneHint()
                    + (scrapReason == null ? "" : $" A pierce in open scrap was also tried: {scrapReason}")
                    + (erodedReason == null ? "" : $" A pierce found by eroding the cutout was also tried: {erodedReason}")
                    + " Replan to check the changes."));
            // Uncertain candidates are NOT refused by the precheck: they reach the emitted-
            // prefix Check and complete replay, which remain the authority on them.
            return selection.Choices.Concat(selection.UncertainChoices).Take(snapshot.MaxEntries).ToArray();
        }

        // A support fallback's selection keeps only the fitting entries whose tab steadies the
        // part most: every one that holds it level, or else those as good as the best.
        private static ContourSelectionResult Steadiest(PreparedContours prepared, ContourSelectionResult selection)
        {
            var fitting = selection.Choices.Concat(selection.UncertainChoices).ToArray();
            if (fitting.Length == 0)
                return selection;
            var best = fitting.Max(prepared.SupportMarginAt);
            bool Keep(ContourChoice choice) => prepared.HoldsLevelAt(choice)
                || prepared.SupportMarginAt(choice) >= best - OpenNest.Math.Tolerance.Epsilon && !fitting.Any(prepared.HoldsLevelAt);
            return selection with
            {
                Choices = selection.Choices.Where(Keep).ToArray(),
                UncertainChoices = selection.UncertainChoices.Where(Keep).ToArray(),
            };
        }

        // Where the tool comes from to a part's outside: its cutouts, which are all cut first, so
        // the outside entry ranks near the one it can be reached from (a cutout holding the
        // arrival is entered from the arrival itself). Null for a cutout or a part without any.
        private IReadOnlyList<Vector> OutsideApproaches(PreparedContours prepared, int contour, Vector arrival)
        {
            if (contour != prepared.PerimeterOrdinal || !prepared.HasCutPerimeter || prepared.PerimeterOrdinal == 0)
                return null;
            var centers = prepared.HoleCenters(token);
            return Enumerable.Range(0, prepared.PerimeterOrdinal)
                .Select(hole => prepared.HoleContains(hole, arrival) ? arrival : centers[hole]!.Value)
                .ToArray();
        }

        // One contour's automatic catalog ranked toward the next cut, before lead checks. The
        // support fallback leads with the entries whose tab steadies the part most.
        private IReadOnlyList<ContourEntryCandidate> RankedEntries(FixedProgramPlacement source, int contour,
            Vector? target, Vector arrival, Vector[] sightTargets, SupportEntries supportEntries)
        {
            // Last contour has no downstream target, but still needs its exact native
            // closest-arrival fallback. Keep target null in the ranker: arrival is not
            // a next cut and must not acquire facing-side priority.
            var catalog = source.Prepared.AutomaticEntryCandidatesWithFallbacks(contour, target ?? arrival, token,
                supportEntries);
            var ordered = catalog.RankTowardNextCut(target, arrival, OutsideApproaches(source.Prepared, contour, arrival));
            // With no lead-out the tool leaves the part from its outside entry. From inside a
            // slot or pocket the straight way to the next cut runs back over the part just
            // cut, so entries with the clearest way out lead. Order only: every entry stays.
            if (sightTargets is { Length: > 0 } && contour == source.Prepared.PerimeterOrdinal
                && source.Material is { IsComplete: true } material)
            {
                var perimeter = material.Rings[0];
                ordered = ordered.OrderBy(c => sightTargets.Count(sight => PostVerificationGeometry.Crosses(
                    c.Choice.Point + source.Location, sight, perimeter, token))).ToList();
            }
            // A hole is left where it was entered too: entries whose rapid to the next
            // pierce clears the hole itself lead, and ahead of them the one whose way out toward
            // it is shortest and clean (for a hole with a lead-out, or a re-entrant one).
            if (target is { } next && contour != source.Prepared.PerimeterOrdinal)
                ordered = ordered.DepartingClear(source.Prepared, next, token)
                    .LeadingWithCleanExit(source.Prepared, contour, next, token);
            if (supportEntries == SupportEntries.Any && contour == source.Prepared.PerimeterOrdinal)
                ordered = ordered.OrderByDescending(c => source.Prepared.SupportMarginAt(c.Choice)).ToList();
            return ordered;
        }

        // The hole route and preferred hole entries from the tool's global arrival onto the part,
        // ending at the outside entry.
        private HolePreference PlanHoles(FixedProgramPlacement source, Vector arrival, ContourChoice perimeter)
        {
            var prepared = source.Prepared;
            var holes = Enumerable.Range(0, prepared.PerimeterOrdinal).ToArray();
            // The part's scribes and open cuts come first: the holes start where they end.
            var localArrival = prepared.OpeningDeparture(arrival - source.Location, token) ?? arrival - source.Location;
            var centers = CuttingHoleOrder.Centers(prepared, localArrival, token);
            var endpoint = perimeter.Point;
            var entries = new Dictionary<int, ContourChoice>();
            var pierces = holes.ToDictionary(h => h, h => centers[h]);
            var route = holes;
            IReadOnlySet<int> jumps = new HashSet<int>();
            var raisePerimeter = false;
            try
            {
                CountExpansion(source);
                endpoint = PreferredContourEntries.Pierce(prepared, perimeter, token);
                route = CuttingHoleOrder.Plan(holes, centers, localArrival, endpoint, token).ToArray();
                // With a heat start limit, the holes are cut where the part is cool, jumps head up.
                (route, jumps, raisePerimeter) = CuttingHoleOrder.PlanHeat(prepared, route, centers, localArrival,
                    endpoint, snapshot.Heat, token);
                var proposal = PreferredContourEntries.TryPlan(prepared, perimeter, route, centers,
                    localArrival, candidate => Evaluate(source, candidate), token);
                if (proposal.IsPreferred)
                    foreach (var choice in proposal.HoleChoices)
                    {
                        CountExpansion(source);
                        entries.Add(choice.ContourOrdinal, Raised(choice, jumps));
                        pierces[choice.ContourOrdinal] = PreferredContourEntries.Pierce(prepared, choice, token);
                    }
                else
                    rejected.Add(Finding(source, proposal.Shortfall == ContourSelectionShortfall.Incomplete
                        ? PostVerificationKind.Incomplete : null, proposal.Reason ?? "No preferred hole path."));
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or ArithmeticException or NotSupportedException)
            {
                // A proposal is not a gate. Unknown emissions still reach prefix/final
                // replay through retained candidates; never label an uncertain probe clear.
                rejected.Add(Finding(source, PostVerificationKind.Incomplete,
                    $"Preferred hole path unavailable: {ex.Message}"));
            }
            return new(route, entries, pierces, endpoint) { Jumps = jumps, RaisesPerimeter = raisePerimeter };
        }

        // The choice with its arrival raised when the heat-aware hole order jumps to its contour.
        private static ContourChoice Raised(ContourChoice choice, IReadOnlySet<int> jumps) =>
            jumps.Contains(choice.ContourOrdinal) && !choice.RaisesArrival ? choice with { RaisesArrival = true } : choice;

        /// <summary>
        /// The order with segments placed, where each holed part cut straight after a segment
        /// takes the hole route and entries planned from the segment's end, where the tool
        /// really is. The free search planned the part as if the segment were not there, from
        /// where the tool was before it. The part's outside entry and the order stay, so the
        /// route is still the one planned without the lines; a kept order replanned later plans
        /// the same holes from the same point. A part keeps its planned holes when the new
        /// route has no preferred entry for every hole or does not pass the checks.
        /// </summary>
        internal IReadOnlyList<FixedProgramPlacement> FollowSegments(IReadOnlyList<FixedProgramPlacement> order)
        {
            var followed = order.ToArray();
            var checker = snapshot.NewReleasedState(planning: true);
            var position = snapshot.StartPoint;
            try
            {
                for (var index = 0; index < followed.Length; index++)
                {
                    if (index > 0 && IsSegment(followed[index - 1])
                        && FromSegment(followed[index], position, checker) is { } replanned)
                        followed[index] = replanned;
                    var placement = followed[index];
                    checker.Check(placement.Execution, position, placement.SourceOrdinal + 1, placement.IsCutOff,
                        placement.FixedMotions(placement.Execution), token);
                    position = placement.Execution.DeparturePoint;
                }
            }
            catch (BudgetExceededException)
            {
                // The plan is complete without this refinement; keep it as placed.
                return order;
            }
            return followed;
        }

        // The part re-planned from arrival with its outside entry kept, or null to keep it.
        private FixedProgramPlacement FromSegment(FixedProgramPlacement placement, Vector arrival,
            ReleasedContourState checker)
        {
            var source = snapshot.Placements[placement.SourceOrdinal];
            var prepared = source.Prepared;
            if (prepared is not { HasCutPerimeter: true } || prepared.PerimeterOrdinal == 0
                || placement.ContourChoices.Count != prepared.Count
                || placement.ContourChoices[^1].ContourOrdinal != prepared.PerimeterOrdinal)
                return null;
            // Its holes were routed from the end of its open cuts, wherever the tool arrives.
            if (prepared.HasOpening && !prepared.OpeningFollowsApproach)
                return null;
            var perimeter = placement.ContourChoices[^1];
            var preference = PlanHoles(source, arrival, perimeter);
            if (preference.Entries.Count != prepared.PerimeterOrdinal)
                return null;
            var choices = preference.Route.Select(hole => preference.Entries[hole]).Append(perimeter).ToArray();
            Program program;
            OwnedExecution execution;
            try
            {
                CountExpansion(source);
                program = prepared.Emit(choices, arrival - source.Location);
                execution = ExecutionMotionReader.Read(program, source.Location, arrival, token);
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or ArithmeticException or NotSupportedException)
            {
                return null;
            }
            return Check(source, execution, arrival, checker.Copy(), new Attempt(null), choices)
                ? source.Propose(program, execution, choices, arrival - source.Location, token) : null;
        }

        // The placements cut at a node, and the excluded ones, which count as cut throughout, by
        // ordinal (see Cut). Nodes share their order array while a part is cut, and each child of a
        // node asks again, so the last order's flags are kept; no caller may change them.
        private bool[] Finished(Node node)
        {
            if (!ReferenceEquals(finishedOrder, node.Order))
            {
                var cut = new bool[snapshot.Placements.Count];
                foreach (var placement in node.Order)
                    if ((uint)placement.SourceOrdinal < (uint)cut.Length)
                        cut[placement.SourceOrdinal] = true;
                foreach (var ordinal in excluded)
                    if ((uint)ordinal < (uint)cut.Length)
                        cut[ordinal] = true;
                (finishedOrder, finishedFlags) = (node.Order, cut);
            }
            return finishedFlags;
        }

        // Whether a node's Finished flags hold an ordinal, as a set of them would; an ordinal past
        // the placements (none is expected) is looked up directly.
        private bool Cut(Node node, bool[] cut, int ordinal) =>
            (uint)ordinal < (uint)cut.Length ? cut[ordinal]
                : excluded.Contains(ordinal) || node.Order.Any(o => o.SourceOrdinal == ordinal);

        internal void CountExpansion(FixedProgramPlacement source)
        {
            token.ThrowIfCancellationRequested();
            if (Expansions == snapshot.ExpansionBudget)
            {
                rejected.Add(Finding(source, null, $"Expansion budget {snapshot.ExpansionBudget} reached before the next candidate."));
                throw new BudgetExceededException();
            }
            Expansions++;
            snapshot.ExpansionObserver?.Invoke(Expansions);
            token.ThrowIfCancellationRequested();
        }

        /// <summary>The nearest ready parts a safest-route step weighs when none has a safe route.</summary>
        private const int SafestRouteNearest = 4;

        // A kept order's parts face the next part along it; a free walk's, the nearest ready part.
        private int[] KeptSequence => snapshot.PreservePartOrder ? Enumerable.Range(0, snapshot.Placements.Count).ToArray() : null;

        internal IReadOnlyList<FixedProgramPlacement> SafestRoute()
        {
            var node = new Node([], snapshot.StartPoint, snapshot.NewReleasedState(), null, null);
            while (node.Order.Length < snapshot.Placements.Count)
            {
                token.ThrowIfCancellationRequested();
                var finished = node.Order.Select(o => o.SourceOrdinal).ToHashSet();
                var ready = (snapshot.PreservePartOrder ? [snapshot.Placements[node.Order.Length]]
                        : snapshot.Placements.Where(p => !finished.Contains(p.SourceOrdinal)
                            && snapshot.Dependencies.IsReady(p.SourceOrdinal, finished)))
                    .OrderBy(p => Center(p).DistanceTo(node.Position)).ThenBy(p => p.SourceOrdinal).ToArray();
                // Nearest first, the first part with a route that passes every check wins. When
                // none of the nearby parts has one, the least unsafe of them is cut.
                SafestStep best = null;
                foreach (var source in ready.Take(SafestRouteNearest))
                {
                    if (best is { Severity.IsClear: true })
                        break;
                    if (SafestPart(node, source) is { } step
                        && (best == null || step.Severity < best.Severity
                            || step.Severity == best.Severity && step.Distance < best.Distance))
                        best = step;
                }
                if (best == null)
                    return null;
                node = best.Node;
            }
            return node.Order;
        }

        /// <summary>The holes, next along the tour, a safest-route step weighs for its next cut.</summary>
        private const int SafestHoleWindow = 4;

        /// <summary>
        /// <paramref name="order"/> with the parts at <paramref name="from"/> through <paramref name="to"/>
        /// of <paramref name="sequence"/> planned again, each by the safest-route step facing the
        /// next part along it, from where the proposals before <paramref name="from"/> leave the
        /// tool. The proposals after <paramref name="to"/> are kept as they are. The sequence must
        /// match the order outside that window. Null when a part cannot be emitted.
        /// </summary>
        internal IReadOnlyList<FixedProgramPlacement> Resequence(IReadOnlyList<FixedProgramPlacement> order,
            int[] sequence, int from, int to)
        {
            var checker = snapshot.NewReleasedState();
            var position = snapshot.StartPoint;
            foreach (var proposal in order.Take(from))
            {
                token.ThrowIfCancellationRequested();
                var execution = ExecutionMotionReader.Read(proposal.CopyProgram(), proposal.Location, position, token);
                checker.Check(execution, position, proposal.SourceOrdinal + 1, proposal.IsCutOff,
                    proposal.FixedMotions(execution), token, snapshot.WarnsTabLeadOuts(proposal));
                position = execution.DeparturePoint;
            }
            var node = new Node([.. order.Take(from)], position, checker, null, null);
            for (var index = from; index <= to; index++)
            {
                if (SafestPart(node, snapshot.Placements[sequence[index]], sequence) is not { } step)
                    return null;
                node = step.Node;
            }
            var kept = order.ToDictionary(p => p.SourceOrdinal);
            return [.. node.Order, .. sequence.Skip(to + 1).Select(ordinal => kept[ordinal])];
        }

        // One part's route from the node, its perimeter last, facing the next part along the
        // sequence (a kept order's when none is given). Null when it cannot be emitted.
        private SafestStep SafestPart(Node node, FixedProgramPlacement source, int[] sequence = null)
        {
            sequence ??= KeptSequence;
            var arrival = node.Position;
            if (source.Prepared is not { } prepared)
            {
                // A head-locked far-edge cutoff segment: the end that breaks fewer checks, then the nearer.
                SafestStep fixedBest = null;
                foreach (var cut in source.Reversed == null ? [source] : new[] { source, source.Reversed })
                {
                    CountExpansion(source);
                    var fixedChecker = node.Checker.Copy();
                    var step = new SafestStep(new([.. node.Order, cut], cut.Execution.DeparturePoint, fixedChecker, null, node),
                        Score(cut, cut.Execution, arrival, fixedChecker), cut.Execution.RapidDistanceFrom(arrival));
                    if (fixedBest == null || step.Severity < fixedBest.Severity
                        || step.Severity == fixedBest.Severity && step.Distance < fixedBest.Distance)
                        fixedBest = step;
                }
                return fixedBest;
            }
            // Recovery's contour solver first: its first route whose only violations, if any, are
            // where the arrival rapid crosses cut contours. It passes every check when it can.
            if (HasRecoverableHoles(source) && prepared.Count > 1 && prepared.PerimeterOrdinal <= MaximumRecoveryHoles
                && RecoverPart(node, sequence, source, new Attempt(null), arrivalMayCross: true).FirstOrDefault() is { } recovered)
            {
                var proposal = recovered.Node.Order[^1];
                return new(recovered.Node, Score(proposal, proposal.Execution, arrival, node.Checker.Copy(),
                    proposal.ContourChoices), recovered.Distance);
            }
            // Otherwise contour by contour: of the next few holes along the tour, the cut that adds
            // the fewest violations to the part's route, nearest along the tour on a tie.
            // The part's scribes and open cuts come first: the holes start where they end.
            var arriving = arrival - source.Location;
            var approach = prepared.OpeningDeparture(arriving, token) ?? arriving;
            var holes = Enumerable.Range(0, prepared.PerimeterOrdinal).ToArray();
            var centers = CuttingHoleOrder.Centers(prepared, approach, token);
            var remaining = CuttingHoleOrder.Plan(holes, centers, approach, null, token).ToList();
            var onward = LookAheadCenter(node, sequence, source) - source.Location;
            var choices = new List<ContourChoice>();
            Program program = null;
            OwnedExecution execution = null;
            ReleasedContourState checker = null;
            var severity = default(RouteSeverity);
            while (choices.Count < prepared.Count)
            {
                var local = execution != null ? execution.DeparturePoint - source.Location : approach;
                var before = severity;
                ContourChoice chosen = null;
                foreach (var contour in remaining.Count == 0 ? (prepared.HasCutPerimeter ? [prepared.PerimeterOrdinal] : [])
                    : remaining.Take(SafestHoleWindow))
                {
                    // Leave each hole toward the next one along the tour, so its exit rapid does
                    // not run back across it; the perimeter faces the next part.
                    var next = remaining.FirstOrDefault(h => h != contour, -1);
                    var entries = SelectEntries(source, contour, next >= 0 ? centers[next] : onward, local);
                    if (entries.Count == 0)
                        entries = [prepared.ClosestEntry(contour, local)];
                    foreach (var entry in entries)
                    {
                        CountExpansion(source);
                        var prefix = choices.Append(entry).ToArray();
                        Program emitted;
                        OwnedExecution read;
                        try
                        {
                            emitted = prefix.Length == prepared.Count ? prepared.Emit(prefix, arriving)
                                : prepared.EmitPrefix(prefix, arriving);
                            read = ExecutionMotionReader.Read(emitted, source.Location, arrival, token);
                        }
                        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or ArithmeticException or NotSupportedException)
                        {
                            continue;
                        }
                        // The prefix repeats the part's earlier contours: score it from before the part.
                        var trial = node.Checker.Copy();
                        var score = Score(source, read, arrival, trial, prefix);
                        if (chosen == null || score < severity)
                            (chosen, program, execution, checker, severity) = (entry, emitted, read, trial, score);
                        if (score == before)
                            break;
                    }
                    if (chosen != null && severity == before)
                        break;
                }
                if (chosen == null)
                    return null;
                choices.Add(chosen);
                remaining.Remove(chosen.ContourOrdinal);
            }
            return new(new([.. node.Order, source.Propose(program, execution, choices, arriving, token)],
                execution.DeparturePoint, checker, null, node), severity, execution.RapidDistanceFrom(arrival));
        }

        // Whether a step may check only the contour it adds: a middle contour (not the first,
        // which also cuts the part's scribes and open cuts, nor the last, whose full prefix is
        // the part's certified program) of a many-holed part, with no drawing-pinned contour.
        private static bool Continues(FixedProgramPlacement source, ContourChoice[] choices, ContourChoice[] prefix) =>
            !source.IsCutOff && source.Prepared.Count >= ContinuedContours && choices.Length > 0
            && prefix.Length < source.Prepared.Count && !prefix.Any(c => source.Prepared.IsPinned(c.ContourOrdinal));

        // Each choice's own motions, read once; the rapid into it starts where each check says.
        private readonly Dictionary<ContourChoice, OwnedExecution> contourMotions = [];

        /// <summary>
        /// Checks one added contour against the state its prefix left, as <see cref="Check"/> judges
        /// it inside the whole prefix: earlier contours' rapids and leads were checked when they were
        /// added, and contour emission never reads other choices. Null when that cannot be done
        /// exactly (the isolated emission refused, or the checker cannot continue the part); the
        /// caller then checks the full prefix. A step whose checks fail has a null checker.
        /// </summary>
        private ContinuedStep ContinueContour(FixedProgramPlacement source, ContourChoice choice, Node node, Attempt attempt)
        {
            if (!contourMotions.TryGetValue(choice, out var execution))
            {
                try
                {
                    execution = WithoutScribes(ExecutionMotionReader.Read(
                        source.Prepared.EmitCandidateForValidation(choice), source.Location, null, token));
                }
                catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or ArithmeticException or NotSupportedException)
                {
                    return null;
                }
                contourMotions[choice] = execution;
            }
            var checker = node.Checker.Copy();
            var findings = checker.Continue(execution, node.Position, source.SourceOrdinal + 1, token);
            if (findings == null)
                return null;
            rejected.AddRange(Map(snapshot, findings));
            attempt.NoteCrossings(source.SourceOrdinal, findings);
            var lead = LeadPathValidator.Check(execution, source.Material, materials, null, [], token, leadContacts,
                snapshot.PierceZoneRadius);
            if (!lead.IsComplete || !lead.IsClear)
                rejected.Add(Finding(source, lead.IsComplete ? null : PostVerificationKind.Incomplete, lead.Reason));
            return new(execution, findings.Count == 0 && lead.IsComplete && lead.IsClear ? checker : null);
        }

        // The strict checks of Check, counted instead of refused.
        private RouteSeverity Score(FixedProgramPlacement source, OwnedExecution execution, Vector arrival,
            ReleasedContourState checker, IReadOnlyList<ContourChoice> choices = null)
        {
            var isFixed = source.FixedMotions(execution, choices);
            var findings = checker.Check(execution, arrival, source.SourceOrdinal + 1, source.IsCutOff, isFixed, token,
                snapshot.WarnsTabLeadOuts(source)).Strict;
            var lead = source.IsCutOff ? new LeadPathValidationResult(true, true, null)
                : LeadPathValidator.Check(execution, source.Material, materials, isFixed, [], token, leadContacts,
                    snapshot.PierceZoneRadius);
            var kinds = findings.Select(f => (PostVerificationKind?)f.Kind);
            if (!lead.IsComplete)
                kinds = kinds.Append(PostVerificationKind.Incomplete);
            else if (!lead.IsClear)
                kinds = kinds.Append(null);
            return RouteSeverity.Of(kinds);
        }

        // choices: the contours a regenerated execution emits, so its pinned ones are known.
        private bool Check(FixedProgramPlacement source, OwnedExecution execution, Vector arrival,
            ReleasedContourState checker, Attempt attempt, IReadOnlyList<ContourChoice> choices = null)
        {
            // A fixed emission is accepted as given and never constrains the search: its own
            // violations neither reject this candidate nor teach an order rule. Final replay
            // reports them as warnings. Every planner-chosen motion stays strict.
            var isFixed = source.FixedMotions(execution, choices);
            var findings = checker.Check(execution, arrival, source.SourceOrdinal + 1, source.IsCutOff, isFixed, token,
                snapshot.WarnsTabLeadOuts(source)).Strict;
            rejected.AddRange(Map(snapshot, findings));
            attempt.NoteCrossings(source.SourceOrdinal, findings);
            // A fixed cutoff has no material or leads to certify; its rapids are still checked.
            var lead = source.IsCutOff ? new LeadPathValidationResult(true, true, null)
                : LeadPathValidator.Check(execution, source.Material, materials, isFixed, [], token, leadContacts,
                    snapshot.PierceZoneRadius);
            if (!lead.IsComplete || !lead.IsClear)
                rejected.Add(Finding(source, lead.IsComplete ? null : PostVerificationKind.Incomplete, lead.Reason));
            return findings.Count == 0 && lead.IsComplete && lead.IsClear;
        }
    }

    /// <summary>One pass along an order: how far it got, which part stopped it and what that part crossed.</summary>
    private sealed class Attempt(int[] sequence)
    {
        private long progress = -1;

        internal IReadOnlyList<FixedProgramPlacement> Order { get; set; }

        /// <summary>The deepest whole-part boundary reached; its Previous chain leads back to the root.</summary>
        private Node Deepest { get; set; }

        /// <summary>The part cut last before the deepest boundary, or null at the start point.</summary>
        internal FixedProgramPlacement LastCut => Deepest?.Order is { Length: > 0 } order ? order[^1] : null;

        /// <summary>The part cut just before <see cref="LastCut"/>, or null.</summary>
        internal FixedProgramPlacement CutBeforeLast => Deepest?.Order is { Length: > 1 } order ? order[^2] : null;

        /// <summary>The ordinal of the part the attempt could not get past, or null.</summary>
        internal int? Blocked => sequence == null || Deepest == null || Deepest.Order.Length >= sequence.Length ? null
            : sequence[Deepest.Order.Length];

        /// <summary>Parts whose completed contours the blocked part's motions crossed (it can be among them).</summary>
        internal HashSet<int> Crossed { get; } = [];

        /// <summary>
        /// The parts among <see cref="Crossed"/> whose tabbed outside was crossed while tabbed parts
        /// are avoided (<see cref="ReleasedContourState.AvoidedTabbedPart"/>).
        /// </summary>
        internal HashSet<int> CrossedTabbed { get; } = [];

        /// <summary>The deepest whole-part boundary reached, where the blocked part's approach starts.</summary>
        internal Node Boundary => Deepest;

        // Records a node that gets further along the order than any before. True when it does.
        internal bool Advance(Node node)
        {
            var depth = (long)node.Order.Length * (int.MaxValue + 1L) + (node.Active?.Choices.Length ?? 0);
            if (depth <= progress)
                return false;
            progress = depth;
            if (node.Active == null)
            {
                Deepest = node;
                Crossed.Clear();
                CrossedTabbed.Clear();
            }
            return true;
        }

        internal void Restart()
        {
            progress = -1;
            Deepest = null;
            Crossed.Clear();
            CrossedTabbed.Clear();
        }

        internal void NoteCrossings(int ordinal, IEnumerable<PostVerificationFinding> findings)
        {
            if (Blocked != ordinal)
                return;
            foreach (var finding in findings)
                if (finding.Kind == PostVerificationKind.RapidCrossing && finding.OtherPartNumber is int other)
                {
                    Crossed.Add(other - 1);
                    if (ReleasedContourState.AvoidedTabbedPart(finding) != null)
                        CrossedTabbed.Add(other - 1);
                }
        }

        /// <summary>The part boundary at <paramref name="depth"/> on the way to the deepest one.</summary>
        internal Node BoundaryAt(int depth)
        {
            var node = Deepest;
            while (node.Order.Length > depth)
                node = node.Previous;
            return node;
        }
    }

    private sealed class BudgetExceededException : Exception;
    // Every endpoint branch owns its preference; all retained entries/orders remain searchable.
    private sealed record HolePreference(int[] Route, IReadOnlyDictionary<int, ContourChoice> Entries,
        IReadOnlyDictionary<int, Vector> Pierces, Vector PerimeterPierce)
    {
        /// <summary>The holes a heat-aware hole order reaches head up (<see cref="CuttingHoleOrder.PlanHeat"/>).</summary>
        internal IReadOnlySet<int> Jumps { get; init; } = new HashSet<int>();

        /// <summary>Whether the rapid from the heat-aware order's last hole onto the perimeter is made head up.</summary>
        internal bool RaisesPerimeter { get; init; }

        private readonly Dictionary<int, int> ranks = Route.Select((contour, rank) => (contour, rank))
            .DistinctBy(r => r.contour).ToDictionary(r => r.contour, r => r.rank);

        /// <summary>The contour's place along <see cref="Route"/>, or -1 when it is not on it.</summary>
        internal int RankOf(int contour) => ranks.TryGetValue(contour, out var rank) ? rank : -1;
    }
    private sealed record ActivePart(FixedProgramPlacement Source, ContourChoice[] Choices, Vector Arrival,
        ReleasedContourState Before, double Distance, Node Boundary,
        ContourChoice Perimeter = null, HolePreference Preference = null);
    /// <summary>
    /// A search state; Previous links a whole-part boundary to the boundary before it. Anchor,
    /// when set, is where the tool was before the cut-off segments cut last: outside entries
    /// rank from <see cref="RoutePosition"/>; hole routes and every rapid start from Position.
    /// </summary>
    private sealed record Node(FixedProgramPlacement[] Order, Vector Position, ReleasedContourState Checker,
        ActivePart Active, Node Previous, Vector? Anchor = null)
    {
        internal Vector RoutePosition => Anchor ?? Position;
    }
    /// <summary>Rank is the automatic selection slot (entry order) inside its contour stage; int.MinValue for legacy children.</summary>
    private sealed record Edge(Node Node, double Distance, int Ordinal, int Contour, int Entry,
        int Rank = int.MinValue, int ContourRank = 0);
    private sealed record SafestStep(Node Node, RouteSeverity Severity, double Distance);
    private sealed record ContinuedStep(OwnedExecution Execution, ReleasedContourState Checker);
    private sealed class Frame(Node node)
    {
        internal Node Node { get; } = node;
        internal IEnumerator<Edge> Children { get; set; }
    }
}
