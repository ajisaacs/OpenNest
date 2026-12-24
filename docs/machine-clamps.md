# Machine edge clamps

A nest can carry the machine's fixed clamp rail: identical rectangular clamps
(width along the edge, depth into the sheet), each on one sheet edge with its
center measured from the plate origin along that edge. The edges are named from
the origin: the origin side and far side run along X, the origin end and far
end along Y. **Nest > Clamps...** edits the current nest's rail as a list, and
**Plate > Edit Clamps** edits it on the plate view (below).

Parts keep the rail's **clamp clearance** from every clamp, never the part spacing.
Leave **Clearance from parts** unchecked to use each sheet's bottom edge spacing
(the behavior before clamps had their own clearance); check it to set a gap of its
own, such as close to zero for a support block drawn under the sheet, where the only
need is that the laser does not cut or pierce over it. The same clearance governs
Auto Nest's engines, interactive fill, pack and push, the layout check and automatic
cut-off placement; Check Overlaps and pre-post verification still flag only parts
or cuts actually on a clamp. **OK** applies it to every plate of the nest (**Cancel** discards
the edits); removing every center removes the clamps. **Load Machine Defaults**
only fills the dialog with the clamps of the nest's machine (**Nest > Machine**).
**Save as Machine Defaults** writes the clamps, and whether new nests receive them,
into that machine's configuration immediately (in Database mode, the
[shared machine](shared-settings.md) once the server holds it); Cancel does not undo
that write. A nest without a machine on file cannot save its clamps. The dialog
refuses to open while nesting or a plate action is running.

Clamps are physical fixtures of a machine, so each machine keeps its own rail on the
**Clamps** tab of **Tools > Machine Configuration**: whether new nests get it, the
clamp width and depth, the minutes to remove one clamp, the clamp clearance and the
clamp centers, all in
the machine's units. New and BOM import give a new nest the rail of the machine they
assign it (the **Tools > Nest Defaults** machine, or the first by name), converted to
the nest's units. A nest keeps its own copy: editing a machine's clamps, or assigning a
nest another machine, never moves the clamps of an existing nest; use **Load Machine
Defaults** for that. Clamps are off by default: a machine without clamps, or with them
switched off or without a center, gives new nests none. A stored size or removal time
that is not valid falls back to the default, an invalid clearance to the bottom edge
spacing, and an invalid center is dropped.

Before machines held clamps, one `%APPDATA%\OpenNest\clamps.json` (or the server's
shared clamp settings) served every machine. At startup, while no machine has clamps of
its own, OpenNest copies that rail once into the Nest Defaults machine, or the only
machine, converted to the machine's units. With several machines and no default it asks
which machine has those clamps (once per session; **Not Now** leaves new nests without
clamps until a machine has some). Once any machine has clamps the old file is no longer
read; it is left in place.

Every plate follows the nest's rail at its own size and quadrant: clamps wholly
beyond a shorter sheet are left off it, one still reaching onto the sheet keeps
its whole footprint as the avoidance area (it may hang past the sheet edge), and
resizing or rotating a plate re-resolves its clamps. Auto Nest
offers each stock size with the rail resolved for that size, and every committed
sheet keeps exactly the clamps its layout was validated against. Clamps are
drawn as hatched amber rectangles over the sheet; they cannot be selected,
moved or sequenced and never count as parts. Interactive fill, pack and push
keep parts clear of clamps (fill drops the parts that land on one; see
[nesting engines](nesting-engines.md)), Check Overlaps reports parts on a clamp and manual
cut-offs crossing one, automatic cutoffs never place a cut through a clamp, and
pre-post verification warns (with per-attempt consent) about parts, cut-offs
and direct rapids crossing an active clamp - including the first rapid when a
clamp covers the program start point.

## Editing clamps on the plate view

**Plate > Edit Clamps** (or **Edit Clamps** on a clamp's right-click menu)
switches the plate view to clamp edit mode. Each clamp shows a locating
dimension: a line out across the sheet edge to its distance from the plate
origin. Right-click the sheet to choose **Dimension to Clamp Center** or
**Dimension to Near Edge** (the clamp edge nearer the origin, the default); the
choice is remembered.

- Drag a clamp to move it along its edge, or onto another edge. Positions snap
  to 1/8" (1 mm in metric nests) on the dimension's value; hold Shift to move
  freely.
- Point near an edge where there is no clamp: a dashed clamp previews the
  position, and a click adds it. A nest with no clamps takes the clamp size and
  removal time from the machine defaults.
- Click a dimension to type its value, then Enter (Escape cancels).
- Select a clamp and press Delete, or right-click it, to remove it.
- Escape or **Finish Editing Clamps** returns to Select mode.

Every change is applied at once to the nest's rail, so every plate follows it,
as with **OK** in **Nest > Clamps...**: removed clamps are put back on every
sheet, and changes are refused while nesting or a fill is running. Clamps
beyond the current sheet are not shown.

## Removing a clamp by hand

In Select mode, right-click a clamp on the sheet and choose **Remove clamp-N
from This Sheet**. Only that sheet changes. The clamp is drawn dashed with
"remove", parts may be placed over it, and it adds the rail's removal minutes to
that sheet's cut time, the same as a clamp Auto Nest removed. To put it back,
right-click the dashed clamp and choose **Put clamp-N Back on This Sheet**.
Parts already over the restored clamp are not moved; Check Overlaps and pre-post
verification report them. The menu is not offered while inspecting or
previewing a proposal. The change is refused while nesting or a fill is
running. **OK** in **Nest > Clamps...** re-resolves every plate from the edited
rail and puts every removed clamp back, whether removed by hand or by Auto Nest.

## Last-resort clamp removal

When a part cannot be placed on an empty sheet of any offered size with every
clamp in place - neither the selected engine nor the Irregular or Rectangles
lane finds a clamped placement - Auto Nest takes the fewest clamps off one sheet
that let it fit (not necessarily neighbors: a notch may let a clamp between
them stay; the clamps nearest the origin on ties) and nests it
on extra sheets with those clamps removed; other unplaced parts may share the
freed sheets. It never removes a clamp to save material, never re-plans a sheet
the normal nest already used, draws only on stock that is left, and only
removes clamps resolved from the machine rail. The completion summary lists
"Sheet N: remove clamp K (+M min)", the sheet shows each removed clamp dashed
with "remove", and each removed clamp on the sheet adds the rail's removal
minutes (default 5, set in **Nest > Clamps...**) to that sheet's cut time.

Limits: the search stops after 1000 single-part trial solves and then keeps the
normal result, removing nothing; and a part whose material clears a clamp by
less than the engines' 0.0001" grid may still be reported as needing a removal.
