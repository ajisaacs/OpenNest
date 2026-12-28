# Extracting the part from a full drawing

Customers send full drawings: a border, a title block, tables, an edge view and details beside
the view that is the part. Import still makes one item of everything in the block it reads.
The CAD Converter offers to keep one view and set the rest aside.

## Which block is read

Import reads model space. Some drawings are drawn entirely in a paper-space layout and leave
model space empty; for those `DxfDrawingSpace.Find` (IO) reads the layout instead, and every
reader of a DXF or DWG (geometry, bends, dimensions) goes through it.

- Model space is empty when it holds no line, arc, circle, polyline, ellipse or spline on any
  layer, and no block insert. Anything else there, and model space is read as always.
- The layout read is the paper-space block with the most such geometry; of two alike, the
  first in the file. A layout holding only text, dimensions or its sheet viewport is not a
  drawing.
- A layout with a viewport onto model space is never read: the file is left as it imports
  from model space, usually empty.
- `CadImportResult.Layout` names the layout (null for model space), and the import's warnings
  say so: `Read from the layout "Sheet1": model space is empty.`
- A layout is a whole sheet (border, title block, views) and may not be the part, so every
  front end shows that warning beside the file: the CAD Converter in its import warnings; the
  console as `Warning: <file>: ...`; MCP's `import_drawing` and `add_library_drawing` on a
  `Warning:` line; BOM import after its failed drawings (`Check these drawings:` in the
  dialog, `Drawings to check` from `import_bom`); Import BOM to a set in the drawing's Note
  column; Import Files to Library before the row's status; `NestRunner` in
  `NestResponse.ImportWarnings`. Headless callers get the warnings from the
  `CadImporter.ImportDrawing` overload that hands them back. The drawing is imported all the
  same.
- A sheet outline is never read from a layout: `CadImporter.ImportSheetOutline` (Edit Plate's
  Outline button, the console's `--outline`, MCP's `set_plate_outline`) refuses the file and
  names the layout, as a drawing border would become the sheet and its views the obstacles.

## Parts kept in block inserts

Import leaves block inserts out: on a customer drawing most are notes, symbols, tables and
title blocks. Some drawings keep the part itself in one, so `DxfBlockParts` (IO) reads the
inserts that could be a part and hands them over beside the drawing, in
`CadImportResult.BlockParts`, one `BlockPart` an insert with its geometry placed where the
insert puts it. The drawing's own entities, their order and their ids do not depend on its
blocks; block entities are numbered after them.

An insert is read only when all of these hold:

- It sits directly in the block import reads. Inserts inside a block are not followed.
- It is visible, on a layer that is on and not frozen.
- It is a plain copy: one scale for X and Y, greater than zero, lying flat, not an array and
  carrying no attributes. A stretched or mirrored copy would need its arcs redrawn.
- Its block holds nothing but lines, arcs, circles, polylines, ellipses and splines. Text, an
  attribute, a dimension, a hatch or an insert makes it a note, a table or a title block.
- That geometry closes at least one outline that cuts (`EntityRoles.CanOutline` and
  `DrawingViews.ClosesAnOutline`, the rules the view finder uses). What a block draws on
  layer `0` is on its insert's layer, as in CAD, so a block inserted on `ETCH` is a mark
  and not a part.

What a block draws on the `BEND`, `ETCH` and `SCRIBE` layers is dropped, as default import
drops it from the drawing, and no bend is detected inside a block: a part brought in from a
block has no bend lines.

When the drawing's own geometry closes no outline and such inserts exist, the part can only
be in them, and the import's warnings say so: `The drawing has no closed outline of its own;
one block that could be the part was left out. Extract Part in the CAD Converter brings it
in.` Every front end shows it where it shows the layout warning above; a library import,
which gets no part from such a file, shows it after `the file has no cut geometry`. A drawing
with an outline of its own gets no warning: its blocks are usually a symbol or a border.

## Finding the views

`DrawingViews.Find` (Core) takes the item's outlines, as `PartBodies.Find` does (shown entities
that cut, on material layers), the points the file's dimensions measure from
(`SourceDimension.ModelPoints`), where its texts sit, bend notes left out, and the outlines of
the block inserts not yet brought in, one list an insert.

- **One insert, one hand.** An insert's lines close outlines only among themselves, never
  with the drawing's lines or another insert's: a border's lines and a table block's would
  otherwise close a rectangle around a part.
- **Frames.** A rectangle at least half the sheet's extents is a border when dimensions measure
  something inside it, none starts on its edge, and one of these holds:
  - It has a title block: five or more texts in one corner, a third of each side.
  - It holds two or more closed outlines, and one of them has an outline of its own inside (a
    view with a hole) or is a block insert whose edge a dimension measures (a plate's holes can
    be block inserts too, but a hole is measured to its center).

  A rectangular plate with holes looks like a border, and these are what tell them apart: a
  plate carries a text or two at most, its holes hold nothing, and its dimensions usually start
  on its edge. The sheet is what the drawing itself draws when it draws any outline, so a block
  left beside the sheet does not make its border look small. Without dimensions nothing is a
  frame. A double border is two frames. A sheet with neither a title block nor such a view keeps
  its border as one large view, so nothing is offered; text inside a block insert is not read.
- **Views.** Every other closed outline that no outline from the same source (the drawing,
  or one insert) holds is a candidate view, largest first. That includes title-block cells,
  tables, logos and edge views: the finder does not know what a view shows. A block's
  outline never hides a view of the drawing's, so a border kept in a block does not swallow
  the views inside it.
- **The proposal.** The largest view a dimension measures (a dimension point on or inside its
  bounds, with 0.2% of its larger side to spare). Dimension count is not used: a formed part's
  edge view often carries more dimensions than its face. A view the drawing itself draws is
  proposed before one a block draws, whatever their sizes: a block is more often a border or
  a symbol than the part. With no dimension on any view, nothing is proposed, unless the
  drawing draws no view of its own: then the largest block view is.
- **What a view holds.** Its outline and every entity inside it: holes, bend lines, marks and
  any other line drawn there, such as a centerline. An entity is judged by one point (a
  line's midpoint, an arc's midpoint, a circle's center), so a line that runs out of the view,
  such as a leader, stays only when its midpoint is inside.

`ModelPoints` leaves out dimensions in a block or a layout import did not read, whose
coordinates are their own, angles, whose points are not read, and ordinates, whose datum can
lie far from the part.

The proposal is a first guess. On a sample of customer drawings it was the part in about two of
three; it misses when the face view is not a closed outline (a view shortened with break lines)
and can pick an edge view or a detail. An open view is never a candidate, so such a part has to
be cleaned up by hand.

## In the CAD Converter (WinForms)

- A file whose geometry is all in block inserts is listed with an empty preview.
- **Extract Part** shows on the bottom bar when a view is proposed and the item shows
  something outside it, or the file has block inserts not yet brought in. A bare flat
  pattern with no such insert shows no button.
- Clicking it previews the proposal: the view and what it holds in color, labeled **Part**, the
  rest gray. The block inserts are drawn too, though they are not in the item. Nothing in
  the item changes.
- Clicking an entity of another view makes that view the part.
- **Keep Part** first adds to the item every block insert that draws something of the view
  (the view itself, or a hole a block draws inside it), after the item's own entities. The
  other inserts are dropped, as import dropped them. It then excludes every shown entity
  outside the view, the same exclusion the entity menu makes: nothing is deleted, and the
  excluded entities can be included again. Entities a layer filter hides are left alone, and
  bends detected outside the view are not removed. **Cancel** or Escape leaves the item as it was, its
  block inserts still to be offered.
- Changing a filter, simplifying or switching items ends the preview and changes nothing.

The dimension check still lists the whole file's dimensions after a part is kept.

## Limits

- Only the block import reads is searched: model space, or the one layout read in its place,
  with the part-like inserts placed directly in it. An insert inside a block, a mirrored or
  stretched insert and a block holding text are not read.
- Only the CAD Converter brings a block in. Every other import (BOM, library, console, MCP)
  leaves it out and passes on the warning.
- A drawing of many small blocks, such as a wiring diagram's symbols, is offered one of them.
- A view drawn to a scale is extracted at its drawn size; the dimension check flags the scale,
  and [Scale...](scale-and-flip.md) resizes it.
- Avalonia does not offer it yet.
