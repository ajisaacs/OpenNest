# Outline gaps

Plan Cutting refuses a part whose outline does not close. `OutlineGaps`
(`src/OpenNest.Core/OutlineGaps.cs`) finds such drawings before then and, only when the user
asks, closes the small gaps. Nothing is repaired on open, on import or by the planner.

## What counts as a gap

A drawing's program is read as the planner reads material: chains of `Cut`, `Display`, `Tab` and
`DisplayPerimeter` moves between rapids. Marks and `Break` cuts are not outlines. A chain is open
when its end misses its start by more than the planner's closure tolerance (0.000001) after the
two corrections planning makes on its own copy, incremental rounding drift and seam overcuts
(see [source contour closure](cutting-planner.md)). A drawing never warns about something Plan
Cutting would accept. Contours inside sub-programs are not read.

| Gap | What happens |
|---|---|
| Within source rounding | Planning closes it silently, as before |
| Up to 0.001 in (0.025 mm) | Warning, and **Fix Drawing** can close it |
| Wider | Warning only: it may be a missing line, so it is fixed in CAD |

The limit sits in an empty stretch of real data: gaps in archived drawings are either under
0.0003 in (rounding) or over about 0.008 in (drawing errors), with very few between.

A small gap is also left for CAD when the last cut is less than ten times the gap long, when its
arc would swing (a nearly full circle), when the drawing has cut pins, or when the moves around
it hold G-code variables or are not followed by a rapid.

## What the fix changes

The last cut of the contour ends on the contour's start; an arc's center moves with it so the arc
stays round. Every other position in the program stays. The drawing gets a new `Program`
instance, so caches keyed on the old one lapse. Placed parts take the new outline with
`Part.Update`, at the same pose, and their plates' plan and post stamps are superseded. A part
with lead-ins keeps its program, locked or not, and the question says how many there are.

Only the nest's copy changes. The library's copy and the source file still have the gap, and so
do the drawing's `SourceEntities`: editing the drawing in the CAD Converter rebuilds the program
from them and brings the gap back.

## Where it shows

- The Drawings list shows the warning in place of the area, and the drawing's menu offers
  **Fix Drawing...** (`DrawingCommands.FixOutlines`, one "Fix Drawing" undo step).
- Plan Cutting names the drawing on a blocked plate and offers **Fix Drawing...** for the
  drawings that block the plan, then replans (`CuttingPlanText.FixableDrawings`).
- The WinForms desktop in Database mode then offers to save a fixed library drawing as a new
  revision. The Avalonia desktop has no Save to Drawing Library yet.
