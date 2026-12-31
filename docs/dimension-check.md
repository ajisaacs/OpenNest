# Dimension check

A customer drawing carries its own dimensions, and the text on one can disagree with the
geometry under it: a value typed over the measurement, or a view marked not to scale. OpenNest
cuts the geometry, so the CAD Converter compares the two when a DXF or DWG is added and says
where they differ. The check itself changes nothing; its result decides whether a part is
[brought to full size](scale-and-flip.md#automatic-scaling).

## What is read

`DxfDimensions.Read` (IO) turns each dimension entity of the file into a `SourceDimension`
(`src/OpenNest.Core/Dimensions`): its kind, the points it measures between, the text typed over
it (empty when the drawing shows the measurement itself), all the text the file draws for it,
its linear scale factor (the one set on the dimension itself, else its style's), its handle and
the block or layout it sits in. `CadImportResult.SourceDimensions`
holds them; an SVG has none.

The dimensions of the block import reads are the drawing's own (`SourceDimension.Space` is
null): model space, or the paper-space layout a file with nothing in model space is drawn in
(`CadImportResult.Layout`, see [which block is read](extract-part.md#which-block-is-read)).
Every other dimension keeps the name of the block or layout it sits in.

Only what the file states is read. The value a dimension should show is measured by the check
from the geometry, never taken from the file.

## How a dimension is compared

`DimensionCheck.Run` compares each of the drawing's own dimensions with the geometry import
read, as drawn (`CadImportResult.RawEntities`, before import cleanup), and gives it one status:

| Status | Meaning |
|---|---|
| Matches | The geometry measures what the drawing says |
| Differs | The drawing says one value and the geometry measures another |
| Not to scale | As Differs, and the text itself says NTS or NOT TO SCALE |
| Shortened | The drawing says more than the geometry measures, across a view shortened with break lines |
| Not verified | Nothing could be compared; the reason is given |

- A dimension is compared only when its points are on the geometry: within
  `DimensionCheck.SnapTolerance` (0.001) of a line, arc or circle, or of a circle's or arc's
  center. A linear or ordinate dimension may also start in line with a hole's or arc's center,
  across the direction it measures and at most one and a half radii past the edge: CAD starts
  the line locating a hole short of its center mark or past its edge, and the size measured is
  the same (`DimensionCheck.IsAFeature`). A radius or diameter needs a circle or arc at its
  center with the radius it points at.
  Otherwise it is not verified; a dimension floating off the part is never called wrong.
- Linear dimensions measure along their own direction, aligned ones the straight distance,
  radius and diameter the curve they sit on. The style's scale factor is applied, so a view
  drawn at half size with a factor of 2 compares at full size. A negative factor applies in
  paper space only: it is left out in model space and applied, at its size, to the dimensions
  of a layout import reads.
- An ordinate dimension measures how far its feature is from its datum along X or Y
  (`OrdinateMeasure`), and is then compared like a linear one; `0` at the datum itself
  matches. Its feature must be on the geometry, or in line with a hole's center, like any
  other point. The origin a file
  stores for a set of ordinates (same axis, same stored origin) can be left anywhere once the
  values are typed over, so `OrdinateDatums` takes the set's origin from what shows it: the
  feature its `0` dimension points at, or the stored origin when a value in the set was not
  typed (the file measured that one itself). Shown two ways that disagree, it is not shown.
  A typed value in a set that shows no origin matches when it agrees with the stored one and
  is otherwise not verified, never differing: the value may be right and the origin stale.
  An ordinate drawn with the axes
  turned a quarter or half turn measures along the axis that makes it; turned to any other
  angle it is not verified. Each of these cases is not verified, never differing.
- A dimension with no typed text shows what CAD measured, so it matches once its points are on
  the geometry and a number drawn for it is that measurement (`DimensionText.Draws`). Any number
  counts, since a second unit or a note is often drawn beside the value; a count such as `(2X)`
  does not. Fractions compare to 1/16, as coarsely as CAD commonly rounds them. When no number
  agrees the drawn value may be out of date, a pair of limits or rounded some other way, so the
  dimension is not verified, never differing. One the file draws no text for matches.
- Typed text is read by `DimensionText.Parse` and compared at the precision typed: the
  measurement must round to the typed value at its last place. `58.0` over 57.8 differs, `451`
  over 450.8 matches. Fractions compare to 1/64, or to their own denominator when it is finer,
  so `2 1/2` over 2.4375 differs.
- An aligned dimension also matches when its text is the horizontal or vertical distance
  between its points: drafters dimension across a slope that way, and the geometry is right.
- A reference dimension (`REF`, or in parentheses) is compared like any other and marked as a
  reference.
- A matching dimension marked NTS simply matches.

### Views shortened with break lines

A long part is often drawn short, with a piece taken out between two break lines, and dimensioned
at its true size. Its value may be right, but the part drawn is shorter and would be cut that
way, so a dimension across a break is neither a match nor a difference: it is **shortened**, and
the drawing stays flagged. It is not counted in `Verified`, and shortened views are one of the
drawing's `Issues` however many dimensions cross them.

Only a typed value larger than its geometry, not marked NTS, is tested (`ShortenedViews`). Then
`ViewBreaks` looks for a break between the points it measures, along the direction it measures:

- A break line is at least three connected lines or arcs, kinked and running once across the part.
- An exact copy of it lies further along, within twice its length.
- At two heights or more, an edge of the part stops at the first line and goes on from the second.
  Notches, slots and tabs repeated along a part have no such edges.
- No edge runs on between the two.
- A feature the dimension measures is within three lengths of the break lines, above or below, so
  a break in another view does not count.

Break lines sketched by hand, so not alike, are not found: those dimensions still differ. Values
across a break never make or join an implied scale.

### Text that is read

Decimals, fractions, mixed numbers, stacked fractions, feet and inches, with `R` or `Ø` in
front, a quantity (`2X`, `(2)`), an inch mark, a tolerance, a second value in brackets (the
first is compared), and the words TYP, SQ, NOM, MM, IN, REF and NTS. Only the digits 0 to 9
are read as digits. In
`6 SPACES @ 8.5 = 51.0` the total after the equals sign is compared.

Anything else (a thread callout, a gauge, a note, an angle, a limit such as `2.5 MAX`) is
not read as a value. Such a
dimension is not verified, never differing: an unknown word after a number is enough to stop
the comparison.

### Not verified yet

- Angular dimensions.
- Dimensions inside a block, or in a layout import did not read: their geometry is not there
  to measure. When a layout is read, that includes any dimension left in model space.
- Dimensions exploded into plain lines and text are not dimension entities and are not seen.

## Views drawn to a scale

Geometry drawn at half size is cut at half size, whatever its dimensions say, so a scale flags
the drawing like a differing dimension does. A dimension's scale is the dimensioned size over
the drawn size (`DimensionFinding.Scale`, null at full size). A dimension drawn to a scale has
the status Matches, its `Measured` is the geometry at that scale, and its `Drawn` the size it
is and would be cut. The scale
comes from one of two places:

- **Stated:** the linear scale factor of the dimension or its style is not 1 and the dimension matches at
  it. One such dimension is enough, and a factor counts as a scale as soon as it prints as one
  (1.01 does, 1.0002 does not). A value marked NTS that matches at its style's factor is drawn
  to that scale like any other.
- **Implied** (`DimensionScales`): typed values that differ from the geometry, all by one simple
  ratio.

An implied scale is found this way:

- Each differing value proposes the simplest scale it agrees at. A drawing scale is a simple
  fraction, so only these are tried: one to a whole number (1:2, 1:12, 20:1), two parts of
  8 or less (3:4, 3:8), and the inch to millimeter ratio 25.4 either way, simplest first. That
  is why 6.67 over 20 reads as 3:1 and not the 2.999:1
  its rounded value divides out to. A ratio that is no such fraction (6 to 11) proposes
  nothing: the values are wrong, not scaled.
- A value pins a scale only when its last place is within 2% of the value: `5.1` does, `5`
  and `4.9` do not. A whole number agrees with too many scales to prove one.
- A scale needs three values that pin it (`MinimumAgreeing`). The scale the most values pin
  is taken first (of two pinned alike, the one nearer full size), with every differing value
  that agrees at it, coarse ones included; then the
  search repeats on the rest. Fewer than three pinning values stay differing dimensions, and
  so does a value off the shared ratio.
- Values marked NTS never make or join an implied scale.
- Ordinate values propose, pin and join scales like any other; a `0` at the datum agrees with
  every scale and proposes none.

Scales are found across the whole file, not view by view, so two views at one scale are one
scale. A stated and an implied scale of one size are one scale too: scales that print alike
are grouped.

`DimensionCheckResult.Scales` lists each scale with how many dimensions match at it, the
largest group first, written as a drafter writes it (`1:2` for half size, `2:1` for double,
four figures, never an exponent). `Issues` counts each differing dimension and each scale;
a drawing is
flagged when it is above zero. A full-size part beside a scaled detail is flagged until the part
is picked; `DimensionCheckResult.On` then leaves only the dimensions on it.

[Scale...](scale-and-flip.md#scaling-and-the-dimension-check) resizes the drawing and compares the
same measurements at its new size.

## What a result means

`DimensionCheckResult` counts `Verified`, `Differing`, `Shortened` and `NotVerified`. A drawing is
clear only when at least one dimension was verified, none differs and no view is shortened or
drawn to a scale. No
dimensions, or none verified,
means nothing was checked, and the summary says so in words (`DimensionCheckText.Summary`).

## Where it shows (WinForms)

- The file's row in the converter's list turns light red when any of its dimensions differs or
  a view is drawn to a scale or shortened, and its second line starts with the reason
  (`2 dimensions differ, drawn at 1:2`), so color is not the only cue.
- **Check Dims...** in the bottom bar opens the **Dimension Check** window beside the view. It
  turns red and reads `Check Dims (N)` for a file with N issues.
- The window gives each scale one line in red (`6 dimensions`, `Drawn at 1:2, so it would be cut
  at half size. Use Tools > Scale... to make it full size`). Every dimension follows, those drawn
  to a scale included: what the drawing says, what the part measures (`Drawn`, the size it would
  be cut, never allowing for a scale) and the status, differing ones in red, then the ones not
  verified, then the matches. One drawn to a scale reads `Half size (drawn at 1:2)`. A wrong value
  whose file states a scale says what it measures at that scale: `Differs: 20.000 at 1:2`.
  Selecting a row draws the line that was measured over the view (`DimensionFinding.Span`), as
  long as the size: along the direction a linear or ordinate dimension measures, straight between
  the points of an aligned one, across the circle for a diameter and from the center for a
  radius. When a linear dimension's points are not in line, a thin dashed line joins the end to
  the second point. An ordinate's line starts level with its feature at the datum its set
  measures from. The dimension itself is drawn heavier.
- The view draws each of [the file's own dimensions](dimensions.md#the-files-own-dimensions) in
  the color of its result, whether or not the window is open, and the window's rows use the same
  colors (`DimensionCheckColors`): light blue matches, red differs, orange matches at a scale,
  crosses a shortened view or is marked not to scale, gray is not verified. A differing one also
  says what the geometry measures, after its value: `10.25 (measures 10.000)`; one across a
  shortened view says `(view shortened)`.
- **Accept** asks before adding flagged drawings, naming each with its reason. It asks every
  time; the answer is never remembered. Cancel never asks.
- All of this goes by the part on the **Part** tab: once a view is picked, by the dimensions on it.
- The parts **Separate** makes each keep the findings of the part they came from. Split pieces and drawings reopened from a nest have none: the findings come from the
  source file while it is in the converter and are not stored in the drawing or the `.nest`.

The Avalonia desktop does not show the check yet. `DimensionCheckText` holds the wording both
will use.
