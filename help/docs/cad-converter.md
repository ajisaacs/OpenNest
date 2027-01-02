# CAD Converter

The CAD Converter turns DXF, DWG and SVG files into drawings OpenNest can nest. It opens
when you click **Import Drawings** on the **Drawings** tab (or use **Nest > Import
Drawing**) and pick one or more files. Check each drawing here before it goes into the
nest: what you see in the preview is what will be cut.

## The converter window {#window}

![CAD Converter with its areas numbered](images/cad-converter.png)

1. **Drawing list.** Every file you picked, with its size and number of entities
   (lines, arcs and circles). The number on the right is the quantity. Click a drawing
   to check it. To add more files, drag them from File Explorer onto the window.
2. **The tabs along the bottom.** **Drawing** shows the file exactly as it came in, and
   nothing you do changes it. **Part** is what goes in the nest, and where you work on it.
   **Program** shows the contours OpenNest will cut, in order (see [below](#program)). A file
   with a border, title block or other views opens on **Drawing** so you can pick the part; see
   [Customer drawings](#extract-part). A drawing opened from a nest has no **Drawing** tab,
   because the nest doesn't keep the file.
3. **Layers**, **Colors** and **Line Types** in the file. Untick one to leave
   everything on it out of the drawing: dimensions, title blocks, notes or a border.
   **All** and **None** tick or untick every layer. An SVG file's colors are its line
   colors. In a Boxes.py file, green and cyan lines come in on the **ETCH** layer as etch marks.
4. **Bend Lines**, **Breakoffs**, **Tabbed Cutouts** and **Dimensions.** Click **+ Add** to
   add one (**+ Overall** adds the overall dimensions). Expand a section to see what's there;
   select a row to turn on the buttons above it, such as **Edit** and **Remove**. Bend lines are
   found in the file when it's imported. On a full SolidWorks drawing, a line needs its bend
   note beside it, such as *BEND DOWN 90°*, to be found. To add one yourself, click **+ Add** and
   then the line; a gray line left out of the cut works too. **Find in new files**, in the
   **Bend Lines** section, chooses how for files you add from now on; **Auto** suits most files.
5. **Preview.** Scroll to zoom, drag with the middle button to pan, and double-click
   the middle button to fit the drawing. Rulers along the left and bottom edges measure
   in the drawing's units and mark where the pointer is; the grid lines follow the
   ruler marks as you zoom. Right-click a line to change how it's used
   (see [below](#entities)).
6. **Qty** is how many of the selected drawing you need. **Customer** is saved with the
   drawing. Its size and number of entities are below, and a note when it was scaled, such as
   **Scaled 2x: drawing is 1:2**.
7. **The bar under the preview.** Buttons with a green outline show up on the left only when
   the drawing could use them, with how many were found:
    - **Separate (2)** when the file draws more than one part; see
      [Files with several parts](#separate).
    - **Simplify (3)** when runs of short lines could be true arcs.

    The checks are always there. **Dimension** adds [dimensions](#dimensions) by clicking.
    **Holes...** opens the [hole table](#hole-table). **Check Dims...** compares the
    dimensions on the drawing with its geometry; see
    [Checking the drawing's dimensions](#dimension-check). **Holes** and **Check Dims** turn
    red when there's a problem.
8. **Tools** and **View** hold the rest.
    - **Tools > Split...** cuts a part too big for your sheets into pieces. **Scale...** makes
      the drawing larger or smaller; see [Scale a drawing](#scale). **Flip** turns the part
      over to cut it bottom side up; see [Flip a part](#flip). **Simplify...** replaces runs of short lines with true arcs. **Label Box** sets where the part number
      is etched; see [Part number label](#label-box). **Export...** saves the drawing, as it is
      now, to a new file. Pick the file type in the save window: DXF (R14 through 2018), DWG
      (2004 through 2018) or SVG; the save window starts on the type you picked last time. The
      file keeps its layers and includes the bend lines with notes for their direction, angle
      and radius, so if you import it again the bends come back with it.
    - **View > Original** shows the file's geometry as it was read, before any cleanup, faded
      behind the current drawing, so you can compare it with what will be cut. **View >
      Labels** numbers each entity. **View > Symmetry** shows the part's lines of symmetry; see
      [Symmetry](#symmetry).
9. **Accept** adds every drawing in the list to the nest. **Cancel** adds none.

## Choose what's cut {#entities}

Right-click any line, arc or circle in the preview to set what it's for. To set
several at once, click them with ++ctrl++ or ++shift++ held, then right-click one. To
take a whole outline at once, right-click one of its lines and choose **Select Chain**:
it selects every line and arc joined end to end with it. Right-click again to set what
they're for.

![Right-click menu on a hole in the preview](images/converter-entity-menu.png)

1. The menu for the selected hole:
    - **Cut** (the default): cut through.
    - **Etch**: marked on the surface, not cut through.
    - **Display Only**: shown here but not cut or marked.
    - **Exclude** (++delete++): left out of the drawing. Right-click it again and
      choose **Include** to bring it back.
    - **Add Radius Dimension** and **Add Diameter Dimension** (circles and arcs only):
      see [Dimensions](#dimensions).
    - **Use Rounded Corner** and **Use Sharp Corner** (arcs between two straight edges only):
      cut the corner along the arc, or straight out to the point. Use these when a drawing
      shows a corner both ways and the wrong one is cut. The arc is gray while the corner is
      sharp. A corner that **Simplify** rounded can't be made sharp.

Text in the file isn't cut. To engrave it, right-click the text and choose
**Convert "…" to Geometry**; OpenNest asks for an engraving font (`.CHR`) the first
time. The engraving goes where the preview shows the text, turned the same way and with
the same lines.

## Dimensions {#dimensions}

Dimensions show a part's sizes on the drawing while you check it. They're measured from
the geometry that will be cut, so they follow along as you untick layers, exclude lines
or simplify. They never change the part's program, and they don't appear on plates,
reports or exported files (DXF, DWG or SVG).

![Mounting Plate with overall, diameter and radius dimensions](images/converter-dimensions.png)

1. **Overall size:** in the **Dimensions** section, click **+ Overall**. It
   adds the width and the height, below and to the right of the part.
2. **Holes and radii:** select one or more circles or arcs, right-click and choose **Add
   Radius Dimension** or **Add Diameter Dimension**. Only a curve that's cut or etched
   can have one; right-click it and choose **Cut** or **Etch** first.
3. The **Dimensions** section lists each one with its value. Selecting one highlights it
   in the preview.
4. **Remove** deletes the selected dimension.

To dimension anything else, click **Dimension** in the bar under the preview, then click
what to measure. Here it locates the center hole from the plate's left edge:

![Dimension turned on, with the plate's left edge picked and the pointer on the center hole](images/converter-dimension-button.png)

1. **Dimension** is on.
2. The next step is written in the top left corner of the preview.
3. The left edge was clicked first.
4. The pointer is on the hole's center. Click it, then click where to put the dimension.

What you click decides what's measured:

- **A line's length:** click the line, then empty space where the dimension should go.
- **Between two lines:** click one line, then the other, then where to put the dimension.
- **From a line to a point:** click the line, then the end or middle of a line, the center of
  a hole, or the edge of a hole or arc. This is how to locate a hole from the edge of a part.
- **From a hole or arc to a line:** click the circle or arc, then the line. This measures from
  the center. On a large circle, click right at the near or far side to measure from there.
- **A hole or radius:** click the circle or arc, then empty space where the dimension should go.

**Dimension** stays on so you can add several. ++esc++ cancels a pick, and ++esc++ again (or
the button) turns it off. ++delete++ removes the dimension you just placed or clicked.

Drag a dimension by its line or its value to move it, across the part to its other side
if you like. Drag a radius or diameter dimension to swing it around the curve or move it
in or out. Drag a length or distance past either end of its line when the value doesn't fit
between the arrows.

Dimensions are saved with the drawing in the nest.

The dimensions a DXF or DWG already has are shown too, as they were drawn in CAD. They're
there to read while you check the part: they aren't cut, can't be moved, and aren't saved with
the drawing. Their color says whether they agree with the part; see
[Checking the drawing's dimensions](#dimension-check).

## Checking the drawing's dimensions {#dimension-check}

A customer drawing can say one size and be drawn another: someone typed a new number
over a dimension, a view is marked not to scale, or the part is drawn at half size.
OpenNest cuts what is drawn, so it
compares every dimension in a DXF or DWG with the geometry under it when you add the
file. Once you pick a part on the **Drawing** tab, only the dimensions on that part count.

- A file with a dimension that doesn't match, or a view drawn to a scale, turns light red in
  the list on the left, and the line under its name says why, for example
  **2 dimensions differ** or **drawn at 1:2**.
- **Check Dims...** turns red and shows the count, for example **Check Dims (2)**. Click it
  to open the **Dimension Check** window beside the preview.
- The window lists the dimensions: what the drawing says, what the part measures and would be
  cut at, and the result. Rows that differ are red and come first.
- A view drawn to a scale gets one red row at the top, for example **6 dimensions**,
  **Drawn at 1:2, so it would be cut at half size**. Its dimensions are listed below with the
  others, as **Half size (drawn at 1:2)**: the drawing says 0.500 and the part measures
  0.250. OpenNest takes a scale
  from the drawing's dimension style, or from three or more typed sizes that are all off by
  the same simple ratio, such as a half.
- Click a row to see what was measured: a yellow line on the preview runs the way the
  dimension measures, right across the hole for a diameter, and the drawing's dimension gets
  heavier. A thin dashed line leads to the second point when it's off to one side.
- On the preview, each of the drawing's dimensions has the color of its result, even with the
  window closed:
    - **Light blue** matches.
    - **Red** differs, and says what the geometry measures: **10.25 (measures 10.000)**.
    - **Orange** is drawn to a scale, crosses a view shortened with break lines, or is marked
      not to scale. Cut as drawn, the part may not be that size.
    - **Gray** isn't verified. Check it yourself.
- When you click **Accept** with a red file in the list, OpenNest names it and asks
  whether to add it anyway. Fix the drawing in CAD if the dimension is the size you need, or
  [scale it](#scale) if the whole view is drawn at another size.

The results are:

- **Matches**: the geometry measures what the drawing says, to the last place shown.
  `58.0` over a length of 57.8 doesn't match; `451` over 450.8 does.
- **Half size (drawn at 1:2)**, or another size and scale: the drawing says the right size, but
  it's drawn smaller or larger and would be cut that way. [Scale it](#scale).
- **Differs**: the drawing says one size and the geometry is another.
- **Not to scale**: it differs, and the drawing itself marks the dimension NTS.
- **View is shortened with break lines**: a piece of the part is left out of the view, so the
  size on the drawing is longer than what's drawn. The size may be right, but the part would be
  cut as short as it's drawn. Draw it at full length before you use it.
- **Not verified**: OpenNest couldn't compare it, and says why. The dimension isn't
  attached to the part, its text is a note or a thread callout, it's an angle, it's an
  ordinate dimension in a set with no 0 dimension to show where it's measured from, it's
  inside a block, or the number CAD drew isn't what the geometry measures. That last one can be
  a pair of limits, or a dimension that wasn't updated when the part changed.

The part is cut at the size on the **Part** tab, whatever its dimensions say. A
file with no dimensions, or none that could be verified, isn't checked at all, and the
window says so.

A red file isn't always wrong. A drawing with the part at full size and a detail view at
2:1 is flagged for the detail until you [pick the part](#extract-part).

## Scale a drawing {#scale}

OpenNest makes a part full size by itself when every dimension on it that could be checked
agrees on one scale. A part drawn at 1:2 comes in twice as large as it's drawn, the list says
**scaled 2x**, and **Scaled 2x: drawing is 1:2** shows under the list. The **Drawing** tab still
shows it the size it was drawn.

It leaves the size alone when the dimensions disagree, when there are none on the part, and
when inches and millimeters are mixed. A file with several views isn't scaled until you
[pick the part](#extract-part). To set the size yourself:

1. Click **Tools > Scale...** in the bar under the preview.
2. Pick the size:
    - **Full size** shows when the part's dimensions say it's drawn to a scale, such as
      1:2. It's already picked.
    - **The size it is drawn in the file** shows when the part was scaled, and puts it back.
    - **Millimeters to inches** converts a file drawn in millimeters. In a millimeter nest
      it's **Inches to millimeters**.
    - **Multiply by** takes any number: `2` doubles the part, `0.5` or `1/2` halves it.
3. Check **New size**, then click **Scale**.

Everything on the part is resized with it: holes, bend lines, notes and dimensions. The
tabs of breakoffs and tabbed cutouts keep their width.

[Check Dims](#dimension-check) compares the dimensions with the new size straight away, so a
half-size part scaled by 2 turns from red to clear, and a full-size one scaled by mistake
turns red. After a change of units the check still reads in the file's own units, unless its
dimensions were already in the nest's.

## Flip a part to cut it bottom side up {#flip}

Click **Tools > Flip** to turn the part over, left to right, so the side that faced up is face
down on the machine. Use it on signs and on formed parts, or any other part, when the good side
should be down or a bend's marks should be on the other side. **Flip** is checked in the menu
while the part is flipped; click it again to turn the part back.

- Up bends become down bends, and down bends become up, in the bend list and in their notes.
  OpenNest etches marks on up bends, so those move to the bends that are up now.
- Notes and dimensions move with the part but still read normally.
- Other etched lines end up on the back of the part and read backward there. OpenNest tells
  you when there are any; [exclude](#entities) them if you don't want them.
- On tread plate, the [tread side](#tread-side) swaps too.
- The list on the left says **flipped**, and so does the [part printout](nest-settings.md).

To cut some copies each way up, add the file twice and flip one of them.

A drawing already in a nest can be scaled or flipped too: right-click it in the **Drawings**
list and choose **Open in CAD Converter...**. Its parts change on every plate when you click **Accept**,
so check their spacing and plan the cutting again.

## Tread plate: which side the tread is on {#tread-side}

A part cut from tread plate (floor, diamond or checker plate) can come out mirrored if the sheet
lies the wrong way up. OpenNest reads notes such as **TREAD SIDE UP** or **TREAD SIDE DOWN** in the
file, and the list on the left then says **tread up** or **tread down**.

- With no note, or to change it, click **Tools > Tread Side** and pick **Up**, **Down** or **Not
  Set**. It means the part as you see it in the preview. **Drawing Properties** has it too.
- To cut the part the other way up, click **Tools > Flip**. The part and its tread side both turn
  over, so a part drawn tread side down becomes a correct tread side up part.

When the nest's material is tread plate, the side shows above the plate, on the nest report, on the
part printout and on part labels. OpenNest [warns before posting](validate.md#tread-side) when a
side is missing or the parts on a plate don't agree.

## Hole table {#hole-table}

![Hole Table beside the preview of a plate with two hole sizes](images/converter-hole-table.png)

1. **Holes...** opens the **Hole Table** beside the preview.
2. One row for each hole size, by diameter and smallest first, with how many there are.
   The line under the rows counts the holes and sizes.
3. Every hole in the preview takes the color of its row. Closing the table puts the
   normal colors back.
4. **Thickness** checks the holes against the material: sizes too small to laser cut turn
   red, and **Etch Drill Marks** marks them for drilling (see
   [below](#small-holes)).

You can drag the table aside if it covers part of the drawing.

- A round hole is a cut circle, or a ring of arcs on one center, inside the part. The
  outline of a round part isn't a hole.
- A keyed hole, a round hole with a keyway or a flat, gets its own row marked **keyed**,
  after round holes of the same diameter.
- Slots and other shapes aren't listed, nor are etched, display-only or excluded circles.

The table follows the drawing you're checking and updates as you change what's cut. It
only shows; it doesn't change the drawing unless you click **Etch Drill Marks**.

### Holes too small to laser cut {#small-holes}

A laser can't cut a clean hole smaller than the material is thick, such as a .200 hole in
3/8 plate. The converter checks every hole against the nest's thickness:

- When any hole is too small, the **Holes...** button turns red and shows how many, for
  example **Holes (4)**. Point at it to see why.
- In the Hole Table those sizes are red. Change **Thickness** at the top of the table if
  the nest has none or you're checking for another material.
- **Etch Drill Marks** stops cutting the red holes and etches a cross on each center
  instead, as wide as the hole, so the shop can drill them after cutting. The hole stays
  on screen as display only. To cut one again, right-click it and choose **Cut**, then
  exclude its cross.
- Keyed holes are flagged but not marked: a drill can't make the key.

## Symmetry {#symmetry}

Click **View > Symmetry** to check whether the part is the same on both sides. Each line of
symmetry is drawn across the part in purple, as a centerline, and the top left corner of the
preview says how many there are, or **No line of symmetry**. It stays on as you go through the
list, and follows along as you change what's cut. Click it again to turn it off.

- Only what's cut counts: the outline, holes and slits, not etch marks or text.
- Edges and holes may be off by up to 0.005 in (0.1 mm), less on parts under about 5 in across.
- The bend lines are compared too. When they don't match across a line, because a bend is off to
  one side or goes the other way, that line is fainter and the note says so: the flat part is
  the same turned over, but the formed part isn't.
- A round part is symmetric about any line through its center, so two are shown.
- [Separate](#separate) a file with several parts first; it's checked as one drawing.

## Part number label {#label-box}

Plan Cutting can etch each part's number on it, so the parts can be told apart after
cutting. The label box sets where the number goes on each drawing. Nothing is etched
until **Etch part label** is turned on in
[Leads & Tabs…](cutting-planner.md#part-labels).

- Click **Tools > Label Box > Find Best Location**. OpenNest puts the box on flat material
  clear of the edges, holes and bend lines, where it has the most room, level when it can. It
  uses half-inch text when the part has room for it, else 3/8 in, else 1/4 in (12, 9 or 6 mm).
- The box is drawn dashed, with the number inside as it will be etched. Drag the box to
  move it, a corner to resize it (the text is as tall as the box), or the round handle
  above it to turn it, in 5° steps or freely with ++shift++ held.
- Once the drawing has a box, the same menu has **Rotate 90°**, **Make Horizontal** and
  **Remove**. However you turn it, the text never reads upside down.
- The text reads along the box's width and shrinks to fit a short box. If it would end
  up under half the box's height, the box turns red and shows **Too small to etch**:
  nothing is etched there. To run the text up the part, click **Rotate 90°** first, then
  resize the box.
- When not even 1/4 in text fits clear of everything, OpenNest says so and places a box
  for you to move and resize. Until you do, it may cover an edge or a bend line.

The number is the drawing's name in capitals. The etching font has digits, capital
letters and `- _ . /`; spaces and other characters are left out. The box is saved with
the drawing. It doesn't change the part's program and isn't exported to DXF, DWG or SVG.

## Bend lines and bend groups {#bend-groups}

With **View > Show Bend Lines** on, each bend line on the plates is colored by how it runs
against the sheet's grain:

| Line | Bend |
| --- | --- |
| Green, dashed | Across the grain (within 5°): the best direction |
| Yellow, dotted | At any other angle |
| Red, dash-dot | With the grain (within 5°): the most likely to crack |

When **Etch part label** is set to **Part number and bend groups**, Plan Cutting also
etches a letter in a circle beside each bend line: its bend group. **A** is across the
grain and **B** with it, each within 5°; **C** to **L** are the 15° steps between,
counterclockwise from the grain. The grain changes springback, so bends with the same
letter take the same angle correction at the press brake and can be formed together.
The letter doesn't say which way the part bends. It depends on how the part is turned on
the sheet, so it's worked out when the cutting is planned.

- The letter sits just off the bend line, clear of the band the bend forms, of edges,
  holes, other marks and the label box. It's the largest of the label sizes that fits; a
  bend with no room for one gets none. To etch larger or smaller letters, set **Bend
  letter size** in the [cutting settings](cutting-planner.md#part-labels).
- Down bends get no letter: it would show on the outside of the finished bend.
- Parallel bends within 12 in (300 mm) of each other share one letter.
- Bend letters don't need a label box. A drawing without one still gets its bend
  letters, just no number.
- The CAD Converter previews the letters beside the bend lines, as they'd be for the
  part cut unturned on a sheet whose grain runs along X, at the standard sizes.

## Customer drawings with a border and title block {#extract-part}

A customer's drawing often holds more than the part: a border, a title block, tables, an
edge view, details. Such a file opens on the **Drawing** tab, with the view that looks like the
part in color and everything else in gray.

![A customer drawing on the Drawing tab with the suggested view in color and labeled
Part, the border, title block and edge view in gray](images/converter-extract.png)

1. The view OpenNest suggests is labeled **Part**. If it picked the wrong one, such as the
   edge view, click a line of the right one.
2. Click **Use This Part**. The **Part** tab opens with only that view, at
   [full size](#scale).
3. **Drawing** stays as it came in. Go back to it any time to compare, or to pick another view.
   That starts the part over, so OpenNest asks first if you changed anything.

Check the part before accepting:

- OpenNest suggests the largest outline that the drawing's dimensions measure. It is a
  starting point, and on formed parts it can pick an edge view or a detail.
- Lines inside the part that close nothing, such as fold lines, centerlines and the inner line
  of a chamfer, are left out of the cut. They turn gray, and **open lines left out** under the
  drawing list says how many. If one is a real cut, such as a slit, right-click it and choose
  **Include**.
- Where a drawing also extends the edges of a rounded corner to a sharp point, as many do for
  dimensioning, the radius is cut and the extensions are left out. If a corner still comes out
  sharp on the **Part** tab, right-click its gray arc and choose **Use Rounded Corner**.
- Closed shapes inside the part are always kept, and so is anything that looks like a notch
  or like a hole with a gap in it.
- When a closed shape inside takes up more than a third of the part both ways, nothing is left out:
  it may be a chamfer or fold lines and not a hole. Exclude the lines that don't belong yourself
  (see [Choose what's cut](#entities)). Do the same with the outer circle of a countersink, which
  is cut like any other closed shape.
- If you don't pick a part, the **Part** tab holds the whole drawing, border and all, and
  **Accept** adds it that way. Untick layers and exclude lines there when the part can't be
  picked: a view shortened with break lines, or one whose outline doesn't close.
- Some drawings keep the part in a block. The **Drawing** tab shows the blocks that could be a
  part, so pick one as you would any other view. Until you do, it isn't on the **Part** tab.
  Blocks holding text, blocks inside other blocks and blocks placed mirrored or stretched are
  not shown, and bend lines and etch marks inside a block are not brought in.
- Hardware a block draws on one of the part's round holes, such as a weld nut or a stud, stays gray
  and isn't cut, and the line under the drawing says so. The hole is cut at the size the drawing
  itself draws it, so check that size.
- When OpenNest can't tell which view is the part, it suggests none. Click a line of the right
  one.
- **No separate part was found** under the drawing means nothing on it has a closed outline.

## Files with several parts {#separate}

A file can draw several separate parts, such as a sheet of brackets. It comes in as one
drawing, which would cut every part as one. When OpenNest finds two or more parts in it,
**Separate** shows in the bar under the preview with how many, for example **Separate
(4)**.

1. Click **Separate (4)**. Each part is drawn in its own color and labeled with the name it
   will get. Nothing has changed yet.
2. Click **Make 4 Drawings** to make each part its own drawing in the list. **Cancel** or
   ++esc++ leaves the drawing as it was.

If a border or a title block is colored as a part, cancel and
[pick the part](#extract-part) on the **Drawing** tab instead.

To take out only some, select a line of each, right-click and choose **Separate This Part**;
it separates them right away. **Separate All 4 Parts** on the same menu shows the parts first,
as the button does.

Each part keeps what you set on its lines (cut, etch, excluded, breakoffs, tabbed
cutouts and dimensions), and the **Qty** and **Customer**. An SVG's titles name the parts
when the file has them; otherwise each is the file's name and a number, counted in rows
from the top, left to right. A part sitting in another part's hole counts as a part of
its own.

OpenNest won't separate parts that a breakoff or tabbed cutout joins; remove it first.
Changes made on the **Program** tab are lost, so OpenNest asks before it separates.

## SVG files {#svg}

An SVG doesn't always say how big it really is. When a file states its width or height in
real units, such as inches or millimeters, OpenNest uses that. When it doesn't, the **SVG Scale** dialog asks
what one of the file's units is: **1/96 inch (web and Inkscape pixels)**, **1/72 inch
(Illustrator points)**, **1 millimeter** or **1 inch**. The **Imported size** line shows
how big the part comes out for each choice; pick the one that matches the part. **Skip
File** leaves that file out.

### Designs from Boxes.py {#boxes-py}

[Boxes.py](https://github.com/florianfesti/boxes) makes around 200 laser-cut designs,
such as finger-jointed boxes, trays, drawers and living-hinge boxes, from a few
dimensions. It's a separate project that doesn't come with OpenNest, but its SVG files
open directly:

1. Pick a design on the [online generator](https://boxes.hackerspace-bamberg.de/), set
   its dimensions and thickness, set **burn** to 0 (OpenNest allows for the kerf itself),
   and save it as SVG.
2. Open the SVG in the CAD Converter. The file gives its size in millimeters, so the
   **SVG Scale** dialog doesn't ask.
3. Click **Separate** to make each piece its own drawing, named from the design's labels
   where it has them (see [Files with several parts](#separate)). Then delete the 100 mm
   burn-test strip.

A **burn** above 0 makes every part bigger, leaves small loops at inside corners and stops
some outlines just short of closing. OpenNest drops the loops, closes those outlines and
warns you, but the parts are still oversize, so set it to 0.

## Check the program {#program}

The **Program** tab shows each contour OpenNest will cut, in order, with the code it
makes.

![Program tab with the contour list and G-code](images/converter-program.png)

1. The contours, holes first and the perimeter last. Each shows its direction
   (**CW** or **CCW**) and shape.
2. **Reverse Direction** reverses the selected contour. You can also right-click a
   contour for it.
3. The preview. Holes are drawn in blue and the perimeter in green.
4. **G-Code** for the drawing. This is the part's own program; lead-ins, the
   cutting order on the sheet and the machine's code come later, when you
   [plan the cutting](cutting-planner.md) and post.

## Problems on import {#problems}

- **A drawing looks wrong or has extra lines.** Untick the layers or colors that
  aren't part of the shape, or right-click the stray lines and **Exclude** them.
- **"Read from the layout..."** The file has nothing in model space, so OpenNest read the
  layout the drawing is on. Check it is the sheet you meant; its dimensions are checked
  against it like any other drawing's.
- **A file won't import.** OpenNest names the file and the error. Open the file in
  your CAD program, save it again as DXF, and import that.
- **The outline has gaps.** Apart from the tiny gaps it closes in SVG files (see
  [Designs from Boxes.py](#boxes-py)), OpenNest doesn't close gaps on import. The Drawings list
  warns about them, and [Fix Drawing](cutting-planner.md#fix-drawing) can close very small ones.
  Fix wider gaps in CAD.
