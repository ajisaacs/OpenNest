# Grain marks on drops

A drop cut down again and again ends up too small to tell which way its grain runs. With
**Cutting Parameters > Marks > Etch the grain on drops** (`CuttingParameters.EtchGrainMarks`,
off by default) every drop a plate's cut-offs free gets the plate's grain etched on it before
anything on the sheet is cut.

## What a drop is

`GrainMarks.Drops` splits the sheet into cells along every cut-off line (vertical lines at their
X, horizontal lines at their Y). Two neighboring cells stay joined unless one cut-off covers their
whole shared edge: a line stopping short of the edge (`StartLimit`/`EndLimit`) or with a gap
(`CutOff.Gaps`) over it leaves them joined, as the uncut stretch does on the machine. The joined
cells form pieces; a piece no part material reaches into (`PlateRemnant.MaterialBounds`, so marks
and cut-off parts are not material) is a drop. So the X tail beyond a separator, a kept band
across the top and the corner piece beside it are each a drop, while skeleton strips holding parts
are not. A plate with no cut-off, no part or an outline (`Plate.Outline`) has none. Trimming a
line around the parts it crosses is ignored: it happens only where material is.

## The mark

A line along `Plate.GrainAngle` with a barb back from each end, the first on one side and the
last on the other, etched in one stroke in the **edge spacing** along one of the drop's edges
that runs with the grain. It has no text, which would not be legible at that size. Parts nested on the drop later keep the edge spacing clear, so the mark never ends up on
one; the middle of the drop is never used.

- The edges are the drop's boundary stretches (`GrainMarks.DropEdge`): cut-off lines with another
  piece beyond them first, then the sheet's origin-side edges. Its far edges are left out, since
  oversize stock puts the real edge beyond them, and so is a line that stops inside the drop,
  which has the drop on both sides. An edge's depth is how far the drop reaches in from it.
  Longer edges come first; along an edge the middle is tried first, then spots out from it.
- The band is the plate's narrowest `EdgeSpacing` side (the drop may be loaded either way round),
  from 0.03 in off the edge (clear of the kerf) to the spacing line. The mark is as tall as its
  barbs spread (each running back twice that along the line), as tall as the band holds up to
  0.25 in, centered in the band, and 3 in long, or 2 in on a shorter edge.
- Where the band holds less than 0.08 in, a 0.08 in mark is centered on the spacing line, where a
  part nested against the spacing is cut over it: at most 0.04 in reaches past the line. Spacing
  too narrow for that to keep clear of the kerf (under 0.07 in) gets no marks
  (`GrainMarks.NarrowEdgeSpacing`), and so does a plate with a side that has no edge spacing
  (`GrainMarks.NoEdgeSpacing`): parts nest flush to that edge, so nowhere is clear of them.
- The mark keeps clear of every stretch a cut-off cuts (a line stopping inside the drop included)
  and of the clamp zones and their clearance (`ClampZoneFrame.ToPlacement`,
  `Plate.ClampClearance`). A drop with no clear spot, or a grain that is not square to the sheet
  edges, gets none, and Plan Cutting's summary gives the count and the reason.

Sizes are in inches, times 25.4 on a millimeter plate. Drops are marked nearest the plate origin
first.

## When and how it is etched

The marks are derived from the plate as it stands (sheet, grain, parts, cut-offs, clamps) and
never stored, so they cannot go stale; they follow later edits, a re-plan included. The switch is
the plate's own settings (`Plate.CuttingParameters`), which Plan Cutting's Apply sets from the
confirmed parameters; the Lead-in tool's Cutting Parameters set them too on a plate that already
has settings, and a plan applied before then reads Out of date. Clearing
applied cutting work clears them. The setting is saved per machine thickness
(`ThicknessCuttingConfig.EtchGrainMarks`) and in `.nest` cutting settings, both only when on, and
it is part of the settings fingerprint (`grainMarks;`, only when on).

`GrainMarks.PostPart` gives the posts one detached part (drawing `GRAIN`, at the plate origin)
holding every mark as scribe moves. It belongs to no plate: it never counts as a part, in
quantities, utilization, overlap checks or cut order.

- **Cincinnati CL** writes it as the sheet's first etch features, before the first part, and
  requires an etch library for it as for any etch.
- **CI Fiber** writes it as the first part's leading marks, so part numbers are unchanged (later
  contour numbers move up by the marks' count). Its **Leave out etch marks** (on until Cincinnati confirms the etch macros) leaves the
  grain marks out with every other mark.
- The Gravograph IS post does not write them.

Nothing is cut before the marks, so the rapids to and from them cross no cut part. They can still
be long, over a warped sheet: `PostPart` marks each of its rapids longer than the plate's
`LongRapidRaiseDistance` (the first measured from the plate origin) with `HeadRaise.SafetyMarker`,
and both posts give the rapid on from the last mark to the first part the safety raise when it is
that long (`GrainMarks.ArrivalNeedsSafetyRaise`), since Plan Cutting measured that part's arrival
from the machine's start. CI Fiber refuses the nest when such a raise is needed and it has no
head-raise code. Pre-post verification walks the same route: when the post writes them
(`IPostVerificationSupport.WritesGrainMarks`), the grain marks come first, their rapids are checked against the clamp zones and the first part's
arrival is checked from where they end.

The plate view draws the marks in the etch color, on a Plan Cutting proposal too: its preview
(`CuttingPlanProposal.BuildPreview`) carries the plate's grain, units and cut-off definitions and,
when the confirmed parameters ask for marks, the parameters Apply installs and the plate's clamp
rail (so the clamp clearance matches), so the marks show where Apply will put them. The summary counts them as well. The cut-time
estimate and the simulator leave them out: a few inches of etch per drop.
