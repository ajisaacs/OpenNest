# Extracting the part from a full drawing

Customers send full drawings: a border, a title block, tables, an edge view and details beside
the view that is the part. Import still makes one item of everything in the block it reads.
The CAD Converter shows the file on its **Drawing** tab, never changed, and makes the part on its
**Part** tab from the view picked there.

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
one block that could be the part was left out. Pick it on the Drawing tab of the CAD
Converter.` Every front end shows it where it shows the layout warning above; a library import,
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
- **Repeated arcs.** CAD draws the rounded corners of a chamfered edge once for each face. Import
  keeps one of the arcs of a layer and color that are the same from end to end
  (`GeometryOptimizer.RemoveRepeatedArcs`), after ids are given so the rest keep theirs: with both
  in it, an outline did not close and the part could not be picked. The chamfer's inner line is
  inside the view, and is [left out](#lines-inside-that-close-nothing) unless it closes.
  A circle of no size, left where a sketch had a point, is dropped too: it would only pierce.
- **Extended corners.** CAD often carries the edges of a rounded corner on to the sharp corner they
  would meet in, to have a point to dimension from. Joined to its edge, such an extension took the
  outline through the sharp corner and left the arc out. `CornerExtensions` finds them before lines
  are joined, and import leaves them out, in blocks too, without changing the ids of the rest. Only
  this exact shape counts: from each end of an arc a line runs on, tangent to the arc and in
  line with an edge of the arc's layer that ends there, and the two meet where no other line ends.
  `RawEntities` keeps them, as dimensions measure to the sharp corner. An edge drawn whole to the
  corner, past the arc, is kept: nothing in the file says which of the two is the part's, and the
  user [chooses](#corners-drawn-both-ways).
- **Where an outline runs.** Lines are joined end to end in the order of the file. Where others
  are joined to an outline, such as the inner line of a chamfer and its miters, that can end up on
  them, so `OuterBoundary` follows the outside of them all instead:
  - Lines are first cut where others end on them and each stretch is kept once, since a side can
    be drawn whole and in pieces. Lines leading nowhere are left out.
  - Outlines that share only a corner, or that a line joins, are separate views.
  - An outline is made of whole lines of the file, so that the part can hold them.

  A part a little too small is worse than none, and one found before should stay found. So the
  order of the file still decides when:
  - only part of a line is on the outside, or lines cross it without ending there;
  - the part's own edge may have a gap or be missing, and what was found follow the inner line of
    its chamfer there: a loose line runs along outside of it, or leads on from both ends of one of
    its sides the same way, or it goes in from a corner, along a line that goes on inside from both
    of its ends, and out again. A part with a shallow notch and lines inside from its corners looks
    the same and is missed too;
  - the order of the file gives an outline of a tenth of the area or more, a third of it or more
    but not all on the outside. Lines projected from a part to its next view, or its
    dimensions drawn as lines, enclose more than the part;
  - more than 3,000 lines are joined.

  Known limits: where the order of the file gives nothing, joined views are offered as one. A
  chamfered part can still be offered a little too small where its round end is missing, where a
  straight side is missing and only some edges are chamfered, or where a side less than twice as
  long as the chamfer is wide has a gap. A frame with slots in it can be taken for a border.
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
lie far from the part. A radius whose point on the arc is 0,0 counts by its center alone:
SolidWorks saves one so when its leader was redrawn by hand, and 0,0 is often the corner of the
border, which would then look dimensioned and be offered as the part.

The proposal is a first guess. On a sample of customer drawings it was the part in about two of
three; it misses when the face view is not a closed outline (a view shortened with break lines)
and can pick an edge view or a detail. An open view is never a candidate, so such a part has to
be cleaned up by hand.

## In the CAD Converter (WinForms)

`FileListItem` is the part. Its `Source` (`DrawingSource`) is the file: a copy of everything
import read, taken before anything is done to the item, block inserts included. The two share no
entity, layer or bend, so nothing done to a part changes the drawing, and a part can always be
made again.

- **Drawing** shows the source at its drawn size, in a view that selects nothing and has no
  menus. The views are searched once a file, in the background; the search turns lines around as
  it joins them, so two at once would damage them. The proposal and what it holds
  are colored and labeled **Part**, the rest gray; clicking an entity of another view picks that
  one.
- **Use This Part** (`DrawingSource.MakePart`) replaces what the item holds with copies of what
  the view holds, from the drawing and its block inserts alike: entities, the bends with any
  stretch in the view (the middle can lie over a notch and the ends past the edges), the texts in
  it and those bends' notes, and the file's dimensions on it. What a block insert draws over the
  drawing's own cuts is sorted out first ([below](#block-inserts-drawn-over-the-part)). Name,
  quantity and customer stay. The part is then brought to full size
  ([automatic scaling](scale-and-flip.md#automatic-scaling)) and **Part** is shown.
- With no view picked the item holds the whole drawing, without its block inserts, and
  **Accept** takes that. Layer filters and Exclude work on it, for a part that cannot be picked.
- A file opens on **Drawing** when a view is proposed, it differs from what import made (the
  drawing holds something outside it, or a block insert adds to it, such as a hole), and
  the part was neither picked nor changed. Any other opens on **Part**. A tab chosen while the
  search ran is kept, and so is **Program**, for going through several files' programs.
- Picking again after the part was changed (`FileListItem.IsPartEdited`) asks first. Filters,
  roles, exclusions, features, a flip, another scale or units, and added, removed or edited bends
  and entities all count; edits on the **Program** tab do too.
- The parts **Separate** makes share their source and open on **Part**. Split pieces and drawings
  opened from a nest have no source and no **Drawing** tab.

### Lines inside that close nothing

Fold lines, hidden edges, crosses and a chamfer's inner line are inside the view, on layers that
cut. Cut with the part they leave its outline open, and Plan Cutting refuses it. `OpenLines` (Core)
finds them (`PickedGeometry.OpenLines`), and **Use This Part** puts them on the part excluded:
gray, with how many under the drawing list, and **Include** brings one back. They are gray on
**Drawing** too, and the hint there counts them. The item remembers them in `LeftOutIds`; leaving
them out does not count as a change to the part.

A hole lost is worse than a line too many, which only leaves the part refused as before. So lines
that are joined to each other are left out together or not at all, and all stay when some of them:

- close, also where one ends along another, or where lines that stay clear of the outline cross,
  and on the outline too;
- go from the outline and back to it some way around, straight across being less than 0.95 of
  the way: a notch whose edge is drawn on through it;
- nearly close: ends within 2% of the shorter line of each other count as joined, and what is left
  of an opening without one side comes back to nearer its start than 0.68 of the way it went. A
  right angle does not.

Nothing at all is left out when something that closes takes up more than a third of the part both
ways. It can be a real opening, but also a chamfer's inner line or the fold lines around a pan's
base, which would be cut as a hole the size of the part. Any other open line shows that by leaving
the part refused. Nor is anything left out of more than 3,000 lines, or when those clear of the
outline have more than 20,000 crossings, which would take from seconds to minutes.

These tell a line from an opening:

- Fold lines run from edge to edge and can cross into a rectangle. What closes only by such
  crossings with lines that end on the outline is no opening. Neither is a loop of lines with every
  corner on the outline, which would cut the part in pieces: a pan's fold lines meet at its corner
  notches.
- A chamfer's inner line with a gap runs beside the outline: along 80% of the part both ways, as
  far from it all along (within a tenth) and no further than 3% of the part's smaller side. All
  arcs, it is the bore of a thin ring.
- Part of a circle around the middle of a hole, up to 1.4 times its size or down to that much
  smaller, is its thread.

Lines a bend was read from are not cut anyway and are not counted, and break cuts are open on
purpose. A bend line import did not know is left out with the rest; **Add Bend Line** takes it
as it is, gray. It stays excluded under the bend, so removing the bend does not cut it.

Known limits:

- A real slit, cut in from an edge or alone, is left out until it is included, and so are the cuts
  between parts on a drawing of a sheet to shear.
- So is an opening drawn with larger defects, such as every corner missing or both ends of a slot,
  a notch so long and shallow that it looks like a chamfer's line, one with a fold line joined to
  its corner, and the opening of a thin frame of straight sides when it has a gap.
- A closed inner line is cut as an opening when no other line inside is open, as is one that takes
  up less than a third of the part, such as the outer circle of a countersink.
- A drawing whose view is the whole file opens on **Part** with all its lines, unless **Use This
  Part** is clicked.

### Corners drawn both ways

Where edges run past an arc to the sharp corner, the outline is the sharp one. **Use This Part**
puts the arc on the part too, excluded, also where the corner goes in and the arc is outside the
outline (`PickedGeometry`). Right-clicking an arc on **Part** offers **Use Rounded Corner** when two
edges reach it and at least one runs on toward the corner its tangents meet in, and **Use Sharp
Corner** when two edges end at it. `CornerChange` (Core) works out both:

- Rounded ends the edges at the arc, excludes lines that lie between it and the corner, and
  cuts the arc, whatever its role was. A corner is not offered when an edge runs on
  beyond it or stops short of it, at a smaller arc.
- Sharp carries the edges on to the corner and excludes the arc.
- Edges within 0.001 of the tangent count, looser than import, which changes things unasked.
- The edges are replaced by copies with the same ids, in what Simplify starts from as well. A
  corner whose edges hold a breakoff or a tabbed cutout is refused, as tabs are placed by distance
  along them. An arc Simplify made is not made sharp, as Simplify would put it back.

### Block inserts drawn over the part

An insert on the part is a real hole or slot, a second copy of something the drawing cuts, or
hardware: a weld nut, a stud or a hole's symbol. Cut as well, the last two would ruin the part, so
`PickedGeometry` (Core) leaves them out:

- **Symbols**: a closed outline of an insert drawn around the middle of one of the drawing's own
  round holes, from the hole's size up to five times that, and any smaller one the insert draws in
  the same hole. When the insert closes no other outline, its open lines go too, where all that is
  joined together lies within that reach. The drawing's hole is the one cut. These stay gray on
  **Drawing**, and the hint under it says so.
- **Copies**: an open line or arc that others run along from end to end within 0.0005, in one piece
  or several, and a closed outline that the drawing's own closed outlines repeat all of. That
  allows for a turned insert in a file rounded to four places; tiny features get less.

Losing a real cut is worse than cutting twice, so in doubt an insert's geometry is kept:

- An insert's closed outline goes whole or stays whole. Where it stays, loose drawn copies of its
  sides go instead; a side shared with another outline is cut twice.
- An insert that draws the part's own edge draws the part again, not hardware, so what else it
  holds is kept.
- An outline smaller than the hole, with nothing larger beside it, may be a bore inside a drawn
  chamfer or bolt circle. A larger one than five times is taken for an opening with its center
  marked. A circle other circles sit on is a bolt circle, and the part's own edge is no hole.
- A mark and a cut of one shape are both kept. A bend's line, which is not cut, replaces nothing
  that closes.

`DimensionCheckResult.On` restricts the [dimension check](dimension-check.md) to the picked view:
a dimension counts when what it measures is on the view's own geometry, by the rules it was
measured with, so a detail drawn in a notch of the part does not. So does a length from the part to
a point within its bounds, such as the sharp corner of a fillet, one between two such points that
no other closed outline has, and one that could not be measured with its points within the bounds.
A wrong value among these stays flagged, but none of them can tell the part's scale alone.

## Limits

- Only the block import reads is searched: model space, or the one layout read in its place,
  with the part-like inserts placed directly in it. An insert inside a block, a mirrored or
  stretched insert and a block holding text are not read.
- Only the CAD Converter brings a block in. Every other import (BOM, library, console, MCP)
  leaves it out and passes on the warning.
- A drawing of many small blocks, such as a wiring diagram's symbols, is offered one of them.
- Accept does not ask about a file whose part was never picked.
- Avalonia does not offer it yet.
