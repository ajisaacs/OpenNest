# Dimensions

A drawing can carry dimensions, shown in the CAD Converter:

- Overall dimensions: the part's size along X and along Y. In the **Dimensions** panel,
  **+ Overall** adds whichever of the two is missing, below and to the right of
  the part. Drag a dimension line to move it, across the part to its other side if wanted.
- Radius and diameter dimensions on circles and arcs. Select one or more circles or arcs,
  right-click and choose **Add Radius Dimension** or **Add Diameter Dimension**. Each curve
  gets at most one of each. Drag the leader to swing the label around the curve and move it
  in or out; a radius on an arc stays on the arc's sweep.
- Dimensions added by clicking: the bottom bar's **Dimension** button starts a mode with the
  [plate Dimension tool](#plate-dimension-tool)'s pick rules (`DimensionPicker`, shared by both)
  over the entities that are cut or etched. A line then empty space gives its length, a second
  line or a point the distance, a circle its diameter and an arc its radius, or its distance from
  a line clicked next. The mode stays on
  until the button or Escape ends it (Escape drops a pick in progress first); the next step is
  written in the view's top left corner. Dimensioning the same thing again moves its dimension.

Pressing a dimension selects it. **Remove** in the Dimensions panel deletes the selected
dimension, and so does Delete: always while dimensioning, otherwise when no entity is selected.

These are OpenNest's own dimensions. The ones a customer's file carries are read separately,
[shown as the file draws them](#the-files-own-dimensions) and compared with its geometry; see
[dimension check](dimension-check.md).

## Contract

Dimensions are annotations. They never affect the program, nesting, cut time or posts, and
they do not appear on plates, in the nest report or in DXF export (the plate view's own
[Dimension tool](#plate-dimension-tool) measures plates without storing anything). Part
printouts draw the saved radius, diameter, length and distance dimensions (see
[part printouts](nest-reports.md#part-printouts)).

- `Drawing.Dimensions` stores only placement, so a value cannot go stale:
  - Overall: the kind and the signed offset from the part's extents. Positive is above
    (horizontal) or right (vertical).
  - Radius and diameter: the kind, the measured curve's entity ID, the leader angle from the
    curve's center (radians) and the signed offset from the curve to the label along the
    leader, positive outside.
  - Aligned (a length or distance): the kind, the line's entity ID, what it is measured to
    (`DimensionAnchor`) and that entity's ID, the signed offset of the dimension line from the
    measured points, and where along it a value moved past an end sits.
  - Zero is never a valid offset, except for an aligned dimension.
- `DimensionBuilder` (`src/OpenNest.Core/Dimensions`) measures overall dimensions from the
  entities as they will be cut: visible, with roles, breakoffs and tabbed cutouts applied, as
  the Program tab builds them. `FileListItem.Bounds` is not used because it includes hidden
  layers.
- Marks do not count toward overall dimensions: anything `ScribeLayerRepair.IsMarkLayer`
  matches (scribe, etch and engrave, by layer name) and anything `SpecialLayers.IsMaterial`
  rejects (rapids, break cuts). `IsMaterial` compares layer objects, so it alone would count
  source marks on their own layers. Tabs and a breakoff's scrap count: both are material of
  the part as cut.
- Radius, diameter and aligned dimensions find what they measure by ID among the visible
  entities with roles applied,
  before breakoffs and tabbed cutouts, which split an entity into new pieces. A cut or etched
  one can be dimensioned; an excluded, hidden or display-only one is not shown. Adding one
  to a display-only curve explains that it must be set to Cut or Etch first. An arc that is
  a full circle is measured as a circle.
- New radius and diameter labels sit outside the curve by half its radius, or a twentieth of
  the part's larger size when that is more. On a circle the radius leader points up and right
  and the diameter leader up and left, so the two do not overlap; on an arc both point
  through the middle of its sweep. Dragging keeps the label a few pixels clear of both the
  curve and the center; a curve too small for that keeps the label outside.
- A dimension with nothing to measure, a part with no size along its axis, or a curve that
  is gone or no longer cut is listed as not shown and keeps its placement until the geometry
  returns.
- Values show three decimals with no unit, in the drawing's units; radius labels are drawn
  with an `R` prefix and diameter labels with `Ø`.
- Split pieces start with no dimensions, like breakoffs and tabbed cutouts.

## The file's own dimensions

A DXF or DWG keeps a drawing of each of its dimensions in a block: the lines, arrowheads and
value as CAD last drew them. `DxfDimensionDrawings.Read` (IO) reads that drawing and the CAD
Converter's view shows it (`FileListItem.FileDimensions`, `EntityView.FileDimensions`) in the
color of its [dimension check](dimension-check.md#where-it-shows-winforms) result, found by the
dimension's handle: light blue, red, orange or gray, never the green of the dimensions above. Nothing is laid out
again, so a dimension looks as it does in CAD, typed text included.

- They are a picture: not in the item's entities, `Drawing.Dimensions`, the program or the
  `.nest`, and they cannot be picked, moved or removed. A drawing reopened from a nest has none.
- The dimensions of the block import reads are shown, those of other layouts and blocks are not.
  One that is invisible, on a layer that is off or frozen, drawn from behind, or that the file
  keeps no drawing of is left out, and so is any suppressed line in its block. As in CAD, what the block draws on layer `0` follows
  the dimension's layer.
- Arrowheads kept as blocks are placed by their insert. A copied dimension is moved by its
  insertion point. Hatches are not drawn.
- `DrawingText.FromMText` turns the value's formatting codes into the text CAD shows, a stacked
  fraction as `11 5/8` and a stacked tolerance as `+.010 -.004`. The converter reads the file's
  notes with it too, and single-line texts with `DrawingText.FromText`, where a backslash is
  only a backslash. A code it does not know stays in the text, so no words are lost.
- `CadText.Lines` and `CadText.LineSpacing` place a text's lines wherever it is drawn, clicked or
  engraved (`TextEngraving`): each starts five thirds of the text height below the last, as in CAD.
- **Separate** gives each dimension to the part its first measured point is on. Zoom to fit
  takes them into view.

## Plate Dimension tool

**Tools > Dimension** (or the toolbar's **Dimension** button) on the plate view measures the
plate shown, without storing anything. The shared logic is `DimensionTool`
(`OpenNest.Desktop/Interaction`), which picks with `DimensionPicker`. WinForms draws it with
the converter's `DimensionPainter`
(`ActionDimension`); Avalonia's `PlateCanvas` draws the same layouts with Skia. Both use the
colors in `PlateDimensionColors` (placed blue, preview and selected orange, each value on a white box
outlined in its color, readable on the light sheet and the gray background) and the value size
in `PlateDimensionText` (Tools > Options > Dimension text size, user setting
`DimensionTextSize` in points, 6–24, default 11; the converter keeps its 9 pt), and take the
toolkit-neutral drawing rules (value turn, extension
line gap and overshoot, radial label reach) from `DimensionGeometry`
(`OpenNest.Desktop/Rendering`).

- Temporary: dimensions live only in the tool. They are never written to `Drawing.Dimensions`,
  the `.nest`, reports, posts or DXF, and the tool never edits the plate or the undo history. Ending
  the tool (Escape when no pick is in progress, or another tool), showing another plate, or
  any change to the plate's parts or cut-offs (a part added, removed, replaced, moved,
  rotated or reordered, or a cut-off rebuilt) clears them; the geometry is reread at the next
  pointer move.
- Selection: in WinForms the selection is kept while the tool runs and is back when it ends
  (`KeepsSelection`, like Zoom Window). In Avalonia, starting the tool clears the selection.
- WinForms: like Measure Area, the tool gets no pointer input while Auto Nest runs.
- Pickable geometry (`DimensionTargets`): part cut and etch entities, the plate's edges and
  cut-off strokes. An outlined sheet offers its real outline edges, not its bounding box. The
  tool rereads its targets when it next needs them, so plate edits made while it was paused
  (another tool used, then Escape back to it) are picked up. Leads, rapids, tabs and clamp
  zones are never picked. Applying lead-ins moves a part's contours to the `Display` layer; they
  stay pickable, and an edge its lead-in splits is picked, and measured, as one.
  Lines, arcs and circles are picked within 6 pixels; snap points
  (line ends and middles, circle and arc centers and, once a line is picked, the points where
  a circle or arc runs parallel to it) within 8 pixels and win over a line.
- Pick rules: the first pick is a line, arc or circle. After a line, empty space places its
  length (`DimensionKind.Aligned`), a second line measures between them and a snap point
  measures its perpendicular distance from the line extended. Elsewhere on a circle or arc,
  the pointer takes the nearest of its center and tangent points
  (`LinearMeasure.TangentPoints`; an arc has only those on its sweep). A point on the line
  extended measures nothing and is passed over. Parallel lines give their
  separation; non-parallel lines the shortest gap between the segments. Lines that cross, touch
  or lie on one line are refused with the reason in the status bar; for lines that touch it
  reads "the lines meet: click a line that does not touch it, or empty space for its length".
  A circle or full-circle arc gives a
  diameter, a partial arc a radius kept on its sweep, laid out by `DimensionBuilder` as in the
  converter. Clicking a line instead of placing it measures the line's distance from the
  curve's center, or from the tangent point within 8 pixels of where the curve was clicked
  when its radius is at least 24 pixels; it is stored like the same distance picked line
  first. A line through that point is passed over.
- Placed dimensions: with no pick in progress, pressing one by its value or its line (within 6
  pixels, unless other geometry is nearer) selects it and dragging moves it without a jump;
  the measured geometry stays the same. Delete removes the selected one and never the plate's
  parts, also on a read-only plate in WinForms. The selected and hovered ones are drawn
  orange. Escape during a drag puts the dimension back; a selection alone does not make the
  tool busy. Each desktop supplies the drawn size of a value (`DimensionTool.MeasureLabel`).
- An aligned value is centered between its extension lines, or sits at the pointer when that is
  past either of them (`DimensionLayout.OutsideLabel`), so it can be moved out of a gap too
  narrow for it. Outside, the arrows point in from outside and the dimension line runs out to
  the value, which is kept clear of the arrow at any zoom (`DimensionGeometry.Linear`, shared by
  both desktops). That run is picked like the rest of the line.
- Aligned values are drawn turned to the dimension line and never upside down; a vertical one
  reads bottom to top like a vertical overall dimension, in both desktops. An extension line
  starts a 6-pixel gap short of the measured point and runs 5 pixels past the dimension line;
  when the dimension line is within the gap of the point, none is drawn. Ctrl+Z removes the
  last placed dimension before the nest's Undo (Avalonia routes the key to the tool first);
  Escape cancels a pick or drag in progress first.

## Hole table

**Holes...** in the CAD Converter's bottom bar opens a small Hole Table window beside the
view. It lists the drawing's round and keyed holes by diameter, smallest first, with the
quantity of each and a color swatch. While it is open, every hole on the view is drawn in its size's color
with a heavier line; closing the window restores the normal colors. The table follows the
selected file and updates when entities are cut, etched, set to display, excluded or
simplified.

- A round hole is a cut circle, or a closed contour made only of arcs on one center and
  radius, that lies inside another cut contour. The outline of a round part is not a hole.
- A keyed hole is a closed contour around its center with at least 270 degrees of arc on one
  center and radius, and anything else for the rest: a keyway, a flat. It must also lie inside
  another cut contour. It takes the arc's diameter and its own row, marked `keyed`, after
  round holes of that diameter.
- Slots, curved slots and other shapes are not listed.
- Holes are read from the entities as they will be cut (visible, with roles applied), before
  breakoffs and tabbed cutouts. Etched, display-only, excluded and hidden circles are not
  listed.
- Diameters are rounded to four decimals, in the drawing's units; holes that agree to four
  decimals share a row. `HoleTable` (`src/OpenNest.Core/Dimensions`) builds the rows.
- The table is a view only: it stores nothing in the drawing and never affects the program,
  except through **Etch Drill Marks** below.

### Holes too small to cut

A laser cannot cut a clean hole whose diameter is under the material thickness. The converter
takes the nest's thickness (`CadConverterForm.MaterialThickness`, from `Nest.Thickness`, in
drawing units; zero means unknown and flags nothing), and the Hole Table's **Thickness** box
edits it for the session.

- Rows whose diameter is under the thickness (`DrillMarks.IsTooSmall`, `Tolerance.Epsilon`
  below it) are drawn red and bold; a hole equal to the thickness is not flagged. Keyed rows
  are flagged too.
- When the thickness is known and the shown drawing has holes under it, the bottom bar's
  **Holes...** button turns red and reads `Holes (N)`, N being how many such holes there are,
  with a tooltip saying why, whether or not the table is open.
- **Etch Drill Marks** (enabled when a round flagged hole exists) calls `DrillMarks.Apply`:
  each flagged round hole's entities are set to Display (shown, never cut) and a cross as wide
  as the hole, one line along X and one along Y, is added on the center as etch (the drawing's
  own `ETCH` layer when it has one, tagged `DrillMark`). Keyed holes are left alone: a drill
  cannot make their key. The crosses are ordinary etch entities from then on, and are saved and
  posted like any other mark; right-click a hole and choose **Cut** to cut it again (exclude the
  cross yourself).

File format: see [drawing dimensions](nest-file-format.md#drawing-dimensions).
