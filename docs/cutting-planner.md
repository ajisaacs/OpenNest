# Unified cutting planner: direct-XY proposals

`OpenNest.Engine.CuttingPlanning.CuttingPlanService` plans contiguous whole-part
programs. It can retain fixed programs or jointly choose internal contour order,
entries and whole-part order using explicitly confirmed cutting parameters. It
returns an owned proposal; `Apply` installs Ready plate-scoped proposals atomically
after an exact freshness check. The desktop opens it from `Plate > Plan Cutting...` and
`Nest > Plan Cutting (All Plates)...` (see [Desktop workflow](#desktop-workflow)); the console
and MCP server expose the same batch (see [Console and MCP](#console-and-mcp)); there is no
other automatic sequencer or lead-in assignment: otherwise the cut order comes from the user
(Manual Sequence, Sequence by Path).

## Capture before worker planning

Create a `CuttingPlanRequest`, then call `Capture` while source placements,
programs and settings are stable. `ForPlate` plans `Plate.CutParts`: display-only parts are
never planned, and Apply keeps them after every cut part with their programs unchanged. Pass that snapshot to `Plan` on a worker;
`Plan(request)` combines these steps synchronously. The modeled starting point
defaults to `Vector.Zero`, not a discovered controller position.

```csharp
var request = CuttingPlanRequest.ForPlate(plate, startPoint: start,
    confirmedParameters: parameters, expansionBudget: 20000,
    maxEntries: 16, preservePartOrder: false);
var snapshot = CuttingPlanService.Capture(request, cancellationToken);
var result = CuttingPlanService.Plan(snapshot, cancellationToken);
```

- A plate-scoped request (`CuttingPlanRequest.ForPlate`) plans the plate's current
  parts and records its exact state for `Apply`. A detached part list (`new CuttingPlanRequest(parts, ...)`)
  plans the same way but can never be applied. An empty plate is a Ready no-op.
- Omitting `confirmedParameters` preserves the original fixed-program contract:
  locked and unlocked programs stay fixed; only whole-part order may change.
- Supplying confirmed parameters enables regeneration for unlocked placements.
  `eligibleParts` can restrict it to an explicit reference-based subset; an empty
  subset retains all programs but still checks their leads against owned material.
  Locked placements never regenerate. Foreign or duplicate eligible identities
  are invalid; eligibility without confirmed parameters is invalid.
- `preservePartOrder` fixes whole-part order, not eligible internal contour choices.
- With `CuttingParameters.SupportTabs` and a support bed (`CuttingPlanRequest.SupportBed`,
  the plate's own under `ForPlate`), each regenerated part the bed cannot hold level gets a
  tabbed perimeter whose automatic entries are ranked by the route, clear of inside corners,
  not by how well the tab steadies it. A tabbed
  part counts as steady wherever its tab is: it is never warned about and stays crossable once
  cut, though the plan [goes around it where it can](#tabbed-parts-are-avoided-first). A tab in an inside corner is noted on the plan without changing its status. Every such
  part is held by its tab, so any tab clear of inside corners steadies it. Without a bed, or with
  `CuttingParameters.TabBySize`, the parts whose width is in `TabSizeMinWidth`..`TabSizeMaxWidth`
  are tabbed instead, and with no range set the plan notes that nothing was tabbed; see
  [support tabs](support-tabs.md).
- Parameters are caller-confirmed inputs. The service does not recover missing
  operator settings or silently change lead styles to find a solution.

Capture owns clean geometry, placed programs and required settings. Source `Part`
references are identity handles only: workers never read their mutable state.
Clean geometry accounts for the base program's existing rotation before applying
placement rotation; placement translation is applied once. Subprogram copying
must not rotate shared programs through their property setters. No live drawings
are attached to preview plates, so capture/search do not change quantity accounting.
Planning works from this historical snapshot; Apply compares it with live state.
Original
clean and executable graphs are type/mode-checked before cloning can erase unknown
semantics. Exact placed/proposed copies preserve authored motion feed/exact-stop
flags, symbolic bindings and shared subprogram identity; unsupported graphs are
refused. The geometry-only clean transform uses per-parent copies so legacy rotation
does not visit a globally shared descendant twice; it never changes the fixed payload.

## Cutting dependencies

Nominal material validation recognizes contacts at shared endpoints of adjacent
contour segments using `OpenNest.Math.Tolerance.Epsilon` (0.00001 model units).
This avoids false self-intersection warnings from rounding at arc/line joints,
including the contour seam. Overlapping segments and contacts away from those
joints or between separate contours still fail validation. Two curves that meet end to
end (within the check epsilon, 1e-8) are not put to the native intersection query at
all: it is ill-conditioned at such a joint (two circles meeting at a shallow angle, as a
fillet continuing into a larger arc, or a line meeting its fillet), and lands its root up
to 1e-5 off the vertex, which no joint tolerance can tell from a cut that touches beside
the joint; a fillet whose circle is tangent inside the arc it continues, as a keyhole's slot
ends are, gives the supporting-circle query no real root at all, which read as nonfinite
coordinates and refused the whole part. `PostVerificationGeometry.Curve.Contacts` reports the shared vertex itself and
derives the pair's other intersection from it (two circles meet again at the vertex's mirror
image across the line through their centers; a line meets a circle again at the far end of
its chord), keeping it only when it lies on both finite spans. Every consumer of contacts
(material validation, lead checks, nested-part containment and the open-cut proof) sees the
same exact joint, so a part whose DXF arcs were rounded apart from their neighbors by 1e-9
neither fails material validation nor loses its tabbed perimeter's retention proof. For
adjacent finite arcs, material validation still filters any native contact against both
actual arc spans. None of this increases the joint-distance tolerance, discards overlapping
arcs, or waives a second intersection inside both spans. Lead and rapid checks keep their
conservative contact queries.
Source contour closure
in material capture and emitter preparation accepts endpoint gaps up to 0.000001
model units (inches for an inch nest), with a floating-point roundoff allowance
capped at 1e-12. It does not rewrite source endpoints. The one exception is rounding drift
in an incremental program (converted nests): each move is rounded at the source CAM's
precision, so a contour's end is a sum of rounded moves and can miss its start by more
than that tolerance. On the owned clean copy that planning and its lead reviews capture
(never the drawing), a contour that misses by more than
1e-8 but no more than its moves could accumulate (half of 0.000001 per axis per move, and
never more than `Tolerance.Epsilon`) ends its last cut on its start, and the next motion
absorbs the correction so nothing after it moves. Gaps inside the closure tolerance are
closed too, so material capture and preparation cannot disagree at that boundary. Absolute
programs and larger gaps are left alone and still refuse; the desktop warns about them and
offers to close small ones in the drawing itself (see [outline gaps](outline-gaps.md)). A contour entered away from its
seam crosses that gap mid-cut; when an arc follows it, emission bridges the gap with a
straight move and cuts the arc as drawn, rather than starting the arc off its own circle
(which every check refuses as an inconsistent radius). An entry on the seam vertex has no
such bridge, since a lead-in must join the contour itself. Native intersections,
executed-motion checks and pre-post verification retain their existing tolerances.

Arcs of one circle whose centers were each derived from their own endpoints agree only
within the 1e-8 support tolerance, not bit for bit. Their spans are compared at the
1e-6 seam tolerance: arcs that share a span still refuse as overlap, while arcs that
only meet at a joint, or lie apart on the circle (a notched ring), do not.

A seam overcut baked into a clean contour is trimmed from the planner's owned copy
before any of this: the last cut runs on past the contour's own start along its first
cut (same line, or same circle and direction, within `Tolerance.Epsilon`) and a straight
jog returns to the start. Nests converted from another CAM system carry its overcut
this way. The retraced tail encloses no area, so material, regenerated programs and
replay all use the contour closed at its seam; the drawing itself is not edited. Nothing
else is repaired: a jog from beside the first cut, a last cut that stops short of the
seam, lead-in/lead-out layers and symbolic moves are left alone and still refuse.
The overlap analyzer trims the same shape from its own copy (see
[material-overlap diagnostics](geometry/visual-overlap-check.md)).

Capture builds whole-part prerequisites from owned values, and both the search and
the final replay enforce them:

- A cutoff's trimmed segments are separate parts (see [automatic scrap
  cutoffs](automatic-scrap-cutoffs.md#part-sequencing)); each precedes every part its
  nominal line crosses within the segment's span of the line (from the end of the
  segment before it to the start of the one after it, or the line's limits), using the
  same rule as `PlateSequencing.PlaceCutOffs`: nominal position and span against the part's
  placed bounds, matched by drawing reference, never by name or the trimmed cut
  itself. A cutoff whose definition is missing precedes every part. Cutoffs need a
  plate-scoped request; they are always fixed programs, need no lead-in, are not
  material for lead validation and, being open cuts, never become rapid obstacles.
  Rapids into and out of them are still checked.
- A cutoff that splits the whole sheet is cut after every part and every other
  cutoff, so the head never travels back across the separated edge. It qualifies
  when its placed program is one continuous straight cut on its own line spanning
  the sheet from edge to edge (`CutOff.SeparatesSheet`). A continuous line from a
  sheet edge or separator to another, such as the last strip line stopping at a
  remnant's horizontal separator, also qualifies (`CutOff.Separators`): it frees a
  piece with the lines it stops on, so the remnants are cut last and their mass stays
  on the sheet to absorb heat. It is cut just before the separators it stops on. A
  line trimmed around parts, limited short of an edge or separator, on the sheet edge,
  stale after a move or in an unrecognized program form does not qualify and keeps
  the crossing rule above. Being continuous, a separating line passes through no
  part. A kept order that cuts it earlier is a constraint conflict naming the
  separating cutoff.
- A drawing's break cuts (`LayerType.Break`, see [breakoffs](breakoffs.md)) are open
  cuts inside its material. Preparation keeps them apart from contours (no choices,
  no material); every full and prefix emission cuts them after scribes and before any
  contour, entered from the scrap with the internal lead-in. Their leads may run
  through the part's own material but not touch its boundaries; they are never rapid
  obstacles or unexplained open fragments.
- [Slug slices](support-tabs.md#slug-slices) (`CuttingParameters.SliceTippingSlugs`) are break
  cuts capture adds inside each cutout whose slug the plate's support bed cannot hold level,
  along the bed's slice lines and a kerf short of the cutout. Every emission cuts a
  cutout's slices directly before that cutout, pierced on themselves; the open-cut proof leaves
  out those wholly inside one of the part's closed holes.
- A drawing's tabbed cutouts (closed holes with `LayerType.Tab` spans, see
  [tabbed cutouts](tabbed-cutouts.md)) are material but not contour choices. Every full
  and prefix emission cuts their pieces after the break cuts and before any contour,
  entered from the slug without lead-outs; accounting requires each span between tabs cut
  whole, once.
- A plate that cuts its [common lines](common-line-cutting.md#cutting-each-shared-line-once) once
  captures each group's order: the member that owns a shared cut precedes its partner, and the
  tour runs the pair like a nested part before its host. A member regenerates from its owned clean
  copy with its shared spans as tabs: its holes are choices as usual, and its perimeter has one
  fixed entry whose emission is its shared cuts, then its remainder pieces. Capture checks each
  shared cut's and remainder's leads against every part's material and refuses one that fits
  nowhere, naming the span.
- A part whose perimeter lies strictly inside a cutout of another part precedes
  that host. Material bounds (never rapids or scribe marks) only select candidate
  pairs; containment is proven on native clean material. Touching or crossing boundaries, or material that cannot be
  captured, refuse as `UnsupportedGeometry` naming both parts. A part in a concave
  pocket outside the host's material has no dependency.
  Auto Nest's cutout pre-pass commits each insert before its frame, so an unedited
  cutouts-first plate already satisfies this order; its leads are still checked
  ([nesting engines](nesting/filling-cutouts.md)).
- A part whose drawing is marked cut first (a test coupon, for example) precedes every
  part not marked cut first, except one that must already precede it (a part nested in its
  cutout): containment wins over the preference. Cut-first parts have no order among
  themselves. Cutoffs that cross it are still cut before it.
- A preserved manual order that violates a prerequisite, or a cycle, is a
  `ConstraintConflict`. Replay rechecks the captured prerequisites and refuses a
  violating order rather than trusting the search.

## Search and exact output

With regeneration, the bounded deterministic search plans internal contour order
and native entry candidates part by part along a whole-part order. Internal
contours precede their own perimeter; parts remain contiguous. Backtracking can
revisit an earlier entry when a later part cannot be reached safely. For multi-part
requests containing regenerated holes, it first tries one ranked hole chain for
each outside endpoint. This lets a later blocked approach change the previous
part's departure without first exhausting combinations of its earlier holes.
This preferred pass uses the hole centers to propose an order and checks only the
one previously lead-feasible entry selected for each hole; it does not prepare
alternative entries until a subsequent recovery/full pass needs them. It still
checks emitted motions under the shared expansion budget and stall limit, and
on failure the full entry/hole-order backtracking pass remains available. A failed
preferred tour first gets a directed-contour recovery pass for parts with at most
30 holes (a lone holed part gets it too, after its plain search). Recovery can
sweep the holes in reading order, like text: along the way the holes spread
furthest, toward the next cut, it orders them by their far side and leaves each
from its far side (a hole whose next one overlaps it along the sweep, such as a
stencil letter's two pieces, faces that next hole instead), so every hop runs on
past the holes already cut. Each hole tries a few entries there, fitted with its
lead-in or [pierced by erosion](geometry/lead-in-placement.md#cutouts-too-small-for-their-lead-in),
with a little backtracking, and the sweep ends at the first fitting outside entry
beyond every hole. It is held to a few expansions per hole. A part with more than 16
holes, more than the search below was built for, sweeps first; any other part sweeps
only after that search fails for every outside entry, so its plans are unchanged
whenever the search finds one. The search
tries native outside entries beyond the ranked shortlist, then builds a hole route
from actual emitted pierces, checking each transition against already released
contours. The part's scribes and other open cuts are checked once from the arrival,
as emitted, and each hole as a direct hop from the one before it. The nearest hole
is tried first, with its entries that leave toward the holes still to cut first, so
a hop does not run back across the hole just cut. Each outside entry gets a share of
the remaining recovery allowance, so one that no hole tour can reach does not starve
the entries after it. The sweeps are tried even when the searched entries have spent the
allowance: each still gets its few expansions per hole, bounded by the whole budget, since
a frame left from inside its own cutout is often routed only by a sweep. This reaches inner edges of interlocking concave parts which can be
missing from the facing-side shortlist. A failed released-hole-subset/departure
state is memoized only in recovery; it never prunes the retained full search.
Recovered whole programs are checked again and independently replayed. Single-part
and no-hole requests keep their existing search order.

A preserved order is followed as given, cutoff segments included. Otherwise the
cutoff segments that must precede some part are left out of the search: the parts are
planned as if the segments were not there, so a plate's route does not change because
strip lines were added, and the segments are placed into that plan afterwards (see
[cutoff segments](#cutoff-segments) below). The order is an open
traveling-salesman path over part centers from the start point: nearest neighbor,
then 2-opt reversals and Or-opt moves of one to three parts, never placing a part
before a cutoff or nested-part prerequisite. A cutoff, or any program kept as given (a
locked part), is not a center: the path reaches it where its cut starts and leaves from
where it ends (read from its program as given), and a reversed run is costed along its own
legs from each part's exit. A head-locked far-edge segment may be cut from either end, so each
one in turn is costed from its far-edge end too, and keeps that end when the path is shorter. A slender regenerated part with holes (its cut extent at least three times
longer than wide) is not a center either: its holes are cut first and its outside entry
leaves beside them, so after the center tour the path reaches and leaves it at whichever
hole center suits the parts on either side, moves it to the gap where that detour is
shortest, and improves the tour again with those points. A long strip standing beside a
row of parts is then cut beside the rows at its holed end, not beside its middle, where
its center is. A hole-less part keeps its center: its entry faces whatever comes next. The parts
before a line that splits the sheet therefore finish beside the end it is cut from, and the part
cut just before it faces that end. A part with other parts nested in its
cutouts (a host) is cut after all of them, so the tool reaches it from whichever was
cut last, and from the middle of a crowded cutout every straight approach crosses a
finished neighbor. The nested parts of each host are therefore toured as one run,
immediately before the host, ending beside the point of the host's contours nearest
the tool position at the start of the run; nested hosts apply the same rule inside
the run. Host groups follow the parts beside them, because a finished host is a large
obstacle that can only be left across its own outside edge. Learned rules win over
both: a rule between parts of two groups orders the groups, and rules that cannot
keep a group whole fall back to the plain tour. Plates without nested parts get the
plain tour unchanged, except a large grid: a plate of at least 200 parts with no
cutoffs or prerequisites, whose part centers bin into rows by Y and columns by X
within a quarter of the smallest part extent (every gap between neighboring bins
wider than that, no two parts in one cell, at least a quarter of the cells filled,
as interleaved rows fill half), is toured as a serpentine: line by line, alternating
direction, along whichever axis and from whichever corner gives the shortest route
from the start point. Its 2-opt and Or-opt passes would grow with the square of the
part count. Replans after a learned rule use the plain tour (or its heat blocks, below). If a part on that order cannot be
reached without crossing parts already cut, the search learns "cut this part
before those", backs up to just before the earliest of them and re-plans the rest
from the tool position there; parts cut before that point are kept. The last of them was
planned facing the part that followed it; when another part follows it now, it is
planned again, in the same place, facing that one. When the approach
crossed the part cut just before the one it left from, and no other part, the tool went on
past that part and came back across it, so the search learns "cut those two the other way round"
instead: the tool then leaves from the nearer one, as with two stacked strips cut far
one first. An approach that crosses other parts too would still cross them after the swap,
so it teaches "cut this part before those". A swap is a guess: when the search later
stalls with nothing new to learn, it takes back the newest swap. Order rules only move the
parts an approach crossed, but where another part is cut can decide the block: the part cut
just before the crossed ones sets where the tool arrives from, and so how they are entered
and left. So the search first tries each part still to be cut after the blocked one that may
come that early in front of the earliest crossed part, nearest to where the tool arrives
first, one stall-bounded pass each, with the part before it (if any) planned again facing
it. Only when none of those finishes does it learn "cut this part before those" from the
attempt that taught the swap, and back up from there. When the part cannot come earlier (a
sheet separator is cut after everything), it learns the other way round, "cut the part the
approach left from before those", so the tool arrives
from beyond them. The first pass
along an order that teaches such a rule ends the round; the directed-recovery and
full passes run only when the lighter pass taught nothing. An attempt
stops backtracking after a stall of 8 x entries x contours expansions without
getting further, so it learns instead of retrying every entry combination of the
parts before it. The contours are the larger count of the blocked part and the part
cut just before it, whose departure a retry changes, so one many-holed part elsewhere
on the plate does not lengthen every stall. A cutoff is the exception: it is a fixed program and cutting it earlier never
makes its own cut harder, so an approach into a non-separating cutoff that crosses parts already
cut teaches "cut the cutoff before them" at once, without that stall, and one into a sheet
separator teaches its other-way-round rule at once. A rule that would contradict an order already required is skipped.
"Cut before" rules are a heuristic (a part blocked straight after another may be
reachable via a third), so once nothing new can be learned the remaining budget
first tries sequence-free recovery, visiting dependency-ready parts lazily by
material-center distance. When a branch stalls, it disposes the deeper search
frames and resumes alternatives at the root instead of spending the remainder
on that branch's completed prefix. The retained full search runs after it. Each of
these two passes, and the full pass along a kept order, is held to two stalls' worth
of expansions (`JointCuttingPlanSearch.FallbackStalls`): past that they only retry entry
combinations of parts already cut (on 140 production plates neither found a plan the
order passes had missed), so the rest of the budget is left unspent rather than taken
from the kept-order retry and the safest route. Recovery shares the original total
expansion budget; exhausting it still returns a refusal from the service, never a
best-effort upgrade. Only the batch then looks for the separate
[safest route](#safest-route-fallback-when-the-search-runs-out).

### Tabbed parts are avoided first

A tabbed part stays in the sheet, so a rapid may pass over it, but a route around it is safer.
When any regenerated part's outside is tabbed (support tabs or the settings' own tabs),
`CuttingPlanService.Plan` first searches with every tabbed outside as an obstacle once its part
is cut, closed across its tab gap (`CuttingPlanSnapshot.WithTabbedPartsAvoided`,
`ReleasedContourState.AvoidTabbedPart`). Entry backtracking then leaves a tabbed part on a
side that clears it, where its catalog has one.

A pass along the order that stalls at a part whose approach crosses a tabbed part still avoided
makes just the crossed parts crossable (`CuttingPlanSnapshot.CrossableTabbedParts`) and goes on
from there along the same order. It learns no order rule from a tabbed part: on a plate of
tabbed parts, reordering around each one spent the whole budget without finding a plan. So a
tabbed part is passed over only where no entry of the parts on that order avoids it, typically
a part whose only level-holding tab point faces away from the next cut. The checkers of that
search, cut-off placement and the independent replay all read the same set, so the replayed
plan is the one searched. Its hard obstacles are unchanged: a tabbed part's holes, parts cut
free, and tabbed outsides whose lead-out may cut the tab free.

A plan that passes over any tabbed part is not taken at once: the capture is searched again with
no tabbed part crossable (`CuttingPlanSnapshot.WithTabbedPartsKeptClear`), where an approach
crossing a tabbed part teaches an order rule as one crossing a part cut free does. Its plan is
taken when it finds one, so a different part order that keeps every rapid off cut parts wins
over passing over a tabbed one; otherwise the plan that passes over them stands. Plates whose
avoiding search crosses nothing never run it.

A capture this search cannot plan is planned again as before, with every tabbed part crossable.
The desktop batch's short first pass is kept only when it passed over no tabbed part; otherwise
the full pass looks for a route around them. The safest-route fallback and the pre-post review
do not avoid tabbed parts. A plate with no tabbed outside is searched once, exactly as before.

### Cutoff segments

A cutoff segment is a fixed open cut that is cut the same way wherever it goes and is
never a rapid obstacle, so all that its place in the order changes are the rapid into
its pierce and the rapid from its end to what follows. Once the parts are planned, each
segment that must precede some part (`CutOffInsertion`) goes as late as it can before
the first part in its span of the line, into the latest gap where both rapids cross
nothing cut before that point: the part after it keeps the program it was planned with,
and only its incoming rapid is checked again from the segment's end. Segments due in the
same gap are chained in the order placed, latest-due first. A holed part cut straight
after a segment was planned from where the tool was before the segment, but the tool is
at the segment's end, often across the part from there: its holes were routed toward the
wrong side and the rapid onto its first hole could cross the rapids between the others.
So once the segments are placed, each such part keeps its outside entry and its place in
the order, and takes the hole route and preferred hole entries planned from the
segment's end; it keeps its planned holes when that route has no preferred entry for
every hole or fails the checks. A part that opens with open cuts keeps its holes: they were
routed from where those end, which the segment does not move. One that opens with scribes alone
is re-planned like the others, since its marks are etched from the new arrival. This keeps cutting local:
the segment below a row of parts is cut while the route passes it, not up front, and
never before a part it need not precede unless the geometry allows nothing later (a
segment whose pierce is walled off by every part cut after a point goes before that
point). Each gap tried is charged to the expansion budget. When a segment fits in no
gap before its first part, the whole plate is searched again with the segments among
the parts, within the same budget, as plates with cutoffs were planned before. A sheet
separator or a line through open scrap precedes nothing and is planned like a part: a
separator after everything, the other at its tour position.

Wherever a segment sits in an order, the search looks through it: the part before it
faces the next part, not the segment, and the part after it ranks its outside entry
from where the tool was before the segment, while its hole route and every rapid start
from the segment's end. A kept order with segments where a plan put them (an applied
plan replanned with `Keep current part order`) therefore keeps the plan's order and
replays Ready again, on a route no longer than the plan's: a holed part after a segment can
take the shorter shortest-path entry (see [below](#automatic-outside-entries-and-look-ahead)).

Candidates use native closest points, vertices, midpoints and circle angles in
stable order. `maxEntries` caps the normal ranked shortlist, not the recovery
catalog: recovery may inspect the remaining finite native entries, with every
precheck and visited transition charged to the same expansion budget. Circle
rounding, clamping, corner resolution
and tab trimming happen during emission. Validation uses the actual emitted
motions, never the nominal entry point alone. Existing lead styles are not
shortened, disabled or substituted as a search fallback.

Whole-circle candidates rank by distance to their next-cut target; for a hole,
that is the next contour's actual pierce. They do not reward a diagonal point as
if it were a bounding-box corner. All eight
compass options remain available, including the four polar points at 0°, 90°,
180° and 270°, and every alternative still passes the emitted-lead and rapid checks.
Without a next-cut target, the arrival-based rule is unchanged. Polygon corner
preferences are unchanged.

`Round Lead-In Angles` remains an explicit cutting setting: a 90° increment snaps
circular-hole starts to the four polar directions; 45° also permits diagonals.
Snapping can increase reuse of identical hole subprograms and reduce output for
posts that support that reuse, at the cost of a less direct departure. It is not
a clearance exemption or a guaranteed file-size reduction. The planner does not
silently enable rounding, change the increment, or bypass checks on the rounded
motions.

Every candidate rapid is checked against contours already completed, including
earlier holes in the same part. Future contours are not yet obstacles. Rapid
checks skip completed contours whose extents are more than 0.001 clear of the
rapid, ten times the widest band any native contact query allows beyond an
extent; anything closer, touching included, gets the full native check. Native
line/circle queries can report rounding contacts for long leads far from small
circles, and leads keep those results: a lead check skips another part's material
only when their extents are clear by that 0.001 plus 1e-6 times the span of both
extents. The discriminant's rounding error is bounded by about 1e-7 times that span
(about 2e-9 is seen), so a skipped material has no native contact; a 900000-long lead
beside a small circle is still checked. Only native queries that run are charged to
the native query budget, so a skipped material costs nothing, and ray parity is still
asked natively unless the lead's midpoint lies outside the material's Y range. Material
with at least 64 boundaries keeps a grid of its boundary extents: a lead check, a
contour-joint match or replay's contour accounting queries only the boundaries that the
same per-pair clearance cannot skip, in ring order, and ray parity reads only the holes
whose extents reach the point's row. Material capture certifies its boundaries the same
way, sweeping extents along X instead of pairing every boundary with every other, so a
part with thousands of holes stays within the limit. A pierce zone skips material farther than its
radius by the same gap, and within a material it measures the pierce only against the boundaries
whose extents lie within that radius (the same grid), in the search and in the pre-post review, so
a perforated part's pierces are not each measured against every hole. Every prefix of a part repeats its earlier contours' leads, so one search
remembers each other-material verdict by the lead curve's exact bits and the material's
reference, and charges the native query budget the scan ran; replay never uses it. An arc's
extent is its whole supporting circle widened to the distance at which the native
contact query still counts it as touched (for a very small arc up to 0.0001 beyond
its radius). Nothing is skipped when either extent has a nonfinite bound or reaches
beyond 1e6, where rounding of large supports can exceed any fixed margin. Actual
lead-in and lead-out line/arc paths must stay in target scrap and avoid other
placed material; holes in other parts remain scrap. On a plate-scoped plan they
must also stay on the sheet: a lead whose native curve runs past the plate's box by
more than the pre-post plate edge check's slack is refused like a contact, so the
search enters from a side with room, and a contour with none fails naming the edge.
A part whose own material is already off the sheet keeps the old checks: no lead can
fix it, and the plate edge check reports it.
Tangent/coincident contacts
outside the genuine target contour joint and numerically uncertain queries refuse.
Material capture supports a simple closed perimeter minus disjoint, non-nested
holes; unsupported topology is not a bounding-box approximation. A line meeting a
tangent arc at a shared vertex, such as a fillet, is an ordinary joint: an exact
contact that the native query rounds away is not uncertain at a line endpoint the
other curve already touches, while a contact anywhere else on the line still refuses.

Source parts rank by modeled travel (material-center distance at a holed-part
boundary); within a part, preferred contour order and facing-entry rank precede
travel. Ties use stable source/contour/entry ordinals. Hash values and drawing names
are not tie breakers.

When the next whole part is fixed by the tour or a part is already active, the
search generates and checks contour alternatives on demand in contour/entry rank
order. It does not emit every sibling before trying the first. Backtracking still
visits the remaining alternatives when needed; none is pruned. The retained full whole-part
fallback still evaluates all ready sources before ranking their travel distances;
sequence-free recovery instead uses lazy center-distance order.

The expansion budget counts evaluated candidates and frontier ranking, including
rejections, before emission; it is not a wall-clock timeout. An unvisited sibling
consumes no additional DFS-prefix emission work or per-sibling expansion charge;
entry-catalog prechecks still emit isolated contours and consume budget.
Consequently a bounded search can
reach a different frontier and report different rejected approaches than eager
expansion did. All visited candidates retain their lead/rapid checks, and a selected
plan still receives fresh independent replay. Callers can cancel. Exhaustion returns
a refusal, not an unranked fallback or proof of geometric impossibility.

## Automatic outside entries and look-ahead

An unlocked part's outside entry is chosen automatically toward the NEXT cut: the ranker orders the native candidate
catalog by the facing side(s) of the next part's placed-material center, and
the shared lead validator certifies each emitted lead lazily until up to
`maxEntries` feasible candidates remain. At caps of four or more, a corrective
scan reconsiders memoized clear candidates for each missing side before evaluating
more of the catalog; a later side cannot lose a usable point merely because
an earlier side's scan passed it. Replacements preserve other covered sides and
global rank, never exceed the cap, and stop evaluating the tail once coverage
settles. Smaller caps retain rank priority rather than promising all-side coverage.
An inset near a convex corner is measured along the selected native straight edge from
that edge's own endpoint, not a neighboring entity's endpoint. This keeps the
candidate on its selected entity when a joined contour has an accepted rounding gap;
no entry-membership or lead-clearance tolerance is widened.

A target level with the candidates' center along an axis (within 1e-8 times their span), such
as the next part in the same row, faces neither side on that axis, so rounding cannot send the
entry to the far end of a long part. Travel, the tie-break after facing and tier, measures a
holed part's outside from the nearest of its cutouts, which are all cut before it, rather than
from where the tool was before the part.

A holed part's outside entry tries one point first: where the straight line from its cutouts to
the next part's leaves the part (`AutomaticEntryKind.ShortestPath`). The line joins the closest
pair of this part's cutout centers and the next part's, or the look-ahead point when the next
part has none or holds this one; of several crossings it takes the one nearest the cutout. The
tool leaves the cutout cut last and next cuts one of the next part's, so an entry on that line
makes the way between them as short as it can be. The point keeps the perimeter's support-tab
rules and every lead and rapid check; when it fails, the ranked catalog follows. Contour recovery
tries it first too. A kept-order replan of a holed part after a cut-off segment routes its holes
from the segment's end, so it can fit this entry where the plan, which chose the entry routing
from before the segment, could not, and take a shorter route.

With no lead-out the tool leaves a part from its outside entry. An entry inside a slot
or pocket can only be left back over the part just cut, so within the ranked catalog
entries are ordered by how many straight sight lines to the next cut clear the part's
own perimeter: the look-ahead point and, for an ordinary next part, the four corners
of its cut extent. This is a stable reordering before the lead checks; no entry is
dropped, and every emitted rapid is still checked.

When the next cut is the host whose cutout the part sits in, the look-ahead point is
the nearest point of the host's own contours, not its center (which lies in the middle
of the cutout, among the other nested parts).

The next cut is the next unfinished part in a supplied order — recomputed
after every learned-order replan — or, in the full fallback search, the nearest
dependency-ready remaining part, stable-ordinal ties; the last part has no
target and ranks by tier then distance to the tool's arrival. Between source
parts the tour stays nearest-first; the look-ahead rank only orders the entries
inside one part's contour stage, so distance sorting cannot undo the facing.
Uncertain (numerically incomplete) validator answers are not geometric refusals:
those candidates can fill remaining retained slots for emitted-prefix checking and
complete replay. The normal ranked entry count stays within `maxEntries`; directed recovery can
inspect additional native entries as described above. A
part/contour with no fitting lead in its fully evaluated catalog is reported
as "No tested lead-in fits on part N, contour M"; budget exhaustion stays a
budget finding and incomplete checks are never presented as geometric
impossibility. Lead prechecks are reported separately and their requests also consume
the shared expansion budget before native work.

For a holed part, the search chooses an outside endpoint before cutting any hole.
Each endpoint branch builds an open hole-center route from the original arrival to
that endpoint, using bounded nearest-neighbor, 2-opt and Or-opt improvement.
A part whose emission opens with scribes (labels, bend marks), break cuts, tabbed cutouts
or a pocket owner's common lines cuts those first, so its route starts where they end
instead (`PreparedContours.OpeningDeparture`), as do the first hole's entry ranking, the
safest-route walk and the best-effort plan; a part with no opening starts from the arrival.
Scribes are etched from the arrival (their tour starts near it), so where an opening of
scribes alone ends depends on the arrival; open cuts follow the scribes, so an opening with
them ends in the same place from any arrival.
A cutout that contains the route's start (the tool comes from a part nested in it) is
routed from that point itself, not its center, so it is cut first, before a
later hop to it would have to cross the other parts nested there. A host that opens with
scribes has left the cutout to etch them, so its cutouts take their place in the tour.
On a part with at least 64 contours, a middle step of that route (neither the first
contour, which also cuts the part's scribes and open cuts, nor the last) checks only the
contour it adds, continuing the completed-contour state its prefix left rather than emitting
and replaying the whole prefix from before the part. Contour emission reads only its own
contour, so the added rapid and leads are the ones the prefix would cut, and the continued
check numbers contours as the full check does. It continues only when the prefix ended with
every cut closed and nothing deferred, and never for a drawing-pinned contour, a cutoff or
a fixed program; otherwise, and whenever the isolated emission refuses, the step checks its
full prefix. The step that adds the last contour always emits and checks the whole part
from before it, so each completed part's program is certified exactly as before. Parts with
fewer contours check every prefix in full.
Preferred hole entries are then resolved backward from the outside's actual emitted
pierce, ignoring scribe marks: each hole faces the following contour's actual pierce.
Convex corners lead the preference tiers, then straight midpoints/tangent joints,
then native fallbacks. Reflex/cusp corners remain manual-only.

A hole is left where it was entered too, so ahead of those tiers its entries are ordered
by whether the straight rapid from the entry to the following contour's pierce clears the
hole itself. Without this, the midpoint of a tiny corner arc (it lies on both facing sides
of the hole, so it ranks as an ideal corner) is left along its 45° tangent, and a shallow
rapid to a nearby next hole re-enters the corner and crosses the hole just cut; every
outside endpoint's preferred chain then fails the same way. The full search orders its
hole entries the same way toward its route's next pierce. This is a stable reordering
measured from the nominal entry, which is the departure when there is no lead-out; no
entry is dropped and every emitted rapid is still checked. Ahead of the tiers and that ordering, the entry where the way
to the following contour leaves the hole leads when its exit is clean, for a hole with a lead-out or
one with a reflex corner (see the slug exits under head raises).

This preference orders the search; it never certifies a rapid or prunes alternate
retained entries or hole orders. A different outside endpoint recomputes its hole
preference. Every standalone emitted prefix is replayed from the original part
arrival and a copy of the checker from before that part, not from the previous
prefix (which would double-consume holes and scribes). Holes are cut once, the
outside last, and scribes once. Locked programs remain exact. A crossed preferred
route must recover through checked backtracking or return a refusal, never unsafe
`Ready`.

Selected programs are replayed from the beginning with a fresh checker and fresh
lead validation, without regenerating them or trusting cached search verdicts.
Before replay, expected-emission geometry is independently built from the owned
choices/settings, not from the candidate payload. Replay checks actual selected
code against it and independently accounts for directed native boundary coverage:
no partial, duplicated, retraced or reversed cuts, except the exact selected tab.
Equivalent subdivisions and merged collinear moves remain valid. Captured source
identity and pose binding use exact scalar bits, not geometric tolerance.
Arrival positions use actual departures, including lead-outs and subprograms.
`ProposedOrder` retains source identities/poses; `CopyProgram()` returns an
independent deep copy of each exact captured/generated program. `ContourChoices`
are nominal choice metadata, not a substitute for reading actual execution.
Neither obtaining a proposal nor copying its programs installs them on live parts.

## Results and refusal

`Ready` and `IndependentlyReplayed` describe the modeled proposal only. In the
no-parameter fixed route, replay checks rapid crossings and
incomplete retention; it does not add regeneration-mode material/lead checks.
In regeneration mode, replay also checks actual lead paths and contour accounting
against owned clean material. Neither mode certifies final NC, production cutting
readiness or physical machine safety.

Findings and source ordinals use the original zero-based source list, not proposed
sequence positions. Strict service refusals contain no proposed order. The desktop batch may
produce a separate `BestEffort` proposal as described below; it never labels it `Ready` or
sets `IndependentlyReplayed`. The one exception is a safest route that passes every check
on its own fresh replay: that is an ordinary replayed `Ready` proposal.

- `ConstraintConflict`: fixed programs or explored fixed routing violate the
  modeled constraints. Locked internal crossings cannot be repaired by regeneration;
  with confirmed parameters they warn instead (see [fixed emissions](#fixed-emissions-warn)).
- `UnsupportedGeometry`: unsupported motion/material semantics or an incomplete
  check. Open nominal outlines, ambiguous release states or containment, cutoffs
  in a detached part list and scribe-only source drawings are not silently accepted.
- `InvalidInput`: malformed/missing/duplicate placements or settings, invalid
  geometry, an empty detached part list, invalid eligibility or nonpositive bounds.
  An empty plate-scoped request with positive bounds is a Ready no-op.
- `NoSolutionWithinBudget`: the bounded/capped search found no complete proposal;
  it does not prove no possible geometric route exists.
- `Canceled`: capture, search or replay canceled without live mutation.

Malformed original executed graphs are refused, not salvaged. Valid but incomplete
old programs can regenerate from clean geometry. Regenerated programs retain genuine
configured tab gaps; stale tab settings do not establish retention. In confirmed-
parameters mode, an unlocked program a caller left ineligible must cover the complete
directed clean boundary: an open one has no certified selected tab metadata and is
refused, not repaired. A locked program that does not (a tab gap, a partial, reversed
or retraced cut) is kept as given with a fixed-lead warning instead; see below. The
no-parameter route retains its narrower compatibility contract and still refuses
fixed-program violations. A planned lead-out that may bridge a tab, or a malformed
emitted arc, is refused, not automatically repaired. A tabbed perimeter's lead-in that
would reach back over its tab is turned away from it at emission (see
[support tabs](support-tabs.md)). Tabbed lead-outs leave from the
trimmed cut end; planning runs pre-post review's open-cut proof on them (see
[post verification](post-verification.md)), so a support-tabbed or tabbed perimeter with a
lead-out that stays out of its tab plans like any other, and one that reaches into it is refused.

### Fixed emissions warn

With confirmed parameters, a locked program (Place Lead-in locks, PEP-imported locked
parts) is a fixed emission: everything it does after the planner's rapid into it is
accepted as given. So is each drawing-pinned contour of a
regenerated part (see [drawing pins](#drawing-pins)). Their violations are not refusals:

- Its lead-ins and lead-outs meeting another part's material or its own or running off
  the plate, a rapid inside
  it crossing a completed contour, a lead-out after its own open contour, and coverage
  that cannot be certified (a tab gap, a partial, reversed or retraced cut) each become a
  `PostVerificationKind.FixedLead` finding naming the part, the cutting contour where
  known and the other part hit (`CuttingPlanFinding.FixedLead`).
- Fixed emissions never constrain the search: they neither reject a candidate nor teach
  an order rule. Independent replay reports them. Every planner-chosen motion keeps
  every strict check, including the rapid into the locked program and every
  regenerated lead.
- A plate whose only findings are these warnings yields `BestEffort` with
  `IndependentlyReplayed` set (`CuttingPlanPlateResult.HasOnlyFixedLeadWarnings`): never
  `Ready`, so `IsReady`/`CanApply` stay false and `CanApplyWithWarnings` with the
  per-proposal acceptance checkbox is the only way to Apply. `CuttingPlanService.Apply`
  still rejects it. The locked program is never replaced.
- Known part-to-part material overlap, unreadable or unsupported programs, stale input
  and cancellation still block. Unlocked programs a caller left ineligible keep the
  strict rule above.
- The [pre-post review](post-verification.md) checks locked leads again before posting;
  accepting the plan is not posting consent.

### Place Lead-in on a planned part

Plate > Place Lead-in (`Part.ApplySingleLeadIn`) on a part that already has leads (planned,
or placed by hand before) moves only the chosen contour's entry:
`ContourCuttingStrategy.ReplaceSingle` replaces that contour's run in the part's program, from
the markers ahead of its arrival to the next contour's, with the contour led at the clicked
point (lead-out per settings), in the same place in the order. Every other code stays as it
was: the other contours' leads, the contour order, scribes, break cuts, slug slices and
head-raise markers. The rapids into and out of the moved contour are marked as a planned
emission marks them: head up when they leave a cutout's slug once, and with the safety raise when
longer than `LongRapidRaiseDistance`; a mark already there is kept. Hole sub-programs are
renumbered 1..n in call order and the replaced hole's dropped. The part is then locked, so a
later Plan Cutting keeps it exactly (above). A part with no leads, or one whose contour is not
cut by exactly one run (a tabbed cutout, a perimeter cut in several common-line pieces), is led
as before: from its clean program, with only the chosen contour led. A common-line perimeter cut
as one run (a partner's remainder, or an owner cut whole from its common line) is replaced by a
whole led perimeter, as that fallback would also give: place lead-ins on common-line parts only
when they are meant to be cut apart. Remove Lead-ins clears every lead on
the part, placed or planned.

### Drawing pins

A drawing's cut pins (`Drawing.CutPins`, from the drawing library) fix how named contours are
cut: the entry point, lead-in, lead-out and tab; the drawing's pins take precedence over the
plate's settings. Capture resolves each regenerated part's pins against its own rotated
clean contours with `CutPinResolver` and prepares them with
`PreparedContours.Capture(program, parameters, pins)`:

- A pinned contour has exactly one entry, the pin's; every candidate catalog returns it
  alone and emission refuses any other entry for that contour, so the search can never move
  it. It is emitted through the same emitter with the pin's own lead-in and lead-out for
  every contour type, the pin's tab (or none) and angle rounding off; the emitter's own
  geometry rules (pierce clearance, small-circle clamping) still apply as in any emission.
  The certified tab gap is the pinned outside's own.
- Unpinned contours on the same part, and every other part, keep the plate's automatic
  selection; a plate without pins plans exactly as before.
- A pin is never guessed. One that lies on no contour, on several, shares a
  contour with another pin, or cannot be placed on the program leaves its contour automatic
  and adds a `FixedLead` warning naming the pin (`FixedLeadWarning.PinNumber`), for example
  "Drawing pin 2 no longer matches the geometry; planned with nest settings.", which makes the
  plate UNVERIFIED. A tab pinned on an internal contour is not honored either: only the
  outside is tabbed.
- A pinned contour's lead-in, cut, lead-out and tab are a fixed emission like a locked program
  (see [fixed emissions](#fixed-emissions-warn)): a pinned lead that meets another part's
  material or its own part's (an already-cut hole included) is a `FixedLead` warning naming
  the part, cutting contour, pin and the part hit, with the advice "Increase spacing or move
  this part away from the part it meets, then replan". The entry is never moved
  and the lead never shortened to fit; the feasibility precheck accepts it as given. The
  rapids between contours, including the one into a pinned contour, stay strict. Plan
  Cutting does not model clamps, for pinned leads or any other.
- A placement with `Part.DrawingPinsOff` ignores its drawing's pins and plans entirely from
  the plate settings, with no warning. `Part.HasActiveDrawingPins`
  is the shared test for "pins apply here".
- A pinned part is regenerated like any unlocked part, whatever lead-ins or settings it
  carried before. A locked part keeps its exact locked program and warns "Locked lead-ins
  override drawing pins on part N; use Plate > Remove Lead-ins, then Plan Cutting, to apply the
  pins." It is not refused. An
  unlocked part a caller left ineligible warns that its pins are not applied.
- The plate state compared by `Apply` includes each drawing's pin list (reference and exact
  content, `StateFingerprint.Of(pins)`) and each part's pins-off flag, so changing either
  after capture makes the proposal `Stale`.
- Only Plan Cutting applies pins. Plan Cutting is the only automatic lead-in assignment: the
  legacy Assign Lead-ins commands and the lead-in tool's Auto-Assign were removed (tabbing
  by size is now a Plan Cutting setting, `CuttingParameters.TabBySize`).
- The [pre-post review](post-verification.md) warns "Drawing pins not applied" for a part
  with active pins whose placed program does not cut its pinned contours as pinned, and
  re-checks pinned leads like locked ones.

## Apply

```csharp
var commit = CuttingPlanService.Apply(results, cancellationToken); // one result per plate
```

Call it on the thread that owns the plates, with Ready, independently replayed
results from plate-scoped requests; anything else is `InvalidInput`. Apply never
replans. Each plate is compared exactly with the state captured with its request:
part list instance and order, plate quantity/size/quadrant and settings, cutoff
definitions, and for every part its program reference and exact content (an
in-place edit counts), drawing program, cutoff classification and cut pins, pose bits,
lead-in/lock/pins-off flags, settings (reference and exact content) and bounds. When the
confirmed settings etch part labels, it also compares each drawing's name, label box, bends
and source offset and the plate's grain, which the etched text is made from. Any
difference on any plate returns `Stale` and changes nothing, so a proposal that
changes a plate can be applied once; an unchanged (no-op) proposal stays current.
A malformed live program is also `Stale`, not an exception. A part repeated on
two plates of one scope is `InvalidInput`. Caller-confirmed planning settings are
input, not plate state: editing a separate confirmed-settings object after
capture does not stale the result (confirmed settings that are also a part's or
the plate's live settings are live state, and editing them does). Settings are
compared member by member, and only the exact built-in settings types are
supported (the same set regeneration copies): a plate-scoped request whose part
or plate settings, or any lead-in, lead-out or tab
object inside them, is another type (a subclass included) returns
`UnsupportedGeometry` without running that type's code. A settings object
replaced by such a type after capture makes `Apply` return `Stale`. Detached
part-list requests do not capture settings and are unaffected.

The whole scope is validated and its bounds staged first; cancellation is checked
immediately before the install. Order changes through `ObservableList.Reorder`
semantics: same references, no `PartAdded`/`PartRemoved`, so drawing quantities,
sentinel plates and plate lists are untouched. Regenerated parts receive a fresh
owned copy of the replayed program and of the settings captured with the request,
keep their pose and lock, and are marked as having lead-ins. Fixed programs are
not replaced. An exception during install restores every plate exactly and returns
`Failed`. The installer itself is internal: it trusts these owned payloads and
checks only root program references, so `CuttingPlanService.Apply` is the only
public path. After the whole scope is installed, each changed plate raises
`Plate.PartsReordered` once; an observer exception is reported in `RefreshErrors`
on an `Applied` result, not as a rollback.

### Plan status after Apply

An applied plate keeps a stamp (`Plate.CuttingPlan`, `CuttingPlanStamp`): an SHA-256
fingerprint of the layout the plan was made for and whether the plan was verified (a Ready,
replayed route whose overlap check completed clean; an accepted best-effort plan is not).
The fingerprint covers the sheet size, quadrant and outline, the part sequence (cut-off
segments by their definition and place), each part's pose (rounded to nine places) and
lead-in flag (plus `D;` for a display-only part, and only for one; see
[display-only parts](display-only-parts.md)), the cut-off definitions and the common-line
groups as a file saves them.
Drawings are not named: a rename changes no cut, and a drawing edit replaces its parts'
programs, which clears their lead-ins. Settings, the support grid, clamps and pins are not
covered. It reads only what a
`.nest` file stores exactly, so it is saved with the nest and survives a reload and Undo or
Redo. Program content is left out (saved programs round their coordinates), so a lead-in
re-placed by hand after the plan does not change it. `Plate.CopyLayout` copies the stamp.

Remove Lead-Ins (one plate or all) and Clear Lead-ins & Cut-offs (`AppliedCuttingWork.Clear`)
drop the stamp, so lead-ins placed again by hand never read as a plan.
`OpenNest.Desktop.PlatePlanStatus` derives what both desktops show: Not planned (no stamp,
or no part has lead-ins), Ready, Unverified, or Out of date
when the live layout no longer matches the stamp: parts moved, rotated, added, removed or
re-sequenced, a lead-in removed, or the sheet, cut-offs or common lines changed. The
WinForms nest window's Progress list (`OpenNest.Desktop.NestWorkflow`) counts the plates with
parts whose plan is Ready or Unverified, red while any is out of date (refreshed on every
recorded edit, Undo, Redo and plate change, coalesced over a fill's part events), and the
Plates list tags each planned plate beside its number (Planned,
Unverified, Out of date) with the reason in the row's tooltip, caching each row's status
until a cheap key of its layout changes. Posting does not consult it.

## Desktop workflow

`Plate > Plan Cutting...` opens a cutting inspection panel beside the main plate canvas;
`Nest > Plan Cutting (All Plates)...` opens the same panel for every occupied plate.
The toolbar's Plan Cutting button opens it with the scope last chosen in the panel
(`Settings.CuttingPlanAllPlates`, default all plates). When the two scopes differ, the
panel's scope selector switches between **Current plate only** and **All plates**; a
change takes the unapplied scrap cut-offs off first, cancels any running plan and replans.
It captures scope on the editor thread, plans on a worker, and shows only a fresh,
supported detached proposal in that canvas, including proposed part numbers and
rapids. The live `Plate`, part order, programs and quantities remain unchanged
until Apply. The outcome and complete structured findings remain available while
navigating plates; selecting a finding marks its recorded witness (overlap area, rapid,
contacts) like Validate Nest, or frames the affected part extent when it has none, never an
invented contact point. Unsupported or stale output has no proposal preview.

The panel shows the current cutting settings; editing them or switching Keep current
part order starts a new plan and clears the previous warning acceptance. Apply uses
the exact captured proposal. An UNVERIFIED result applies only after its acceptance
checkbox, which starts unchecked, is ticked for that proposal; a blocked plate disables
Apply for the whole batch. A successful
Apply persists the confirmed settings and refreshes the editor; a failed/stale Apply
changes nothing and requires replanning. Escape, the panel X or Cancel restores the
live view and prior viewport; Close during planning waits for the worker before
unlocking inspection. Planning is not live-nest validation or posting consent. The
panel's **Validate Nest (live programs)** mode separately checks current installed
programs across all plates and navigates typed findings on the live canvas; it
never certifies an unapplied proposal. Posting still initiates its own fresh review.
The former standalone planning dialog is retired; only the docked Plan/Validate
panel is wired in the editor. Non-editor callers still use the shared analyzer.

- The panel starts from the plate's cutting settings (or the last-used settings) and plans
  at once. Its options sit in two titled groups so the two settings buttons are not
  confused: **Part cutting** holds `Leads & Tabs...` (the Cutting Parameters dialog) with a
  summary beside it, and **Scrap cut-offs** holds the cut-off box and `Strips...`.
  `Leads & Tabs...` edits them and `Keep current part order` fixes the
  whole-part order; either change replans. Canceling the dialog, or OK with nothing
  changed, keeps the current plan. The settings are confirmed parameters: every
  unlocked part's lead-ins are regenerated. Locked parts keep their exact programs; their
  own violations are fixed-lead warnings on an UNVERIFIED plate (see
  [fixed emissions](#fixed-emissions-warn)), and any warnings require explicit review below.
- When a plate in scope already carries applied lead-ins or cut-offs, a red banner
  above the settings says how many (and how many lead-ins are locked), and that the
  plan keeps locked lead-ins and existing cut-offs unchanged. `Clear Lead-ins &
  Cut-offs...` asks first, then removes every applied lead-in (locked and hand-placed
  ones too), every cut-off and the plates' recorded cutting settings, keeping part
  poses, order and quantities, and replans from scratch. To reverse it, close the panel and use Edit > Undo. The button stays
  enabled while a plan runs: confirming cancels that run, then clears once the cancellation
  lands (so the plates never change under the planner) and replans.
- `Add scrap cut-offs` runs the automatic cut-off planner (defaults 35 in /
  889 mm strips, half-strip minimum, 12 in / 304.8 mm tail, keeping a large band across
  the top: see [automatic scrap cut-offs](automatic-scrap-cutoffs.md#keeping-a-band-across-the-top)) on every plate in scope
  *before* capture, so the cutting plan sequences the new lines like any
  other cut-off. Each segment of an added cut-off is moved in the part list to just before the
  first part in its span of the line (a sheet-separating one last, one that crosses nothing
  ahead of any existing separator), so a kept order, including the fallback after a free
  search runs out of budget, satisfies the cut-off rules; other parts and cut-offs keep their
  positions. The free search places the segments itself (see [cutoff segments](#cutoff-segments)).
  These are the only live changes made before Apply: Apply keeps them,
  while unticking the box, Close or switching to Validate removes them and
  restores the earlier cut-offs and sequence. The proposal preview draws planned cut-offs
  with the same orange-red dashed line as the editor. A blocked cut-off plan adds nothing and
  plans nothing; the panel names the plate and reason.
  `Strips...` opens the Automatic Scrap Cut-offs dialog in settings mode for
  the same scope: it previews on the active plate as usual, but `Use These Settings`
  only returns the values (it adds nothing), ticks the box and replans. The staged cut-offs
  come off while the dialog previews; Cancel, or `Use These Settings` with the box ticked and
  nothing changed (head lock included), puts the same ones back and keeps the current plan,
  so only a change replans. Opened while a plan runs, the dialog waits for that run to
  cancel and replans when it closes. The panel
  remembers the last settings per unit system until the application closes. Cut-off
  order follows the dependency rules above: crossing cut-offs before the parts they
  pass through, sheet-separating cut-offs last.
- Lead-ins are optional for planning. With `None` (or a style that emits no lead
  motion), the emitter places the pierce directly on the selected contour point.
  Unlocked contour starts can still move to improve travel; locked programs keep
  their existing starts. Search and independent replay still check rapid crossings,
  emitted lead paths when present, and contour accounting. The separate pre-post
  missing-lead warning remains available for operator review; a ready plan does not
  waive posting checks.
  When a lead hits another part, the finding suggests more spacing or a shorter lead;
  when no tested entry fits, it suggests reducing lead-in length and, if neighbors
  obstruct it, spacing the parts farther apart. These are suggestions, not guaranteed
  fixes: replanning runs the same strict checks; an unverified fallback requires
  separate warning acceptance and is not approval to post or cut.
- The desktop free-order batch first tries up to eight entries per contour for at most
  1,000 expansions. Only a Ready proposal that passes independent replay is used;
  otherwise it runs the original 16-entry search with its entire plate budget.
  Cancellation stops both attempts. This short pass can choose a different valid
  route, and a hard plate can take up to 1,000 extra expansions before the full
  attempt. The current-order retry still uses its original 16-entry budget.
  Returned expansion counts describe the retained attempt, not a discarded
  short pass plus its full-cap retry.
- Every plate is captured on the UI thread, once (the free-order and kept-order searches plan
  the same owned capture), and checked and planned on a worker. Clean part
  material is checked for overlaps with the pre-post overlap analyzer; known overlapping parts
  still block that plate whatever its route. Incomplete checks remain visible warnings, never
  a clear result (see [pre-post verification](post-verification.md)). A free-order search that ends
  `NoSolutionWithinBudget` is retried once with the current part order, and the summary
  says the order was kept. Both are allowed 400 expansions per part (at least the
  default 20000), because both still plan contour order and entries for every part.
  When both stop at that limit, the batch looks for the
  [safest route](#safest-route-fallback-when-the-search-runs-out) before refusing the plate.
- **Tools > Options > Cut planning effort** (`Settings.CuttingPlanEffort`, default 1.0,
  0.5–10) multiplies both of those budgets. The panel reads it when planning starts and
  passes it to `CuttingPlanBatch.Capture(..., budgetMultiplier)`; the worker never reads
  settings, and out-of-range stored values are clamped. The budget counts expansions, not
  time, so a given effort gives the same plan on every computer; faster hardware only
  finishes it sooner, and raising the effort is how to spend that speed on hard plates.
  The eight-entry, 1,000-expansion first pass is not scaled: it is a cheap probe for easy
  plates, so a higher effort spends more only where the full search runs and leaves easy
  plates' plans unchanged. A plate refused because a search reached its limit (its own
  plan, or the free-order attempt before the current order was kept) says the effort can
  be raised; a longer search may still find no plan. The effort is a desktop setting: console
  `--plan-cutting` and MCP `plan_cutting` run the same planner at the default effort (1.0)
  and have no effort option, and the nesting API does not plan cuts. Direct `CuttingPlanRequest` callers set `expansionBudget` themselves.
- The docked panel keeps text short: one colored outcome line for the batch, one line for the
  shown plate, and one detail line (a remedy for a blocked plate, or what the selected marker
  shows). Below them is a read-only, unsorted issue grid with Plate, source Part, With, and full
  finding text. Every overlap issue/pair and every planner finding has its own selectable row.
  The ◀/▶ plate buttons (shown for more than one plate) and issue selection navigate the editor
  to that plate's live source sheet, then display its detached proposal when available.
  Overlap pairs and checker findings carry their world-coordinate witness
  (`CuttingPlanDiagnosticRow.Witness`, from `CuttingPlanFinding.Witness`), so selection shades
  the overlap or draws the rapid and its contacts with the Validate Nest overlay, on the
  proposal or on a blocked plate's live sheet. Findings without a witness zoom to the affected
  part extent (or both parts for a pair), mapping source positions to proposed cutting order.
  If a plate cannot produce a current, supported proposal preview, its own live sheet remains
  visible; no unsupported geometry is cloned. Replanning, cancellation and stale Apply clear
  old warning targets.
- The plate line gives ready plates' part counts, order change and rapid travel, and other
  plates' blocking reason. Unverified proposals retain every overlap and route
  warning in the selectable grid before the acceptance checkbox is used; they do
  not truncate later parts' warnings. Finding part numbers are the plate's current order, as the
  editor numbers them. The panel shows the selected plate detached from the nest (quantity
  zero, so drawing quantities do not change) in the proposed order with the proposed
  programs. Ready and best-effort proposals can be previewed only while the plate still
  matches capture. Best-effort previews are labeled `UNVERIFIED`. Refused program graphs
  are never copied, and changed plates require replanning.
- Apply requires usable output for every plate and remains all or nothing. The outcome line
  counts best-effort proposals as usable when reporting how many plates block Apply;
  their warnings still require acceptance. Open nominal contour findings identify the
  contour number, endpoint gap in model units (the nest's linear units), and closure
  tolerance, so the source can be reviewed in the drawing editor. Reporting never
  closes gaps or changes the validation tolerance. A fully ready batch
  can apply immediately; an unverified batch requires the unchecked, per-proposal
  `Accept the unverified plan` checkbox (posting consent is still separate). Replanning clears it.
  Both use the same owned-program, freshness and rollback boundary. After it applies, each plate keeps its own copy of the
  confirmed settings, which also become the saved defaults. `Stale` keeps the panel open
  and asks for a replan; nothing changes.
- Closing or canceling while planning cancels the worker and keeps the panel locked until
  it stops. Planning and Apply refuse to start while a nesting or plate operation runs.
  The panel plans with its own copy of the settings, and posts progress and results to
  the thread it was created on rather than to whichever context is current.
- `PlateView` follows `Plate.PartsReordered`: it redraws parts in the plate's order (the
  numbers it draws are the cutting order), rebuilds their graphics and marks the overlap
  check out of date. Both the editor and preview build outlines and lead paths in the
  drawing-local frame, then apply the part placement once. Absolute (G90) programs
  therefore follow moves and clones just like incremental (G91) programs; displaying a
  part does not rewrite its program or coordinate mode.
- Both desktops share the panel's headline, plate-line, block-reason and remedy texts
  (`CuttingPlanText` in `OpenNest.Desktop`). The Avalonia app so far has `Plate > Plan
  Cutting...` for the plate on screen over the shared `PlanCuttingSession`: the same side
  panel (headline with elapsed time, Keep current part order, Replan, the plate line, the
  issues, Accept the unverified plan, Apply, Close), the inspection lock, the preview drawn
  over the live sheet while it matches the plate, and Apply as one `Plan Cutting` step. Its
  `Leads & Tabs...` opens the same cutting settings dialog (leads with their preview, tabs,
  cutouts, marks, pierce, heat in the Options temperature unit and head raise; the rules it
  shares with WinForms are `CuttingSettingsValues` and `LeadChoices`): OK with the same
  settings keeps the plan, otherwise they are saved at once (to the machine's thickness, or
  this PC) and planning restarts, and Apply saves them as WinForms does. `Nest > Plan Cutting
  (All Plates)...` plans every plate with parts at once: the panel's scope list (shown only when
  the two scopes would plan different plates) switches between the plate on screen and all
  plates, replanning and remembering the choice under WinForms' `CuttingPlanAllPlates`, the
  ◀/▶ pager shows each plate with its plan, and Apply records every plate as one step. It has
  no Validate mode, scrap cut-offs, Clear Lead-ins & Cut-offs, issue navigation, Plan Cutting
  toolbar button (the one that opens with the remembered scope), per-plate parts grid or
  part numbers in the proposed order yet.

### Best-effort fallback for imperfect geometry

When strict planning reports unsupported or incomplete geometry, the desktop batch
automatically attempts a bounded, deterministic best-effort proposal. Touching, intersecting
or numerically uncertain material boundaries need not prevent lead-in generation when their
closed executable contours are readable. The fallback reuses the existing contour emitter:
internal contours first, the largest bounding perimeter last, nearest entry from the preceding
departure, with the confirmed lead styles. The internal contours follow the same open
nearest-neighbor + 2-opt/Or-opt tour over hole centers that the strict search proposes, not
source order, so their rapids do not cross each other. On a part with at least 64 contours each
departure is read from that contour's own emission, as the strict search's middle steps are, not
from an emission of everything cut so far, which costs the square of the contour count; a
contour whose isolated emission refuses reads the whole prefix. The two readings agree to within
the rounding of summing incremental moves, so an entry can differ in its last digits. It retains source part order except to satisfy
proven cutoff and nested-part prerequisites. `Keep current part order` still refuses an
order that contradicts a proven prerequisite. Uncertain containment is named as a warning.

No source contours are repaired, removed, simplified, or silently closed. Locked programs
and cutoffs remain exact. The one repair on offer is the user's to ask for: Nest > Remove
Imported Lead-ins takes out lead-in lines that arrived as cut geometry, a common cause of a
contour that touches itself (see [imported lead-ins](imported-lead-ins.md)).

Unknown/null/recursive instruction graphs, suppressed or nonfinite
motions and contours the emitter cannot represent still refuse. This fallback is for
incomplete geometry checks, not every constraint conflict or exhausted search. Known
inter-part material overlap still blocks the entire batch.

A drawing of several separate pieces (`SeparatePieces`, the rule the posts pick a part's
outsides with) gets no plan at all, not even an unverified one: every contour but the
largest would be led as a hole and pierced in its own piece. The refusal names Separate. A
part whose lead-ins are locked, or that is not being replanned, only warns. A hole that runs
over the part's edge, or the island a cut-through letter leaves in its hole, is not a
separate piece and keeps its unverified plan.

The result retains strict refusal findings and available rapid-check findings, and is
explicitly not a certificate of lead clearance, rapid travel or material containment.
Inspect the preview and warnings before accepting it. A route with only an incomplete
overlap check may likewise be accepted with warnings. `CanApply` and parameterless batch
`Apply()` remain strict; `CanApplyWithWarnings` and `Apply(acceptWarnings: true)` are the
explicit review path. `CuttingPlanService.Apply` still rejects best-effort results directly.
Acceptance never skips the separate pre-post checks or grants posting consent.

### Heat start limit

With `CuttingParameters.HeatStartLimit` above 0 (an estimated temperature rise in °C, off by
default; saved per material and thickness, see [machine cutting defaults](machine-cutting-defaults.md)),
the order does not start work where the cut so far left the sheet hot (`CuttingHeatOrder`). The
rule is the same for single parts and for the lines of a large grid: before each next piece of
work it estimates the temperature where the piece starts when the tool gets there. The plain
order's next piece is cut when it is at or under the limit and reached without crossing a part
already cut; otherwise the nearest ready piece under the limit (travel seconds, plus the machine's
head raise time for a move across cut parts or long enough for the safety raise; with no head raise
time set, 2 s for a move across cut parts only); otherwise the coolest. Prerequisites are respected, and a piece whose
first part cannot take a raise (below) is reached across cut parts only when no other piece is
ready.

- Parts: the pieces are the plain tour's parts, on plates without parts nested in others. The
  heat of every part counts, the one just cut included; leaving the latest part out (the heat
  right behind the torch) made the rule fire far less without spreading the heat (see
  [sequencing](plate-heat-map.md#sequencing)). When the search re-plans the rest of a plate
  after a learned order rule, the parts already cut count for the heat and for crossings.
- Grids: the pieces are the serpentine's lines (`CuttingGridOrder.Lines`). Each keeps its parts
  in order and is cut from whichever end lies nearer the tool; only which line comes next
  changes. The estimate keeps every part's heat. The plain order is strided
  (`CuttingGridStride.Default`): every third line per pass, the lines skipped filled on later
  passes, passes alternating direction; its next line is taken across parts already cut, with a
  heat jump, when it starts under the limit, since the stride itself is what spreads the heat.
- Lattices: on a plate whose most common part size forms a grid of at least 200 parts beside
  other parts, the lattice's strided lines and the other parts, as single parts along their
  travel tour, are pieces of one walk (`CuttingHeatOrder.PlanPieces`), so a few odd parts no
  longer decide whether the lattice gets the line order. A plate whose lattice parts take part in
  a required order, or whose other parts are nested in one another or are cut-offs, keeps the
  rules above. See [grid strides and clusters](plate-heat-map.md#grid-strides-and-clusters).
- Holes: a part's holes follow the same rule inside the part (`CuttingHoleOrder.PlanHeat`), with
  the plain hole tour as the order walked and an estimate holding that part's holes alone, from
  when the tool reaches it. Holes forming a lattice of at least 200 are cut as strided lines like
  a grid's, each from its nearer end; fewer go one by one. A move whose straight rapid passes over
  a hole already cut (its box widened by the largest hole's half-size, since the tool leaves a hole
  from its edge) is a jump: that hole's `ContourChoice.RaisesArrival` is set and emission writes
  `HEAD RAISE` before its rapid or sub-program call, so the search, replay and posts all treat its
  crossings as raised. The rapid from the last hole onto the perimeter is raised the same way when it
  passes over a hole. These raises are counted in `HeatRaises` and noted as raised over holes
  already cut. See [hole order](plate-heat-map.md#hole-order).

A leg of the plain order is checked for crossings only against parts the rule cut ahead of it
and parts cut before a re-plan; the plain order's own legs over parts it cut in order are the
search's to judge, as without the limit. So a limit the estimate never reaches leaves the plain
order unchanged. The estimate is the removed sequencer's ([plate heat map](plate-heat-map.md#sequencing)):
a Gaussian per finished part, spreading and fading with time, fed by the Cut Simulator's feeds and
pierce (`CuttingPlanRequest.CutTimes`, `CutParameters.Default` when not given), and taken at the
next piece's arrival. A head raise time set for the machine passes on that clock for every jump and
safety raise, those of parts already cut before a re-plan included; the 2 s stand-in never does. It is
uncalibrated, so the limit compares orders rather than promising a temperature.

A move to a piece whose straight rapid crosses the box of a part already cut is a heat jump. The
arrival rapid of a part the order reaches by a heat jump is raised in the strict search
(`ReleasedContourState.RaisesArrival`), so its crossings are not findings, and marked `HEAD RAISE`
before replay (`RaisedRapids.MarkHeatJumps`). Such a jump is designed: it is counted in
`CuttingPlanResult.HeatRaises`, not `HeadRaises`, and each is listed as a note. A part with a
locked program or a cut-off cannot carry the mark (`CuttingHeatItem.CanRaise`), so it is reached
head-down as before. With the limit at 0 nothing here runs, and plans are byte-identical to the
plain tour's and the plain serpentine's.

Once the estimate is calibrated against FLIR readings, the rule could insert a dwell before a
start when no order keeps it under the limit; that is future work.

### Long-rapid safety raise

Long rapids cross more of a warped sheet than height sensing can follow at rapid speed, so the
head goes higher for them. Plan Cutting decides which rapids those are: after the order and every
other raise are settled, each planner-chosen rapid longer than
`CuttingParameters.LongRapidRaiseDistance` (nest units, saved per material and thickness, see
[machine cutting defaults](machine-cutting-defaults.md)) is marked with a `SAFETY HEAD RAISE`
comment (`HeadRaise.SafetyMarker`, `RaisedRapids.MarkLongRapids`). The length is the straight
rapid from where the tool is to where it goes, the arrival into a part included. A rapid already
raised over cut parts (a slug exit, a heat jump or the fallback below) keeps its raise, now marked
as the safety one. Like those raises, a rapid into or inside a locked program, or inside a hole
sub-program, is never marked, and the rapid arriving at a hole sub-program is marked on its call.
Unlike those raises, the rapid to each scrap cut-off segment is marked too. Cut-off programs are
regenerated from their definitions, so Apply records the marks on the definition
(`CutOff.SafetyRaises`, one per segment), which regeneration, plate copies and the `.nest` file
keep; **Remove Lead-Ins** drops them with the plan. Each plan starts from unmarked cut-offs, so planning again drops raises it no longer wants.

The default is 12, read as 12 in: machine defaults give 12 in converted to the nest's units when
the thickness sets none, and parameters saved before the setting existed load with 12. 0 turns it
off and leaves plans byte-identical to plans made without it. Like the other settings, it is not
in the applied plan's stamp, so plans applied before it existed (or before it changed) keep their
status and carry no safety marks until they are planned again; posts then write no safety raise
for them. The capture fingerprint reads it only when it is set. Marking happens before
replay, so the proposal replayed is the one applied. Every marker kind is a raise to the checker,
the simulator and the estimate (`Travel, head raised`); the result counts these in
`CuttingPlanResult.LongRapidRaises`, and the summary says how many rapids take the safety raise.
Posts follow the marks and measure nothing: the Cincinnati CL post writes its safety raise before
a safety-marked rapid, and the CI Fiber post its **Head raise** block before every marked one.

### Safest-route fallback when the search runs out

Planning ranks routes safest first, then fastest. The strict search only accepts a route that
passes every check, so on a hard plate (for example scrap cut-offs whose trimmed segments wall
off a column of parts, since rapids are straight) it can run out of budget without a plan even
when a slightly unsafe one would be acceptable after review. The batch then plans the safest
route it can find instead of refusing the plate. It runs only when the plate's plan stopped at
the search limit (`NoSolutionWithinBudget`, or a free-order search at its limit followed by a
refused current order), never for overlaps, unsupported geometry, invalid input or
cancellation, and the progress phase is `SafestRoute`.

`JointCuttingPlanSearch.SafestRoute` walks the plate greedily from the start point. Each step,
of the dependency-ready parts nearest first (the next part when the order is kept), it cuts
the first whose route passes every check; when none of the four nearest has one, it cuts the
least unsafe of them, then the nearer. A part's route comes from the recovery contour solver
when it has 16 holes or fewer, with every motion strict except the rapid onto the part, which
may cross cut contours; otherwise its next contour is the safest of the next four holes along
the hole tour, each entry facing the hole after it, the perimeter last. Cut-off and nested-part
prerequisites always hold. The walk weighs violations with `RouteSeverity`, compared in tiers:
motions into material, cut-order and nested-lead conflicts and incomplete checks first, then
rapids across cut contours, then everything else (missing lead-ins, pierce zones, support).
It gets twice the plate's expansion budget, so the planning effort scales it too.

Before replay, each rapid of the walk that still passes over parts already cut is marked to
raise the head (`RaisedRapids`, `OpenNest.CNC.HeadRaise`): a `HEAD RAISE` comment directly
before the rapid in the part's program, which saves with the nest. A sub-program may be shared,
so it is never marked: when the rapid arrives at a hole sub-program (a round hole is cut as one),
the comment goes directly before the part's own call, and the call's arrival rapid is the raised
one (`ExecutionMotion.CallCode` names the call a sub-program's motions run in). Apart from the
slug exits below, the heat jumps of an opt-in heat start limit ([Heat start limit](#heat-start-limit))
and the [long-rapid safety raise](#long-rapid-safety-raise), this is the only place a raise is added, so a plate the strict search can plan never gets one: it is the
last resort for a route no search kept head-down, not a shortcut.

A cutout's lead-out ends in its slug, which is cut free and may drop or tip, so the rapid after
it always leaves over the cutout just cut. Emission therefore marks that rapid to raise the head
(or the next hole's call, as above) when a cutout has a lead-out and the straight rapid from the
lead-out's end to where the next contour starts meets the cutout's cut exactly once on the way
out (a round hole always does); the checker accepts such a raised rapid and reports none of its
crossings, in the search, in replay and in pre-post verification. These designed raises are not
counted in `HeadRaises` or listed as notes. A rapid out that would cross its cutout again (a
re-entrant cutout, such as one with a notch it passes back over) is left head down, so it crosses
its cutout and the search refuses it and tries another entry, exit or order; only the safest-route
fallback may then raise it, as a counted, listed raise. To keep such exits from arising and to keep the way out
short, a cutout ranks one entry ahead of its tiers, corners included
(`AutomaticEntryKind.ExitFacing`, `PreferredContourEntries.LeadingWithCleanExit`): where the straight
line from the cutout's center to the next contour's start leaves the cutout (added when the catalog
lacks that point), or else the ranked entry nearest it, the first of a few tried whose exit is
clean. With a lead-out the exit is clean when the emitted lead-out end leaves the cutout once toward
that start, so the lead-out ends just inside the edge facing the next cut and the raised rapid out
is about as short as it can be. Without one the tool leaves from the cut where it entered, and the
exit is clean when its rapid does not cross the cutout (the rule hole entries are already ordered
by, under the hole preference above); this applies only to a cutout with a reflex or cusp corner
(`PreparedContours.IsReentrant`), such as a sharp notch, whose facing corners can lie off the way
out; any other cutout without a lead-out keeps its tiers (a concave arc or a filleted notch has no
such corner, so it is not covered). This applies in both the preferred hole chain and the search's hole ranking; when no
tried entry exits cleanly or the target lies inside the cutout, the ranking is unchanged. Every
ranked entry stays and the lead checks still decide. A raised rapid that crosses its cutout again
for any other reason is treated as any raised rapid. A cutout cut without a lead-out, or with its cut run on
along itself as an overcut, leaves from the cut and keeps the head down. A cutout cut last in a
part with no cut perimeter leaves into the next part's arrival rapid, which emission cannot mark,
so that rapid is still checked strictly. Only rapids the planner chose in a
regenerated program are marked; a rapid into or inside a locked program or a cut-off, and a
rapid inside a hole sub-program after its arrival, keeps its crossing as a finding. The exception
is a rapid to a cut-off long enough for the [safety raise](#long-rapid-safety-raise): it is made
head-up, so its crossings are noted like any raised rapid's. The checker sets a raised rapid's crossings apart
instead of reporting them, in replay and in pre-post verification alike.

The walk never goes back to a part it has cut, so a free-order route then tries local changes to
its order where it raises the head (`RaisedRapidRepair`). For a part whose planner-chosen rapids
cross parts already cut, it tries that part just before the earliest part crossed, then each
crossed part, latest first, just before and just after it, keeping every prerequisite. Only the
parts whose place changed, the part before them (planned facing a different next part) and the
part after them are planned again by the walk's own step, each facing the next part along the
changed order; the rest keep their programs. Each change is marked and replayed in full, and the
first that breaks no more checks (tiers as above) and raises the head fewer times is kept; the
search then starts again from the new route. It stops when no change helps, after 200 replays or
when its expansion budget (the plate's) runs out, so it can only make a route safer. A kept order
is never changed.

The batch walks both the free order and the current order, replays each against its captured
input with fresh checks, and keeps the one with the lower severity, then fewer head raises, then
the shorter rapid travel; a route that passes every check without a raise is taken at once.
A route that passes every check on replay is an ordinary `Ready` proposal. One with raises
names them in its summary ("N rapids raise the head") and lists each as an advisory note naming
the cut part it passes over (`CuttingPlanResult.HeadRaises`). Posts raise the head before every
marked rapid: the Cincinnati CL post writes `M47` (or its safety raise for a rapid marked as long)
whatever the M47 mode, and the CI Fiber post writes its **Head raise** block, refusing a marked nest while
that block is blank, as it does for the head-height lock. Otherwise
the result is `BestEffort` with `IsSafestRouteFallback`, listing every violation; the summary
calls it the safest route found, gives the number of checks it breaks and its rapid travel,
and Apply requires explicit warning acceptance like any unverified plan. The fallback never
offers material damage: a route with any motion in the first tier (a lead-in that does not
fit, a cut-order or nested-lead conflict) or whose replay cannot be completed is dropped, and
the plate keeps its strict refusal and its advice, such as shortening a lead-in that does not
fit. A walk that finds no route likewise leaves the refusal unchanged.

## Console and MCP

Both front ends run `CuttingPlanBatch` exactly as the desktop does: capture, plan, then an
all-or-nothing Apply of the captured proposal, with the same summary text. Neither adds scrap
cut-offs; plan those in the desktop.

Settings are never invented. They come from an explicit cutting settings JSON file (the
format `CuttingParametersSerializer` writes, as stored in `.nest` plates), or else from the
plates' own saved settings, which must be identical across the plates in scope. MCP then falls back
to the nest's machine when it has the nest's material and thickness, naming it and anything it does
not set ([session setup](mcp-nest-server-tools.md#session-setup)); the console does not. A JSON
`null` is refused rather than read as the defaults. Without a source, planning is refused.

- Console: `--plan-cutting` plans the plates the run produced (the target plate, or every
  sheet `--autonest` added) after filling and before saving or posting; `--no-fill` plans a
  loaded `.nest` as it is, and `--all-plates` widens the scope to every occupied plate.
  `--cutting-params <path>` supplies settings and `--keep-part-order` fixes whole-part order.
  A blocked or canceled plan exits 2 and saves or posts nothing. An unverified plan is
  applied only with `--accept-unverified-plan` for that invocation; posting still runs its own
  verification and needs `--acknowledge-post-risks` separately.
- MCP: `plan_cutting(plateIndex = -1, keepPartOrder, cuttingParametersPath, settings = auto)` reports the
  proposal without changing anything and keeps it in the session when it can be applied;
  `-1` plans every occupied plate. `apply_cutting_plan(acceptWarnings)` applies that exact
  proposal once. `load_nest` (a file or a server nest) replaces the session's nest and drops the proposal.
  Applying is refused when a planned plate left the session or changed since planning (Stale),
  and an unverified plan needs `acceptWarnings=true` on that call. Plate numbers in the report are session plate indices;
  part numbers are 1-based positions in each plate's part list. Save with `save_nest`.

## Remaining integration boundaries

The service does not establish clean-material non-overlap, scrap release by open
cutoff cuts or sheet edges, or physical retention strength. It does not write CNC
or set posting consent. A `Ready` proposal can still be unsuitable for cutting.

Review the desktop preview and the generated CNC output before cutting.
Fresh [pre-post verification](post-verification.md) is still required; it is not a
physical safety qualification.

## Portable regression gate

```sh
dotnet test tests/OpenNest.Tests/OpenNest.Tests.csproj -c Release --filter 'FullyQualifiedName~CuttingPlanning|FullyQualifiedName~PostVerificationAnalyzerTests'
```

Synthetic fixtures exercise whole-part routing and internal-hole crossing repair,
ineligible refusal and locked fixed-lead warnings, actual native lead paths, shared subprograms, ownership,
entry/whole-part backtracking, deterministic budgets, cancellation and fresh replay
rejection. Retained emission characterizations cover styles, winding, corner rules,
circle rounding/clamping and tabs; unsupported cases remain explicit refusals.
`PlanningCharacterizationTests` freeze the batch output (proposals, expansions, emitted
motions) for the six synthetic nests and focused fixtures; a change that is meant to
leave plates without fixed-lead warnings untouched must keep those digests.
