# Etch marks

Etch (scribe) marks are drawn on the surface, never cut through: part numbers, labels, bend
dashes. They are not material, so they never count toward area, utilization, support, cut length
or material-overlap diagnostics. They are still part of the part's footprint wherever they lie
outside it.

## Import

- DXF and SVG imports keep geometry on `ETCH` and `SCRIBE` layers (any case) as etch, and
  `ENGRAVE` as before. In a Boxes.py SVG, green and cyan strokes (its etching and deep etching)
  import on `ETCH` too, whatever their group; see [SVG import](svg-import-export.md). Text objects (`TEXT`, `MTEXT`) and block inserts are not imported: explode
  labels into lines, arcs or polylines first.
- Marks are added after every other entity, so the cut geometry keeps the entity IDs it had when
  imports dropped marks.
- A bend's etch is regenerated from the bend, so a file's own straight mark lying on a detected
  bend line (within 0.001) is dropped; OpenNest's split-DXF export writes those. With bend
  detection off, every mark is kept.
- Bend repair (`CadImportOptions.BendRepair`) handles marks as it always has.

## Room on the sheet

A label etched beside its part, on what becomes the skeleton, is ruined if another part is cut
through it. `NestingMaterial.ForNesting` therefore returns the part's footprint
(`MarkClearance`):

- Each mark stroke lying wholly off the part (no point inside it or within 0.001 of it, no
  segment crossing it) is thickened to `MarkClearance.HalfWidth` (0.01) either side, joined to
  the perimeter by the shortest bridge, one stroke wide, and merged into one outline; holes the
  strokes enclose are filled.
- A stroke that touches or crosses the part is a mark on its surface and claims nothing, even
  where it runs past the edge: PEP bend ticks can end a hair past the material, and such a part
  must still sit flush to the sheet edge. Labels are drawn apart from the part.
- The outline is clipped to the convex hull of the perimeter and the marks, so it never passes
  the program's bounding box at any rotation and is the same in every frame. The perimeter is
  flattened inside its arcs (0.0001), and the work runs at 1e-6, so a footprint computed in a
  part's rotated frame agrees with one turned from its drawing frame well inside the spacing
  slack.
- Parts without a detached mark keep their material exactly as before, the same entities in
  the same order, so their nesting does not change.
- Part spacing is kept from the footprint, so other parts stay a spacing away from a label.

Every nesting, fill, overlap and spacing path reads this footprint: whole-job geometry
(`JobPartGeometry`) and the runner's validation, `NestLayoutCheck`, `Part.Intersects`,
`PartOverlapChecker`, fill boundaries (`PartBoundary`), best-fit pairs and the outline heuristics
(rotation, classification, Rectangles bounds) through `NestingMaterial.WithMarkClearance`, and the
pre-post spacing review.

What keeps the real edges (`NestingMaterial.ForNestingWithoutMarks`): support and center of
gravity, common-line edges and spans, common-line pairing and cut length. Auto Nest never pairs a
part whose marks claim room on common lines; a manual common-line join of such a part is the
user's call. `NestLayoutCheck`'s work-area and clamp checks use the footprint.

When the drawing is built, an etch contour is never chosen as the perimeter, however large (an
etch frame round the part). Irregular sheet outlines read from a file ignore etch layers.

Stray etch anywhere in a part's file (a title block, another part's label) is bridged into that
part's footprint: delete it before import.

Not covered: automatic and manual cut-offs and remnant shapes read material only, so a cut-off
can cross a label on the skeleton. Marks inside a part's hole are treated as inside the part.

## Output

Marks are emitted as scribe moves. The CI Fiber post omits wholly scribe contours by default
(**Leave out etch marks**), because its etch macros are unconfirmed, so a label is etched there only
when that setting is off; see [CI Fiber](cincinnati-ci-fiber-post-output.md#etch-marks).
