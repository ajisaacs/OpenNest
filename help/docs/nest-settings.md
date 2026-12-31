# Nest settings

This page covers the settings that belong to a nest, the defaults new nests start
from, OpenNest's own options, and how to get a nest out as files and reports.

## Typing sizes {#typing-sizes}

Size and spacing boxes show their unit beside the number. You can type a value in other
units and OpenNest converts it to the nest's: `10 mm`, `2.5 cm`, `1 m`, `0.5 in`,
`1 ft`, or a fraction such as `3/8"` or `1-1/4`.

**Thickness** boxes (in **Nest > Edit** and when you save to the Drawing Library) list
steel gauges (26 to 3 ga) and plate fractions (1/16" to 2") with their decimals. Pick
one, or type a gauge (`16ga`, `#16`), a fraction (`3/32`) or a decimal. Text OpenNest
can't read stops **Done** or **Save** instead of being read as zero.

## The nest's details {#nest-info}

**Nest > Edit**, or a click on the material in the status bar, opens **Edit Nest**.
Right-click the material in the status bar for **Edit Nest...** and **Show in Machine
Configuration...**, which opens the nest machine's settings for this material; see
[Machines](machines.md). The material shows in red until the nest has both a material and a
thickness, and in amber when the nest's machine has no cutting settings for that material
and thickness; hover over it to see which is missing.

**Info** tab:

- **Name.** In Database mode you can rename the nest here. In File mode the name is the
  file name; change it with **File > Save As**.
- **Customer**, **Job #**, **Made By** and the dates it was made and last changed. A blank **Made
  By** starts with your name: the one you last typed there, or your Windows user name.
  The arrows on **Customer** and **Job #** list ones you have used before (in Database mode,
  also those of nests saved on the server); you can still type a new one. **Job #** lists
  only the chosen customer's jobs, or all of them while **Customer** is blank. Changing
  the customer clears the job number. Picking a job number replaces what is in the box. To
  enter several, type them separated by commas.
- **Status:** **Draft**, **Quote**, **To Be Cut**, **Has Been Cut** or **Superseded**; see
  [Nest status](nest-server.md#nest-status).
- **Material:** **Material** and **Thickness**. **Material** is the material
  and grade together, such as **Mild Steel HR**, and lists those the nest's machine has in
  **Tools > Machine Configuration...** (every machine's, for a nest with no machine). You can
  type one that isn't listed: a known material name followed by a grade reads as that
  material and grade. The **Thickness** list starts with the thicknesses the machine has for
  the chosen material, under the names its configuration gives them (such as **16 ga SS -
  0.06**), above a line, then the standard gauges and fractions. Typing a configured name
  picks the machine's thickness. The thickness's name comes with it: the configured name,
  or the nearest standard gauge or fraction; a name a nest already has stays until you
  change its thickness or material. Together with
  the [machine](machines.md), they decide the starting lead-ins, kerf and cut-off settings.
  When the machine has no settings for the material and thickness, an amber line under them
  says so, and this PC's cutting settings are used.
- **Process:** shown when this material and thickness can be cut more than one way, such as at
  260 A or 130 A on the Hypertherm Phoenix plasma, or with a laser
  [cut profile](machines.md#cut-profiles) (lens, nozzle and gas). **Default** uses the first one
  in the post's settings or on the thickness's **Cut Profiles** tab; anything else is kept with this
  nest. Only processes set up there are listed. If the one a nest uses is later removed, posting
  stops until you pick another.
- **Units:** **Inches** or **Millimeters**.

**Defaults** tab: the **Size**, **Part Spacing**, **Edge Spacing** and **Quadrant** that
new plates in this nest get, and the **Sheet cost** of one sheet of that size, which the
[cost estimate](cost-estimate.md#sheet-cost) uses for plates of the default size without
a cost of their own (blank for none). Check **Also use these defaults for new nests** to save
the size and spacing for every new nest as well; the sheet cost stays with this nest. **Notes** tab: free text saved with the nest.

To change one plate instead, use **Plate > Edit**; see
[Edit a plate by hand](edit-plates.md#plates).

## Defaults for new nests {#nest-defaults}

**Tools > Nest Defaults...** sets what **File > New** and BOM import start from: the
[**Machine**](machines.md#default-machine) and **Units**, the **Plate Size** (**Width**
and **Length**), the **Quadrant** (click one to select it), the **Spacing**
**Between parts** and from each of the **Plate edges**, and under **Auto Nest** the
[**Common lines**](auto-nest.md#common-lines) and
[**Minimize rotations**](auto-nest.md#one-way) choices new nests start with. Click
**Save**.

**Plate > Set as Default** and **Tools > Save Current Plate as Defaults** copy the current
plate's size and spacing into those defaults in one step.

In Database mode the server keeps one shared copy of the nest defaults; see
[Shared settings](nest-server.md#shared-settings).

## Options {#options}

**Tools > Options** holds settings for OpenNest on this PC. Pick a page in the list on
the left. **Save** keeps the changes on every page except where a button below says it
saves at once; **Cancel** drops the rest.

**General**

| Setting | What it does |
| --- | --- |
| **Create a new nest on startup** | Opens an empty nest with your nest defaults each time OpenNest starts. |
| **Color scheme:** | The colors of plates, parts and cut paths. |
| **Clone push placement:** | Where ++shift++ + click and ++ctrl++ + click [push a placed part](edit-plates.md#place-parts). Every push goes toward the plate's origin corner. **Closest to origin** tries a sideways push first and an up-or-down push first, and keeps whichever ends nearer that corner; **Push horizontally first** and **Push vertically first** always push in that order. |
| **Temperature unit:** | Shows heat readings in the cut simulator and Plan Cutting's heat start limit in **Celsius (°C)** or **Fahrenheit (°F)**. Settings and files keep degrees Celsius. |
| **Printout bend angle:** | The angle [part printouts](#export) label each bend with. **Bend angle (SolidWorks)** is measured from flat, so a right-angle bend reads 90° and a slight bend reads near 0°. **Included angle (press brake)** is the angle left between the flanges, as the press brake simulator shows it: 180° less the bend angle. **Both angles** (the default) shows the bend angle, then the included angle marked *incl.* |
| **Dimension text size:** | The size of the values **Tools > Dimension** draws on the plate, from 6 to 24 pt (11 pt by default). The sample below the box shows the size as you change it. |

**Nesting & Cutting**

| Setting | What it does |
| --- | --- |
| **Auto-size plate factor:** | The step **Plate > Resize to Fit** rounds plate sizes up to. |
| **Cut planning effort:** | How long [Plan Cutting](cutting-planner.md#not-ready) searches on hard plates: 1 is normal, up to 10. |

**Fill Strategies**: the fill methods the engines try, in order. Clear a strategy's box
to skip it. Leave them as they are unless you're asked to change them.

**Post Processors**: the posts on **Nest > Post** and the toolbar's **Post** button.
Clear a post's box to take it off both on this PC, for a machine your shop doesn't run
or a post that isn't ready yet. It still loads, so its materials stay available;
tick it again to bring it back. New posts show until you hide them. A hidden post is still
used, and listed, for nests on a machine [set to post with it](machines.md#machine-post).

**Nest Server**: the [nest servers](nest-server.md#change-server-address) this PC uses.

- **Saved servers** lists each server's **Name** and **URL**. Type in the blank last
  row to add one. To remove one, select its row and click **Remove Server**.
- **Active server:** is the one Database mode uses; it's marked **Active** in the list.
  You can't remove the active server until you choose another.
- Changes here are kept when you click **Save**.

**MaterialLedger**: the ledger **URL:** and **API key:**, for
[stock from MaterialLedger](auto-nest.md#materialledger). **Test Connection** checks
them; **Save Ledger** saves them at once. Leave **URL:** blank to turn the ledger off.

**Updates**

| Setting | What it does |
| --- | --- |
| **Install:** | Which versions this PC installs. **Stable releases only** (the default) takes full releases. The development-build choices also take the newest test build, made from every change as it's finished: **Development builds, at most once a day**, **Development builds, at most once a week**, or **Every development build**. Keep PCs that cut production work on stable releases. Takes effect after a restart. |
| **Feed URL:** | Where OpenNest checks for [updates](#updates). Leave it blank to get them from the nest server in Database mode (or GitHub if the server has none), and from OpenNest's GitHub releases otherwise. **Save Feed URL** saves it at once. Takes effect after a restart. |

## Updates {#updates}

The status bar shows which version of OpenNest is running. A copy installed with the
OpenNest installer checks for a new version a minute after it starts and downloads it in
the background. When it's ready, a green up arrow appears beside the version in the
status bar; point to it to see the new version. Click it to restart into the new version,
and save your work first, because an unsaved nest is lost. If you don't, the new version
installs the next time OpenNest starts.

- **Help > Check for Updates...** checks now, even when **Install:** is set to once a day or
  once a week. If you're up to date, it says so.
- **Help > About OpenNest** shows the version and the releases page.
- A copy that wasn't installed with the installer, such as one unzipped to a folder,
  can't update itself. **Check for Updates...** offers to open the releases page so you
  can download the new version.

## Machines and posts {#machine-configuration}

**Tools > Machine Configuration...** lists your machines. For each one you set its
materials, grades and thicknesses, with the lead-ins, lead-outs, kerf, tabs, pierce and
cut-off settings for each thickness, its plate sizes, its clamps and their clearance, its
[support bed](machines.md#support-grid) and its acceleration limits for
[cut time](sequencing.md#cut-time). Right-click a machine and choose **Copy Machine** to
start a new one from its settings. See [Machines](machines.md) for how a nest uses them.

Each post processor has its own settings, shown when you [post](first-nest.md#post).
OpenNest saves them for next time. In Database mode, machines and post settings are
[shared by every PC](nest-server.md#shared-settings).

## Save and export {#export}

- **File > Save** (++ctrl+s++) and **Save As** save the nest: to a `.nest` file in File
  mode, or to the [nest server](nest-server.md) in Database mode.
- **File > Save Copy as .nest File...** writes a `.nest` file in either mode, to share
  or back up. It doesn't change where **Save** goes.
- **File > Export Plate...** saves the current plate as a **DXF file** (pick the
  version, R14 through 2018, in the save window's file type), an **SVG file**,
  an **image** as it's shown on screen (`.jpg`), or a text file of each part's
  **locations and rotations**. **SVG for laser software, e.g. LightBurn (*.svg)** saves
  only what gets cut or marked, without the plate outline, rapids or uncut tabs, with
  each kind of line in its own color so it lands on its own layer.
  The save window starts on the type you picked last time (DXF 2004 the first time).
- **File > Export All Plates...** saves every plate at once. Pick one **File name**,
  **File type** and **Save in** folder, then **Export**: each plate gets its own file with
  its plate number on the end, such as `N26-0001-P1.dxf`. Empty plates are skipped. The
  window shows which files it will write, asks before replacing any that are already
  there, and **Cancel** stops a long export. It starts on the type and folder you used last.
- **File > Nest Report...** opens a PDF report of the whole nest in a window, with
  **Save As...** to keep it as a file and **Print...**: each sheet layout, every part
  with its size, weight, and how many are needed and nested, utilization and any
  shortfall (marked **SHORT**). The report doesn't post or check the nest.
  On each sheet layout, every part carries its ID from the parts table. A part too thin
  to hold its ID gets it just outside, on a thin leader line. Parts are also filled in
  their drawing's color, and that color sits beside the ID in the parts table, so you
  can match parts that have no room for an ID. A part held by tabs has a **\*** after
  its ID. Etch marks are drawn on each part in green, here and on the part's picture
  on the first page; they are etched on the surface, not cut.
- **File > Part Printouts...** opens a one-page printout for every part in the
  nest, with **Save As...** and **Print...**: the part drawn to fit the page with its
  overall dimensions and any [dimensions](cad-converter.md#dimensions) you added in the
  CAD Converter, the material and thickness in a gray band as on the nest report,
  and a table with its size, cut length, pierce count, area, weight and quantity needed.
  Bend lines are drawn dashed in blue, each labeled with its direction (UP or DOWN),
  angle and inside radius, and etch marks are drawn in green; a key in the drawing's
  corner names them. A label too long for its bend line, or one that would cover part
  of the part such as a hole or an edge, moves beside the bend with a thin leader to a
  dot on it. A part that goes to forming after cutting gets a
  **Goes to forming.** note above the gray band, with its bend count
  and bend lengths. Bend lines in a straight line with the same direction, angle and
  radius, such as one line split by a notch, count as one bend. A bend's length leaves
  out any notch or hole it crosses; when that makes it shorter than the bend from end
  to end, the full span follows in parentheses. A part
  [flipped in the CAD Converter](cad-converter.md#flip) gets a **Cut bottom side up.** note.
  On tread plate, a **TREAD UP** or **TREAD DOWN** note says
  [which way the sheet lies](cad-converter.md#tread-side) instead.
  Choose which bend angle the labels show under **Tools > Options > Printout bend
  angle**. To
  print one part, right-click it in the drawing list and choose **View Part
  Printout...**.
- **File > Export Package...** saves the nest as one zip to email or store, such as for
  an outside quote: a **Parts** folder with a DXF of every part, a part list in Excel
  with quantities, material and thickness, and the nest report.
    - Untick a part to leave it out, such as a test square.
    - **Replace part numbers with generic ones** names the parts after the package
      (RFQ1211-01, RFQ1211-02...), and **Replace the customer with** shows another
      customer, or none when left blank. Either one also hides the nest name and job
      number. If a hidden name would still show somewhere, nothing is saved and a
      message says where.
    - **Etch marks in the part files and reports** puts the etch marks in the DXFs and
      draws them on the nest reports. It is unticked for you with generic part numbers,
      because an etched part number would give the real one away.
    - With generic part numbers, an **Original Names - INTERNAL** Excel file is saved
      beside the zip so you can match the parts up later. Don't send that one. You can
      delete it: OpenNest keeps the same list under **File > Past Packages...**
    - **Check before sending** lists things the other shop will ask about, such as holes
      too small to laser in that thickness, or a package name you have used before.
- **File > Past Packages...** tells you what the generic part numbers stood for. Type a
  part number from the other shop's quote, or your own, in **Find**: the matching
  packages are listed at the top, newest first, and the matching parts are in bold below.
    - **Save Name List...** saves the **Original Names** Excel file again.
    - In Database mode everyone on the nest server sees the same list. If the server was
      off when you exported, the list waits on your PC and is sent the next time you
      export or open this window. In File mode it stays on your PC.
    - Packages exported before this window was added aren't listed, so keep their Excel files.
- Part weights use the nest's thickness and the material's density from **Tools >
  Machine Configuration**, and show in kilograms for a millimeter nest and pounds for an
  inch one. When either is missing, the report shows **-** and says
  what's missing.

## Other ways to add drawings {#add-drawings}

Most drawings come in through the [CAD Converter](cad-converter.md) or the
[Drawing Library](drawing-library.md). Two more ways:

- **Nest > Shape Library** makes simple parts without a DXF: rectangles, rounded
  rectangles, circles, rings, triangles, trapezoids, polygons, L and T shapes, pipe
  flanges, and flat blanks for formed angles, channels and rolled plates. Pick a shape, enter its sizes, a **Name** and a **Quantity**, and click
  **Add to Nest**.
- **File > Import BOM...** in File mode makes nests from a BOM spreadsheet (`.xlsx`) and
  its drawings. See [Import a BOM](#import-bom) below. In Database mode the same command
  makes a [drawing set](drawing-sets.md#import-bom) instead.

### Import a BOM {#import-bom}

1. Open **File > Import BOM...** and choose the **BOM file**: click **Browse...**, paste
   its path, or drop the file on the window. Its parts are listed at once. You can leave
   the file open in Excel.
2. Check the **Drawings folder**. It starts as the BOM's own folder; choose another if
   the `.dxf` or `.dwg` files are somewhere else, and the parts are matched again.
3. Check the **Job name**. Each nest is named after it, with its thickness and material.
4. Fix the rows that aren't **Ready**. Highlighted cells need a value: type the
   **Material**, **Thickness** (`0.375` or `3/8`) or **Qty**. To fill several rows at
   once, select them, type the value and press Enter. Or right-click the selected rows
   and pick the **Material**, **Grade** or **Thickness** from the ones set up in
   **Tools > Machine Configuration...**. For a row with **No drawing
   found**, double-click it and choose the file; if you added the file to the folder,
   press Enter in **Drawings folder** to match the parts again. **Several drawings
   found** means more than one subfolder has a file of that name: double-click the row
   and choose the right one. **Qty "12 EA" not read** means the BOM's quantity isn't a
   whole number: type it in the **Qty** cell. Right-click a row to leave it out.
5. Check **Nests to create**. There is one nest per material and thickness. **Plate
   Sizes** lists every sheet size the machine has for that material and thickness on the
   **Plate Sizes** tab in **Tools > Machine Configuration...**; Auto Nest chooses among
   them, and the first one is the nest's first plate. If the machine lists none, the
   plate from **Tools > Nest Defaults...** is used. To use other sizes for a nest, type
   them, for example `48 x 96, 60 x 120`.
6. Click **Create Nests**. Each nest opens with its drawings and quantities, and Auto
   Nest runs on them one after another. When a search finishes with more than one
   layout you have a few seconds to click the one you want; otherwise the best one is
   used. Click **Stop** to leave that nest and the ones after it for you to nest
   yourself. To only create the nests, untick **Nest after creating** first.

The BOM needs a sheet whose first row has a **File Name** or **Part Name** column; a
sheet named **Parts** is looked at first. **Qty**, **Material**, **Thickness** and
**Description** columns are used when they're there. A part with a blank **Qty** counts
as 1.

If the drawings folder has no drawings of its own, its subfolders are searched, and the
line at the bottom of the window says how many drawings came from subfolders. Point to
a part's **File Name** to see which file it uses.

The part list in a package from **File > Export Package...** works as it is: unzip the
package, choose its **Part List** file, and the drawings are found in its **Parts**
folder.
