using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using OpenNest.Diagnostics;
using OpenNest.Geometry;

namespace OpenNest.CNC.CuttingPlanning;

/// <summary>Direct XY completed-contour checker. This is not physical machine safety.</summary>
public sealed class ReleasedContourState
{
    // Completed contours in the order they closed: a read-only prefix with a grid over it, both
    // shared with copies, then the ones added since. Obstacles are only ever appended, so copying
    // a state copies only the recent ones, and a rapid tests the prefix obstacles the grid finds
    // it may reach and every recent one.
    private Obstacle[] shared = [];
    private ExtentGrid sharedGrid;
    private readonly List<Obstacle> obstacles = new();
    private readonly bool reportMissingLeadIns;
    // Parts (by caller part number) whose single tab may not hold them level: once cut, their
    // tabbed perimeter is an obstacle as if cut free, since the part may tip into the head's path.
    private readonly Func<int, bool> tabMayNotHold;
    // Common-line members (by caller part number): their outside is cut as open remainder pieces
    // that end in kerf their shared cuts opened, so once the part's program ends it is cut free.
    private readonly Func<int, bool> commonLineMember;
    // How the last analysed part ended: the contours it numbered, and whether nothing it left
    // (open fragments, deferred findings, a reported tab, a dangling lead-in) can change how
    // motions appended to it are judged. See Continue.
    private int partContours;
    private bool partClosed;

    /// <summary>
    /// Parts (by caller part number) whose tabbed outside is an obstacle once the part ends, closed
    /// across its tab gap, as if the part were cut free. A tabbed part stays in the sheet and may be
    /// passed over, but a route around it is safer: planning looks for one first and lets rapids
    /// cross only the tabbed parts it finds no way around. It is asked at each rapid, so a part can
    /// become crossable after it was cut, in this state and its copies alike. Null avoids none.
    /// </summary>
    internal Func<int, bool> AvoidTabbedPart { get; init; }

    /// <summary>
    /// Parts (by caller part number) a heat-aware order reaches with the head raised: the rapid that
    /// arrives at such a part from another part is judged as if marked to raise the head, so its
    /// crossings are the raise's reason, not a fault. Planning only; the plan's programs are marked
    /// before replay, which reads the marks. Null raises none.
    /// </summary>
    internal Func<int, bool> RaisesArrival { get; init; }

    // The part the last check or continuation was for, so a continuation's opening rapid is known
    // to arrive from another part or not. Zero before any.
    private int lastPart;

    /// <summary>
    /// The part whose tabbed outside <paramref name="finding"/>'s rapid crosses, when that outside is
    /// an obstacle only because tabbed parts are avoided (<see cref="AvoidTabbedPart"/>); null otherwise.
    /// </summary>
    internal static int? AvoidedTabbedPart(PostVerificationFinding finding) =>
        finding is { Kind: PostVerificationKind.RapidCrossing, OtherPartNumber: { } part }
        && finding.Message.EndsWith(TabbedOutside(part), StringComparison.Ordinal) ? part : null;

    private static string TabbedOutside(int part) => $"the tabbed outside of part {part}.";

    /// <summary>Why a lead-out after an open cut is refused when the open-cut proof cannot clear it.</summary>
    internal const string LeadOutRetentionMessage =
        "A lead-out follows an open cutting contour and may cut through its retention gap. "
        + "Rapid safety for that contour requires manual review.";

    public ReleasedContourState() : this(true) { }

    /// <param name="reportMissingLeadIns">Keep pre-post warnings by default. Planning
    /// may pierce directly on a contour and checks travel without requiring a lead.</param>
    public ReleasedContourState(bool reportMissingLeadIns) : this(reportMissingLeadIns, null) { }

    /// <param name="tabMayNotHold">Part numbers whose support tab may not hold them level (no
    /// single tab can steady them): the longest open cut a part leaves, its tabbed
    /// perimeter, becomes an obstacle when the part ends, closed across its tab gap.</param>
    public ReleasedContourState(bool reportMissingLeadIns, Func<int, bool> tabMayNotHold)
        : this(reportMissingLeadIns, tabMayNotHold, null)
    {
    }

    /// <param name="commonLineMember">Part numbers of common-line members (docs/common-line-cutting.md):
    /// a member's open cuts are its remainder pieces, which end in kerf its shared cuts opened. They
    /// need no retention proof, and when the part ends they become one obstacle, closed across its
    /// shared spans, since the part is then cut free.</param>
    public ReleasedContourState(bool reportMissingLeadIns, Func<int, bool> tabMayNotHold, Func<int, bool> commonLineMember)
    {
        this.reportMissingLeadIns = reportMissingLeadIns;
        this.tabMayNotHold = tabMayNotHold;
        this.commonLineMember = commonLineMember;
    }

    public ReleasedContourState Copy()
    {
        var copy = new ReleasedContourState(reportMissingLeadIns, tabMayNotHold, commonLineMember)
        {
            AvoidTabbedPart = AvoidTabbedPart,
            RaisesArrival = RaisesArrival,
            lastPart = lastPart,
            partContours = partContours,
            partClosed = partClosed,
            shared = shared,
            sharedGrid = sharedGrid,
        };
        copy.obstacles.AddRange(obstacles);
        return copy;
    }

    /// <summary>Consumes one whole owned program; part numbers are caller identity keys.</summary>
    public IReadOnlyList<PostVerificationFinding> Check(OwnedExecution execution, Vector? arrival,
        int partNumber, CancellationToken token = default) => Check(execution, arrival, partNumber, false, token);

    /// <summary>
    /// As the analyzer does for cutoffs: rapids are checked, but cutoff cuts need no lead-in and,
    /// being open, never become obstacles.
    /// </summary>
    public IReadOnlyList<PostVerificationFinding> Check(OwnedExecution execution, Vector? arrival,
        int partNumber, bool cutoff, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(execution);
        if (arrival is { } point)
            PostVerificationGeometry.Validate(point);
        var moves = Arriving(execution, arrival, partNumber);
        var findings = new List<PostVerificationFinding>();
        AnalyzeMoves(moves, cutoff, new(findings, fixedFindings: new(), raised: new()), 1, partNumber, token);
        lastPart = partNumber;
        return findings.AsReadOnly();
    }

    /// <summary>
    /// As <see cref="Check(OwnedExecution, Vector?, int, bool, CancellationToken)"/>, but a
    /// finding whose offending motion <paramref name="isFixed"/> owns (by motion index) is
    /// returned apart: a fixed emission is accepted as given and only reported. The checker
    /// state advances exactly as it would without ownership. Crossings made by a rapid with the
    /// head raised are returned apart as well, as Raised: they are the raise's reason, not a fault.
    /// With <paramref name="settingsLeadOuts"/>, the program was emitted from the cutting settings:
    /// a lead-out no fixed emission owns that may cut its tabbed outside free is returned apart as
    /// Warnings (<see cref="PostVerificationKind.TabLeadOut"/>), kept as configured and reported,
    /// and the part then counts as cut free. Otherwise such a lead-out stays an incomplete check.
    /// </summary>
    internal (IReadOnlyList<PostVerificationFinding> Strict, IReadOnlyList<PostVerificationFinding> Fixed,
        IReadOnlyList<PostVerificationFinding> Raised, IReadOnlyList<PostVerificationFinding> Warnings) Check(
        OwnedExecution execution, Vector? arrival, int partNumber, bool cutoff, Func<int, bool> isFixed,
        CancellationToken token, bool settingsLeadOuts = false)
    {
        ArgumentNullException.ThrowIfNull(execution);
        if (arrival is { } point)
            PostVerificationGeometry.Validate(point);
        var moves = Arriving(execution, arrival, partNumber);
        var findings = new List<PostVerificationFinding>();
        var fixedFindings = new List<PostVerificationFinding>();
        var raisedFindings = new List<PostVerificationFinding>();
        var warnings = new List<PostVerificationFinding>();
        AnalyzeMoves(moves, cutoff, new(findings, fixedFindings, raisedFindings, settingsLeadOuts ? warnings : null),
            1, partNumber, token, isFixed);
        lastPart = partNumber;
        return (findings.AsReadOnly(), fixedFindings.AsReadOnly(), raisedFindings.AsReadOnly(), warnings.AsReadOnly());
    }

    /// <summary>
    /// Checks <paramref name="execution"/> as the continuation of the part the last check ended
    /// in, as if that part's whole execution had been checked with these motions appended: the
    /// findings are those the appended motions would add, and the state advances the same way.
    /// It needs that part to have ended with every cut closed and nothing deferred, and the
    /// continuation to open with a rapid and end the same way; otherwise the result is null and
    /// this state must be discarded, and the caller checks the whole execution instead. Fixed
    /// emissions and cutoffs are not continued.
    /// </summary>
    internal IReadOnlyList<PostVerificationFinding> Continue(OwnedExecution execution, Vector arrival,
        int partNumber, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(execution);
        PostVerificationGeometry.Validate(arrival);
        if (!partClosed || execution.Motions.Count == 0 || !execution.Motions[0].Rapid)
            return null;
        var moves = Arriving(execution, arrival, partNumber);
        var findings = new List<PostVerificationFinding>();
        AnalyzeMoves(moves, false, new(findings), 1, partNumber, token, contoursBefore: partContours);
        lastPart = partNumber;
        return partClosed ? findings.AsReadOnly() : null;
    }

    // The motions with the first starting at the arrival, raised when it arrives from another part
    // at one reached with the head raised (RaisesArrival).
    private ExecutionMotion[] Arriving(OwnedExecution execution, Vector? arrival, int partNumber)
    {
        var moves = execution.Motions.ToArray();
        moves[0] = moves[0].WithStart(arrival);
        if (moves[0] is { Rapid: true, HeadRaised: false } && partNumber != lastPart && RaisesArrival?.Invoke(partNumber) == true)
            moves[0] = moves[0].WithHeadRaised();
        return moves;
    }

    // findings.Warnings: where a configured lead-out that may cut its tabbed outside free is reported
    // (see Check); without it, as for programs judged as they are, it stays an incomplete check.
    internal void AnalyzeMoves(IReadOnlyList<ExecutionMotion> moves, bool cutoff, ContourFindings findings,
        int plate, int part, CancellationToken token, Func<int, bool> isFixed = null, int contoursBefore = 0)
    {
        var current = new CutGroup();
        var unfinished = new List<CutGroup>();
        // Part-local cuts read only by the open-cut proof below: closed contours, break cuts
        // and leads no contour owns. Each lead belongs to the cut it enters or leaves.
        var closed = new List<CutGroup>();
        var otherOpen = new List<CutGroup>();
        var loose = new CutGroup();
        var leadIns = new List<PostVerificationGeometry.Curve>();
        CutGroup previous = null;
        var deferred = new List<(List<PostVerificationFinding> Target, int Index, PostVerificationFinding Finding)>();
        // The lead-outs those findings withheld, with the cut each was added to.
        var deferredLeadOuts = new List<(CutGroup Group, PostVerificationGeometry.Curve Curve, bool Fixed)>();
        var hasLead = false;
        var contourNumber = contoursBefore;
        var inBreakCut = false;
        var member = commonLineMember?.Invoke(part) == true;
        var reportedTab = false;
        // The contour last closed, and the one a lead-out has just left it into: a cutout's
        // lead-out ends in its slug, so the rapid after it must leave over that cutout's own cut.
        CutGroup lastClosed = null;
        Obstacle lastObstacle = null;
        Obstacle exited = null;
        var exitPoint = Vector.Zero;
        for (var index = 0; index < moves.Count; index++)
        {
            token.ThrowIfCancellationRequested();
            var move = moves[index];
            var owned = isFixed?.Invoke(index) == true;
            if (!move.Rapid && move.Layer != LayerType.Leadout)
                exited = null;
            if (!move.Rapid && move.Layer is LayerType.Break or LayerType.CommonLine)
            {
                // A break cut is intentionally open and retained by its uncut tabs: it is never a
                // rapid obstacle and never an unexplained fragment, but it is still pierced. A
                // common line's shared cut runs in the kerf between two parts: it bounds and
                // retains nothing, so it is never an obstacle and takes no part in the open-cut proof.
                if (!inBreakCut)
                {
                    Finish();
                    if (reportMissingLeadIns && !cutoff && !hasLead)
                        Add(new(PostVerificationKind.MissingLeadIn, plate, part, null,
                            move.Layer == LayerType.Break ? "A break cut is missing lead-in geometry."
                                : "A common-line shared cut is missing lead-in geometry.")
                        { Location = move.Curve.Start }, owned);
                    inBreakCut = true;
                    hasLead = false;
                    previous = new CutGroup();
                    previous.Leads.AddRange(leadIns);
                    leadIns.Clear();
                    if (move.Layer == LayerType.Break)
                        otherOpen.Add(previous);
                }
                if (move.Curve.Length > PostVerificationGeometry.Epsilon)
                    previous.Curves.Add(move.Curve);
                continue;
            }
            inBreakCut = false;
            if (move.Rapid)
            {
                Finish();
                hasLead = false;
                loose.Leads.AddRange(leadIns);
                leadIns.Clear();
                previous = null;
                var leaving = exited;
                exited = null;
                if (move.Start is not { } start || start.DistanceTo(move.End) <= PostVerificationGeometry.Epsilon)
                    continue;
                // A raised rapid out of a slug its cutout's lead-out ended in is the designed way
                // out: it may cross that cutout once, and passes over the rest with the head up.
                if (move.HeadRaised && leaving != null && start.DistanceTo(exitPoint) <= PostVerificationGeometry.Epsilon
                    && LeavesOnce(leaving, start, move.End, token))
                    continue;
                CheckRapid(move, start, owned, findings, plate, part, token);
            }
            else if (move.Layer == LayerType.Leadin)
            {
                Finish();
                previous = null;
                hasLead |= move.Curve.Length > PostVerificationGeometry.Epsilon;
                if (move.Curve.Length > PostVerificationGeometry.Epsilon)
                    leadIns.Add(move.Curve);
            }
            else if (move.Layer is LayerType.Leadout or LayerType.Scribe)
            {
                if (move.Layer == LayerType.Leadout && move.Curve.Length > PostVerificationGeometry.Epsilon)
                {
                    // Withheld until the part ends, where the open-cut proof may show it cuts no gap.
                    if (current.Curves.Count > 0 && !PostVerificationGeometry.Closed(current.Curves))
                    {
                        Defer(new(PostVerificationKind.Incomplete, plate, part, null, LeadOutRetentionMessage), owned);
                        deferredLeadOuts.Add((previous ?? loose, move.Curve, owned));
                    }
                    (previous ?? loose).Leads.Add(move.Curve);
                    if (previous != null && ReferenceEquals(previous, lastClosed))
                    {
                        exited = lastObstacle;
                        exitPoint = move.Curve.End;
                    }
                }
                Finish();
                hasLead = false;
                if (move.Layer == LayerType.Scribe)
                    previous = null;
            }
            else if (move.Curve.Length > PostVerificationGeometry.Epsilon)
            {
                // A clean program's tab spans close their cutout but are not meant to be cut.
                if (move.Layer == LayerType.Tab && !reportedTab)
                {
                    reportedTab = true;
                    Add(new(PostVerificationKind.Incomplete, plate, part, null,
                        "A tabbed cutout still has its tabs as motions, so it may be cut free. " +
                        "Assign lead-ins or plan cutting to cut it in pieces around its tabs.")
                    { Location = move.Curve.Start }, owned);
                }
                if (current.Curves.Count == 0)
                {
                    contourNumber++;
                    if (reportMissingLeadIns && !cutoff && !hasLead)
                        Add(new(PostVerificationKind.MissingLeadIn, plate, part, null,
                            $"Cutting contour {contourNumber} is missing lead-in geometry.")
                        { Location = move.Curve.Start }, owned);
                    hasLead = false;
                    // A rapid can pause/reposition without leaving any material gap.
                    // Retain already-cut fragments, but do not turn them into obstacles
                    // until an actually continuous chain closes.
                    var resumed = unfinished.FindIndex(chain =>
                        chain.Curves[^1].End.DistanceTo(move.Curve.Start) <= PostVerificationGeometry.Epsilon);
                    if (resumed >= 0)
                    {
                        current = unfinished[resumed];
                        unfinished.RemoveAt(resumed);
                    }
                    current.Leads.AddRange(leadIns);
                    leadIns.Clear();
                }
                current.Curves.Add(move.Curve);
                current.Fixed |= owned;
                previous = current;
                // A completed contour becomes an obstacle immediately, not at part end.
                if (PostVerificationGeometry.Closed(current.Curves))
                    Finish();
                else if (OvercutClosure(current.Curves) is { } closing)
                {
                    current.OvercutEnd = current.Curves[^1].End;
                    current.Curves[^1] = closing;
                    Finish();
                }
            }
        }
        Finish();
        loose.Leads.AddRange(leadIns);
        // Open cuts that provably enclose nothing retain all their material, however many
        // pieces a tabbed cutout was cut in, and so does a tabbed perimeter whose lead-out stays
        // out of its tab: planning and pre-post review prove them alike. Otherwise they need
        // manual review.
        // A common-line member's open cuts are its remainder pieces: they end in shared kerf, not at
        // tabs, and the planner's contour accounting proves they cut its outside exactly once.
        var remainders = member && !cutoff && unfinished.Count > 0;
        // Slug slices (docs/support-tabs.md#slug-slices) cross one another inside one of the part's
        // own holes: what they enclose is that hole's slug, scrap, so they take no part in the proof.
        var retained = !cutoff && (unfinished.Count > 1 || deferred.Count > 0)
            && (remainders || OpenCutsRetained(closed, unfinished, otherOpen, loose, token));
        // A tabbed outside whose configured lead-out the proof cannot clear: the lead-out may run
        // over the tab gap into the lead-in and cut the part free. The lead-out is kept as
        // configured and reported, and the part counts as cut free from here on.
        var cutFree = findings.Warnings != null && !retained && !cutoff && !member && unfinished.Count == 1
            && deferredLeadOuts.Count > 0 && !deferredLeadOuts.Any(lead => lead.Fixed) && !unfinished[0].Fixed
            && IsOutside(unfinished[0], closed);
        if (cutFree)
        {
            deferred.Clear();
            findings.Warnings.Add(new(PostVerificationKind.TabLeadOut, plate, part, null,
                "The lead-out of this tabbed outside runs past its tab gap toward the lead-in and may cut the "
                + "tab free, so the part is treated as cut free. Shorten or turn the lead-out, or enlarge the tab, "
                + "to keep the part in the sheet.")
            { Location = deferredLeadOuts[0].Curve.Start });
        }
        for (var i = deferred.Count - 1; i >= 0 && !retained; i--)
            deferred[i].Target.Insert(deferred[i].Index, deferred[i].Finding);
        // Only one open fragment per part can be the planner's own certified tab, so a
        // further fragment that a fixed emission cut makes this uncertainty that emission's.
        if (unfinished.Count > 1 && !retained)
            Add(new(PostVerificationKind.Incomplete, plate, part, null,
                "Multiple interrupted/open cutting fragments remain. Their combined cuts may release material; " +
                "they cannot be assumed to be retained by tabs. Review rapid travel manually."),
                unfinished.Any(chain => chain.Fixed));
        AddOpenCutObstacle(unfinished, remainders, cutoff, cutFree, part, contourNumber);
        partContours = contourNumber;
        partClosed = !cutoff && isFixed == null && unfinished.Count == 0 && deferred.Count == 0 && !reportedTab
            && !inBreakCut && loose.Leads.Count == 0;

        void Add(PostVerificationFinding finding, bool fixedEmission) => findings.Add(finding, fixedEmission);

        // Records the finding's place among the others, in case it is reported after all.
        void Defer(PostVerificationFinding finding, bool fixedEmission)
        {
            var target = findings.TargetFor(fixedEmission);
            deferred.Add((target, target.Count, finding));
        }

        void Finish()
        {
            if (current.Curves.Count == 0)
                return;
            // A real uncut gap leaves the contour attached. CuttingParameters can be stale;
            // no flag or tab configuration is used as evidence of retention.
            if (!cutoff && (current.OvercutEnd.HasValue || PostVerificationGeometry.Closed(current.Curves)))
            {
                lastObstacle = new(part, contourNumber, current.Curves.ToArray(), current.OvercutEnd);
                obstacles.Add(lastObstacle);
                closed.Add(current);
                lastClosed = current;
            }
            else if (!cutoff)
                unfinished.Add(current);
            current = new CutGroup();
        }
    }

    /// <summary>
    /// Reports each completed contour the rapid from <paramref name="start"/> crosses or touches,
    /// in obstacle order: as raised when the head is up, otherwise by whether the rapid is owned.
    /// </summary>
    private void CheckRapid(ExecutionMotion move, Vector start, bool owned, ContourFindings findings,
        int plate, int part, CancellationToken token)
    {
        var reach = new PostVerificationGeometry.Extent(System.Math.Min(start.X, move.End.X),
            System.Math.Min(start.Y, move.End.Y), System.Math.Max(start.X, move.End.X),
            System.Math.Max(start.Y, move.End.Y));
        if (obstacles.Count > UnindexedObstacles)
        {
            shared = [.. shared, .. obstacles];
            sharedGrid = new ExtentGrid(shared.Select(o => o.Extent).ToArray());
            obstacles.Clear();
        }
        // The grid leaves out only obstacles well clear of the rapid, which the scan would skip
        // below; the rest are tested in obstacle order, as without it.
        var near = sharedGrid != null && reach.IsWellConditioned
            ? sharedGrid.Near(reach, 2 * PostVerificationGeometry.Extent.ClearMargin) : null;
        var fromShared = near?.Count ?? shared.Length;
        for (var k = 0; k < fromShared + obstacles.Count; k++)
        {
            token.ThrowIfCancellationRequested();
            var obstacle = k < fromShared ? shared[near?[k] ?? k] : obstacles[k - fromShared];
            // A rapid well clear of a contour's extent can neither cross nor touch it.
            if (reach.IsClearOf(obstacle.Extent))
                continue;
            // A tabbed part is avoided only while planning still looks for a way around it.
            if (obstacle.Tabbed && AvoidTabbedPart?.Invoke(obstacle.Part) != true)
                continue;
            // A rapid leaving an overcut departs from its retraced tail, which lies on the first
            // cut only within the seam tolerance its arcs were matched at. Contact within that
            // much of the departure is the departure itself.
            var from = start;
            if (obstacle.OvercutEnd is { } tailEnd && tailEnd.DistanceTo(start) <= PostVerificationGeometry.Epsilon
                && start.DistanceTo(move.End) > PostVerificationGeometry.RaySeamTolerance)
                from = start + (move.End - start) * (PostVerificationGeometry.RaySeamTolerance / start.DistanceTo(move.End));
            if (!PostVerificationGeometry.Crosses(from, move.End, obstacle.Curves, token))
                continue;
            var crossing = new PostVerificationFinding(PostVerificationKind.RapidCrossing, plate, part,
                obstacle.Part, (move.HeadRaised ? "Head-raised" : "Direct") + " XY rapid crosses or touches "
                + (obstacle.TabMayNotHold
                    ? $"the tabbed outside of part {obstacle.Part}, which its tab may not hold level."
                    : obstacle.TabCutFree
                    ? $"the tabbed outside of part {obstacle.Part}, whose lead-out may cut its tab free."
                    : obstacle.Tabbed
                    ? TabbedOutside(obstacle.Part)
                    : $"completed untabbed contour {obstacle.Contour} of part {obstacle.Part}."))
            {
                Location = (start + move.End) * 0.5,
                RapidStart = start,
                RapidEnd = move.End,
                ContactPoints = PostVerificationGeometry.ContactPoints(from, move.End, obstacle.Curves, token)
            };
            // The head clears a cut part on a raised rapid; the crossing is the raise's reason.
            if (move.HeadRaised)
                findings.Raised?.Add(crossing);
            else
                findings.Add(crossing, owned);
        }
    }

    /// <summary>
    /// Whether a part's open cuts, with its break cuts that free no more than a hole's slug and
    /// its loose leads, provably retain all their material (see <see cref="OpenCutsEncloseNothing"/>).
    /// </summary>
    private static bool OpenCutsRetained(List<CutGroup> closed, List<CutGroup> unfinished, List<CutGroup> otherOpen,
        CutGroup loose, CancellationToken token) =>
        unfinished.All(group => LeadsClearOpenEnds(group, unfinished.Count == 1 && otherOpen.Count == 0))
        && OpenCutsEncloseNothing(closed, unfinished
            .Concat(otherOpen.Where(group => !CutsOnlySlug(group, closed, unfinished, token)))
            .Append(loose).ToList(), token);

    /// <summary>
    /// When a part ends with open cuts, adds the obstacle they leave: a common-line member's
    /// remainder pieces joined into its outside, or the longest open cut closed across its tab gap
    /// when that part is cut free, may not be held level or is avoided as tabbed.
    /// </summary>
    private void AddOpenCutObstacle(List<CutGroup> unfinished, bool remainders, bool cutoff, bool cutFree,
        int part, int contourNumber)
    {
        // A part that may tip once cut is avoided like one cut free. The retention proof is
        // unchanged: the part is still attached by its tab, just not held level by it.
        if (remainders)
        {
            // Its remainder pieces in cutting order, joined across the shared spans between them:
            // the member's outside, now cut free.
            var curves = new List<PostVerificationGeometry.Curve>();
            foreach (var chain in unfinished)
            {
                if (curves.Count > 0 && curves[^1].End.DistanceTo(chain.Curves[0].Start) > PostVerificationGeometry.Epsilon)
                    curves.Add(PostVerificationGeometry.Curve.Create(curves[^1].End, chain.Curves[0].Start, null, false));
                curves.AddRange(chain.Curves);
            }
            if (curves[^1].End.DistanceTo(curves[0].Start) > PostVerificationGeometry.Epsilon)
                curves.Add(PostVerificationGeometry.Curve.Create(curves[^1].End, curves[0].Start, null, false));
            obstacles.Add(new(part, contourNumber, curves, null));
        }
        else if (!cutoff && unfinished.Count > 0 && (cutFree || AvoidTabbedPart != null || tabMayNotHold?.Invoke(part) == true))
        {
            var perimeter = unfinished.MaxBy(chain => chain.Curves.Sum(curve => curve.Length));
            var curves = perimeter.Curves.ToList();
            if (curves[^1].End.DistanceTo(curves[0].Start) > PostVerificationGeometry.Epsilon)
                curves.Add(PostVerificationGeometry.Curve.Create(curves[^1].End, curves[0].Start, null, false));
            var mayNotHold = !cutFree && tabMayNotHold?.Invoke(part) == true;
            obstacles.Add(new(part, contourNumber, curves, null)
            {
                TabMayNotHold = mayNotHold,
                TabCutFree = cutFree,
                Tabbed = !cutFree && !mayNotHold,
            });
        }
    }

    /// <summary>
    /// Whether the rapid from <paramref name="start"/> inside <paramref name="cutout"/> to
    /// <paramref name="end"/> outside it meets its cut just once, on the way out: a rapid that
    /// leaves a re-entrant cutout and passes back over it crosses the cut where the slug may lie.
    /// </summary>
    private static bool LeavesOnce(Obstacle cutout, Vector start, Vector end, CancellationToken token) =>
        PostVerificationGeometry.Inside(start, cutout.Curves, token)
        && !PostVerificationGeometry.Inside(end, cutout.Curves, token)
        && PostVerificationGeometry.ContactPoints(start, end, cutout.Curves, token).Count == 1;

    /// <summary>
    /// The closing piece of a contour cut on past its own start along its first cut, as a source
    /// CAM's seam overcut is (see <see cref="SeamOvercut"/> for the clean-contour form): the last
    /// cut passes back through the start and its tail retraces the first cut. The tail encloses
    /// nothing, so the contour is closed by the last cut up to its start. Null for any other shape.
    /// Arcs of one circle may carry centers derived from their own rounded endpoints, so the seam
    /// is matched at <see cref="PostVerificationGeometry.RaySeamTolerance"/>, the closure seam
    /// ray parity already admits; the obstacle keeps that seam, never the retraced tail.
    /// </summary>
    private static PostVerificationGeometry.Curve OvercutClosure(IReadOnlyList<PostVerificationGeometry.Curve> curves)
    {
        if (curves.Count < 2)
            return null;
        const double tolerance = PostVerificationGeometry.RaySeamTolerance;
        var first = curves[0];
        var last = curves[^1];
        if (!last.SameDirection(first, tolerance) || !last.Contains(first.Start, tolerance)
            || !first.Contains(last.End, tolerance))
            return null;
        var seam = last.ClosestPoint(first.Start);
        var along = last.DistanceAlong(seam);
        var tail = last.Length - along;
        return along > tolerance && tail > tolerance && tail <= first.Length + tolerance ? last.Until(seam) : null;
    }

    /// <summary>
    /// Whether one part's open cuts, with their leads, can release no material. A closed
    /// contour with its own leads already encloses whatever it releases and counts as one node.
    /// Open cuts may touch any cut only at their own ends, and must form no loop through those
    /// nodes or each other: a forest of open paths separates no region of the sheet. Kerf and
    /// tab strength are not modeled, exactly as for a single open contour.
    /// </summary>
    private const double JointTolerance = 1e-5;

    /// <summary>
    /// Whether every lead at an open end of <paramref name="group"/> stays out of the uncut gap
    /// beyond it: a lead-out never reaches ahead of the end it leaves, and a lead-in never
    /// behind the start it enters. A lead that curls into the gap can cut the tab with its kerf
    /// even where its centerline does not touch the next cut.
    /// </summary>
    // Whether the open cut is the part's outside: no closed cut's extent reaches beyond its own.
    private static bool IsOutside(CutGroup open, IReadOnlyList<CutGroup> closed)
    {
        static PostVerificationGeometry.Extent Extent(CutGroup cut) =>
            cut.Curves.Aggregate(PostVerificationGeometry.Extent.None, (sum, curve) => sum.Union(curve.Extent));
        var outside = Extent(open);
        return closed.All(cut => Extent(cut) is var inner && inner.MinX >= outside.MinX && inner.MinY >= outside.MinY
            && inner.MaxX <= outside.MaxX && inner.MaxY <= outside.MaxY);
    }

    private static bool LeadsClearOpenEnds(CutGroup group, bool onlyOpenCut)
    {
        var start = group.Curves[0].Start;
        var end = group.Curves[^1].End;
        var behindStart = group.Curves[0].Tangent(false) * -1;
        var aheadOfEnd = group.Curves[^1].Tangent(true);
        // The only open cut of a part leaves one gap, between its own two ends. On a straight edge
        // that lies along the tangents, but a tabbed perimeter's cut can start at a corner, with the
        // gap along the other edge: an in-line corner lead-in runs back along its first edge's line,
        // off the part, never toward the other end. The pieces of a cutout cut around several tabs
        // each meet a neighbor's end across their gaps instead, so they keep the tangents.
        var span = start.DistanceTo(end);
        if (onlyOpenCut && span > PostVerificationGeometry.Epsilon)
        {
            behindStart = (end - start) * (1 / span);
            aheadOfEnd = behindStart * -1;
        }
        foreach (var lead in group.Leads)
        {
            if (Touches(lead, start) && lead.Reach(start, behindStart) > PostVerificationGeometry.Epsilon)
                return false;
            if (Touches(lead, end) && lead.Reach(end, aheadOfEnd) > PostVerificationGeometry.Epsilon)
                return false;
        }
        return true;

        static bool Touches(PostVerificationGeometry.Curve lead, Vector point) =>
            lead.Start.DistanceTo(point) <= PostVerificationGeometry.Epsilon
            || lead.End.DistanceTo(point) <= PostVerificationGeometry.Epsilon;
    }

    /// <summary>
    /// Whether break cut <paramref name="group"/>, its leads included, lies wholly inside one of
    /// the part's closed holes and touches none of it: whatever it frees is that hole's slug. Only
    /// straight cuts qualify. The part's outside is its largest cut, never a hole.
    /// </summary>
    private static bool CutsOnlySlug(CutGroup group, IReadOnlyList<CutGroup> closed, IReadOnlyList<CutGroup> unfinished,
        CancellationToken token)
    {
        var cuts = group.Curves.Concat(group.Leads).ToList();
        if (cuts.Count == 0 || !cuts.TrueForAll(cut => cut.IsLine))
            return false;
        var outside = closed.Concat(unfinished).Where(cut => cut.Curves.Count > 0).MaxBy(cut =>
        {
            var extent = cut.Curves.Aggregate(PostVerificationGeometry.Extent.None, (sum, curve) => sum.Union(curve.Extent));
            return (extent.MaxX - extent.MinX) * (extent.MaxY - extent.MinY);
        });
        foreach (var hole in closed)
        {
            token.ThrowIfCancellationRequested();
            if (ReferenceEquals(hole, outside) || !PostVerificationGeometry.Closed(hole.Curves))
                continue;
            if (cuts.TrueForAll(cut => PostVerificationGeometry.Inside(cut.Start, hole.Curves, token)
                && PostVerificationGeometry.Inside(cut.End, hole.Curves, token)
                && PostVerificationGeometry.ContactPoints(cut.Start, cut.End, hole.Curves, token).Count == 0))
                return true;
        }
        return false;
    }

    private static bool OpenCutsEncloseNothing(IReadOnlyList<CutGroup> closed, IReadOnlyList<CutGroup> open,
        CancellationToken token)
    {
        var edges = open.SelectMany(group => group.Curves.Concat(group.Leads)).ToList();
        var nodes = new DisjointSet(closed.Count + 2 * edges.Count);
        int Node(int edge, bool end) => closed.Count + 2 * edge + (end ? 1 : 0);
        try
        {
            for (var i = 0; i < closed.Count; i++)
                for (var j = 0; j < i; j++)
                    if (Touch(closed[i], closed[j], token))
                        nodes.Union(i, j);
            for (var a = 0; a < edges.Count; a++)
            {
                var edge = edges[a];
                if (edge.Start.DistanceTo(edge.End) <= PostVerificationGeometry.Epsilon)
                    return false;
                for (var g = 0; g < closed.Count; g++)
                {
                    foreach (var other in closed[g].Curves.Concat(closed[g].Leads))
                    {
                        token.ThrowIfCancellationRequested();
                        if (edge.Extent.IsClearOf(other.Extent))
                            continue;
                        foreach (var point in Contacts(edge, other))
                        {
                            if (EndAt(edge, point, other) is not { } end)
                                return false;
                            nodes.Union(Node(a, end), g);
                        }
                    }
                }
                for (var b = a + 1; b < edges.Count; b++)
                {
                    token.ThrowIfCancellationRequested();
                    var other = edges[b];
                    if (edge.Extent.IsClearOf(other.Extent))
                        continue;
                    foreach (var point in Contacts(edge, other))
                    {
                        if (EndAt(edge, point, other) is not { } end || EndAt(other, point, edge) is not { } otherEnd)
                            return false;
                        nodes.Union(Node(a, end), Node(b, otherEnd));
                    }
                }
            }
        }
        catch (Exception exception) when (exception is ArgumentException or NotSupportedException
            or ArithmeticException)
        {
            return false;
        }
        var forest = new DisjointSet(closed.Count + 2 * edges.Count);
        for (var a = 0; a < edges.Count; a++)
        {
            var start = nodes.Find(Node(a, false));
            var end = nodes.Find(Node(a, true));
            if (forest.Find(start) == forest.Find(end))
                return false;
            forest.Union(start, end);
        }
        return true;

        static IReadOnlyList<Vector> Contacts(PostVerificationGeometry.Curve a, PostVerificationGeometry.Curve b)
        {
            var points = a.Contacts(b, out var overlap);
            if (overlap)
                throw new ArgumentException("Cuts share a span.");
            return points;
        }

        // Native contacts at a near-tangent joint (a lead or line meeting an arc) can land
        // slightly off the vertex the two cuts share; that is still their shared end.
        static bool? EndAt(PostVerificationGeometry.Curve curve, Vector point, PostVerificationGeometry.Curve other)
        {
            foreach (var end in new[] { false, true })
            {
                var vertex = end ? curve.End : curve.Start;
                if (point.DistanceTo(vertex) <= PostVerificationGeometry.Epsilon
                    || point.DistanceTo(vertex) <= JointTolerance
                    && (vertex.DistanceTo(other.Start) <= PostVerificationGeometry.Epsilon
                        || vertex.DistanceTo(other.End) <= PostVerificationGeometry.Epsilon))
                    return end;
            }
            return null;
        }

        static bool Touch(CutGroup a, CutGroup b, CancellationToken token)
        {
            foreach (var curve in a.Curves.Concat(a.Leads))
                foreach (var other in b.Curves.Concat(b.Leads))
                {
                    token.ThrowIfCancellationRequested();
                    if (!curve.Extent.IsClearOf(other.Extent) && Contacts(curve, other).Count > 0)
                        return true;
                }
            return false;
        }
    }

    /// <summary>One contour's cut motions with the leads entering and leaving it.</summary>
    private sealed class CutGroup
    {
        internal List<PostVerificationGeometry.Curve> Curves { get; } = new();
        internal List<PostVerificationGeometry.Curve> Leads { get; } = new();
        internal bool Fixed { get; set; }
        // Where the cut really ended when OvercutClosure closed it: the retraced tail's end, on the
        // first cut. Its last curve now ends at the seam instead.
        internal Vector? OvercutEnd { get; set; }
    }

    private sealed class DisjointSet(int count)
    {
        private readonly int[] parents = Enumerable.Range(0, count).ToArray();

        internal int Find(int node)
        {
            while (parents[node] != node)
                node = parents[node] = parents[parents[node]];
            return node;
        }

        internal void Union(int a, int b) => parents[Find(a)] = Find(b);
    }

    // The most recent obstacles a rapid scans in full: past this, they join the shared prefix.
    private const int UnindexedObstacles = 128;

    private sealed record Obstacle(int Part, int Contour, IReadOnlyList<PostVerificationGeometry.Curve> Curves,
        Vector? OvercutEnd)
    {
        internal PostVerificationGeometry.Extent Extent { get; } =
            Curves.Aggregate(PostVerificationGeometry.Extent.None, (extent, curve) => extent.Union(curve.Extent));

        /// <summary>A tabbed perimeter closed across its tab gap, for a part its tab may not hold level.</summary>
        internal bool TabMayNotHold { get; init; }

        /// <summary>A tabbed perimeter closed across its tab gap, whose lead-out may cut the tab free.</summary>
        internal bool TabCutFree { get; init; }

        /// <summary>A tabbed perimeter closed across its tab gap, avoided while another route exists.</summary>
        internal bool Tabbed { get; init; }
    }
}
