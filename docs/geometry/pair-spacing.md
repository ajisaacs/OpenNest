# Pair spacing: checks and limits

Best fit builds interlocked pairs by sliding one copy of a part against another until their
spacing outlines touch. This page covers what is checked afterwards, what is not, and how to
measure a pair's gap. The slide itself is described in [directional slides](directional-slides.md).

## Before you cut

Interactive Fill can place a pair whose parts are closer than the part spacing, because a pair is
kept when its parts do not overlap, not when they keep the spacing. Look at what the checks report:

- **View > Overlap Check** flags parts closer than the plate's part spacing
  ([overlap check](visual-overlap-check.md)). **Plate > Arrange > Fix Spacing** opens those gaps
  where there is room ([fix spacing](fix-spacing.md)).
- Auto Nest checks spacing in its result and lists any problems before you choose to keep it
  ([automatic nesting](../automatic-nesting.md)).
- Posting warns about parts closer than the part spacing
  ([pre-post verification](../post-verification.md)).

## Known limits

- **Pairs are not checked for spacing when they are found.** `PairEvaluator` rejects only pairs
  that overlap, and interactive fill and group paths can start from a pair that is too close.
- **Some angled pairs may still be too close.** On one U-shaped part at 0.25 spacing, 49 of 568
  kept pairs measured under the spacing, the worst about 0.206. The slide solver has changed since
  and the part has not been measured again.
- **Saved pairs can be out of date.** Best-fit sets saved in a `.nest` file carry no algorithm
  version, so pairs found by an older release can be reused as they are
  ([when sets are dropped](../nest-file-format.md#saved-best-fit-pairs-cache-only)). Import the
  drawing again to compute them afresh. Existing layouts are never changed.

Next: measure the U-shaped part's angled pairs again on material-only outlines. If any are still too
close, isolate the contact in a regression test. Checking spacing when a pair is kept, and versioning
the saved sets, are separate changes.

## Curved contact

A convex offset corner inside a concave slot touches where the center distance equals the
*difference* of the two radii, not the sum. Of the two points where the slide could meet that
circle, the nearer can lie outside the arc's angular span, so both must be tested.

`NativeUFixture` is the reference case: a U 2.5 wide and 3 tall, with semicircles of radius 1.5
(outer) and 0.875 (inner) centered at (1.5, 1.5). At 0.25 spacing each outline is offset by 0.125,
so a tip corner becomes a 0.125 arc and the slot a 0.75 arc. With the moving corner's center
starting at (5.5, 2), a slide to the left must stop after 4.375. Testing endpoints only gives
4.4146, which leaves the parts about 0.2255 apart instead of 0.25.

## Measuring a gap

- Measure the raw material outlines, flattened finely (chord tolerance 1e-6 in
  `NativeUClearanceTests`, 0.0001 in `CrescentPairSpacingTests`), not the offset outlines or the
  slide solver's own distances.
- Drop entities that are not material (`SpecialLayers.IsMaterial`) before flattening. The opening
  rapid from the program origin otherwise reads as a spur on the outline and reports false
  violations. A crescent-shaped part once appeared to fail for this reason alone.
- The layout check's spacing outline circumscribes arcs by more than its slack, so it confirms
  each pair it flags on the native contours (`NativeContours`) before reporting it.

## Touching parts at zero spacing

Without part spacing, neighbors may share an edge, so the layout check has no gap to measure. Its
outlines are rounded to a 0.0001 grid, and parts that touch exactly with sides off that grid (1/32
sizes, or any odd angle) read there as overlapping. The check therefore judges each pair the
outlines flag on unrounded contours (`NativeContours.Overlaps`, flattened at 0.000005): the pair is
an overlap when either part's boundary runs more than 0.00002 into the other's material, measured
to the nearest boundary, or when the boundaries coincide and one part lies on the other. That limit
is the flattening error of two facing arcs plus the geometry tolerance (0.00001) that slides stop
at. The outlines still choose the pairs, and their overlap test ignores shared areas of up to about
0.00001 square units, so a sharp corner may enter a neighbor deeper than the limit unflagged.

`NestLayoutCheck.Clears`, which engines certify with, reads the outlines alone and stays stricter.
The runner's candidate validation, `PlateFillService.CertifyClear`, `PartOverlapChecker` and the
material-overlap diagnostics test zero spacing by shared area on their own unrounded polygons, so
near the limit they can differ from the layout check either way.

## Tests

```bash
dotnet test tests/OpenNest.Tests/OpenNest.Tests.csproj -c Release \
  --filter 'FullyQualifiedName~CurveContactDistanceTests|FullyQualifiedName~NativeUClearanceTests|FullyQualifiedName~CrescentPairSpacingTests'
```

`CurveContactDistanceTests` covers curve contact, `NativeUClearanceTests` the U's best pair and
fills, and `CrescentPairSpacingTests` a part with two sharp tips. The clearance tests measure
gaps independently of the slide solver.
