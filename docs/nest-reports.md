# Nest report PDF export

Desktop: **File -> Nest Report...** renders `<nest-name>.report.pdf` for the
active nest's whole job. The command is disabled without an open document and
during a background database save, and it refuses to run while whole-job
nesting, an open progress window, interactive fill or a busy plate action holds
the nest or any second window sharing it. The target and those conditions are
revalidated before the write; the snapshot is then captured synchronously on the
UI thread and only that detached snapshot reaches the renderer. Reporting never
changes the selected plate, dirty state, timestamps or quantities, and it never
touches post selection, verification or CNC output. There are no persisted report
settings or templates.

The report renders to a private folder under `%TEMP%\OpenNest\Reports\` and opens
a modeless viewer window (WebView2's PDF viewer, sharing Help's WebView2 data
folder) with **Save As...**, which copies the rendered file to a chosen path, and
**Print...**, the WebView2 print dialog. Save As is the only way to keep the PDF;
there is no separate direct-save command. Closing the window deletes its temporary
folder; a render failure opens no viewer and leaves no folder. Without the WebView2
Runtime the window still offers Save As.

The cross-platform desktop (`OpenNest.Avalonia`) shares the file name check,
capture and writer (`OpenNest.Desktop.NestReportExport`) but has no viewer of its
own: **File -> Nest Report...** writes the PDF to a private folder under the
system temp folder's `OpenNest/Reports/` and opens it in the system's PDF viewer
(`ExternalFileLauncher`: the Windows shell, `open` on macOS, `xdg-open`
elsewhere), which saves and prints it. Because that viewer's closing cannot be
seen, each view removes viewed-report folders older than a day instead. Like
WinForms it has no separate direct-save command. It refuses while Auto Nest runs
on the nest, checked again once the machines are read.

The desktops capture through `OpenNest.Desktop.NestReportExport.Capture`, which adds the cut
parameters, catalog density and thickness name the sections below describe; the underlying
calls are:

```csharp
var snapshot = NestReportBuilder.Capture(nest, DateTimeOffset.Now, cutParameters, catalogDensity);
NestPdfWriter.Write(snapshot, destinationPath);
```

The MCP server's `print_nest` writes the nest report, the part printouts below, or both, for
nests saved on the nest server or `.nest` files, captured the same way, or their [part labels](part-labels.md)
([MCP nest server tools](mcp-nest-server-tools.md#print_nest)).

Reporting does not select a post, generate CNC, refresh drawing quantities, change
the selected plate, or certify that a layout passed geometry/pre-post checks.

## Part printouts

In the WinForms desktop, **File -> Part Printouts...** prints every non-cutoff drawing of the active
nest; **View Part Printout...** on the drawing list's right-click menu prints the
selected one. Both render to `%TEMP%\OpenNest\Reports\` and open the report viewer,
suggesting `<nest-name>.printout.pdf` or `<drawing-name>.printout.pdf`. Each part
gets one Letter portrait page, bookmarked by name, with the name and customer (the drawing's, else the
nest's) as the header, the part's material contours stroked to fit (leads, rapids
and marks omitted) with its overall dimensions, a details table and the generated
time. The dimensions follow the Shape Library's: X extent below the part, Y extent
to its right, each line at least 18 pt out with arrows and a boxed label kept
14 pt clear of the part, and extension lines that stop 6 pt short of the outline
itself (not its bounding box). The part and its dimensions are scaled and
centered together 28 pt inside the drawing border. The drawing's saved radius and diameter
[dimensions](dimensions.md) are drawn as the CAD Converter draws them, at their saved angle and
offset with the leader run on to the label's box, labeled with an `R` or
`Ø` prefix, three decimals and the unit. Its saved lengths and distances keep their line where
the CAD Converter put it, with a level boxed label. A label moved past an end there, or too long
to fit between the arrows on the page, sits past an end with the arrows outside pointing in.
Side by side, a saved length whose line would run under a shorter one's label is moved out to a
row of its own. Saved labels that would still overlap, or cover another's arrowhead
or touch another's leader, are moved apart, never off their own line: a length's
label slides along its line or past an end, and a radius or diameter's leader runs longer. The
spot chosen is near and hides little of the part and the other dimensions; the others
stay put. When there is no room the part is drawn smaller, down to 60%, and past that
labels may still overlap.
What each measures is found by ID among the unsuppressed source
entities with roles applied, then put on the part by `Drawing.ToProgramFrame`, so an offset or
rotated program keeps its dimensions. A dimension that does not resolve is left out. Saved overall
dimensions add nothing, since the overall dimensions are always drawn; they sit outside every
saved one. Bend lines are drawn dashed in blue at `Drawing.BendsInProgramFrame()` (so an
offset or rotated program keeps them on the part), each labeled at its middle along the line
(never upside down; a vertical label reads upward) with whatever the bend gives of its
direction, angle and inside radius. A label stays on its line only when the line is at least as
long as the label and the label's white box keeps clear of the contours, etch, other bend lines
and labels; otherwise (`BendLabelPlacement`) it is set level beside the bend, clear of all of
those and of the dimensions, inside the drawing frame above the key, with a thin leader to a dot
at the bend's middle. The spot chosen keeps the leader short, nearly square to the bend and off
other lines; a label with no clear spot stays on its line. The angle follows the `PrintoutBendAngle` the caller sets
on the snapshot (WinForms reads the `PrintoutBendAngle` user setting, Tools > Options): `Bend`
is the stored angle, measured from flat as SolidWorks gives it; `Included` is 180 less it, the
angle between the flanges the press brake simulator gives, marked `incl.`; `Both` (the default)
shows `45° / 135° incl.`. Degenerate or nonfinite bends are left out. The program's etch
(scribe) moves are stroked in green apart from the contours and add nothing to the bounds. A key
in the drawing's lower-left corner names the bend and etch lines when either is shown. A part
with `Drawing.IsFormed` (bend lines, or an explicit formed answer for a rolled part) gets the
note `Goes to forming.` above the material and thickness band, followed by its bend
count by direction and each bend's length when it has bend lines. The count is of bends the
press brake forms (`BendGroups`), not bend lines: lines on one line (within 0.001 in or
0.025 mm, either way round) with the same direction, angle and radius are one bend, whatever
the gap between them. A bend's length is the material on its line between its outermost ends,
clipped against the program's material region, so a notch or hole it crosses is not counted;
when that differs from its end-to-end span the span follows in parentheses
(`40.60" (51.25" span)`), and bends all of one length say it once (`10.00" each`). A part with
`Drawing.IsFlipped` gets a second band above that, `Cut bottom side up.`: the page shows it as it
is cut, so its bend directions are from that side ([scaling and flipping](scale-and-flip.md)).
Above the table,
the nest report's shaded band gives the nest material and thickness (led by the
thickness name) in larger bold type, or `Not specified`; the table does not repeat them. The table shows the
bounding box (Y extent x X extent), cut length and
pierce count, net area, weight
(the nest report's density rules) and required quantity. Cut length sums the moves the head cuts (cut, break, common-line and lead layers); each run of
them is one pierce, so scribe marks, tab spans, display moves and a display
perimeter's tail add neither length nor pierces, and a tabbed cutout counts one
pierce per piece. Printouts read drawings only, so running fills do not block them, and they share the nest report's
Latin-1 text limit and render lock.

```csharp
var snapshot = PartPrintoutBuilder.Capture(nest, drawingsOrNull, DateTimeOffset.Now, catalogDensity);
PartPrintoutWriter.Write(snapshot, destinationPath);
```

## Snapshot contract

- IDs (`1`, `2`, ...) are local to the report. Visit non-cutoff placements in plate
  and part order, then append unseen demanded drawings ordered by ordinal name and
  source path. Identity is by reference: distinct same-named drawings stay distinct,
  including placed drawings absent from the name-keyed drawing collection.
- Recount nested quantities from placements times sheet copies exactly once using
  checked wide integers. Include unplaced demand; report shortage and extra
  separately. Cached `Quantity.Nested` is not authoritative.
- Omit trailing empty stock plates from report pages, layout counts and physical
  sheet totals. Keep the live nest and remaining plate numbers unchanged.
- Distinguish distinct layouts from physical sheets. Per-sheet quantities do not
  include copies; total quantities do. Utilization uses net part area divided by
  full sheet area, excluding cutoffs.
- Actual placed programs already contain rotations. Capture their material paths
  with the location applied once. Preserve holes and intentional tab gaps; exclude
  rapid, scribe, lead-in and lead-out paths. Keep Cut and Display contours.
- Etch (scribe) moves are captured apart from the material, as the part printout
  captures them (`NestReportGeometry.CaptureMarks`): `ReportDrawing.Marks` in the
  drawing's frame and `ReportPlacement.Marks` from the placed program, so they turn
  and move with the part. They are display only: they add nothing to a part's
  bounds, its size, weight or area, or the plate's utilization, and a part with no
  etch has none. A placement's marks include what Plan Cutting etched into it
  (the part number and bend group letters), since that is what the sheet gets.
  `Capture(..., drawingMarksOnly: true)` takes each placement's marks from its
  drawing instead, turned by the part's rotation and moved to its location
  (`NestReportGeometry.PlaceMarks`, values only), and
  `NestReportSnapshot.WithoutMarks()` drops them all; both are for a reader who
  must not see a name ([nest packages](nest-packages.md#hidden-names) with hidden
  names: an etched label could spell one).
- If any material contour of a part is open (a tabbed part), its outline keeps
  every gap: do not close it or substitute the drawing's nominal outline. It is
  still filled in its drawing's color, the fill bridging each tab gap with a
  straight line, and its ID is marked `*` on the diagram and in the plate's parts
  table, with a "* Tabbed: held in the sheet by tabs." legend line under the diagram. Cutoffs are separate
  strokes with no product ID or quantity.
- A formed part (bent or rolled after cutting, `Drawing.IsFormed`) has its ID
  marked `F` on the diagram and in the plate's parts table (`7F`, or `7F*` when
  it is also tabbed), with an "F Formed: goes to forming." legend line under the
  diagram, so the operator sorts formed and flat parts onto separate skids. A
  drawing with bend lines (brake bends, or a rolled part's centerline bend with
  its roll radius) is formed unless **Formed after cutting** is unchecked in
  Drawing Properties; checking it marks a part whose bend lines were lost. When
  any drawing in the job is formed, every plate's parts table adds a **Formed**
  column (Yes / blank).
- Snapshots retain values, not live drawings, parts, CNC programs or mutable
  geometry. Invalid/missing/nonfinite geometry fails with drawing/plate context.
- A drawing's weight is its net area (holes excluded) times the nest thickness
  times the material density, read as **pounds per cubic inch** as in the machine
  material defaults (steel 0.2836; Machine Configuration shows and takes kg/m³ for a
  millimeter machine, stored in lb/in³). The nest material's density wins. Nest
  materials picked by name and grade carry none, so the desktop passes
  `Capture(..., catalogDensity)` from `MaterialDensityLookup`: the nest machine's
  exact name and grade, any machine's exact name and grade, then the same material
  name on the nest machine or any machine. The drawing's own material is the last
  fallback. Millimeter jobs convert the volume to
  cubic inches and report kilograms. With no thickness or no density the weight
  is unknown, never zero.
- A plate's sheet weight is one full sheet (its outline area for an irregular
  sheet) times the nest thickness and density, from the nest material or the
  catalog only: a drawing's own material does not say what the stock is.
- A plate's clamps are its clamp zones moved into the parts' frame with
  `ClampZoneFrame`, then any rail clamps taken off that sheet (`RemovedClamps`,
  resolved by the rail for the sheet), flagged as removed. Footprints stay whole,
  even where they hang past the sheet.

## Layout, pagination and dense-label fallback

An empty/demand-only job, a single plate, or many plates and drawings all
produce one document: a Letter portrait summary followed by one Letter
landscape section per plate, every page carrying a repeated header and a
footer with the generation time (left, in the computer's time zone, no offset)
and "Page X of Y" (right). Long notes, long drawing names, many drawings and many parts
per sheet paginate naturally: MigraDoc continues the Plates table and each
plate's part table across pages with the heading row repeated, the summary's
part cards continue row by row, and notes flow as an ordinary paragraph. No
row, card, table or note text is ever dropped or truncated to fit a page.

The summary shows each drawing as a card, normally four to a row: its ID and name, a
thumbnail, then one line per fact with a gray label on the left and the value
against the right edge. **Nested** comes first, in bold, as nested / required
counts; a shortage (**SHORT n**, in red with the counts) or extra (**EXTRA n**)
has its own line below them, and complete drawings show no status. Next are the
bounding-box size (width x length, to three decimals), the weight of one part
and of all nested copies, and the plates. With only one plate layout, however
many sheets it is cut on, every card leaves out the plates line. A name that
wraps makes the whole row leave room for it, so the pictures line up. Cards
without a weight show
"-" with a note under the Parts heading saying what is missing. A card row is
a one-row table, so a card never splits across pages, and the thumbnail is
short enough (50 pt) that a full page holds five rows of typical cards. Each
row being its own table keeps MigraDoc from drawing the next row's top edges
under the last row on a page.

A report with up to six drawings has larger cards, two to a row, so small
differences between parts show: thumbnails up to 200 pt tall for one or two
drawings and up to 120 pt for three to six. A row's thumbnails are only as tall
as its parts need at the card's width, never under 50 pt. The larger cards never
add a page: where the summary would run longer than with the standard cards, that
limit drops in 10 pt steps to 60 pt, and if that is not enough the report keeps the
standard cards. A plates table long enough to push the cards to a later page gives
them that page's room, so they are large there again.

The summary and every plate page open with a bordered, shaded band holding the
material and thickness in larger bold type, so neither is mistaken for another
number (part spacing was read as the thickness). Below it the summary lists the
job on the left and the totals on the right, to leave room for part cards on the
first page; a plate page lists part spacing in the left column, away from the
band. The thickness's name leads its decimal: "16 ga (0.0598 in)". The name is
the nest's own (`Nest.ThicknessName`), else the nest machine's **Name / Gauge**
(matched as the [machine cutting defaults](machine-cutting-defaults.md) match
it), else the nearest standard gauge or fraction. The desktop supplies it, since
Reporting does not read machine configs.

Stock sizes read **width x length** in job units. Plate tables use **Quantity**
and **Parts per plate**; the plate quantity multiplies per-plate part counts for
the totals. The summary's Plates table adds a **Sheet weight** column when any
plate's weight is known; a plate with copies shows one sheet's weight, then all
copies on a second line.

A plate page's parts table is split into two side-by-side halves, so twice as
many drawings fit beside the diagram. Entries run left to right, then down (IDs
in order across each row), which keeps the order intact when the table continues
on later pages; each continuation repeats both halves' headings.

The diagram is at least 265 pt tall. Where the whole parts table fits on the
diagram's page below that, the diagram grows into the room left over and the table
sits at the foot of the page, so a plate with few drawings gets a larger picture.
The plate pages are laid out once to measure that room, then again with the grown
heights. A wide sheet stops growing in size at the page width. A table too long
for the page keeps the 265 pt diagram and continues on later pages.

Individual IDs use 7 pt text centered on the part's pole of inaccessibility
(`PolyLabel`, as in `PlateView`), clear of edges, holes, cutoffs and other labels.
The search uses a placement-independent quantized copy for consistent placement
on identical parts. When the pole is too narrow (a ring around a large hole), the
ID goes in the clear spot of one of the part's own enclosed holes with the most
room, nearest the part's center. Open space beside a concave part (inside a C
shape's opening) never holds its ID that way, since it reads as belonging to
whatever is nearby.

An ID clear inside its part's material or hole is drawn bare over the part's fill.
Every other label (one overhanging a thin strip's outline, one beside its part on
a leader, a group's shared ID) keeps a white box so outlines and leaders under it
do not cross the text.

A strip a hair thinner than its ID (closely packed bars) still takes the ID at its
pole: the label may overhang the part's own outline by up to the clearance, so its
center stays in the part's material, but it never touches another part, cutoff,
clamp or label. Without this, packed rows of two drawings got no ID: each drawing's
cluster rectangle took in the other's bars, so it could not be grouped, and leaders
could only reach the bars on the edge.

Each drawing has a color, assigned in ID order from a 12-color light palette
(ColorBrewer Set3) that keeps black outlines and IDs legible and still reads in
grayscale; drawings past the twelfth reuse it. Its parts are filled with it on the
plate diagram and its card thumbnail, and its ID cell in the plate's parts table is
shaded with it, so the table is the color key for a part whose ID could not be
placed.

A part still unlabeled after the groups below (a thin strip or a narrow band with
no hole to hold its ID) gets its ID in the nearest clear space outside it, with a
thin leader to a dot at its pole. The label keeps the usual clearance; the leader
crosses no other part, cutoff, clamp, label or leader. Tiny parts (under two label
heights long) whose ID other unlabeled parts share get no leaders, so an ungroupable
cluster does not bury the sheet in them; a lone tiny part gets one. Labels are best
effort: there are no closeup or grid pages, and a part too small to label never
prevents export. Every part remains in the quantity tables even when its diagram
label cannot fit.

Nearby small parts with the same report ID may share a dotted rectangular outline
and one ID. Separate clusters get separate outlines; an outline stays within half
the part spacing of its parts, so clusters of different parts packed one spacing
apart each keep their own outline and ID. The group ID goes wherever it has the
most room, inside the outline (between the parts or in a hole) or beside it. With
no clear spot, it covers the group's own parts near the outline's center (the
parts list shows each part up close), but never another part or a cutoff. No ID
sits across the sheet outline. A group is omitted if its rectangle includes any
other part or cutoff, or if even that fallback finds no place for its label.
Clearance is tested against real contours, not bounding boxes, so a cluster nested
in a larger part's cutout or notch is still grouped and labeled. Dotted group outlines are distinct from dashed scrap cutoffs.

Etch marks are stroked in the part printout's green (`NestPdfWriter.EtchColor`) on the
plate diagram and the card thumbnails, never filled, each stroke its own path. On the
diagram they go over every part's fill and under the IDs, a little heavier than the
outlines (0.9 pt) so thin green shows on a colored fill. Marks never move an ID: a mark
often runs through the very spot a part has room for it. A bare ID a mark passes under
gets the white box other labels over linework have instead. A thumbnail is fitted to
the outline and its marks together, so a mark drawn off the part (a label beside it)
stays in view; the size printed on the card is still the outline's. A plate with any
etched part adds "Green lines are etched, not cut." to the legend line under its
diagram; a plate with none gets no etch legend.

Machine clamps appear on the plate diagram as white, diagonally hatched
rectangles drawn under the parts, and IDs keep clear of them like any other
obstacle. A clamp taken off the sheet is a dashed rectangle crossed out, drawn
over the parts (they may sit where it was) so the operator sees it must come off
before cutting. Only a removed clamp (and a formed, tabbed or etched part) gets a legend
line under the diagram, all sharing one line; hatched
clamps and the rulers explain themselves, which leaves room for ten parts-table
rows on a plate page even with an estimated cut time.

Rulers sit beside the diagram: a horizontal one below it and a vertical one to its
left, each spanning the sheet and reading its plate coordinates (negative in
quadrants 2-4) in job units, with the unit in the corner between them. Numbered
ticks use the smallest 1-2-5 step at least 40 pt apart whose numbers do not touch,
subdivided as finely as stays legible. The diagram is fitted in two passes so the
ruler bands are sized to their numbers, and labels never enter those bands. The
rulers are drawn as their own content stream before the diagram's, so the
diagram's stream holds only the sheet and what is on it.

The writer still rejects, with `NotSupportedException` and before touching
the destination:

- a page header (nest name plus plate/material line) needing more than 3
  wrapped lines;
- a table cell or part-card field needing more than 20 wrapped lines.

Card thumbnails and the sheet diagram are vector paths, never raster images.
Each thumbnail is a small PDFsharp page embedded by MigraDoc as a form XObject.
The diagram is drawn into a fixed-height table row reserved in MigraDoc's flow,
located after layout with `DocumentRenderer.GetRenderInfoFromPage`. Closed parts
use one even-odd filled path, so holes stay unfilled. A part with any open contour
is filled first as one even-odd path of loops (each closed contour alone, open
pieces chained end to nearest start until the loop's own start is nearer), with
no stroke. Its contours, and cutoffs (dashed), then stroke each contour as its own path: PDFsharp's
`StartFigure` does not start a new subpath after an open figure, and would
otherwise draw a false segment across a tab gap.

A report is fully rendered to a unique temporary sibling before replacement of
its destination. A failed render or write leaves an existing report untouched and
removes temporary output. Applications should obtain overwrite consent before
calling the library. PDFsharp/MigraDoc layout and font state is process-wide;
`NestPdfWriter.Write` serializes every export behind one static lock so
concurrent calls cannot lay out text differently from a sequential export.

## Estimated cut time

When the caller passes `CutParameters` (the desktop always does, from the
settings last used in Calculate Cut Time or the simulator, with the acceleration and
rates of the nest's machine), each plate gets an
estimated time per copy from `CutSimulation`, plus clamp-removal minutes, the same
as Calculate Cut Time (see [cut-time estimates](cut-time-estimates.md)). The summary
shows the job total over all sheets, and the plates table gains an "Est. cut time"
column (a plate with copies gives the time for each, then the total on a second
line). Each plate page shows the time per plate and for all its copies. The report
does not state the settings behind the estimate. These are estimates, not
machine-reported times. Without `CutParameters` the report has no timing rows or column.

The nest report omits cutting distances, pierce counts, costs, gas use, and machine/NC identity
until their semantics are verified (part printouts give each drawing's cut length and pierce count).
The PDF can be opened or printed through a normal PDF viewer.

## Backend, fonts and redistribution

- Official `PDFsharp-MigraDoc` Core **6.2.4**, with `PDFsharp` **6.2.4**, targeting
  net8.0. No GDI/WPF dependency or printer driver is used. MigraDoc owns flowing
  document layout; PDFsharp draws vectors into its measured reserved areas.
- DejaVu Sans **2.37**, regular and bold, is bundled unmodified as assembly
  resources. Source: https://dejavu-fonts.github.io/ ; binary provenance:
  Ubuntu `fonts-dejavu-core` **2.37-8**. Both required faces are embedded in PDFs;
  neither generation nor viewing needs a platform font installation.
- A custom resolver is installed once before fonts are created. Repeated exports
  reuse it. An already-installed foreign resolver is an explicit integration
  error, never silently replaced. A host that already uses PDFsharp needs resolver
  composition before adding report support. MigraDoc's predefined error font is
  pointed at the bundled family; its default (`Courier New`) is a platform font
  the bundled resolver deliberately cannot supply.
- The text contract is printable ASCII/Latin-1 and line/tab separators.
  Other codepoints, controls and soft hyphens fail with the field and codepoint;
  there is no silent missing-glyph substitution. Broader Unicode/shaping support
  is deferred rather than implied by the font's larger character inventory.
- PDFsharp/MigraDoc are MIT-licensed. The actual v6.2.4 license and the Microsoft
  transitive dependency notices are in `src/OpenNest.Reporting/THIRD-PARTY-NOTICES.txt`.
  Font permission/redistribution terms are in `src/OpenNest.Reporting/Fonts/LICENSE.txt`
  (Bitstream Vera permission with DejaVu changes in the public domain). Preserve
  both files in `ReportingNotices/` when publishing; embedded fonts do not replace
  the obligation to ship their notices. Package notices are deduplicated, not
  rewritten or shortened.

## Verification

```sh
dotnet test tests/OpenNest.Tests/OpenNest.Tests.csproj --filter FullyQualifiedName~Reporting
```

The writer tests read page sizes and content streams with PDFsharp. Text
assertions use Poppler's `pdftotext -bbox` coordinates to rebuild visual rows;
`-layout` can return columns in a different order on Windows. Part cards are
read column by column (`ReportPdf.PartCards`), each ending at its "Plates" line,
or at its last weight line in a report with one plate or none. They are skipped,
not passed, when poppler-utils is absent. The tests run the first `pdftotext` on
`PATH` whose help offers `-bbox`, so an older one listed first (Git for Windows
ships Xpdf's) does not hide Poppler's; they fail, naming what they found, when
every `pdftotext` on `PATH` lacks it. Set `OPENNEST_PDFTOTEXT` to a full path to
choose one outright. The Windows release workflow installs
an SHA-256-pinned Poppler binary because the runner's built-in `pdftotext` lacks
`-bbox`; no PDF text test is skipped for that reason in a release candidate.
For manual inspection also use `pdfinfo`,
`pdffonts` and `pdftoppm -png` (Linux verification baseline: poppler-utils
24.02.0). Confirm page sizes, quantity rows, page X of Y, embedded fonts, native
vector curves, unfilled holes, visible tab gaps with no connecting stroke and green
etch marks on a part that has them (a 6 x 4 plate with four holes and one 4.5 etch
line, placed level and turned a quarter, shows the line along each part's middle).
Pixel inspection supplements geometry assertions; it is not a CNC-validation
result.

Windows compilation is not runtime acceptance. `tests/OpenNest.WinForms.Tests/Forms/NestReportExportTests.cs`
covers enablement and busy, failure and viewer adapter behavior; on Linux it is only
compiled, not run. Windows runtime acceptance must still cover: reporting a real nest
(and the packaged application, so bundled fonts/notices are verified), checking
page sizes/labels/copies and embedded fonts with `pdffonts`, a tabbed part with a
hole, saving and printing the PDF from the viewer, and exercising fill/nesting
rejection with job state unchanged.
