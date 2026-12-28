# Separating parts

A file can draw several parts, such as a sheet of ornaments. Import still makes one item of it, whose program would cut every part as one drawing. The CAD Converter offers to separate it.

## Finding the parts

`PartBodies.Find` (Core) takes the item's outlines: shown entities that cut (`EntityRoles.Of` is `Cut`) on material layers. Closed contours are sorted by what holds what:

- A contour no other contour holds starts a part. The contours directly inside it are its holes, and a contour inside one of those holes starts another part (a part in a hole is never treated as a hole).
- One contour holds another when its bounds hold the other's, it is larger, and its polygon holds most of a sample of the other's vertices, so a vertex on a shared edge cannot decide alone.
- Open chains never start a part.
- Every other entity (open paths, marks, hidden entities, bend lines, text) goes to the innermost part whose outline holds a point on it, or to the nearest part when none does.
- Parts are numbered in reading order: rows from the top, each left to right.

The search runs off the UI thread whenever an item loads or its filters change. With two or more parts, the **Separate (N)** button shows in the bottom bar, and the entity right-click menu adds **Separate This Part** and **Separate All N Parts**.

**Separate (N)** previews before anything changes: every entity is drawn in its part's color (the Hole Table palette) and each part is labeled above its outline with the name it would get. While it shows, it overrides the Hole Table's colors and the bar's other fixes are hidden. **Make N Drawings** separates; **Cancel** or Escape leaves the item as it was. Changing a filter, simplifying or switching items ends the preview, since the parts may no longer be the ones shown. A click on **Make N Drawings** within the system's double-click time of opening the preview is ignored: the button takes Separate's place, so the second half of a double-click would land on it. **Separate All N Parts** on the menu opens the same preview; **Separate This Part** acts at once, on the parts already selected.

A drawing left unseparated can be placed, but Plan Cutting and Place Lead-in refuse it (`SeparatePieces`): leads are chosen for one outside with holes, so the other parts would be pierced in their own material. They refuse less than Separate finds: a part counts only when nothing encloses, crosses or touches it, so the island in a cut-through letter and a hole running over an edge are still planned.

## What a separated item keeps

Each new item takes the entities of its part, with their IDs, so entity roles, exclusions, suppression, breakoffs, tabbed cutouts and dimensions follow them. Bends go with their source entity or, without one, their midpoint; text goes by its position. Quantity, customer and source path are copied, so every drawing records the same file. `BuildDrawing` then gives each its own source offset.

Names come from the file's labels (SVG element titles): the smallest label region that holds the part's outline and no other part's. Without one, the part is `<file>-<number>`. Names are made unique within the list.

**Separate This Part** moves only the chosen parts out; the rest stay together under the item's name.

Separation is refused when a breakoff or tabbed cutout has edges in more than one part, before the preview opens. Edits made in the Program tab are lost, after a warning, since each part's program is rebuilt.
