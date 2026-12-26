# Dimension check

A customer drawing carries its own dimensions, and the text on one can disagree with the
geometry under it: a value typed over the measurement, or a view marked not to scale. OpenNest
cuts the geometry, so the CAD Converter compares the two when a DXF or DWG is added and says
where they differ. It only reports: nothing in the drawing, its entities or its program changes.

## What is read

`DxfDimensions.Read` (IO) turns each dimension entity of the file into a `SourceDimension`
(`src/OpenNest.Core/Dimensions`): its kind, the points it measures between, the text typed over
it (empty when the drawing shows the measurement itself), the text the file draws for it, its
style's linear scale factor and the block or layout it sits in. `CadImportResult.SourceDimensions`
holds them; an SVG has none.

Only what the file states is read. The value a dimension should show is measured by the check
from the geometry, never taken from the file.

## How a dimension is compared

`DimensionCheck.Run` compares each dimension with the file's model-space geometry as drawn
(`CadImportResult.RawEntities`, before import cleanup) and gives it one status:

| Status | Meaning |
|---|---|
| Matches | The geometry measures what the drawing says |
| Differs | The drawing says one value and the geometry measures another |
| Not to scale | As Differs, and the text itself says NTS or NOT TO SCALE |
| Not verified | Nothing could be compared; the reason is given |

- A dimension is compared only when its points are on the geometry: within
  `DimensionCheck.SnapTolerance` (0.001) of a line, arc or circle, or of a circle's or arc's
  center. A radius or diameter needs a circle or arc at its center with the radius it points at.
  Otherwise it is not verified; a dimension floating off the part is never called wrong.
- Linear dimensions measure along their own direction, aligned ones the straight distance,
  radius and diameter the curve they sit on. The style's scale factor is applied, so a view
  drawn at half size with a factor of 2 compares at full size. A negative factor applies in
  paper space only.
- A dimension with no typed text shows the measurement, so it matches once its points are on
  the geometry.
- Typed text is read by `DimensionText.Parse` and compared at the precision typed: the
  measurement must round to the typed value at its last place. `58.0` over 57.8 differs, `451`
  over 450.8 matches. Fractions compare to 1/64, or to their own denominator when it is finer,
  so `2 1/2` over 2.4375 differs.
- An aligned dimension also matches when its text is the horizontal or vertical distance
  between its points: drafters dimension across a slope that way, and the geometry is right.
- A reference dimension (`REF`, or in parentheses) is compared like any other and marked as a
  reference.
- A matching dimension marked NTS simply matches.

### Text that is read

Decimals, fractions, mixed numbers, stacked fractions, feet and inches, with `R` or `Ø` in
front, a quantity (`2X`, `(2)`), an inch mark, a tolerance, a second value in brackets (the
first is compared), and the words TYP, SQ, MAX, MIN, NOM, MM, IN, REF and NTS. In
`6 SPACES @ 8.5 = 51.0` the total after the equals sign is compared.

Anything else (a thread callout, a gauge, a note, an angle) is not read as a value. Such a
dimension is not verified, never differing: an unknown word after a number is enough to stop
the comparison.

### Not verified yet

- Angular and ordinate dimensions.
- Dimensions inside a block or a paper-space layout: import reads model space only, so their
  geometry is not there to measure.
- Dimensions exploded into plain lines and text are not dimension entities and are not seen.
- A view drawn to a scale its dimension style does not state: its typed values differ from the
  geometry by one ratio and are each reported as differing.

## What a result means

`DimensionCheckResult` counts `Verified`, `Differing` and `NotVerified`. A drawing is clear only
when at least one dimension was verified and none differs. No dimensions, or none verified,
means nothing was checked, and the summary says so in words (`DimensionCheckText.Summary`).

## Where it shows (WinForms)

- The file's row in the converter's list turns light red when any of its dimensions differs,
  and its second line starts with the count (`2 dimensions differ`), so color is not the only
  cue.
- **Check Dims...** in the bottom bar opens the **Dimension Check** window beside the view. It
  turns red and reads `Check Dims (N)` for a file with N differing dimensions.
- The window lists every dimension: what the drawing says, what the geometry measures and the
  status, differing ones first and in red, then the ones not verified, then the matches.
  Selecting a row draws what was measured over the view: the two points and the line between
  them, or a curve's center and the point on it.
- **Accept** asks before adding drawings with differing dimensions, naming each. It asks every
  time; the answer is never remembered. Cancel never asks.
- The parts **Separate** makes each keep the whole file's findings, since each records the same
  file. Split pieces and drawings reopened from a nest have none: the findings come from the
  source file while it is in the converter and are not stored in the drawing or the `.nest`.

The Avalonia desktop does not show the check yet. `DimensionCheckText` holds the wording both
will use.
