# Edit a plate by hand

Auto Nest lays out a whole job, but you can place, move and fill parts yourself, and
change the plates they sit on. Everything here works on the plate in the plate view.
Use the arrows above it, or **Nest > Next Plate** (++ctrl+right++) and **Previous
Plate** (++ctrl+left++), to move between plates.

After editing a plate by hand, check it with [Overlap Check](validate.md#overlap-check)
before you plan the cutting.

## Plates {#plates}

The **Plates** tab lists every sheet in the nest with its size and utilization.

- The last row in the list is always an empty plate. Put parts on it and a new empty
  plate is added after it.
- To delete a plate, right-click it in the list and choose **Delete Plate**, or select
  it and click **Remove Selected** above the list. **Edit > Undo** brings it back.
  **Nest > Remove Empty Plates** removes every plate with no parts, except one with a
  [grain mark you placed](cutting-planner.md#grain-marks-by-hand); delete that one
  yourself.
- To copy a plate and its layout, right-click it and choose **Duplicate Plate**. The
  copy goes right after it.
- **Plate > Edit** changes the plate's **Size**, its **Quantity** (how many sheets are
  cut with this layout), its **Part Spacing** and **Edge Spacing**, and the
  **Quadrant** its origin is in, and can give it a [sheet outline](#sheet-outline).
  Under **Cost**, **Sheet cost** is what one sheet of this plate costs (leave it blank
  to use the nest's default or the sheet's weight; the gray text beside it shows the cost
  a blank box gives now), and **Charge full sheet** says whether the whole sheet goes to
  its parts with no remnant credit; see [Cost estimate](cost-estimate.md#sheet-cost).
- **Plate > Set as Default** makes this plate's size and spacing the default for new
  plates in this nest and for new nests; see
  [Nest settings](nest-settings.md#nest-defaults).
- **Plate > Rotate** turns the whole plate and its parts 90° either way, or 180°. A
  90° turn turns the sheet's [grain](#grain) with it.
- **Plate > Resize to Fit** (++ctrl+p++) shrinks or grows the plate to fit its parts,
  rounded up to the **Auto-size plate factor** in **Tools > Options**, whatever the
  plate's size.
- **Nest > Clear Nest...** removes every part from every plate.

Point at a plate in the **Plates** list to see the stock it's cut from, when it was
loaded from [MaterialLedger](auto-nest.md#materialledger).

To change the order of the plates, for example to keep sheets of one size together,
drag a row in the **Plates** list to a new place, or select it and press ++alt+up++ or
++alt+down++. Moving a plate changes only its place in the list, never its quantity, and
**Edit > Undo** takes it back.

### Odd-shaped sheets {#sheet-outline}

A remnant, a drop or a sheet with a damaged area can be nested as it is. Draw its shape
in CAD: the largest closed outline is the sheet, and any closed shape inside it is an
area to keep empty.

1. Open **Plate > Edit** and click **Outline...**.
2. Pick the DXF, DWG or SVG file. The box beside the button shows how many corners and
   areas to keep empty it found, and **Size** becomes the outline's overall size (it
   can't be typed while the sheet has an outline).
3. Click **Done**. The plate view shades the sheet, hatches the areas to keep empty and
   draws where parts may go.

**Clear** makes the sheet a rectangle again. Parts are kept the largest edge spacing
inside the outline.

Only [Auto Nest](auto-nest.md) with the **Irregular** engine (or **Default**, which
tries it) nests on an outlined sheet. ++ctrl+f++ fill and Pattern Tile need a
rectangle; on an outlined plate the status bar says so and nothing is added. Sheet
cut-offs are cut only where they cross material. Automatic Scrap Cutoffs and **Resize
to Fit** leave an outlined plate alone.

## Place parts {#place-parts}

1. On the **Drawings** tab, click a drawing, then move the pointer onto the plate. A
   copy of the part follows the pointer.
2. Click to place it. Keep clicking to place more. ++enter++ or ++f1++ places one too.
3. Press ++esc++ to stop.

++shift++ + click places the part and pushes it toward the plate's origin corner until it
meets other parts or the plate edge, fitting it into the shapes of the parts it meets.
It pushes the way the ++x++ and ++y++ keys do, so a part clicked partly over the side of a
cutout slides into the cutout and stops at its walls.
++ctrl++ + click pushes it the same way but stops square to the other parts' outer edges,
so it never tucks into a shape. **Clone push placement** in
[**Tools > Options**](nest-settings.md#options) picks which way both go.

While a part follows the pointer, press ++ctrl+f++ to fill the largest empty area
around the pointer with that part: the larger of the two areas Measure Area can show
(below). On an empty plate it fills the whole sheet.

You can also drag a drawing from the list onto the plate.

The **Drawings** tab counts each placed part: **12 of 30 nested** goes up as you place
parts and down when you delete them. **Hide fully nested drawings** hides the
drawings that are done. When every drawing is done the list says so; click that note to
show them again.

### Sort the drawings {#sort-drawings}

The **Sort drawings** button at the end of the **Drawings** tab's toolbar orders the
list. Point at it to see the order in use.

| Choice | Order |
| --- | --- |
| **Name** | Alphabetical. |
| **Area (largest first)** | By the part's area. |
| **Bounding Box Size (largest first)** | By the area of the box around the part. |
| **Remaining Qty (most first)** | By how many are still to nest. The list re-sorts as you place parts. |

Drawings that tie are listed by name. OpenNest remembers your choice for every nest.

### Fill with a pair {#best-fit}

**Tools > Best-Fit Viewer** shows the best ways to pair two copies of a part, for
example one turned 180° to tuck into the other. Use **Prev** and **Next** to page
through them, then double-click one to place that pair on the plate like a single part.

### Pattern tile {#pattern-tile}

**Plate > Arrange > Pattern Tile** fills a plate with a repeated pattern of one or two
drawings. Pick **Drawing A** (and optionally **Drawing B**) and the **Spacing**, then
compare the **Horizontal** and **Vertical** layouts. With two drawings, **Auto Arrange**
pushes them together as tightly as they fit. Click **Apply** to put the layout on the
plate.

### Fill remnants {#remnants}

**Remnants** on the toolbar opens a list of the empty areas on the current plate. Click
one to show it on the plate. **Filter by part size** hides areas too small for any
part in the nest. Place or fill parts into a remnant as above.

## Select and move parts {#move-parts}

- Click a part to select it. Drag a window to select several. Clicking empty space, or
  starting a window there, clears the selection first. **Edit > Select All**
  (++ctrl+a++) selects every part.
- Hold ++ctrl++ to add to the selection: ++ctrl++ + click adds a part, and ++ctrl++ +
  drag a window from empty space adds the parts in it while keeping what's already
  selected. ++ctrl+shift++ + click adds a part too. Clicking a selected part again
  doesn't unselect it; click empty space without ++ctrl++ to start over.
- Drag selected parts to move them.
- The arrow keys move the selection by the offset increment. Set it with **Tools > Set
  Offset Increment** (++f5++). Tick **Calculated distance (selection size + part
  spacing)** to have each press move the selection by its own size plus the part
  spacing, so it lands right beside where it was, one part spacing away, ready to
  repeat a row. The
  move isn't stopped by parts or the edge; the [layout check](validate.md#overlap-check)
  shows anything it lands on.
- ++x++ or ++shift+left++ pushes the selection left until it meets another part or the
  plate edge; ++shift+x++ or ++shift+right++ pushes it right. ++y++ or
  ++shift+down++ pushes down; ++shift+y++ or ++shift+up++ pushes up. A selection that
  already overlaps a part slides out of it, but still stops at that part's edges ahead,
  such as the far side of a cutout. A slot or cutout it is too wide for doesn't stop it.
  One that starts closer than the part spacing slides
  along or away, never closer.
- Click the middle mouse button to turn the selection 90°. ++shift++ + scroll turns it
  by the rotation increment (**Tools > Set Rotation Increment**, ++f6++); add ++ctrl++
  for a tenth of that.
- ++delete++ removes the selected parts.
- **Edit > Copy** (++ctrl+c++) puts copies of the selection on the pointer to place
  like a new part, on this plate or another. **Edit > Cut** (++ctrl+x++) does the same
  but takes the originals off the plate first.

## Arrange parts {#arrange}

**Plate > Arrange** lines up and spaces parts. For the line-up commands, the part you
selected first stays put and the others move to it.

| Command | What it does |
| --- | --- |
| **Left**, **Right**, **Top**, **Bottom** | Line up those edges. |
| **Horizontally**, **Vertically** | Line up the centers across or up and down. |
| **Evenly Space Horizontally**, **Evenly Space Vertically** | Spread the parts out evenly between the outermost two. |
| **Center Parts** | Moves every part on the plate together to the middle of the sheet. Not available while the plate holds a display-only part. |
| **Expand Spacing** | Spreads the selected parts apart as far as the plate and the other parts allow. A repeating pattern, such as a fill, is stretched evenly so it stays a pattern. It can take a while; **Cancel** leaves the parts where they were. |
| **Fix Spacing** | Pushes apart the parts the [layout check](validate.md#overlap-check) flags as overlapping or closer than the part spacing; with parts selected, only flagged pairs that include one. When moving alone can't clear a pair, a part that may rotate can also tilt up to 3°; the status bar says how many turned. **Cancel** leaves the parts where they were. |

## Display-only parts {#display-only}

Right-click a selected part and choose **Display Only** to keep it on the plate without
cutting it. Choose it again to cut the part again. Use it for a part that is already gone
from the sheet, or for one you want to see but not cut yet.

- The part is drawn hatched, with no cut number.
- Other parts are kept off it: Auto Nest, Fill and Push nest around it, and the overlap and
  spacing checks still hold parts to it.
- It is never cut. Plan Cutting and the post skip it, and it doesn't count toward the
  drawing's nested quantity, cut time, estimates, reports or labels.
- It can't be moved or turned, by dragging, the arrow keys, Push or the Arrange commands.
  You can still select it, delete it or turn Display Only off.

Cut-offs and parts joined on a common line can't be made display only.

## Common lines {#common-lines}

Two parts with straight edges facing each other exactly one kerf apart can share one
cut. That saves the part spacing along the shared edge, which counts on costly plate.
[Auto Nest](auto-nest.md#common-lines) can place parts this way; you can also join them
by hand.

![Two joined parts selected, with the part right-click menu](images/common-line-parts.png)

1. The plate draws each shared edge as a teal dashed line.
2. Clicking a joined part selects the whole group, so dragging, nudging, pushing,
   turning and lining up move the joined parts together.
3. Right-click a part for **Join Common Line** and **Remove Common Line** on the
   selection, below [Display Only](#display-only). A command that doesn't apply is
   grayed out: here the parts are already joined, and joined parts can't be display only.

- **Plate > Arrange > Join Common Line** slides the selected parts together, one kerf
  apart, so their facing edges share a cut. The kerf is the machine's for the nest's
  material and thickness. Parts that are nearly lined up along the shared edge (less
  than 1/4", or 6.35 mm in a metric nest, off) are also slid into line, so the corners
  match and the whole edge is cut once. If any part has no edge to share, nothing moves. Nothing
  moves either if a part would land on another part or a clamp, come closer than the
  part spacing to a part that isn't joined, or leave the plate or its edge spacing: the
  message names the part in the way. Make room, then join again.
- **Plate > Arrange > Remove Common Line** separates them again. The parts stay where
  they are and are held to the part spacing again.

To move one part alone, remove the common line first. Copied and pasted, joined parts
stay joined.

[Plan Cutting](cutting-planner.md) cuts each shared edge once. Only the CI Fiber post
can post that; other posts refuse the nest. For those, or to cut every edge in full,
tick **Plate > Arrange > Cut Common Lines Twice** and plan the cutting again. The
[check before posting](validate.md#before-posting) lists any **Common lines** problem,
such as a joined part that was moved away from its partner.

!!! warning "Try it on the machine first"
    Cutting a shared edge once hasn't been proven on a machine yet. Cut a test pair and
    measure both parts before using it for production.

## Clamps {#clamps}

Clamps hold the sheet on the table. Parts must stay clear of them, and Auto Nest and
the checks treat them as off-limits.

- **Nest > Clamps...** sets where the clamps are for every plate in the nest. Pick the
  clamp's edge, type its **Center:** (measured from the plate origin along that edge) and
  click **Add**.
  Tick **Clearance from parts** to set how far parts stay from every clamp; while it's
  clear, they keep the sheet's bottom edge spacing. A clamp that sits under the sheet can
  have close to zero. **Save as Machine Defaults** saves them for the machine; tick **Give new nests
  these clamps** to use them in new nests. The machine's own clamps and **Clearance**
  are also on the **Clamps** tab in **Tools > Machine Configuration...**.
- **Plate > Edit Clamps** (or right-click a clamp and choose **Edit Clamps**) edits them
  on the plate itself: drag a clamp along its edge or onto another edge, click near an
  edge to add one, or click a clamp's dimension to type its position. ++delete++
  removes the selected clamp. The change applies to every plate in the nest, as in the
  dialog.

## Sheet cut-offs {#sheet-cut-off}

A cut-off is a straight cut across the sheet that trims away the unused part, or chops
the skeleton for the scrap bin.

1. Click **Sheet Cut-Off** on the toolbar (or **Plate > Sheet Cut-Off**).
2. A preview line follows the pointer. Press ++space++ to switch between a vertical
   and a horizontal cut.
3. Click to add the cut-off. It stops short of parts by the machine's cut-off
   clearance, and at the first cut-off that crosses it. Press ++tab++ for lines that
   run the full sheet instead.
4. Press ++esc++ to stop.

Drag a cut-off to move it; the lines that stop on it move with it. To shorten, lengthen
or gap a line where others cross it, see [Trim and extend cut-offs](trim-extend-cutoff.md). For cut-offs that chop the whole skeleton into strips, see
[Scrap cut-offs](cutting-planner.md#scrap-cut-offs).

## Lead-ins by hand {#place-lead-in}

[Plan Cutting](cutting-planner.md) places lead-ins for you. To put one exactly where
you want it, use **Plate > Place Lead-in**:

1. Click the part.
2. Click the contour (the outside edge or a hole) to lock onto it.
3. Click where the cut should start. The point snaps to corners and midpoints.

Right-click to step back: first unlock the contour, then let go of the part. On a part
that already has lead-ins, only that contour's lead-in moves: the other contours keep
their lead-ins and their place in the cut order. Lead-ins placed this way are locked,
so Plan Cutting keeps them. **Plate > Remove Lead-ins**
removes the current plate's lead-ins; **Nest > Remove Lead-ins (All Plates)** removes
them all.

### Lead-ins that came with a drawing {#imported-lead-ins}

Some drawings, mostly ones brought over from an older nesting system, already have a
lead-in cut into every hole: a short straight line from inside the hole to its edge,
cut once on the way in and again on the way out. **Remove Lead-ins** can't take those
out, because to OpenNest they are part of the hole. Plan Cutting then reports an
**Unverified plan** and adds its own lead-in on top of the old one.

**Nest > Remove Imported Lead-ins...** takes them out:

1. Choose **Nest > Remove Imported Lead-ins...**. OpenNest lists each drawing that has
   them, how many holes are affected and which plates its parts are on.
2. Click **Yes**. The parts stay where they are.
3. Run [Plan Cutting](cutting-planner.md) again: lead-ins you had on those parts are
   removed along with the old ones.

**Edit > Undo** puts everything back. Only a straight line that sits in scrap and
touches nothing else is removed. Arc lead-ins, and lines that cut into the part itself,
are left as drawn.

## Other tools {#other-tools}

- **Tools > Measure Area**: point at an empty spot on the plate to see the size of the
  open area around it. The area keeps the part spacing from the parts' real outlines, not
  their boxes, so it reaches into the notch of an L-shaped part, the pocket between two
  parts or a large hole. ++ctrl+f++ while placing a part fills the larger of the two
  shapes at the pointer. When that shape sits beside other parts, the fill also moves
  its parts down and left as far as the outlines allow and adds turned copies in the
  room left around it, keeping that only when it places more parts. ++space++ switches between the
  area's two possible shapes (wider or taller).
- **Tools > Dimension** (or the toolbar's **Dimension** button) measures the plate's geometry:
  part cut and etch lines, arcs and
  circles, the plate's edges and cut-off lines. On a sheet with an outline, its real edges
  are picked, not its box. Hover to highlight what a click picks; the status bar says what
  it is.
    - Click a line, then empty space: the line's length.
    - Click a line, then a second line: the distance between them. Parallel lines give
      their separation; other lines give the shortest gap between them. Lines that cross,
      touch or lie on one line are refused, and the status bar says why (for lines that
      touch: "the lines meet: click a line that does not touch it, or empty space for its
      length").
    - Click a line, then a point (an end or middle of a line, or the center of a circle or
      arc, picked within a few pixels of the pointer): the point's distance square to the
      line, extended past its end when needed.
    - Click a line, then a circle or arc: the distance from the line to the edge or the
      center of the circle, whichever is nearest the pointer. For example, click the sheet's
      left edge, then the right side of a flange, to measure to the flange's far edge. Point
      at the side facing the line for its near edge, or at the top, bottom or center for its
      center. An arc offers only the edges it reaches.
    - Click a circle or arc, then a line: the distance from its center to the line. On a large
      circle, click right at the near or far side to measure from there instead.
    - Click a circle, then empty space, for its diameter (Ø), or an arc for its radius (R).

    The dimension then follows the pointer in orange; click to place it, and it turns blue
    once the pointer leaves it. To move a placed dimension, drag it by its value or its line;
    it keeps its measurement. When a value does not fit, as across a narrow slot, move it past
    either end of its dimension line: the arrows then point in from outside and the line runs
    out to the value. Move it back between the ends to center it again. Click one to select it (it turns orange) and press ++delete++ to
    remove it, or click empty space to deselect it.
    Each value sits on a white box; its size is set under **Tools > Options > Dimension text
    size**. Values show three decimals in
    the nest's units. ++ctrl+z++ removes the last dimension, ++esc++ cancels a pick or a drag and
    ++esc++ again ends the tool. Dimensions are only measurements: they are never saved, they
    disappear when the tool ends or you show another plate, and they are cleared whenever the
    plate changes under them: parts added, removed, moved, rotated or reordered, or cut-offs
    rebuilt. If you use another tool and come back to Dimension
    with ++esc++, it picks up any changes you made to the plate meanwhile. In the Windows
    desktop the selected parts stay selected while you dimension, and the tool, like
    Measure Area, does not respond to the mouse while Auto Nest runs. In the cross-platform
    desktop (Avalonia) ++ctrl+z++ goes
    to the tool before the nest's Undo, and starting the tool clears the selection.
- **View** turns on extra drawing: **Draw Rapids**, **Draw Pierce Points**, **Draw
  Bounds** (each part's box), **Draw Offset** (the part spacing around each part),
  **Draw Cut Direction** and **Draw Support** (the [support bed](machines.md#support-grid)).
- **View > Show Bend Lines** shows the bend lines on bent parts and the sheet's grain;
  see [Bend lines and grain](#grain).
- **View > Zoom To** zooms to an **Area** you drag, the **Plate**, the **Selected** parts
  or everything (**Fit**, or ++f++). The buttons to the right of the plate arrows zoom
  out, in, to fit and to an area you drag.
- **Plate > View in CAD** opens the current plate as a DXF in your CAD program.

## Bend lines and grain {#grain}

Bends should run across the sheet's grain; a bend along the grain is more likely to
crack on the outside. Turn on **View > Show Bend Lines** to check a nest before it's cut.

- Each bend line is colored by how it runs against the grain, as listed under
  [Bend lines and bend groups](cad-converter.md#bend-groups). Green is across the
  grain (good), yellow at an angle and red with the grain: turn parts with red or yellow
  lines if the bend matters.
- Bends that go up get short green marks along the line.
- The **GRAIN** button off the plate's lower-left corner shows which way the grain runs.
  If the sheet you'll cut has its grain the other way, click it: the grain turns a
  quarter turn (side to side or front to back) and the bend colors follow. **Edit >
  Undo** takes back **Turn Grain**. The button is gray, and can't be clicked, while
  another tool is active or a cutting plan is shown for review.
- **Plate > Rotate** 90° turns the grain with the sheet; 180° leaves it as it was.
