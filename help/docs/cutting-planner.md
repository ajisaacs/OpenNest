# Plan the cutting

Plan Cutting decides how each plate is cut:

- the order of the parts, and of the holes in each part
- where each contour starts, and its lead-in and lead-out
- the rapid moves between cuts, so the head never crosses a part that's already cut

It shows the plan beside the plate first. Nothing on the plate changes until you click
**Apply**.

| To plan | Use |
| --- | --- |
| The plate you're looking at | **Plan Cutting** on the toolbar, or **Plate > Plan Cutting...** |
| Every plate with parts | **Nest > Plan Cutting (All Plates)...** |

## The Cutting Inspection panel {#panel}

![Cutting Inspection panel showing a plan ready to apply](images/cutting-plan-panel.png)

1. **Plan Cutting** on the toolbar opens the panel and starts planning at once.
2. The outcome:
    - Green **Ready to apply** means every plate passed every check.
    - Yellow **Unverified plan** means the plan can be used only after you review it;
      see [When a plate isn't ready](#not-ready).
    - Red **Can't apply** means a plate is blocked. The issues below say why.
3. The panel's mode. **Plan Cutting** shows the new plan. **Validate Nest (live
   programs)** checks what's on the plates now; see [Check a nest](validate.md).
4. **Leads & Tabs…**, in the **Part cutting** group, sets lead-ins, lead-outs, tabs,
   pierces and etched marks (see [below](#cutting-settings)). The line beside it sums
   them up.
5. **Keep current part order**, also under **Part cutting**. Tick it to keep the parts in their current order and
   plan only where and how each one is cut. Leave it off to let the planner reorder
   the parts as well.
6. In the **Scrap cut-offs** group, **Add scrap cut-offs** adds cut-off lines that chop
   the skeleton into strips, and plans them with the parts. **Strips…** sets the strip
   size, shown beside it; see [Scrap cut-offs](#scrap-cut-offs).
7. **Apply**, at the bottom right, puts the plan on the plates. **Close** (or ++esc++)
   closes the panel and leaves the plates as they were. **Replan**, near the top beside
   the plates list, plans again.
8. A line for the plate: its part count, whether the part order changed, and the
   total length of rapid moves. With several plates, its arrows move between them.
   When some rapids have to raise the head over parts already cut, it says how many;
   they're listed under **Issues**, and the plan is still ready. The post raises the
   head for each one.
9. **Issues** lists every problem by plate and part; **Parts** lists every part and
   whether it passed. Click an issue to show it on the plate.

Changing a setting, or ticking or clearing a box, plans again straight away. Canceling
**Leads & Tabs…**, or clicking **OK** without changing anything, keeps the plan you
have. So does canceling **Strips…**, unless **Add scrap cut-offs** is ticked; then it
plans again. While the plan is shown, the plate view shows the proposed cutting order as part numbers.

When the nest has more than one plate with parts, a list beside **Replan** chooses
**Current plate only** or **All plates**. Changing it takes off scrap cut-offs that aren't applied
yet and plans again. The **Plan Cutting** toolbar button opens with the choice you made
last (all plates at first); **Plate > Plan Cutting...** is always the current plate and
**Nest > Plan Cutting (All Plates)...** always every plate.

When the panel covers several plates, the ◀ (**Previous plate**) and ▶ (**Next
plate**) arrows on the plate's line show each plate in turn. They only change which plate
you're looking at: **Apply** applies every plate at once, or none.

## Cutting settings {#cutting-settings}

**Leads & Tabs…** opens the **Cutting Parameters** dialog. Its settings belong to
the nest's [machine](machines.md#machine-lead-ins), material and thickness, so each
thickness keeps its own: 1/4" plate can be tabbed while 1/2" isn't. The line above the
fields says what you're editing, for example **Saved for CL-980 · Mild Steel A36 0.25
in**. When the machine has no entry for the nest's material and thickness, or the nest
has no machine, material or thickness, it says **This PC's settings:** and why, and the
settings you used last on this PC are used instead. The leads are on the left; **Tabs**,
**Cutouts**, **Marks**, **Pierce**, **Heat** and **Head raise** are beside them.

![Cutting Parameters dialog](images/cutting-settings.png)

1. **Leads**, with one tab for each kind of contour: **Outside** (each part's
   perimeter) and **Holes** (inner contours, round holes included).
2. **Lead-in.** **None**, **Line**, **Arc**, **Line + Arc**, **Clean Hole** or **Line +
   Line**. Set its **Length** and **Approach angle** (or the sizes the type needs). An
   **Arc** lead-in has a **Radius** and a **Sweep angle**: how much of a circle the arc
   is, in degrees from 1 to 180. 90 is a quarter circle; 180, the default, is a half
   circle. **Round lead-in angles to every** rounds approach angles to that many degrees.
   **Feed**, the last field under the type's, is the share of the cut feed the machine
   runs on the lead, from 10 to 100 % in steps of 5 (default 100). It keeps its value when
   you change the type, and is unavailable with **None**.
   When the settings are saved for a machine thickness, only the leads a machine
   thickness can hold are offered: no **Line + Line**, no sweep angle (arcs are half
   circles) and no **Clean Hole** on the **Outside** tab.
3. **Lead-out.** **None**, **Line** or **Arc**, with its own **Feed** below its fields.
   Beside the fields, a sample part with a
   hole shows the leads and pierce points as you change them; the tab's own contour is
   drawn strong.
4. **Tabs** leave small uncut gaps that hold parts in the sheet. Tick **Add tabs to hold
   parts in the sheet**, set the **Tab size**, then choose:
    - **Tab parts the support grid can't hold level** uses the nest's
      [support bed](machines.md#support-grid) and tabs only the parts that could tip. A
      tabbed part stays in the sheet on its tab wherever the tab goes, so the planner
      puts it where it suits the cutting route. On a plate with no support bed, it tabs
      by size instead.
    - **Tab parts by size** ignores the support bed and tabs every part whose narrow side
      is in the range **Narrow side from** … **to**. The narrow side is measured on each
      part's smallest box at any angle, so turning a part doesn't change it. Leave the
      second number at 0 to tab nothing by size.
5. **Cutouts.** **Slice slugs the support grid can't hold level** cuts slugs that could
   tip into pieces first; see [Slice slugs that would tip](#slug-slices).
6. **Marks.** **Etch part label** etches each part's number, and its bend groups if you
   choose, before its cuts; see [Etch part labels](#part-labels). **Etch the grain on
   drops** marks the grain on every drop the cut-offs free; see
   [Grain on drops](#grain-marks).
7. **Pierce.** **Clearance from contour** is how far each pierce stays from the contour
   it leads into. **Pierce zone diameter** is the size of the hole a pierce blows
   through the plate; when it's above 0, every pierce keeps half of it clear of all
   parts (0 = off).
8. **Heat.** **Don't start above (°C rise)** keeps the planner from starting a part
   where the cutting so far has left the sheet hotter than that. It goes to a cooler
   part first, raising the head when the way there crosses parts already cut. 0 (the
   default) turns it off. The temperatures are the same estimates the
   [heat map](sequencing.md#simulate-heat) shows, in °F when **Tools > Options** is set
   to °F.
9. **Head raise.** **Safety raise rapids over** raises the head higher for every
   rapid longer than this, including the ones to scrap cut-offs, so it clears plate that
   has warped. The plan marks those
   rapids and the post writes the machine's safety head raise before each one. 12 in is
   the default; 0 turns it off.
10. Click **OK**. The plan starts again with the new settings.

Curved leads (**Arc**, **Line + Arc** and **Clean Hole** lead-ins, and the **Arc**
lead-out) meet the contour smoothly, curving the same way the cut goes, so the head
doesn't change direction where the lead joins the cut. When a lead-in starts at an outside
corner, the curve lines up with the edge that is cut first and stays clear of the part.

At a sharp hole corner (under 90°), a **Line** lead-in or lead-out runs straight down the
middle of the corner whatever its **Approach angle**, since a lead turned off that line
would cut into the part. Curved leads don't fit there, so the plan starts those holes
somewhere else.

With lead-in type **None**, the cut pierces right on the contour. The plan allows it,
but the check before posting still reports **Missing lead-ins**.

The settings are saved as soon as you click **OK**, even if you don't apply the plan,
and the next plan on any nest of that machine, material and thickness starts from them.
In Database mode the machines are [shared](nest-server.md#shared-settings), so every PC
gets them. If the machine can't be saved, for example because the server can't be
reached, OpenNest says so and keeps them on this PC for that material and thickness. A
plate that's already planned keeps its lead-ins until you apply a new plan to it.

### Slice slugs that would tip {#slug-slices}

A cutout's slug drops onto the support bed too, and one the bed can't hold level can tip
up into the head's path. Tick **Cutouts > Slice slugs the support grid can't hold level**
to have Plan Cutting cut each such slug into pieces, right before it cuts that cutout, so
the pieces drop between the supports.

- On a grid of points the slices run midway between the rows and the columns of points,
  so they never cut over a point. On slats they run along each slat's center line.
- Each slice stops one kerf short of the cutout, so the pieces stay put until the cutout
  is cut and then drop together. With no kerf for the thickness there are no slices.
- A slice that would only cut off a thin strip along the cutout's edge, resting on no
  point, is left out; the strip stays with the piece beside it.
- Not sliced: slugs the bed holds level, slugs too small for a slice line to cross,
  tabbed cutouts, and cutouts with another cut or a nested part inside them.

It's off by default and, like the other settings here, kept for each thickness.

### Etch part labels {#part-labels}

**Marks > Etch part label** chooses what Plan Cutting etches on each part, before its
cuts:

- **Off** (the default): nothing.
- **Part number**: the drawing's name, in the [label box](cad-converter.md#label-box)
  set in the CAD Converter. A drawing with no label box gets no number.
- **Part number and bend groups**: the number, and each bend's
  [group letter](cad-converter.md#bend-groups) in a circle beside its bend line. Down
  bends get no letter.

With bend groups chosen, **Bend letter size** sets how big the circle around each letter
is, at least 1/4 in (6 mm): a smaller number is raised to that. Where the size doesn't fit
beside a bend, the smaller standard sizes (3/8 and 1/4 in, or 9 and 6 mm) are tried. Leave
it at 0 to start at the standard 1/2 in (12 mm).

The etching counts in the cut time and is kept for each thickness. Parts already planned
get labels only when they're planned again. Nothing is etched on parts whose cutting is
locked or left out of the plan, or on parts joined on a common line. If you change the
choice, or a drawing's name, label box or bends, or the plate's grain, after planning,
the plan is stale: replan before **Apply**.

### Grain on drops {#grain-marks}

A drop cut down a few times gets too small to tell which way its grain runs. Tick **Marks >
Etch the grain on drops** and every drop the plate's [cut-offs](#scrap-cut-offs) free from the
sheet gets a line along the grain with a barb at each end, etched before anything on the
sheet is cut. The arrow sits in the edge spacing along one of the drop's edges, so when the
drop is nested again no part lands on it. It follows the plate's
[grain](edit-plates.md#grain), so set it before you plan.

- A drop is a piece the cut-offs cut all the way around with no part in it: the tail beyond
  a separator, a band kept across the top, the corner piece beside it. Strips with parts in
  them aren't drops.
- The arrow goes along a cut-off line or the sheet's edge at the origin, never the far
  sheet edges, which can be oversize. Narrow edge spacing gets a smaller arrow; spacing too
  narrow even for that puts it on the spacing line, where a part nested against the
  spacing is cut over it. Edge spacing under about 1/16" on any side gets no arrows.
- A short edge gets a shorter arrow. A drop with no clear edge (clamps along it, say) gets
  none; the plan's summary says how many drops are marked and how many have no room.
- The arrows show on the plan's preview before you apply it, and they follow the plate:
  move a cut-off or turn the grain and they move with it.

It's off by default and kept for each thickness. On the CI Fiber the arrows are etched
only when its post writes etch marks.

### Grain marks by hand {#grain-marks-by-hand}

The drop arrows only go on drops the cut-offs free. For other material you keep, such as a
big cutout inside a part that you'll use as a remnant, place the arrow yourself:

1. Choose **Plate > Grain Mark**. An arrow follows the pointer, running along the plate's
   [grain](edit-plates.md#grain).
2. Click where you want it. It's etched there, centered on the click, at full size (3" long).
   It isn't moved into the edge spacing; parts you nest there later keep off it. An
   arrow that would run off the sheet (or off an outlined sheet's material) shows red and
   can't be placed there, and the check before posting warns of one etched over a clamp.
3. To move a placed arrow, drag it: it follows the pointer and lands where you let go. An
   arrow dragged where it would run off the material shows red, and letting go leaves it
   where it was.
4. To remove a placed arrow, click it (it turns red under the pointer) or point at it and
   press **Delete**. Press **Esc** when you're done.

Placed arrows are only moved and removed in this tool; the normal pointer doesn't pick them.

Arrows you place are etched before anything is cut, with or without **Etch the grain on
drops**, and they're saved with the nest. They turn with the grain and move with the plate
when you rotate it. Nesting keeps parts off them: **Auto Nest** with
current plates, **Fill** and the other nesting tools place parts around each arrow, as they do
around a clamp. With **New plates**, Auto Nest starts new sheets on a fresh plate after a plate
that has one. If a part ends up under an arrow anyway, the check before posting warns you, as
the part would be etched. Placing, moving or removing one after posting means posting the plate again. The
plan's summary counts them, and **Edit > Undo** takes back each one
placed, moved or removed. As with the drop arrows, the CI Fiber etches them only when its post writes
etch marks.

## When a plate already has lead-ins {#existing-lead-ins}

If a plate already has lead-ins or cut-offs, a red banner above the settings says how
many. The plan keeps lead-ins that are locked (for example, ones placed with **Place
Lead-in**) and the cut-offs exactly as they are, and plans everything else.

To start from scratch, click **Clear Lead-ins & Cut-offs…** and confirm. It removes
every lead-in (locked ones too), every cut-off and the plates' cutting settings, then
plans again. Parts keep their places. To get them back, close the panel and use
**Edit > Undo** ([Undo a change](first-nest.md#undo)).

## Add a cut-off by hand {#sheet-cutoff}

**Plate > Sheet Cut-Off** (or the **Sheet Cut-Off** toolbar button) draws a cut-off line
where you click. A dashed preview follows the pointer and stops short of the parts it
would cross.

A new line runs from its start edge (set by the machine's cut direction) and stops at the
first cut-off that crosses it, the way scrap cut-offs do. It runs the full sheet when
nothing crosses it.

- Press ++space++ to turn the line between vertical and horizontal. The tag by the
  pointer and the status bar show which way it will turn.
- Press ++tab++ to switch to full-length lines, for a line that should run through the
  others, and again to switch back. The choice lasts until you close the nest.
- Click to add the line. Keep clicking to add more.
- Press ++esc++ when you're done.
- To remove a cut-off, select its line and press ++delete++.

To shorten or lengthen a cut-off where other cut-offs cross it, or to swap which one
runs through a junction, see [Trim and extend cut-offs](trim-extend-cutoff.md).

## Scrap cut-offs {#scrap-cut-offs}

Tick **Add scrap cut-offs** to cut the leftover skeleton into strips that fit your
scrap bin. The strip size is shown beside the box, for example **35 in strips**. Click
**Strips…** to change them; **Use These Settings** returns to the plan.

- **Nominal spacing along sheet length:** the most material between two strip lines.
  It isn't the length of each cut.
- **Minimum strip:** the shortest strip. Strip lines move between this and the
  spacing to cut less, for example crossing a part's gap instead of running beside it.
  Set it equal to the spacing for a fixed grid.
- **Minimum tail to keep:** a leftover piece past the parts at least this long is cut
  off whole, so it can go back on the rack. A shorter one is cut into strips with the
  rest of the skeleton.
- **Lock head height and overcut the far edge by:** see
  [below](#head-locked-overcut).

When the parts leave a band across the top of the sheet (away from the origin) at least
**Minimum tail to keep** wide, and that band is worth more than the tail along the
length, a cut-off along the length separates it and the strip lines stop there. The band
stays whole as a remnant. A horizontal cut-off you placed yourself above the parts
works the same way.

The cut-offs are planned like parts: a cut-off that crosses parts comes before them,
and one that separates the sheet comes last. Clearing the box, or closing the panel
without applying, takes them off again.

To add scrap cut-offs without planning the cutting, use **Plate > Automatic Scrap
Cutoffs...** (this plate) or **Nest > Automatic Scrap Cutoffs (All Plates)...**. The
dialog has the same settings, previews the cut-offs on the sheet, and **Apply** adds
them at the end of each plate's cutting order. For the whole nest, a table lists each
plate as **Ready**, **Blocked** or **No change**; one blocked plate stops every plate
from changing.

!!! warning "Check the strips fit your scrap bin"
    The spacing doesn't promise that every scrap piece is separated. Clearance around
    parts and skipped short cuts can leave pieces joined. Check the preview, and the
    sheet's real width, against your bin.

### Overcut the far edge {#head-locked-overcut}

Sheets often arrive wider than their nominal size, so the far edge (the one away from
the origin) may not be where the nest thinks. A cut-off normally never starts there.

Tick **Lock head height and overcut the far edge by** and enter how far past the edge
to cut (1.5 in, or 38.1 mm, by default). Cut-offs made afterwards cut past the far
edge by that much with the head height locked, so the head doesn't dive off the edge
of the sheet. Plan Cutting may then start such a cut at the far edge when that's
quicker. Cut-offs you already have keep their old setting; delete and add one again to
change it.

With the box clear, a cut-off can still run past the top or right edge: that is the
machine's **Overtravel** for the material and thickness, and the dialog's details say
how much. To change it, use the cut-off settings in [Machine Configuration](machines.md),
then delete the cut-offs and add them again.

The post needs head-lock codes set up. Without them, a cut-off that ends past the far
edge stops at the sheet's nominal edge instead (the posting review lists it under
**Cut-off overcuts skipped**). One planned to start at the far edge is cut the other way
by the Cincinnati CI Fiber post, and other posts can't post it. Try it on the machine
before production.

## When a plate isn't ready {#not-ready}

**Overlapping parts** block the plan for that plate. Fix the layout first; see
[Check a nest](validate.md#overlap-check).

**Leads off the sheet.** Plan Cutting keeps every lead-in and lead-out on the sheet, so
a part close to the edge is entered from a side with room. When a contour has no such
entry, the issue names the edge, for example **Lead-in runs 0.062 past the plate's left
edge**. Move the part farther from the edge or shorten the lead in **Leads & Tabs…**,
then replan. A locked lead that runs off the sheet is listed as a **Fixed lead**.

**Common lines.** Parts [joined on a common line](edit-plates.md#common-lines) are
cut one after the other, and each shared edge is cut once, by the part cut first. A
group that was broken, a joined part that's locked or left out of the plan, or a shared
edge with no room for its lead, blocks the plate; the issue names the parts. Rejoin or
unlock them, or tick **Plate > Arrange > Cut Common Lines Twice** to cut each part's
whole outline.

**Hard plates.** If the planner runs out of tries before finding a plan that passes
every check, it tries again with the current part order. If that fails too, it offers
the safest route it found, with every rule it breaks listed under **Issues**. To let
it search longer, raise **Cut planning effort** in **Tools > Options** (1 is normal;
up to 10). A longer search takes more time and may still find no plan.

**Unverified plans.** When a plan couldn't be fully checked (for example, a drawing
with touching or uncertain outlines) or only the safest route was found, the outcome
reads **Unverified plan** and the plate's line says **UNVERIFIED**. Read every issue and
look at the plan on the plate, especially its lead-ins and cut order. To use it anyway,
tick **Accept the unverified plan**, then click **Apply**.

**Drawings with separate pieces.** Plan Cutting won't plan a drawing that holds two or more
separate pieces, because the lead-ins for the smaller ones would start inside them. On the
**Drawings** tab, choose **Edit Drawings in Converter**, click
[**Separate**](cad-converter.md#separate) to make each piece its own drawing, then place
those instead of the combined part and plan again. **Place Lead-in** refuses these drawings too.

If the parts came from an older nesting system and every hole shows a short line from
its middle to its edge, the drawing has lead-ins cut into it. Close Plan Cutting, use
[Nest > Remove Imported Lead-ins](edit-plates.md#imported-lead-ins) and plan again.

### A drawing's outline is open {#fix-drawing}

The plate's line names a drawing whose outline doesn't close, so OpenNest can't tell what
to cut. The Drawings list shows the same warning before you plan.

1. Click **Fix Drawing...** in Plan Cutting. Or, with Plan Cutting closed, right-click the
   drawing in the Drawings list and choose **Fix Drawing...**.
2. Read which outline will change and by how much, then confirm. Parts stay where they
   are, and you can undo it.
3. If the drawing came from the Drawing Library, OpenNest offers to save the fixed drawing
   there. Until you do, new nests get the drawing with the gap.

OpenNest closes gaps up to 0.001 in (0.025 mm). A wider gap may be a missing line, so
fix it in CAD. Parts that already have lead-ins aren't changed: unlock them if they're
locked, then plan their cutting again.

**Stale plan.** If the plate changed after planning, **Apply** does nothing and asks
you to replan.

!!! note "Applying a plan isn't approval to post"
    OpenNest checks the nest again when you post, whatever the plan said. See
    [Check a nest](validate.md#before-posting).
