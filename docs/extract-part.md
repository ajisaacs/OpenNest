# Extracting the part from a full drawing

Customers send full drawings: a border, a title block, tables, an edge view and details beside
the view that is the part. Import still makes one item of everything in model space. The CAD
Converter offers to keep one view and set the rest aside.

## Finding the views

`DrawingViews.Find` (Core) takes the item's outlines, as `PartBodies.Find` does (shown entities
that cut, on material layers), and the points the file's dimensions measure from
(`SourceDimension.ModelPoints`).

- **Frames.** A rectangle at least half the sheet's extents that holds two or more closed
  outlines is a border when both of these hold: one of the outlines inside it has an outline
  of its own inside (a view with a hole), and dimensions measure something inside it while
  none starts on its edge. A rectangular plate with holes looks like a border, and these are
  what tell them apart: its holes hold nothing, and its dimensions usually start on its edge.
  Without dimensions nothing is a frame. A double border is two frames. A sheet whose views
  have no holes keeps its border as one large view, so nothing is offered.
- **Views.** Every other closed outline that no other outline holds is a candidate view, largest
  first. That includes title-block cells, tables, logos and edge views: the finder does not
  know what a view shows.
- **The proposal.** The largest view a dimension measures (a dimension point on or inside its
  bounds, with 0.2% of its larger side to spare). Dimension count is not used: a formed part's
  edge view often carries more dimensions than its face.
- **What a view holds.** Its outline and every entity inside it: holes, bend lines, marks and
  any other line drawn there, such as a centerline. An entity is judged by one point (a
  line's midpoint, an arc's midpoint, a circle's center), so a line that runs out of the view,
  such as a leader, stays only when its midpoint is inside.

`ModelPoints` leaves out dimensions in a block or layout, whose coordinates are their own, and
angles and ordinates, whose points are not read.

The proposal is a first guess. On a sample of customer drawings it was the part in about two of
three; it misses when the face view is not a closed outline (a view shortened with break lines)
and can pick an edge view or a detail. An open view is never a candidate, so such a part has to
be cleaned up by hand.

## In the CAD Converter (WinForms)

- **Extract Part** shows on the bottom bar when a view is proposed and the item shows
  something outside it. A bare flat pattern shows no button.
- Clicking it previews the proposal: the view and what it holds in color, labeled **Part**, the
  rest gray. Nothing in the item changes.
- Clicking an entity of another view makes that view the part.
- **Keep Part** excludes every shown entity outside the view, the same exclusion the entity
  menu makes: nothing is deleted, and the excluded entities can be included again. Entities a
  layer filter hides are left alone, and bends detected outside the view are not removed.
  **Cancel** leaves the item as it was.
- Changing a filter, simplifying or switching items ends the preview and changes nothing.

The dimension check still lists the whole file's dimensions after a part is kept.

## Limits

- Only model-space geometry is searched. Geometry inside block inserts is not imported.
- A view drawn to a scale is extracted at its drawn size; the dimension check flags the scale.
- Avalonia does not offer it yet.
