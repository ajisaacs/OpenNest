# Scaling and flipping a drawing

The CAD Converter can resize the shown drawing (**Tools > Scale...**) and turn its part over so
it is cut bottom side up (**Tools > Flip**). Both map everything the item holds through one
`DrawingTransform` (`src/OpenNest.Core/Converters`), so nothing is left behind at the old size
or on the old side.

## What moves

The lower-left corner of what is cut stays put when scaling, and a flip is about the vertical
line through its middle, so a part already placed on a plate keeps its place.

| Held by the item | Scale | Flip |
|---|---|---|
| Entities, the Original overlay, block inserts not yet brought in | resized | mirrored left to right |
| Bend lines | resized; angle and radius stay | mirrored; up becomes down and the reverse, in the note too |
| Bend etch | made again, since its marks have a fixed length | made again: only up bends are etched |
| Breakoffs, tabbed cutouts | the same side stays scrap; tabs keep their width | same |
| Dimensions placed in OpenNest | resized | same place on the part |
| The file's texts and dimensions | resized | same place, still reading left to right or upward; a bend note says the other direction |
| Label box | moved; shrinks with the part, never grows | mirrored, still readable |
| Cut pins | same place on the contour | same place on the contour |
| Entity roles, exclusions, filters | unchanged | unchanged |

- Every entity is replaced by a copy with the same ID. Until the converter is accepted, the
  entities of a drawing being edited are still the nest's own, so Cancel must leave them alone.
- Tabs stay where they were on the part, a tab at the end of a joining line at its end. Tabs
  that would run into each other are spaced evenly instead. A breakoff or cutout with no room
  for them even then stops applying, so its line would be cut through, and a message says so.
- Bend etch made again takes the IDs its marks had (`Bend.EtchIds`), so marks excluded or
  given another role stay so, also when a flip took them away and flipping back returns them.
  Accepting a flipped drawing and reopening it forgets marks it does not have.
- A flipped arc swaps its start and end, so it runs the same way round as before; a line keeps
  its ends. Dimensions anchored to an arc's end follow it.
- Edits made on the **Program** tab are lost, after a question, as when separating parts. An
  open Simplify window closes, and an Extract Part or Separate preview ends.

## Scaling and the dimension check

The [dimension check](dimension-check.md) measures a file once, at import. Scaling does not
measure again: `DimensionCheckResult.Moved` compares the same measurements at the new size, so
the tolerances and gaps stay the file's.

- A typed value is compared at full size first, because the drawing was resized to be full size.
  Any number of dimensions may agree; three are needed only to imply a scale nobody stated.
- Otherwise it is compared at the factor the file states, divided by the resizing: a view with a
  factor of 2 is full size once doubled. An untyped value is what CAD measured, so resizing a
  full-size drawing flags it.
- A value that still differs shows what the resized geometry measures.
- A view shortened with break lines stays flagged at any size: scaled until its length agrees,
  the break lines are still in the part.

The Scale dialog offers each scale the check found, the one with the most dimensions chosen.
**Multiply by** takes a decimal or a fraction from 1/10000 to 10000.

**A change of units** (millimeters to inches, or the reverse in a millimeter nest) is not a new
size: `DrawingTransform.ConvertUnits` leaves every result as it was, and the check goes on
reading and measuring in the file's own units. When most of the dimensions are 25.4 times off,
they are in the nest's units and only the geometry is not: converting it is then a resize, and
clears the check.

One scale applies to the whole item. On a full drawing, keep the part first
([Extract Part](extract-part.md)); a detail view at another scale stays flagged either way.

## A flipped part

`Drawing.IsFlipped` says the stored geometry is turned over. It is saved in the nest
(`flipped`), kept by split pieces, separated parts and drawing packages, and shown:

- as a check mark on **Tools > Flip** and in the converter's list (`flipped`);
- on the part printout, as **Cut bottom side up.** above the material band;
- as a warning when a library update brings a revision lying the other way.

Nothing else reads it: nesting, cutting and posts work from the mirrored geometry. Etched marks
other than bend etch end up on the back of the part, reading backward there, so Flip says so
when the drawing has any; it changes none of them.

A mirrored part is another shape to the engines, so to cut some copies each way, add the file
twice under two names and flip one. A drawing whose rotation is limited to a range keeps that
range as it was, not mirrored.

## Limits

- The nest report and printed labels do not mark flipped parts.
- WinForms only: the Avalonia desktop has no CAD Converter yet.
