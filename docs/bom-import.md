# BOM import

**File > Import BOM...** turns a part list workbook and a folder of drawings into nests. In File
mode `BomImportForm` makes the nests directly, one per material and thickness; in Database mode
the same workbook becomes a [drawing set](nest-storage.md#import-bom-to-a-set-desktop). Both read
the workbook with `BomReader` and match its rows to drawing files with `BomImportRows`
(`src/OpenNest.IO/Bom/`).

## The workbook

- The first sheet whose first row names the drawing files is read, the sheet named `Parts`
  before the others. A workbook with no such sheet is refused with a message, a `Parts` sheet
  without that header included. The file is opened shared, so a workbook still open in a
  spreadsheet program can be read.
- Columns are found by their header, case and outer spaces ignored: `File Name`; `Part` or
  `Part Name`; `Qty` or `Quantity`; `Description`; `Material`; `Thickness`; `Item #`, `Item Number`
  or `Item Num`. `Config` or `Configuration`, `K-Factor` and `Default Bend Radius` are read too. A
  sheet with no `File Name` column names its drawing files in `Part Name`.
- Rows with nothing in any of the columns read are left out.
- A thickness is a number, or text `BomThickness` can read: a decimal, fraction or mixed number
  that may be followed by an inch mark or unit and a name in brackets (`0.375" (3/8)`, `3/8`,
  `1 1/2`, `6 mm`). Text is read with a decimal point, or the PC's decimal comma where it has
  one; a point is never a thousands mark. The unit is not converted: the number is the thickness in the units of the
  nests being made. A gauge alone (`16GA`) is not read and leaves the row needing a thickness.
- A blank quantity counts as 1 and is marked as assumed. Any other quantity must be a whole number
  (`BomQuantity`): `12 EA` or 2.9 is never rounded or taken as 1. Its text is kept
  (`BomPartRow.UnreadQty`) and the row says **Qty "12 EA" not read** (`BomRowStatus.UnreadQuantity`),
  making no nest until a quantity is given. A thousands separator is read only where it is the PC's
  own and every group has three digits: `1,200` is 1200 on a PC that writes thousands so and is not
  read on one with a decimal comma, and `1.200` the other way round.

## Drawing files

`DrawingFileIndex` looks a row's file name up among the `.dxf` and `.dwg` files of the drawings
folder, ignoring case and a `.dxf` or `.dwg` ending; a `.dxf` wins over a `.dwg` of the same name.

- When the folder holds no drawings itself, those of its subfolders are used instead, and
  those of the subfolders of one named `Parts` (a package's layout). Nothing deeper is read, so
  a BOM at the top of a drive of jobs does not go through them all. A folder with drawings of
  its own never looks in its subfolders, so an "old" or "superseded" subfolder is not picked up
  by accident. Rows matched this way are counted in the summary ("3 drawings from subfolders",
  `BomPartRow.FromSubfolder`), and a row's File Name tooltip shows its file.
- A name that more than one subfolder holds is not guessed: the row says **Several drawings
  found** (`BomRowStatus.SeveralDrawings`) until the operator chooses the file.
- A name a file name cannot hold is also looked up as a nest package writes it, with each such
  character a dash (`1001/A01` is `1001-A01.dxf`).

## Nest packages read back

The part list of [File > Export Package](nest-packages.md) imports as it is: its sheet is named
after the package, its names are in `Part Name`, its thickness is text and its drawings are in
`Parts/<material> - <thickness>/` below it. Unzip the package and choose the part list; the
drawings folder is the part list's own. `NestPackageTests.Write_PartList_ReadsBackThroughBomImport`
writes a package and reads it back. A material written as name and grade ("Steel A36") becomes
that material and grade when a machine has them so (`BomMaterial.Resolve`); otherwise the text is
the material's name.

## The dialog (File mode)

- Choosing, dropping or typing the BOM reads it at once; there is no separate step. The drawings
  folder and job name follow the BOM (its folder; its file name without a trailing " BOM" or
  " Part List") until the operator types their own. Changing the folder, or pressing Enter in
  its box, matches the listed rows again and keeps what was typed in them
  (`BomImportRows.Rematch`). A press on the create button that itself loads another BOM or
  folder (it left a box holding new text) creates nothing: the list is shown first.
- Rows with a drawing can have their material, thickness and quantity typed. The value typed
  in one of several selected rows fills them all. Rows without a drawing take one the operator
  chooses (`BomPartRow.ChooseDrawing`), and rows can be left out.
- The parts' right-click menu sets a value from the machines' lists on every selected row that
  has a drawing: **Material** (the names on file), **Grade** (the grades on file for the rows'
  material, when they share one; it replaces the grade the rows name) and **Thickness** (those
  on file for the rows' materials, or every thickness on file when those have none). A list
  with nothing to offer is disabled and its tooltip says why. `BomMaterial` builds the lists:
  - Thicknesses are listed in the units of the nests being made, converted from each
    machine's own units, so the one picked finds that machine's settings again.
  - A grade is not offered when the name and grade together spell another material's name
    ("Aluminum" with grade "5052" beside a material named "Aluminum 5052"): the one cell
    would be read as that other material.
  - Opening the menu commits a cell still being typed in, so the lists are for the rows as
    they stand; text the cell refuses is dropped, as Esc would.
- **Nests to create** lists one nest per material and thickness (`BomImportGroups`) with the
  machine's spacing for it and its **Plate Sizes**: every size the new-nest machine lists for
  that material, grade and thickness (`MachineCuttingDefaults.PlateOptionsFor`), or the nest
  defaults' plate when it lists none. The operator may type others (`BomPlateSizes`; sizes are
  separated by semicolons where the PC's decimal mark is a comma); sizes not retyped keep the
  machine's exact values, not the rounded text. The first size is the nest's plate size; two or more become the nest's plate-size options, among which
  Auto Nest chooses.
- **Create Nests** builds each nest with `BomNestBuilder` and opens it. A drawing that fails to
  import is reported, as is a second file whose drawing has the name of one already in the nest
  (a nest's drawings are keyed by name); when no nest could be made the dialog stays open.
  A drawing read from a paper-space layout
  ([which block is read](extract-part.md#which-block-is-read)) is added to its nest and listed
  in the same message under `Check these drawings:`, with the layout's name
  (`BomNestBuildResult.Notes`, worded by `BomGroupNests.ImportReport`). Import BOM to a drawing
  set shows the same note in the drawing's Note column (`BomSetDrawing.Warnings`).
- With **Nest after creating** ticked (the default, remembered per user), the main window then
  runs Auto Nest on each new nest in its tab, in the order listed (`MainForm.NestImportedAsync`).
  It is Make Nests' live nesting without a ledger: the progress window and plan strip, a layout
  pick that waits five seconds once a search has finished, the nest's plate sizes, and only a
  valid layout kept, as one undo step. Stop, or switching tabs, leaves that nest and the ones
  after it as created. One message at the end names the nests left with parts to place and
  the clamps Auto Nest removed as a last resort; while another nesting job runs (a fill's
  progress window does not block the menu) nothing is nested and the message says so.
  Nothing is saved either way.
- Text a cell refuses is explained under the cell, and never keeps **Cancel** from closing.

## MCP

`read_bom` (`src/OpenNest.Mcp/Tools/BomTools.cs`) reads a workbook and its drawings folder (the
workbook's own by default) with the same `BomReader`, `BomImportRows` and `BomImportGroups`, and
changes nothing.

- Each row is listed with its number in the worksheet (the header is row 1), name, quantity,
  material, thickness, drawing file and status; an assumed quantity says so, and one that is not a
  whole number is shown as the BOM has it and needs an override. Rows that cannot be
  imported as they stand come first, with what each needs. A drawing is never guessed.
- Each nest is listed with its name, material and grade, part types, copies, and the plate sizes and
  spacing of the machine (`BomGroupNests` in `OpenNest.Desktop`, which the dialog uses too).
- `units` are the nests' units, and so the unit of the BOM's thicknesses; the default is the nest
  defaults'. `machine` replaces the nest defaults' machine. Machines and defaults are only read.

`import_bom` takes the same inputs and makes the nests, without nesting them. The workbook, the
drawings folder and every option are checked before anything is written.

- `overrides` stand in for the dialog's cells: `row` (the worksheet row number `read_bom` lists) with
  any of `quantity`, `material`, `thickness`, `drawingPath` and `skip`.
- A row that is not ready refuses the import, listing every such row, until an override settles it or
  `skipUnresolved` leaves it out. A drawing file that does not import does not stop the others: the
  answer lists it under `Drawings NOT imported`, and rows left out, skipped or taken as 1 as well.
  A drawing read from a paper-space layout is imported and listed under `Drawings to check`,
  with the layout's name, whether the answer is the session's nest, `.nest` files or a set.
- `outputFolder` writes one `.nest` file per nest, named like the nest with characters a file name
  cannot hold as dashes. Every nest is built first. A file already there refuses the import unless
  `overwrite`, and so do two nests with one file name (their thicknesses read the same to three
  places). A `.nest` file keeps no empty plate, so after `load_nest` use `create_plate` before
  `autonest_job`.
- `setName` makes a [drawing set](nest-storage.md#import-bom-to-a-set-desktop) on the nest server
  through the desktop's `BomSetDrawings` and `DrawingSetImport`: a library drawing of the same details
  and geometry is reused, one of other geometry gets a new revision, any other is new. The set is
  saved at once, without the desktop's confirmation and set editor, and its name must be free. Rows
  with no material or thickness are refused or left out like the others, where the desktop keeps them to
  fix in the set editor. The BOM's whole material text ("Mild Steel A36") is stored as the material's
  name with no grade, as the desktop stores it, so drawings either of them imported are found again and
  none is added twice; `.nest` files and the session's nest take the name and grade it stands for, as the
  dialog's nests do.
- With neither, a BOM that makes one nest puts it in the session, replacing the nest there; more than
  one is refused.
