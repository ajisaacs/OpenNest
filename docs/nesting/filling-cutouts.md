# Filling cutouts

Every whole-job `NestPipeline.Run` (desktop Auto Nest, Console, MCP and API) first places parts
inside other parts' enclosed cutouts, before the selected engine, so every engine benefits and
none needs to know about holes. The steps below prepare frame-plus-insert bundles; the engine
places each bundle's frame as an ordinary part and never sees its reserved inserts.

Filling maximizes the job's material seated in cutouts (`CutoutSeatedArea`): every square inch in
a hole is saved from the sheet, so proposals compare insert outline area, never copies, and equal
areas keep the tighter or earlier proposal. A hole takes one large part over a crowd of tiny ones
of less area; a crowd of small copies still wins when it seats more.

## Ways to fill one hole

`CutoutLatticeFill` (`src/OpenNest.Engine/Jobs/Cutouts/`) fills one closed cutout with copies of one
part. It runs Lattice over the cutout's bounds plus one part step on every side, then shifts that
lattice across a grid of offsets of up to half a step each way. At each offset it keeps the copies
whose spacing-grown outline lies inside the cutout, using the part's inner-fit region of the
inscribed, flattened cutout, and the offset keeping the most copies wins. Every returned pose is
then checked against the frame and the other copies with `NestLayoutCheck.Clears`, the test the
layout check uses. The method suits many small copies in a large cutout; a few large inserts are
meant for no-fit-polygon placement.

The internal `CutoutRouter` can propose copies from the shifted lattice, then search bounded
inner-fit/NFP sample points for remaining copies and other insert requirements. It keeps
original requirement IDs, reindexes accepted copies and checks clearance against the frame
and every previously accepted insert. Lattice shifts account for occupied poses before
quantity trimming; a pre-fill work limit declines giant grids and lets bounded NFP sampling
try instead. A null NFP proposal is not proof of geometric impossibility. No material-area
ratio cutoff rejects a possible placement: the measured 0.10 and 0.35 ratios guide
search order only. Below 0.10 it starts with the lattice fill for three or more copies;
between 0.10 and 0.35 it compares lattice-plus-NFP with NFP-only counts; above 0.35 it tries
NFP first, then the lattice fill if demand remains, taking the higher-count valid proposal.
Those comparisons are between copies of one part, so count and area agree.
A 0.20 NFP-only rule would lose a second 4-inch square in a 10-inch round hole.
Six geometry-only, anonymized shop-job probes and neutral ring fixtures informed
the search-order hints; these limited cases are not a global density guarantee.

Every such hole is also packed by `CutoutPackerProposal`: the Irregular engine's
`FrontierPacker` run with the cutout as its boundary (`PackBoundary`) in place of a rectangular
work area. Each insert orientation's free region starts from its inner-fit polygon of the
inscribed, flattened cutout eroded by half the spacing (the orientation's clearance footprint
carries the other half, so the frame keeps the full spacing exactly as another part would), less
the no-fit polygons of inserts already seated in the hole; the inner fits are computed once per
orientation per boundary. The packer then places every offered requirement at once under its
usual gap-fill and least-advance rule, so copies settle against the wall and each other instead
of at the first sampled point that clears. All six strategy variants pack the hole. The frontier
rule's first move in an empty hole is the least advance per area, which sends narrow small parts
first, so largest-first candidates follow: each of the 12 largest requirements opens the hole on
each axis with as many copies as fit, then up to three fewer (two wide bars can leave room for a
plate that a third bar would take), and the other requirements are offered around them one at a
time, largest first (`FrontierPacker.Fill` takes those seated parts as blockers). A hole's
largest-first candidates share a budget of 60,000 counted region updates and stop there; a single
requirement has none. The candidate seating the most area wins, and ties go to the tighter layout
(smaller bounding box of the placed inserts, then lower, then further left). Every pose is
certified with `NestLayoutCheck.Clears` against the frame, the occupants and the other poses, as
the lattice and NFP poses are; no tolerance is loosened. The router keeps the packer's proposal
when it seats more area than the lattice-and-NFP proposal, or the same area more compactly. Two
bars with quantity two, which the lattice never tries and the sampled NFP search scattered
across a tall window, now stand together against one wall. Without a boundary the packer is
unchanged: rectangular stock still starts from the work-area inner-fit rectangle, so engine
layouts are identical.

A nearly rectangular cutout (at least 0.97 of its bounding box) is also solved as a small knapsack
by `CutoutBoxProposal`. Inside the rectangle the flattened cutout holds, a deterministic beam search
over maximal free rectangles (`MaxRectsSheet.Carve`), bounded by a count of expanded states, places
or gives up the lowest-left free corner, and in other passes the leftmost-low one, to maximize
seated outline area. Boxes come from `BoxCatalog`, so they follow the rotation policy and the layout
check's arc flattening. A part filling under 0.8 of its box with two or more copies is also offered
with its half turn slid against it along each axis, which closes two triangles into one box; the
slide takes a few clearance checks where a best-fit search can take a minute for a new drawing, and
only pairs at least 0.05 denser than a single copy are offered. The three best selections are
certified with `NestLayoutCheck.Clears`, then `CutoutPackerProposal` drops the remaining demand into
what is left, with the boxes as its occupants. The router keeps this proposal only when it seats
more outline area than the others.

When the cutout is one circle and every insert fills at least 0.8 of its enclosing circle (discs,
washers, gears by their tip circle), `CutoutCirclePacker` first packs the whole insert list as
discs: largest first, at centers tangent to two of the hole wall and the placed discs, or at the
hole's center. It tries a wall-first pass, which starts at the hole's lowest point and reaches the
optimal counts for up to nine equal discs, and a center-out pass, and the pass seating more outline
area wins, the wall-first pass on a tie. So a single insert sits against the wall at the lowest
point, not concentric, and the room it leaves is one crescent that smaller round parts fill, largest
first. Each gap is the spacing plus twice `NestTolerances.ValidationOutline`, and every pose passes
`NestLayoutCheck`. Its result is the router's proposal for that hole: the lattice and NFP searches
never placed more there and were slow on round inserts, most of all when demand exceeds what fits.

## Building the bundles

`CutoutPipelinePrepass` builds quantity-one proxy instances for eligible closed-cutout frames. It
considers legal frame rotations without outer-perimeter symmetry reduction, shifts insert rotation
policies into the local frame, and reserves certified router poses by original requirement ID. It
can fill multiple holes and repeated/different frame requirements; inserts with a different priority
stay independent, and a hole smaller in area than an insert's outline (a bolt hole) is not searched
for it. A part whose every cutout is smaller in area than the job's smallest part outline (a strap
with bolt holes) is an ordinary insert: no part can land in its holes.

Frames are bundled smallest first, so a larger frame's round cutout can take, through
`CutoutCirclePacker` only, a round part with a cutout some part fits (a washer with an empty bore)
or an earlier bundle as one insert: a flange holds a washer that holds a smaller washer that holds a
slug. Chains stop at 32 parts deep (`CutoutPipelinePrepass.MaxLevels`), which only bounds the
recursion: 58 ring sizes with random bores chain ten deep. Lattice and NFP proposals never take such
inserts, since they could seat a part in a ring's bore or over a nested bundle's reserved inserts;
non-round frames with such cutouts stay independent.

A frame's proposals and angles are compared by outline area seated, a nested bundle counting its
frame's outline plus its contents (all of that leaves the sheet), and ties keep the flat router's
proposal or the earlier angle. Holes are still filled one after another, frames smallest first, each
taking the most area it can from what remains. It uses the largest offered spacing for every bundle
because the current job contract cannot condition insert demand on the stock selected later.

Remaining demand is offered to the selected engine once. Only actually placed proxies expand,
recursively, to original frame and insert identities. An unplaced proxy's reservations, including
every nested frame and insert, return to the original unplaced demand; they cannot be packed
retroactively in that same solve. Engine indices and metadata are checked, then every physical pose,
stock, rotation, quantity and fulfillment is independently validated before binding caller drawings.
Forged or geometrically invalid composites return no bindable plates even with invalid-result
consent. Candidate evaluation progress is forwarded with unverified proxy commitment counts zeroed;
transformed proxy commits are hidden. Physical commits are reported only after physical validation.

Preparation is bounded to 16 base sweep-angle samples per frame (automatic quarter-turns are all
retained) and to 32 bundles that the lattice and NFP searches were consulted for; past that a hole
is offered to the disc packer alone. Round inserts in a round hole are packed analytically and do
not count, so a job of repeated rings bundles every copy, up to 4,096 bundles; 20 each of 58 ring
sizes seats 700 of its 1,160 rings in bores, on 160 sheets of 60 x 120 where 32 bundles left 217.
Remaining copies stay ordinary requirements.

The spacing check answers a part lying wholly inside another's cutout without its triangle test
(`SpacingOutline.Overlaps`), which a seated ring made as slow as it gets: every triangle pair
overlaps and each piece is subtracted by the whole cutout. Within one preparation, geometry reads
and `NestLayoutCheck.Clears` answers are replayed (`CutoutMemo`: same geometry, bit-identical
poses), so repeated frame instances and frame angles do not repeat that check, its main cost;
layouts are the same as without the replay. A hole's proposal is also replayed whenever the same
frame, hole and offered inserts (ids, remaining quantities and frame-local rotation policies) come
up again: automatic-rotation inserts ask the same question at every frame angle, and a second
instance of the frame asks it again until the first instance's inserts change the remaining demand.
The lattice and NFP searches prepare the frame's and the occupants' validation outlines once per
search (`NestLayoutCheck.Prepare`) and test each candidate against the small occupants before the
frame, so a crowded window no longer re-outlines and re-triangulates the frame at every candidate;
the answers are those of the pairwise check. Fixed legal proxy orientations are a conservative
search choice, not full engine choice among all legal orientations; unsupported bundles remain
ordinary independent requirements.

## Choosing the result

`NestPipeline.Run` keeps a bundled trial that is valid and complete. Otherwise it also runs the
ordinary solve of the same job (with last-resort clamp removal, which the bundled trial does not
offer) and returns:

- the ordinary solve when the trial was refused, with the refusal on
  `NestPipelineResult.RefusedCutoutTrial` (never in `Violations`, since the refused trial has no
  bindable plates);
- the ordinary solve when the trial was incomplete and the valid ordinary solve places more
  physical parts;
- otherwise the incomplete trial, which is a keepable layout like any other incomplete result.

So with common lines off a job with cutouts may take up to two engine solves, and a job without
eligible frames takes one, exactly as before; common lines add up to two trials more (see [common
lines](../nesting-engines.md#common-lines)). Expanded sheets list each frame's inserts immediately before the frame, at
every level (innermost first), so the committed part order cuts every insert before the cutout that
would release its slug. Leads are not changed: pre-post verification still warns when a host's hole
lead or an insert's lead meets the other part, or when a later reorder (by hand) puts the host first
(see [pre-post verification](../post-verification.md)); Plan Cutting cuts each insert before its frame
and refuses a kept order that does not. Engine benchmarks call engines directly and do not run this
pre-pass; internal `NestPipeline.RunWithoutCutouts` is the ordinary-solve baseline for tests.
