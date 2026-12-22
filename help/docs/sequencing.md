# Cut order, simulation and cut time

The cut order is the order the parts on a plate are cut in. [Plan
Cutting](cutting-planner.md) chooses it for you, with the lead-ins and rapids, and is
the usual way to set it. This page covers changing the order yourself, watching the cut
play out, and estimating how long it takes.

When you change the order after planning, plan the cutting again (with **Keep current
part order** ticked to keep your order), or run [Validate Nest](validate.md#validate-nest)
to check the rapids.

## Sequence parts {#sequence-parts}

**Plate > Sequence Parts** has two ways to set the order yourself:

| Command | What it does |
| --- | --- |
| **Manual Sequence** | You click the parts one at a time. |
| **Sequence by Path** | You draw lines over the plate, and parts are cut in the order the lines pass them. |

Turn on **View > Draw Rapids** to see the route between parts. Rapids the head makes
raised are drawn as a bolder green dash-dot line, as in the cut simulator.

### Manual sequence {#manual-sequence}

1. Choose **Plate > Sequence Parts > Manual Sequence**.
2. Set **Sequence** to the position to start from (1 for the first part).
3. Click the parts in the order they should be cut. Each click puts that part at the
   current number, and the number goes up by one.
4. Click **Done**, right-click or press ++esc++ to finish.

### Sequence by path {#sequence-by-path}

Sequence by Path is quickest for rows and columns of parts. Open it with **Sequence by
Path** on the toolbar or **Plate > Sequence Parts > Sequence by Path**.

1. Drag a line over the plate through the parts you want cut first. Their numbers update
   as you drag. Each part goes to the line that passes closest to its middle.
2. Let go, then drag the next line. The jump between lines is a rapid and doesn't pick
   up parts. To add a single part, click it.
3. Parts no line has reached yet are drawn faded. They're cut last, in the order of the
   line they're nearest to.
4. Click **Done** or press ++esc++ when you're finished.

**Undo Line** (++backspace++ or ++ctrl+z++) removes the last line. **Clear** (or a
right-click) removes them all and puts the order back as it was when you started.

### What stays fixed {#fixed-order}

- **Cut first** drawings, such as a test square, are always cut before everything else.
  Tick **Cut first** in the drawing's properties (double-click it on the **Drawings**
  tab).
- A cut-off that crosses parts is moved ahead of them, and one that splits the whole
  sheet is cut last, whichever way you order the parts.

## Simulate cutting {#simulate-cutting}

**Simulate Cutting** on the toolbar (or **Plate > Simulate Cutting**) plays the cut on
the plate view: the head moves along each lead-in, cut and rapid in order, and parts
not reached yet are drawn faded.

Rapids are drawn as thin blue dashes. A rapid made with the head raised (over parts
already cut, out of a cutout's slug, or longer than **Safety raise rapids over** in
[Cutting Parameters](cutting-planner.md#cutting-settings)) is drawn as a thicker green
dash-dot line, so raised travel stands out.

- **Play / pause** (++space++), **Restart** (++home++) and **Jump to end**.
- **◀◀ Part** and **Part ▶▶** (++page-up++, ++page-down++) go to the previous and next
  part; **◀ Cutout** and **Cutout ▶** (++ctrl+left++, ++ctrl+right++) go to the previous
  and next cutout or perimeter. ++left++ and ++right++ step one move.
- Drag the slider to scrub through the cut. **Speed** sets how fast it plays.
- **Skip pierces in playback**, on the **Settings** tab, plays straight past each pierce
  so the head keeps moving on thick plate. The time still counts every pierce, and the
  choice is remembered.
- The window shows the time so far and the total, which part is being cut, and its
  drawing.

While the simulator is open the nest is for viewing only: you can zoom, pan and move
between plates, but selecting and editing parts, the menus, toolbars and lists, and
**Undo** are off until it closes. Click **Done** or press ++esc++ to close it; closing
the nest closes it too.

The time uses the same settings as Calculate Cut Time (below): the outside and hole
feeds, the nest's machine, whose acceleration times the moves, and **Skip etch-only contours**.
Rates the nest's machine sets for its thickness are used the same way, noted on the
**Settings** tab.

### Heat map {#simulate-heat}

**Heat** on the simulator's **Status** tab colors the sheet by how hot the cut has made
it, so you can see where heat builds up and compare cut orders. It needs the nest's
thickness, and uses the grade's [heat properties](machines.md#material-heat) from the
machine.

- **Now** shows the heat in the sheet at the current moment. Heat spreads out and fades
  as the cut moves on, and slugs that drop out take their heat with them.
- **Peak so far** shows the hottest each spot has been up to this point, so areas the
  cut has kept coming back to stand out.
- **Off** hides the map.

![Cut Simulator heat map, Peak so far](images/simulate-heat-peak.png)

![Cut Simulator heat map, Now](images/simulate-heat-now.png)

The scale at the top right of the plate view labels the colors in degrees above room
temperature: red is the hottest half percent of the whole cut (here 159 °C or more),
pale blue is barely warm, and spots under 10 °C aren't colored. Under the **Heat** list,
the simulator shows the hottest temperature, the material, and whether the sheet is
cooled by air alone or also by the support bed. **Heat input** on the **Settings** tab
is the torch power that stays in the sheet (1000 W unless changed).

The temperatures are estimates, not measurements: use them to compare cut orders of one
plate, not as real readings.

## Calculate cut time {#cut-time}

**Nest > Calculate Cut Time** shows how long the nest takes to cut and where the time goes.

1. The window opens with the time already worked out for the nest's machine (the one chosen
   in **Nest > Machine**). The bar under the time shows what it is spent on: each color
   matches a line of the **Breakdown** tab, and pointing at one shows its name and time.
2. **Timed with**, on the left, lists the machine and its values. To try others, change the
   **Outside feed**, **Hole feed**, **Rapid**, **Pierce** or **Skip etch-only contours**. The
   times update as you go. **Reset** puts back the values the window opened with. **Nest
   totals** below gives the lengths and the number of pierces.
3. The tabs show where the time goes:
    - **Breakdown**: the whole time split into outside cutting, hole cutting, lead-ins and
      lead-outs, pierces, etching, travel, travel with the head raised over cut parts, and
      clamp removal, each with its share, distance or count. The last line is how much of
      it the machine spends speeding up and slowing down for corners.
    - **Drawings**: each drawing's parts on every sheet together, the most time first, with
      the average time for one. Cut-offs and clamp removal have their own lines.
    - **Plates**: each plate's time for one sheet and for all its sheets.
    - **Parts**: each part's time on one sheet, including the travel to reach it, and its
      share of the sheet. Cut-offs are listed too.

    Columns for etching, lead-ins, raised travel and clamps show only when the nest has some.
    **Copy** puts the open table on the clipboard, ready to paste into a spreadsheet.

Each head raise adds the machine's [**Head raise time**](machines.md#machine-process) to its travel. If the machine
doesn't set one, only the travel counts.

Feeds are per minute in an inch nest and per second in a millimeter nest.

The acceleration always comes from the nest's machine. So does the rapid, when the machine has a
**Rapid speed**, and so do the feeds and pierce time, when the machine sets [cut-time rates](machines.md#machine-process) for the nest's material and
thickness; the window then says **Process rates from** *machine* **for** *material and
thickness*. Changing a value the machine sets lasts only until you close the window. Any
rate the machine doesn't set starts at the value you last used on this PC: closing the window
keeps your changes to those, and the cost estimate and nest report use them too. Click **Reset**
first if you were only trying values out. An etch feed set
on the machine times the etching; there is no box for it.

To turn the time into money per drawing and per plate, use
[**Nest > Cost Estimate...**](cost-estimate.md).

!!! note "An estimate, not a quote"
    The acceleration comes from the machine in **Tools > Machine Configuration...**. A
    machine shown as **(placeholder acceleration)** has no measured limits yet, so its times
    are rough. A nest with no machine shows **None (full speed)**, which ignores
    acceleration and reads low.
