# Auto Nest

Auto Nest lays out every part you still need on as many sheets as it takes. By default
it never touches a plate that already has parts: the sheets it makes go onto empty
plates. To fill the space left on the nest's plates instead, see
[Use the current plates](#plate-source). Nothing is added to the nest until you keep
the result.

Open it with **Auto Nest** on the toolbar or **Nest > Auto Nest**. For a short
walk-through, see [Your first nest](first-nest.md#run-auto-nest).

## Choose the parts {#parts}

The dialog shows the parts on the left, the sheets on the right and the nesting options
below them. Drag its edges, or the bar between the two lists, for more room; it opens at
the same size next time.

![Auto Nest dialog](images/auto-nest-parts.png)

1. **Nest** is how many of each drawing to nest. It starts at the number still to be
   nested (the full quantity, less any already on plates). Set it to 0 to leave a
   drawing out of this run.
2. **Priority** decides which parts get space first. Higher numbers go first, and when
   not everything fits, the highest numbers are the ones placed. Every part starts at 10,
   which treats all parts alike. Give one part a higher number to put it ahead of the
   rest, or a lower one, such as 5, to place it last.
3. **Rotation** says how a part may be turned. **Any** lets OpenNest choose, and most
   jobs should. Click it to set a **Start**, **End** and **Step** in degrees for this run;
   **Any Rotation** takes the limits off again.
4. What this run will nest, and on which sheets. **Start Nesting** is grayed out while
   there are no parts to nest.

Left of **Nest**, the gray **Required** and **Placed** columns show how many of each
drawing the nest needs and how many are already on its plates. A drawing that's fully
placed and left out of the run is gray. To set every row's **Nest** at once:

- **All Required** sets each **Nest** to the full required quantity, to nest a whole
  order again.
- **Remaining** sets each **Nest** back to what's still left to place (required less
  placed), as the dialog opens.

!!! note "Keep a part to its grain"
    To allow only 0° and 90° for a part with a grain direction, click its **Rotation**
    and enter **Start** 0, **End** 90 and **Step** 90. The row then reads
    **0–90° by 90°**.

## Choose the engine {#engines}

**Nest Engine** picks the nesting engine. The engine chosen on the toolbar is
selected when the dialog opens. The open list, here and on the toolbar, describes each
engine beside its name.

![Nest Engine list open in the Auto Nest dialog](images/auto-nest-engines.png)

| Engine | Use it for |
| --- | --- |
| **Default** | Most jobs. It tries Rectangles, Raster, Circles and Irregular, in that order, and keeps the best layout. Because Raster runs early, a run you stop soon still has an interlocking plan. When the job has only one part, it also tries the two remnant patterns, so you can choose between a layout that keeps the drop on the right side and one that keeps it at the top. |
| **Rectangles** | Rectangular and nearly rectangular parts. Each part is packed as its bounding box, so it never tucks a part into another's notch. It is the fastest. |
| **Irregular** | Odd shapes that should interlock. |
| **Circles** | Jobs where every part is round: blanks, washers, flanges. If any part isn't round it places nothing. |
| **Raster** | A fast first plan for irregular parts. It packs them on a fine grid, holes included, in seconds where Irregular can take a minute, at the cost of a little more material. |
| **FlatBar** | Cutting parts from flat bar, one row along the bar. Shaped ends are nested into each other. |
| **Lattice** | Many copies of a few parts. It repeats them in tight rows and pairs. It was called **Fill** before. |
| **Strip**, **Vertical Remnant**, **Horizontal Remnant** | Fixed fill patterns, the same ones used to fill a single plate by hand. Strip fills one strip at a time; the remnant patterns keep the largest drop on the right side or the top. |

++ctrl+f++ while placing a part ([Place parts](edit-plates.md#place-parts)) fills with the
chosen engine when it's Lattice, Strip or a remnant pattern, and with Lattice for any other
engine.

Whatever the engine, Auto Nest first puts small parts inside the holes of larger parts
where they fit.

Irregular also tries nesting each part type with three or more copies as one group,
which makes parts easier to sort and package off the table. It keeps the grouped layout
only when it beats mixing the types, so grouping never costs you sheet.

## Common lines {#common-lines}

Two parts placed one kerf apart, straight edge to straight edge, can share one cut
and save the part spacing between them.

![Common Lines list open in the Auto Nest dialog](images/auto-nest-common-lines.png)

1. **Common Lines** says when Auto Nest may place parts that way:
    - **Off** (the default) nests as usual.
    - **When it adds parts** keeps a common-line layout only when it places more parts
      or uses fewer sheets.
    - **Whenever available** also takes one that shortens the cut or uses less
      material, never at the cost of a part.

![Drawing Properties with Allow common line ticked](images/drawing-properties-common-line.png)

1. Only drawings with **Allow common line** ticked take part. Double-click a drawing on
   the **Drawings** tab to open **Drawing Properties** and tick it. It's off by default
   because a shared edge is cut from the centerline, which some customers' edge-quality
   requirements don't accept.

A drawing pairs only with copies of itself, and only when it may turn half a turn. The
kerf comes from the nest's machine for its material and thickness.

The choice is saved with the nest. ++ctrl+f++ fill doesn't use it. New nests start from
**Common lines** in [**Tools > Nest Defaults...**](nest-settings.md#nest-defaults). To join parts by hand, and
for how they're cut and posted, see [Common lines](edit-plates.md#common-lines).

## Minimize rotations {#one-way}

To nest tightly, Auto Nest turns copies of a part freely: one column half a turn from
the next, or triangles at several angles on one sheet. Whoever stacks the cut parts
then has to turn every copy that lies differently from the rest.

Tick **Minimize rotations** to tidy that up. After
nesting, Auto Nest turns each copy lying differently from most copies of its part on
that sheet back the same way, if it fits in the spot it already had. The layout itself
doesn't change: same sheets, same parts, each copy where it was. Copies that only fit
turned, like triangles nested in pairs, stay turned, so the nest never gets worse.

A copy that looks the same after a turn, like a plain rectangle turned end for end,
doesn't count as turned. Holes and notches count: a plate with an off-center hole turned
end for end is turned.

The choice is saved with the nest. New nests start from **Minimize rotations** in
[**Tools > Nest Defaults...**](nest-settings.md#nest-defaults). ++ctrl+f++ fill doesn't use it.

## Use the current plates {#plate-source}

**Plates**, beside **Stock**, says where the parts go. It opens on **New plates** each
time.

- **New plates** lays out fresh sheets: the [sheet sizes](#stock-options) you offer, or
  sheets like the current plate.
- **Current plates only** fills the free space beside parts already placed, then the
  nest's empty plates, and makes no new plate. It fills beside parts only on rectangular
  plates. On a plate with cut-offs it leaves a drop the cut-offs already free alone, and
  the cut-offs are trimmed around the new parts. It nests around any
  [grain mark you placed](cutting-planner.md#grain-marks-by-hand), as around a clamp.
  The sheet sizes are hidden, since none are used.
  Beside placed parts it keeps trying the parts in other orders and offers the
  [best layouts](#pick-layout) it finds. A layout that fits more of your
  higher-[priority](#parts) parts always wins; when the same parts fit, the one leaving the
  larger free strip does.
- **Current, then new** fills the current plates first, then lays out new sheets for
  what's left.

The review shows the parts that were already on a plate in gray, so you can see what
Auto Nest added. **Keep** adds it all as one step, so one **Edit >
Undo** takes it back. If nothing fits, a message says so and names the parts it couldn't
place. Current plates are always nested on this PC, never [on the server](#nest-on-server).

## Fill the remaining space {#fill-remaining}

When a customer wants the rest of the sheet filled with one or two other parts, nest the
order first, then use **Nest > Fill Remaining Space...**. It finds the most parts that fit
in the ratio you give, so you don't have to guess quantities. The parts already placed
don't move, no sheet is added, and the part and edge spacing stay as set on each plate.

![Fill Remaining Space window with two parts ticked](images/fill-remaining-parts.png)

1. Tick **Fill** beside each part to fill with. A part that's also on the order can be
   ticked.
2. For two or more parts, set the **Ratio**. 1 and 1 places equal counts; 1 and 2 places
   twice as many of the second part.
3. Every plate that holds parts is filled. Tick **This plate only** to fill just the one
   on screen.
4. Click **Fill**. If parts on the order aren't placed yet, OpenNest names them and asks
   first, since filling may use the space they need. **Stop** drops the search and changes
   nothing.
5. Check the counts and click **Keep** or **Discard**.

![Review of a fill at 1 and 2, with the parts already placed in gray](images/fill-remaining-review.png)

The line of sets gives the counts, here **68 sets: 68 Gusset + 136 L Bracket**. A set is one
round of the ratio. Extras are single parts that still fit after the last whole set, always
fewer than another set. On a plate cut more than once, a part goes on every copy, so the
extras can be a few more.

**Keep** also raises a part's **Required** when the fill places more than the order asked
for, so reports don't show it as extra. One **Edit > Undo** takes back the parts and the
new Required.

**Room for** shows how many of each part would fit if it were the only one ticked, so you can
tell a customer what's possible before they pick. OpenNest counts several parts at once, ticked
parts first; **...** means a part isn't counted yet. You don't have to wait for the counts to
click **Fill**. Two parts share the space, so don't add their numbers together. **?** means
the count failed.

Outlined sheets aren't filled; the window and the review say which plates were left out.
On a plate with cut-offs, a drop the cut-offs already free is left alone.

### Renest with Fillers {#renest-with-fillers}

If you need one more part or set, click **Renest with Fillers** in the review. It nests the
parts already placed and the fillers together, so the placed parts move. Each sheet keeps its
own parts, and none is dropped. It can take several minutes and often finds no more room.

- When it fits more, a second review shows the new layout. **Keep** uses it; **Discard** goes
  back to the first fill.
- When it doesn't, OpenNest says why and the first fill is still there to keep.
- **Stop** ends the search and keeps the best layout found so far.

A plate with cut-offs, common-line parts, display-only parts or lead-ins can't be renested,
because that work would be lost. The review says which plates and why. Applying Plan Cutting
adds lead-ins, so renest before you plan, or use **Plate > Remove Lead-ins** first and plan
again after.

## Sheet sizes and stock {#stock-options}

With **Choose from these sheet sizes** off, Auto Nest uses sheets the size of the plate you're looking
at, with that plate's spacing. Turn it on to let Auto Nest choose from several sizes.

![Auto Nest dialog with the sheet sizes turned on](images/auto-nest-stock.png)

1. **Choose from these sheet sizes.** Tick to offer a list of sizes.
2. The sheet sizes on offer. Type each **Size** as width x length, for example
   `60 x 120`. Type in the blank last row to add a size. To remove one, click the gray
   box at the left of its row and press ++delete++.
    - **Use:** untick a row to leave it out of this run without deleting it.
    - **Qty:** how many of that sheet you have. Leave it blank for no limit; the
      row then shows **No limit**.
    - **Cost** is the price of one sheet. Either leave every cost at 0, which makes Auto
      Nest use the least material, or give every row a cost to have it spend the least
      money. Don't mix the two.
    - **Source** says where a row loaded [from MaterialLedger](#materialledger) came
      from. It's blank on rows you type.
3. **Salvage Rate.** How much of a usable offcut's value counts as saved. At 50%,
   leftover material that can go back on the rack counts half its cost (or area).
   Set it to 0 to count only what you buy.
4. **Min Salvage Size.** Offcuts smaller than this, in the nest's units, count as
   scrap.
5. Click **Start Nesting**.

The sizes, costs and salvage rate are saved with the nest, so they're filled in the
next time you run Auto Nest on it.

### Stock from MaterialLedger {#materialledger}

If your shop tracks sheets and drops in MaterialLedger, Auto Nest can offer the stock
that's free right now. Set it up once on each PC: in **Tools > Options**, on the
**MaterialLedger** page, enter the ledger's **URL:** and **API key:**, click **Test
Connection**, then **Save Ledger**. The nest needs a material and a thickness (**Nest > Edit**).

1. Tick **Choose from these sheet sizes** and click **Load from ledger**.
2. The ledger's free full sheets and drops of the nest's material are added as rows,
   each with how many are free. Rows you typed yourself stay. Point at a row to see its
   item codes and rack locations.
3. Lower a ledger row's **Qty**, or untick **Use**, to keep stock out of the run. You
   can't change a ledger row's size or cost.

The line beside the button sums up what was loaded, or why nothing was (for example, no
mapping for the material, or the ledger can't be reached).

- **Substitutes.** Stock the ledger accepts in place of the nest's grade reads, for
  example, **A1011 P&O for HR** in amber. It's ticked like the rest; untick **Use** if
  you don't want it.
- **Drops** of the same size share one row. An irregular drop shows **(irr.)** and is
  offered as the largest rectangle that's safe to use.
- **Costs.** While any ledger row is ticked, Auto Nest uses the least material and
  ignores the costs on rows you typed. The summary line says so.
- **Nothing is reserved.** The stock is what was free when you loaded it; someone else
  can take the same drop first. Hold the sheets in MaterialLedger.

When you keep the result, each sheet cut from ledger stock remembers its item code. The
**Plates** tab shows it when you point at the plate. Ledger rows aren't saved with the
nest. In Database mode the status bar shows the nest's [ledger holds](nest-server.md#ledger-holds).

## Watch it run {#progress}

The **Nesting Progress** window opens tall, most of the screen's height, so the layouts
are easy to read. Under **TOP LAYOUTS** it shows the best layouts found so far, best
first, each with its sheets and the free strip its last sheet leaves. Each one places the
parts differently: the same layout on a larger sheet isn't listed again. Each layout's
line gives the total area of its sheets (square feet, or square meters in a metric nest);
the layouts after the first also say how much more or less sheet they take than the
first, such as **392 sq ft (+1.6% vs best)**, and how many more or fewer parts they place
when that differs. **Stop** throws
the run away and leaves your nest as it was. See
[Your first nest](first-nest.md#run-auto-nest) for a picture.

### Pick a layout {#pick-layout}

- **While it runs:** click a layout and **Use This Layout** (or double-click it) to stop
  the search and use that one.
- **When the search ends** with more than one layout, the line at the bottom turns
  green and says **Search finished. Pick the layout to use.** The title changes to
  **Nesting Finished**. The engine's pick is marked **Best**. Select one and click
  **Use This Layout**, or **Discard** to throw them all away.

A layout you picked goes straight onto the nest, without the
[Keep or Discard review](#review); you already chose it. If parts couldn't be placed, a
message names them afterwards. The review still opens when there was only one layout to
choose from, for [server nests](#nest-on-server), and on [current plates](#plate-source)
when parts went both beside placed parts and onto empty or new plates.

## Nest on the server {#nest-on-server}

In Database mode, a big job can run on the nest server instead of tying up your PC.
Tick **Nest on the server** before you click **Start Nesting**. Auto Nest
remembers the choice. It's grayed out for plug-in engines, which run only on your PC, and unless **Plates** is
**New plates**.

- The server nests one job at a time. The progress window shows your place in the queue,
  then the server's stage and its **Best plan so far**. The server has no time limit, so
  it can take longer than a run on your PC, but it finds the same nest.
- **Stop**, or closing the progress window, stops the job on the server as well.
- If the server can't take the job, OpenNest asks whether to nest on this PC instead.
- If OpenNest isn't in front when the job ends, Windows shows a notification. Click it
  to go back to the result.
- Your PC checks the result and shows the usual review. **Keep** and **Discard** work as
  they do for a run on your PC.

A result you haven't kept or discarded waits on the server, for example one that
finished after OpenNest closed. Find it in [My Server Jobs](nest-server.md#server-jobs).

## Keep or discard the result {#review}

When Auto Nest chose the layout for you (see [Pick a layout](#pick-layout)), it shows
the result for you to keep or discard:

![Review Auto Nest window](images/auto-nest-review.png)

1. Every sheet in the result, with its size, part count and utilization. A layout cut
   more than once is shown once, titled with its sheet numbers and count, for example
   **Sheets 2–4 (×3)**.
2. Totals for the run. When the sheets have costs, the gross cost and salvage credit
   are listed too. Any part that couldn't be placed is named here with the reason.
3. **Keep** (++enter++) puts the sheets on empty plates in the nest. **Discard**
   (++esc++) drops the whole result.

### When the result fails its check {#validation-problems}

Auto Nest checks every layout before you see it. If a layout breaks a rule (parts
overlapping or closer than the part spacing, off the sheet, on a clamp, or turned
outside their rotation limits), the **Auto Nest — validation problems** window lists
each problem first.

- **Discard** leaves your plates unchanged. Try another engine, or check the drawings
  for bad geometry.
- **Keep anyway** goes on to the review. If you keep the layout, **View > Overlap
  Check** is turned on so the overlaps are shaded on the plates. Fix them before you
  plan the cutting; see [Check a nest](validate.md#overlap-check).

### Clamps removed {#removed-clamps}

When a part only fits by moving a clamp out of the way, Auto Nest may remove the
clamp as a last resort. After you keep the result, a message names each removed clamp
by sheet and the time it adds. Move those clamps before cutting.
