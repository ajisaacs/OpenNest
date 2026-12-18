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

A double-headed arrow along `Plate.GrainAngle`, 3 in long, with `GRAIN` in the stroke font above
it, read left to right or upward. It is centered in a rectangle of the drop's cells
joined only across uncut edges (the largest first, up to 64 tried), so a strip line that stops at a
separator splits the grid without crowding the mark, and it keeps half an inch inside that
rectangle's edges and clear of every stretch a cut-off cuts, a line stopping inside the drop
included. Each size is tried in every rectangle before the
next smaller one: full, then three-quarter, then half size. A mark that fits nowhere clear of the
clamp zones and their clearance (`ClampZoneFrame.ToPlacement`, `Plate.ClampClearance`) is left out,
and Plan Cutting's summary says how many drops have no clear spot. Sizes are in inches, times
25.4 on a millimeter plate. Drops are marked nearest the plate origin first.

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

The plate view draws the marks in the etch color; a Plan Cutting proposal is drawn without
them (its preview has no cut-off definitions), and the summary lists them instead. The cut-time
estimate and the simulator leave them out: a few inches of etch per drop.
