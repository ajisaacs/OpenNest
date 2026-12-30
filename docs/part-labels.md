# Printed part labels

**File > Part Labels...** (WinForms and Avalonia) and MCP `print_nest` with `what: "labels"`
print stick-on labels for a nest's parts as a PDF on laser label sheets, viewed and printed
through the report viewer. They are an option beside etched part numbers
([label box](label-box.md), `PartLabelMode`), not a replacement. Labels read the nest only:
they never change the nest, its programs, nesting, Plan Cutting, posts or the `.nest` file.
User guide: `help/docs/part-labels.md` (topic `part-labels`).

Code: `OpenNest.Reporting` (`LabelSheetLayout`, `PartLabelBuilder`, `Code128`,
`PartLabelWriter`), `OpenNest.Desktop/PartLabelExport.cs` (file names, capture, the dialog's
count and the remembered `PartLabelSettings`), the dialogs `src/OpenNest/Forms/PartLabelsForm`
and `src/OpenNest.Avalonia/PartLabelsDialog.cs`, and `src/OpenNest.Mcp/Tools/PrintTools.cs`.

## Sheet layouts

Layouts are defined by geometry, not brand, in one table (`LabelSheetLayout.BuiltIn`, the
default first); adding a template is one entry. Lengths are inches on Letter paper:

| Id | Sheets | Label | Grid | Top / side margin | Pitch (across / down) |
|---|---|---|---|---|---|
| `5160` | Avery 5160, weatherproof 5520 | 1 x 2-5/8 | 3 x 10 | 1/2 / 3/16 | 2-3/4 / 1 |
| `5163` | Avery 5163 | 2 x 4 | 2 x 5 | 1/2 / 5/32 | 4-3/16 / 2 |

Labels fill a sheet left to right, then down. Layouts at least 1.5" tall (`HasThumbnail`) draw
a picture: the plate on a part label, the part itself on a box label.

## Part or box labels

A part too small for a stick-on label, or with no clear flat spot for one, gets a **box
label** instead: one label for the box (tote) its parts go in, with their quantity.

- **Fit rule** (`PartLabelFit`): a part gets its own labels only when `LabelBoxFinder` finds a
  clear spot the size of the chosen layout's label (1" x 2-5/8" for 5160/5520, 2" x 4" for
  5163, in any orientation the finder tries), with the etched [label box](label-box.md)'s clearances
  (`LabelBoxOptions.Default`, 1/8" or 3 mm from edges and holes, the bend clearance from bend
  lines) and material rules. Millimeter nests scale the label size by 25.4. The finder is
  deterministic, so each drawing is checked once per layout and cached by drawing reference;
  the dialogs share one cache across count updates.
- **Per-drawing choice** (`PartLabelChoice`): Auto (the default) follows the fit rule;
  Per part labels every part even where it does not fit; Box always gives a box label. Skip
  once and Never give no labels (`PartLabelKind.None`): Skip once for this print only (parts
  labeled already), Never for every print (test cuts that go to scrap). The choice is kept by
  drawing name (case ignored) in the remembered settings, never in the `.nest` file.
- **Skipped drawings** are always counted, so a remembered Never does not go unnoticed: the
  dialogs' count adds `, 2 drawings skipped` (those with parts on the printed plates,
  `PartLabelBuilder.Skipped`), and MCP names them. Other drawings' labels, `n of N` included,
  do not change.
- **Grouping**: by default one box label per drawing for the whole nest, all printed first,
  in the order the drawings first appear. With **Box labels per plate**
  (`BoxLabelsPerPlate`), each printed plate's box labels print just before that plate's part
  labels, one per drawing on it.
- **Quantity**: a nest-wide box label's `Qty` is the drawing's parts on the printed plates,
  plate copies included (the sum of each plate's count times its `Quantity`); choosing plates
  counts only those. A per-plate box label's `Qty` is that plate's count times its
  `Quantity`, and it prints once for the plate, not once per sheet copy.
- Box-labeled drawings get no part labels, and `n of N` counts only part-labeled parts.
  Labels per part (`CopiesPerPart`) repeat box labels too.

## Weight split

`PartLabelOptions.MaxBoxWeight` (pounds, whatever the nest's units; the desktops' default is
40, `PartLabelSettings.DefaultMaxBoxWeight`) splits each box label's quantity so each label's
parts weigh at most that much (`BoxLabelSplit`). Which box or bag holds them is the packer's
call; OpenNest only splits the count.

- **Weight**: the net part weight the nest report computes (`NestReportBuilder.PartWeight`:
  net area x thickness x density; the nest material's density, then the machine catalog's,
  `PartLabelOptions.CatalogDensity`, resolved by `PartLabelExport.CatalogDensity` as the nest
  report does; then the drawing material's). Millimeter nests' kilograms convert to pounds.
- **Split**: `floor(limit / weight)` parts on each full label, the last taking the remainder,
  in place of the one label (nest-wide labels split the nest-wide quantity, per-plate labels
  each plate's). A label reads `1 of 3 · Qty 40`; an unsplit one stays `Qty N`
  (`PartLabelWriter.BoxCountText`). `PartLabel.BoxIndex`/`BoxCount` number them. The extra
  labels count in `PartLabelBuilder.Count`, the summary and the start position.
- **No limit** (0) or room for all: one label, as before.
- **No weight** (no density anywhere, or no thickness): not split; `PartLabel.NoWeight`, the
  dialogs' Box labels column says `no weight: not split`, the summary adds
  `PartLabelExport.NoWeightNote`, and MCP says why.
- **A part over the limit**: one part per label (`PartLabel.OverLimit`), said in the column
  (`1 each: a part weighs over 40 lb`) and by MCP.
- `PartLabelBuilder.BoxSplits` gives the dialogs each box-labeled drawing's nest-wide
  quantity and split.

## Order and counting

- One plate at a time, in report plate order (trailing empty stock is left out, as the nest
  report does). Each plate's labels follow its `Parts` order: the cut order once Plan Cutting
  has run, otherwise placement order.
- A plate with `Quantity` > 1 repeats its whole run per sheet copy, so labels peel off in
  unload order sheet after sheet.
- Cut-off parts (`Drawing.IsCutOff`) get no label.
- `n of N` counts each part-labeled drawing (by reference, not name) across every plate and
  plate copy of the whole nest, so it reads the same whichever plates are printed.
- Labels per part (`CopiesPerPart`) repeat a label in place and do not change `n`.
- The start row and column (from 1) is the first used label on the first sheet; later sheets
  start at their first label. A start off the sheet, or a plate number with no parts, is refused.

## Content

Part (drawing) name, large and bold; customer (the drawing's, else the nest's) and job number;
nest name, plate number with `sheet k/n` when the plate runs more than once, and `n of N`;
the thickness (`16 ga (0.0598")` when the machine names it, as the nest report) and material;
and a black `F` for a formed part (`Drawing.IsFormed`, the report's marker). The 1" label puts
customer and job on one line, which the barcode replaces, and nest, plate and count on one line.
The 2" label gives each its own line plus the plate thumbnail: the plate drawn small with
every part light gray and this part filled black (`NestPdfWriter.DrawGeometry`, each plate
drawn once as a shared PDF form).

A box label has a black `BOX` tag beside the name (and the `F` when formed), `Qty N` in bold
(`1 of 3 · Qty 40` when split by weight) in place of `n of N`, the nest name with `Plate n` (and `(xN)` for a plate that runs N sheets)
only when it is per plate, the same customer, job, material and barcode lines, and on 5163
a picture of the part itself, outlined, instead of the plate.

Text that does not fit shrinks to a least size, then is cut off with `...`; nothing is drawn
outside its label (each label is clipped). Text must be printable Latin-1, as for the reports.

## Barcode

Off by default: it only helps once something scans it. When on, it holds the drawing name as
Code 128 (subset B, switching to C for runs of four or more digits, with the mod-103 checksum
and 10-module quiet zones), drawn as filled rectangles since PDFsharp has no Code 128. A name
that is not printable ASCII, or too long for modules of at least 0.0075" across the label's
text width, gets no barcode; the label still prints and the dialog (or MCP result) lists it.
The content may change once a scanning workflow exists (a nest-server part ID, for one).

## Alignment page

**Alignment Page...** writes one page outlining every label of the layout with its row and
column. Printed at actual size on plain paper and held against a label sheet, it shows the
printer's offset.

The Sheet tab's **Printer offset** (`PartLabelOptions.OffsetX`/`OffsetY`, inches, +X right,
+Y down, at most `MaximumOffset` 0.5" either way; others are refused) moves every label, and
the alignment page with them, so a reprinted alignment page shows what is left. The page
states the offset it was drawn with.

Label and alignment PDFs set the catalog's `/ViewerPreferences /PrintScaling /None`, so
Chromium's print dialog (the WebView2 viewer, Edge) and Acrobat open at actual size instead
of fitting the page.

## Remembered choices

Both desktops remember the layout id, barcode, start position, box labels per plate, the
weight limit and the drawings' choices in `user-settings.json` (`PartLabelLayout`,
`PartLabelBarcode`, `PartLabelStartRow`, `PartLabelStartColumn`, `PartLabelBoxesPerPlate`,
`PartLabelMaxBoxWeight` (pounds; missing, unreadable, negative or over 10000 reads as 40, 0 is
no split), `PartLabelOffsetX`/`PartLabelOffsetY` (inches; missing, unreadable or past 0.5 reads
as 0), and
`PartLabelChoices`, a JSON object of drawing name to `PerPart`, `Box` or `Never`). Auto is not
stored; setting a drawing back to Auto forgets it. Skip once is not stored either
(`PartLabelSettings.Remember`): the drawing's Per part or Box choice stays for the next print,
and a Never is forgotten. Choices for drawings of other nests are kept, up to
`MaximumChoices` (2000), the longest unchanged dropped first. Unreadable values, or a start off
the saved layout's sheet, fall back to the defaults (5160, no barcode, row 1 column 1, box
labels for the whole nest, 40 lb per box label, every drawing Auto). MCP takes the layout,
barcode, per-plate choice, weight limit (`maxBoxWeight`) and drawing choices from them when
the call gives none, and always the printer offset (`boxLabels` and `partLabels`
override a drawing's choice, and naming one drawing in both is refused); its start defaults
to row 1, column 1. The dialogs put the drawings on a Parts tab of their own (sheet, plates,
barcode, copies and start on the Sheet tab; the label sheet and count above and below both),
and resize, so a nest with 20+ drawings shows them at once. They list each part drawing with its nest-wide quantity, its
choice and what it prints (`Part labels` or `Box label`, with `(auto)` when Auto decided, or `No labels`),
the box labels it takes (`3 (40 each)`), and the count reads
`112 part labels + 6 box labels on 4 sheets`, box labels counted after the weight split.

## Library labels

For parts already cut with no nest (unlabeled parts on a skid), the Drawing Library (WinForms,
`DrawingLibraryView`) keeps a **label queue** (`OpenNest.Desktop/LibraryLabelQueue.cs`): its
menu's **Add to Label Queue** adds the selected rows (the grid is multi-select) from any search
or page, and **Label Queue (N)...** prints them all in one run so a label sheet goes through the
printer once. The queue is `LibraryLabelQueue.Shared`, kept in memory across library windows
until the app closes, never saved; it holds at most `LibraryLabelExport.MaximumDrawings` (200).
A drawing added again keeps its place and quantity and takes the listed revision.

- **Reading**: `LibraryLabelExport.LoadAsync` downloads each queued revision; one gone from the
  server or unreadable is listed and left out (and stays queued). `ToItem` makes a
  `LibraryLabelItem`: the record's name and customer, the material line from the record's
  thickness (named by the machines, else the standard gauges, as `ThicknessNames`), material and
  grade, and the catalog density (`MaterialDensityLookup`), weighed in the package's units.
- **Dialog**: `PartLabelsForm` opened on items has no plates or per-plate box labels, opens on
  the Parts tab and its **Qty** column is editable (0 to `LibraryLabelBuilder.MaximumLabels`).
  The quantities typed are written back to the queue even when canceled; drawings printed leave it.
- **Labels** (`LibraryLabelBuilder`): drawing after drawing in queue order; a part-labeled
  drawing's labels read `n of N` for its quantity, a box-labeled one's are split by weight
  (`SplitFor`: area x item thickness x density, the drawing material's density as fallback).
  Choices, the fit rule, barcode, copies, start and offset follow `PartLabelOptions` and the
  remembered settings as for a nest. Labels carry no nest, job or plate (`PlateNumber` 0); each
  carries its own `PartLabel.Material`. The 2" label draws the part itself. More than
  `MaximumLabels` (3000) labels in one capture is refused.

## Tests

`tests/OpenNest.Tests/Reporting/PartLabelSheetTests.cs` (layouts, order, Code 128, writer),
`tests/OpenNest.Tests/Reporting/PartBoxLabelTests.cs` (fit rule, choices, quantities, order),
`tests/OpenNest.Tests/Reporting/PartLabelWeightSplitTests.cs` (weight split, remainder,
per plate, no weight, over the limit, start position),
`tests/OpenNest.Tests/Reporting/LibraryLabelTests.cs` (library labels),
`tests/OpenNest.Desktop.Tests/LibraryLabelExportTests.cs` (reading and the queue),
`tests/OpenNest.Desktop.Tests/PartLabelExportTests.cs`,
`tests/OpenNest.WinForms.Tests/Forms/PartLabelsFormTests.cs` and
`tests/OpenNest.Server.Tests/McpPrintNestTests.cs`. Set `OPENNEST_LABEL_SAMPLES` to a folder
and run `PartLabelSheetTests.WriteSamples` to write a made-up sample sheet of each layout, box labels included, and
its alignment page, to print on real labels.
