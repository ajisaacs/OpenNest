# MCP nest server tools

`OpenNest.Mcp` has Database-mode tools beside its local `.nest` tools: an agent can go from
"these sets × these quantities" to saved, nested Draft nests on the nest server in one or two
calls, the same nests the desktop's **Make Nests** makes ([release panel](nest-storage.md#make-nests-the-release-panel-desktop)).
They live in `src/OpenNest.Mcp/Tools/`, one class per thing they act on: `LibraryDrawingTools.cs`
(the drawing library), `DrawingSetTools.cs` (drawing sets), `ReleaseTools.cs` (releases),
`ServerNestTools.cs` (saved nests) and `SessionServerTools.cs` (between the session's nest and the server). The id-or-name lookups and the answer text they share are
`NestServerLookup` and `NestServerText` in `src/OpenNest.Mcp/Database/`; the release itself is
`OpenNest.Data.SetReleaseSession`, unchanged.

Every connected client receives every tool's description and parameter descriptions in every
session, so they say only what an agent needs to choose the tool, call it correctly and read its
result: what it writes, what it refuses, units and defaults. How a result is computed and every
side effect of a change belong on this page (and in [nest estimates](nest-estimates.md) for
`estimate_nest` and `estimate_set`), not in the description.

## Setup

The tools read this PC's desktop settings when first used (`NestServerContext.Load`):

- `%APPDATA%\OpenNest\storage.json` must be in Database mode with a server URL; otherwise
  every tool returns `Error: OpenNest is not in Database mode...`. `print_nest` and `export_package`
  still take `.nest` files then. So does `load_nest`, which answers a nest id or name with an error
  that says it is not a `.nest` file path, followed by that reason.
- New nests are made as File > New makes them (`OpenNest.Desktop.NewNestSource`): nest
  defaults and machines from the server's shared copy or this PC's files
  (`SharedSettingsSource`, `MachineSettingsSource`), the group's units, material, thickness
  and machine spacing, and a server-allocated name. The local counter in
  `user-settings.json` is the fallback, as on the desktop.
- Auto Nest uses the engine saved in `engine-selection.json` (the desktop's last choice)
  unless a call names one, with `Nest.DefaultMinimumRemnantDimension`.
- MaterialLedger stock is offered first when `material-ledger.json` is set up for this
  Windows user (the key is DPAPI-protected); otherwise the nests use sheet sizes only and the
  result says so.
- `SavedBy`, `ReleasedBy` and `UndoneBy` are the Windows user name.

Every tool returns text. Failures start with `Error:` and say what was left unchanged; such a
result is also marked `isError`, so a client can tell a failure without reading the text.
Sets, drawings and nests are named by id or exact name (case-insensitive); an ambiguous
name is refused with the ids to choose from, and an unknown one lists similar names.

## Failed calls

This holds for every tool of the server, the local `.nest` tools included. The server's
call-tool filter (`ToolErrorResults`, installed in `Program.cs`) marks a result `isError` and
leaves its text as it is:

- A result is a failure when one of its lines starts with `Error:` at the line's first
  character. The line need not be the first: `autonest_plate` lists `Violation:` and
  `Unplaced:` lines before it, and `post_nest` its verification report.
- Indented text never marks a result. Notes and comments an answer repeats have their lines
  after the first indented (`NestServerText.Echo`), so a note line starting with `Error:` does
  not make a saved change read as a failed call.
- Answers that are not refusals stay unmarked and say what happened in their own words:
  `post_nest`'s `Posting blocked:` (it asks for consent to warnings or to another machine's post), a fill that placed nothing,
  `renest_server_nest`'s `Not saved:`, and `make_nests` reporting a failed group or
  `Release NOT recorded:` (its nests may already be on the server, so the call is not one to
  retry blindly).
- An exception a tool lets escape comes back the same way, as `Error: <message>` with
  `isError`, and is logged to stderr. So does a wrong or missing argument, which the SDK
  rejects while it binds the call.
- An unknown tool name and a malformed request stay JSON-RPC errors, and a canceled request
  stays canceled.

New tool text must keep to the rule: start a failure's line with `Error:`, and never start a
line of a success with it.

## Tools

The Writes column agrees with the [annotations](#annotations) each tool publishes: `no` is a
read-only tool, `file, replaces` writes only a file on this PC and may replace one, `server, adds` writes the nest server but only adds to it, `server, replaces`
can replace or delete something there, and `session, replaces` changes only this MCP server's
in-memory nest. The table lists the tools that write to or load from the nest server. The rest are
classified under [annotations](#annotations): `estimate_set`, which may read library sets and
drawings from the server but writes nothing, and the local tools (the session tools, the
Debug-only `test_engine`, and `list_posts` and `compare_programs`, which are not read-only).

| Tool | Writes | What it does |
|---|---|---|
| `search_library_drawings` | no | Library query: text, customer, material, grade, thickness, `includeArchived`, paging. |
| `get_library_drawing` | no | One drawing's record, notes and the sets that list it. |
| `add_library_drawing` | server, replaces | Imports a DXF, DWG or SVG and saves it through `LibraryFileImport` (OpenNest.Desktop), the code behind the desktop Library tab's Import Files, which reads with `CadImporter.ImportDrawing` and saves through `DrawingLibrarySaveSession`; no nest or plate. Material and thickness are required (or taken from the drawing it revises), so `plan_release` accepts it at once; material and grade are spelled as in `update_library_drawing`. The name defaults to the file name without its extension, units to inches and the cut type to Laser. An active drawing with the same name (`SharedListNames.Key`) refuses the save unless `revise` names the drawing to give this file as its next revision (new geometry and details; omitted details, the name, units and cut type included, keep that drawing's, except that a material given without a grade has none; other units are refused) or `allowDuplicate` adds a separate one; the two together are refused. `svgUnitsPerInch` is needed only for an SVG that does not state its real-world size ([SVG import](svg-import-export.md)). Returns the id, name, revision and X-by-Y bounding box. A file read from a paper-space layout is saved all the same, and the answer says so on a `Warning:` line, naming the layout. |
| `update_library_drawing` | server, replaces | Next revision of a library drawing's material, grade, thickness, name, customer or notes, through the desktop's `DrawingLibraryEditSession` (the code behind Edit Library Drawing; metadata only: same package, nests keep the revision they copied). Omitted fields keep their value; an empty grade clears it. Material and grade are matched to the library's spelling ignoring case and spacing (`SharedListNames.Key`) and saved in that spelling, so `plan_release` groups them with the drawings already there; one no active drawing uses is refused unless `newMaterial`. A change duplicating another active drawing (D4: same customer, name, material, grade, thickness, units and cut type) is refused unless `allowDuplicate`. |
| `update_server_nest` | server, replaces | Any of a saved nest's plain fields in one call: status, notes, customer, job number, name, material, grade, thickness and thickness name, as the Edit Nest dialog applies them (`NestInfoValues.ApplyTo`). It saves one new revision of the archive and the record together (`UpdateFileAsync` with If-Match on the revision just read), so `nest.json` and the server record agree on every field; a metadata-only PUT would leave the archive stale. Notes (job, PO, parts list) are the record's `comments` and the archive's `notes`; new notes replace the current ones. An empty string clears the grade, thickness name, notes, customer or job number, and a job number may be several separated by commas. Status text is read as the server's queries read it, case ignored, after dropping spaces, dashes and underscores (`to be cut`); the statuses are Draft, Quote, ToBeCut (sent out or released to the floor), HasBeenCut (the parts came back) and Superseded (its parts were moved into another nest, or another nest replaced it; never cut as saved). `mergedInto` (a live nest's id or exact name, not this nest) marks a nest whose parts were moved into that one: it sets Superseded (refused with any other status given) and adds the line `Superseded: merged into <name>` to the notes, after any new notes, unless they already hold it. An optional `revision` refuses the change when the nest has been saved since; a new name is refused when another live nest has it (case ignored). Nothing is saved when no field differs (a requested field the archive still disagrees on counts as a difference, and the archive is brought into line); the result lists each changed field, old -> new. Only the material fields reach further: material and grade are checked as in `update_library_drawing`; a new material, grade or thickness clears ledger stock codes; a new thickness clears the thickness name unless one is given; and every drawing the nest holds then gets the nest's material and grade (`NestMaterialSelection.ApplyToDrawings`, keeping its density), since reports and quote packages group by them, which also repairs a nest whose own material is already right. Status, notes, customer, job number and name leave the plates and drawings alone. Edit Nest on the desktop changes only the nest. Library links keep the revision they name, and the result lists those whose details differ. |
| `search_sets` | no | Set query: text, customer, `includeArchived`, paging. |
| `get_set` | no | One set with each member's drawing and quantity per kit. |
| `create_set` | server, adds | New set from `members: [{drawing, quantity}]`; refuses a name another set has, an unknown drawing or one listed twice. |
| `import_bom` | server, replaces | With `setName`, a new set from a BOM workbook and its drawings; otherwise it writes `.nest` files or the session. See [BOM import](#bom-import). |
| `update_set` | server, replaces | Next revision: omitted fields keep their value, `members` replaces the list, and `archived` archives (`true`) or restores (`false`) the set through the server's archive and restore, so releases already made are kept. The `If-Match` revision is the one just read. The server edits only a live set, so an archived set's details change only with `archived: false` (restored first); details plus `archived: true` save the edit, then the archive. Nothing is saved when nothing differs; the result lists each changed field, old -> new. |
| `plan_release` | no | `sets: [{set, quantity}]` (kits) and `drawings: [{drawing, quantity}]` (on their own) into material groups (`SetReleasePlan.Build`): each group's key, parts, warnings, refusal, and the Draft nests it could merge into (`SetReleasePlan.FindDraftsAsync`). |
| `make_nests` | server, replaces | The release; see below. |
| `update_server_nest_drawings` | server, replaces | Updates a saved nest's drawings to their latest library revision and keeps the layout; a dry run unless `save: true`. See below. |
| `renest_server_nest` | server, replaces | Re-nest a saved Draft or Quote nest; see below. |
| `search_server_nests` | no | Saved-nest query (`NestQuery`, filtered and paged by the server): text, status, material, grade, thickness, `hideSuperseded`, `sort` and `descending` (newest saved first), paging. The text is matched against the name, customer, job number, material, grade, thickness name, made by, notes and status; there is no separate customer or job number filter. Status is read as in `update_server_nest`. |
| `get_server_nest` | no | A saved nest: status, material, plate defaults and options, sheets with sizes and utilization, each drawing's required and nested quantity. |
| `load_nest` | session, replaces | Loads a saved nest into the session for `plan_cutting`, `post_nest` and the export tools, replacing the whole session: the nest and any plates and drawings created in it. It is the same tool that loads a `.nest` file (`InputTools.cs`): its `nest` argument is read as a file when it ends in `.nest` or is a rooted path (a rooted `.cnc`/`.nc` path a loaded post reads is rebuilt from the program instead; see [reading posted programs back](posted-program-import.md)), and otherwise as a saved nest's id or exact name, so a saved nest whose name ends in `.nest` or begins like a rooted path (`/`, `\` or a drive letter) is loaded by id. The record's fields are applied to the archive read (`NestServerLookup.ReadNestAsync`). Loading changes nothing on the server; `save_server_nest` saves the session's nest back there and `save_nest` writes a file. |
| `save_server_nest` | server, replaces | Saves the session's nest to the nest server, as the next revision of the nest it was loaded from or as a new nest; see below. |
| `insert_library_drawings` | session, replaces | Adds library drawings, by id or exact name with a quantity, to the session's nest as the desktop's library insert does (`LibraryDrawingInsert`), all or none. A nest with no material, grade or thickness takes the first drawing's, which is why the tool is not adds-only; otherwise a drawing that differs is added with a warning and without its cut pins. A revision the nest already holds gets the quantity added. Refused: other units, another revision of a drawing in the nest, a name the nest already has, a drawing listed twice. Returns each drawing's X-by-Y size, material and required quantity. Tests: `McpInsertLibraryDrawingsTests.cs`. |
| `print_nest` | file, replaces | The nest report, part printouts or both of one or more saved nests or `.nest` files as one PDF, or their part labels; see below. |
| `export_package` | file, replaces | One or more saved nests or `.nest` files as one zip of part DXFs, a part list and nest reports, with the real names or hidden ones; see below. |
| `get_release` | no | One release: sets, drawings, notes and its nests with undo state. |
| `undo_release` | server, replaces | `UndoReleaseAsync`, all or nothing. A nest changed since the release refuses it and is listed; pass its id in `skipNests` to leave it as it is. |

### make_nests

Takes the same `sets` and `drawings` as `plan_release`, plus `notes`, `sheetSizes`, `merge`,
`includeArchived` (default false: archived drawings are skipped), `nestAfterRelease` (default
true), `useLedger` (default true), `skipRefusedGroups` (default false), `engine` and `timeLimitSeconds`.

- It makes one Draft nest per material group, new (named by the server and set up as File > New
  sets one up, see Setup) or merged into a named Draft, nested with the desktop's engine
  (MaterialLedger stock first when set up on this PC), saved to the nest server and recorded
  as one release, which `undo_release` undoes.
- Every group must be releasable, or nothing is created and the refusals are listed;
  `skipRefusedGroups` releases the others (the desktop's unticked rows).
- `merge: [{group, draft}]` merges a group (its key from `plan_release`) into a Draft nest
  instead of a new one. The session re-checks the draft (status, units, material, cut type)
  and saves over the revision just read.
- With `nestAfterRelease`, each nest is nested before anything is uploaded, as
  `ReleaseRenest.RunHeadlessAsync` does for the desktop (ledger first, then the plate
  defaults). A nest is saved even with parts unplaced, as on the desktop; the result lists them.
- `timeLimitSeconds` bounds the nesting of the whole call, counted from its start. Each group in turn gets
  an equal share of the time left, so what a quick one leaves goes to those after it, and splits it
  among its solves (each sheet size alone, all together, then the chosen one on the release's nest) as
  [renest_server_nest](#renest_server_nest) does, each solve getting at least a second. One solve's
  share covers both its stages: ledger stock gets half of it, and the plate defaults the time then left. A
  stage that runs out of time places nothing, and what the other stage placed is kept. Reading
  the library counts against the limit, but saving comes after it. The limit also covers fitting parts into
  other parts' cutouts, as in [renest_server_nest](#renest_server_nest), whose overruns apply here for every
  group. A group whose layout does not place every
  part is saved with it, reported as a `Partial layout` with each drawing's placed and unplaced count and the
  ledger codes on its plates. A group with no valid layout by its
  deadline is still saved and released, without sheets, and the result says so; `renest_server_nest` nests it
  later. Progress notifications name the group, the trial and the best plan so far.
- The result gives the release id (or why it was not recorded), and per group its outcome,
  nest name, id and revision, new or merged, each plate's size, count, parts and
  utilization, parts required and nested, unplaced parts, sheet trials and notes.

### save_server_nest

`save_server_nest` saves the session's nest, layout and applied cutting plans included, through the
desktop's own `NestSaveSession`. With `load_nest`, `plan_cutting` and `apply_cutting_plan` it plans a
saved nest and puts the plan back.

- **A nest loaded from the server** is saved as that nest's next revision, with If-Match on the revision
  `load_nest` read. A save made since, by someone else or by another tool here such as
  `update_server_nest`, refuses it, naming the newer revision, and nothing is overwritten:
  `load_nest` it again and redo the change, or keep the session's nest with `asNew`. After a save the
  session is on the new revision, so it can be changed and saved again.
- **Any other nest** (made in the session with `new_nest`, or loaded from a `.nest` file or a posted
  program) becomes a new nest, which the session then holds. It is saved under `name`, else its own name. With
  neither, or with an empty `name`, it gets the server's next nest number, as File > New does; when
  the server gives none the save is refused, and this PC's counter is never used. Whatever replaces
  the nest in the session starts without a record on the server.
- `asNew: true` saves a loaded nest as a new one under the `name` it then needs; the original is
  unchanged and the session goes on with the new nest, as with Save As. A copy of a nest that
  [Has Been Cut](cut-nests.md) starts as Draft, since it could not be saved again otherwise.
- **MaterialLedger stock codes** on the plates are re-checked before every save as the desktop's save does
  (`LedgerCodeReview`): against the codes on other open nests and, when the ledger is set up on this PC, its
  free stock and this nest's own holds. For a new nest or an `asNew` copy, the original counts as another
  nest, a cut one included. A code that is not the nest's to use refuses the save, naming the code, the plate and why (such as
  the nest holding it), unless `stockCodes` is `remove`, which takes those codes off the plates and keeps the
  layout, or `keep`, which saves with them; both list them. A ledger that is set up but cannot be read never
  blocks by itself: as on the desktop the codes on other nests are still checked, and the answer says the ledger was
  not. Without a ledger the other nests are checked too. A nest saved as Has Been Cut is not checked.
- `name` also renames a loaded nest and `notes` replaces its notes. A name another live nest has is
  refused, case ignored.
- Refused as well: a nest with no drawings, no material or no thickness (`update_nest` sets them), and
  one that [Has Been Cut](cut-nests.md) on the server, until `update_server_nest` changes its status
  and it is loaded again.
- **Read warnings.** `load_nest` lists what a nest or `.nest` file holds that could not be read, which the
  session's nest then lacks. Saving over the record it was read from would lose that for good, so it is
  refused, naming each warning, unless `acceptReadWarnings: true`; `asNew` leaves the record as it is and
  needs no consent. `update_server_nest`, `update_server_nest_drawings` and `renest_server_nest` (when they
  save) and a `make_nests` merge into a Draft refuse such a nest the same way and take the same option.
- **Lost replies.** A save that fails is looked up on the server at once and reported as saved when
  the server holds exactly what was sent. When the server cannot be asked, the error says that the
  nest may or may not be there, and the next call looks first. If it finds the save it says so and saves
  nothing more, since the session's nest may have changed meanwhile; otherwise it goes on, sending a new nest
  under the same id, so there is never a second one.
- The result gives the name, id, new and old revision, plates and parts, and each plate's
  [plan status](cutting-planner.md#plan-status-after-apply), numbered as the session tools number plates.

Tests: `tests/OpenNest.Server.Tests/McpSaveServerNestTests.cs`.

### Sheet sizes

`make_nests` and `renest_server_nest` take `sheetSizes`, such as `["60x120", "72x144", "12x72"]`:
width × length in the nest's units. Without it a nest uses its plate defaults and plate
options, as the desktop does. With one size, that size is the plate default and the plate
options are cleared. With several, `SheetSizeTrials` nests a copy of the nest (read back
from its archive) on each size alone and on all of them together as `Nest.PlateOptions`,
which the engine may mix, without ledger stock. It keeps the layout that was kept at all,
then leaves the fewest copies unplaced, then uses the fewest physical sheets, then the least
sheet area, and the result lists every trial. For `make_nests` the choice is then nested again
on the release's own nest (with ledger stock first when set up); `renest_server_nest` nests it
again only on ledger stock and otherwise keeps the trial's layout. When that last run keeps nothing
(it ran out of time, say) or leaves more parts unplaced than the trial did, the trial's layout is kept
instead, validated again on the nest, the note says so and the ledger sheets the run had taken are free
again. A second run may otherwise differ slightly from its trial when the engine is not deterministic. The saved nest keeps the chosen size or options as its
defaults. The engine's own stock choice with plate options minimizes net area, not sheet
count, which is why sizes are also tried alone.

### update_server_nest_drawings

The desktop's [Update Drawings](nest-storage.md#update-drawings-desktop) for a nest saved on the
nest server, with the same code and so the same rules (`LibraryDrawingUpdate`, with
`LibraryUpdateDownload` fetching the packages): what is skipped, what an update replaces, which
corner stays in place, and what happens to lead-ins, cut plans, cut-offs and common lines.

- `nest` is an id or exact name. `drawings` limits the update to the nest's drawings with those
  exact names (case ignored); a name the nest does not have is refused with the names it has.
  Without it every drawing with a newer revision is updated.
- **It is a dry run by default.** The nest is read as `load_nest` reads it, and the update and the
  layout check run on that in-memory copy; nothing goes to the server. Only `save: true` saves
  the copy, as one new nest revision. There is no undo, but the nest's revision history keeps the
  revision before it.
- `revision` refuses the call, dry run or not, when the nest has been saved since. The save itself
  always sends the revision just read (`UpdateFileAsync` with If-Match), as `update_server_nest`
  does, so a save someone made meanwhile is never overwritten. The library is read again by each
  call: a drawing revised after the dry run is saved at its newer revision, and the result says
  which one.
- The result lists every drawing with its revision in the nest, the latest one, the copies nested
  and what happens to it: updated, with its warnings; skipped or not updated, and why; or newer but
  not asked for. Then come the parts and plates changed and what the layout check found on each of
  those plates: overlaps, part spacing, parts off the plate or outside the work area, clamps,
  broken common lines and parts that could not be checked. An incomplete check names its plates and
  is never reported as clear.
- The check does not refuse the save, as on the desktop: read the dry run first. Findings are of
  the whole plate, so they can include problems it had before the update.
- A nest of any status can be updated. For one that is not Draft or Quote the result notes that
  its sheets may already be posted or cut with the old revision.
- When no drawing can be updated, nothing is saved and the answer starts with `Nothing to update`.

Tests: `tests/OpenNest.Server.Tests/McpUpdateNestDrawingsTests.cs`.

### renest_server_nest

Re-nests a Draft or Quote nest from scratch: every plate removed and every drawing's
required quantity nested again on `sheetSizes` (or its own defaults), ledger stock first
when `useLedger` and set up (codes on this nest are not counted as in use). It saves a new
revision only when a layout was kept and every part is placed, with
`UpdateFileAsync(id, archive, record, expectedRevision)`, so a nest saved since it was read
is not overwritten. `save: false` only reports. When the nest wants common lines, the kerf is read
before its plates are removed.

`timeLimitSeconds` bounds the whole re-nest: the sheet-size trials (each size alone, all together,
then the chosen size again on ledger stock) share it, each solve getting an equal share of the time
left (at least a second), its ledger and plate-default stages together (`StagedDeadlineEngine`), under
`DeadlineNestingEngine`, which keeps the best valid plan reported by then; a trial with none by its deadline is recorded as not kept.
The [cutout pre-pass](nesting/filling-cutouts.md) before each solve counts too: it gets at most half of
that solve's time, and what it had not finished by then is nested as ordinary parts. The call can still run
past the limit: by the second each solve gets at least (four solves under a 2 s limit take about 4 s), by up to
a second more for a stage or fallback solve that starts once the solve's share is used up, by the moment a
search takes to notice the limit, and by reading the nest, checking layouts and saving. Omitted, every trial runs to the
end. Either way the tool sends MCP progress notifications when the client asks for them: the
current trial and the best plan so far (sheets, unplaced parts, elapsed seconds), on every improved
plan and at least every 15 seconds, so a long re-nest is not taken for a hung call.

### print_nest

`print_nest` (`src/OpenNest.Mcp/Tools/PrintTools.cs`) writes what the desktop's **File > Nest Report...** and
**File > Part Printouts...** write ([nest reports](nest-reports.md)), without opening the desktop. `nest` takes saved nests' ids or
names and absolute `.nest` paths, told apart as `load_nest` does and read by the code `export_package`
reads them with (`NestServerLookup.ReadNestsOrFilesAsync`); `.nest` files alone need no nest server. A file
whose nest has no name is printed under the file's name. Each nest is captured with the desktop's own calls:

- the nest report through `NestReportExport.Capture(nest, now, machines, userSettings)`, as the
  Avalonia desktop does: the nest's machine by id, every machine's materials for the density, and
  the cut-time settings last used on this PC (`user-settings.json`) for the estimated cut times,
  with the acceleration and rates of the nest's machine;
- the printouts as `EditNestForm.WritePartPrintouts` does (`PrintTools.CapturePrintouts`): the
  catalog density from `MaterialDensityLookup.Resolve`, the thickness name from
  `NestReportExport.ThicknessName`, and the bend angle from the call's `bendAngle`, else the
  desktop's Options choice (`PrintoutBendAngle` in `user-settings.json`), else both angles.

Machines are read without writing any (`MachineSettingsSource.LoadSavedMachines`): the server's
shared machines in Database mode, else this PC's. A nest whose machine is not found is still
printed, and the result says so. `what` is `nest`, `parts` or `both`; `drawings` limits the
printouts to drawings by exact name (case ignored), each of which must be in one of the nests, and
a nest left with none prints no printouts. Every printout is of a non-cutoff drawing, in the
nest's own order. Several nests, or both kinds, are merged (PDFsharp) into one PDF in the order
the nests are given, each nest's report before its printouts, with a bookmark per section and, under
a printout section, per drawing; a single section is the writer's own file with its bookmarks. The
default output is the Windows Desktop, named after the nests joined by ` + ` with `.report.pdf`,
`.printout.pdf` or `.report+printout.pdf`; an existing file at the output path is replaced.
Nothing is written to the nest server or a `.nest` file, and a refusal (unknown nest or drawing, a nest named
twice, `drawings` with `what: nest`, an output that is not a `.pdf` or whose folder is missing)
writes no file. Tests: `tests/OpenNest.Server.Tests/McpPrintNestTests.cs`.

`what: labels` writes the nests' stick-on part labels instead, as **File > Part Labels** does
([printed part labels](part-labels.md)): `PartLabelExport.Capture` with the nest's machine for
the thickness name, `labelLayout` (`5160` or `5163`) and `barcode` from the call, else the
desktop's last choice (`PartLabelSettings` in `user-settings.json`), and `startPosition`
(`"row,column"`, default `1,1`). Parts with no clear spot for a label get box labels (see
[part or box labels](part-labels.md#part-or-box-labels)): `boxLabels` and `partLabels` name
drawings to force either way (naming one in both is refused, and a name in no nest is
noted), other drawings keep the desktop's remembered choice, else Auto. Drawings remembered as
Never get no labels unless named, and the result lists them; `boxLabelsPerPlate`
puts box labels before each plate's part labels instead of first; `maxBoxWeight` (pounds, 0 to
10000, 0 no split) overrides the remembered weight limit that splits box labels
([weight split](part-labels.md#weight-split)), weighed with the nest's machine catalog density.
The result counts part and box labels for each nest, lists each box-labeled drawing's labels
and counts (`SYN-TAB: 3 box labels (5, 5, 2)`), saying when the parts could not be weighed or
one part is over the limit, and states the limit used. Every plate is labeled; `drawings` does not apply. A nest with no
parts is skipped with a note, and a name that cannot be a barcode is listed. The default output
is the nests' names joined by ` + ` with `.labels.pdf`; an unknown layout or a start off the sheet
writes no file.

### export_package

`export_package` (`src/OpenNest.Mcp/Tools/PackageTools.cs`) is the desktop's **File > Export
Package** for one or more nests ([nest packages](nest-packages.md)). `nest` takes saved nests' ids or
names and absolute `.nest` paths, told apart as `load_nest` does; `.nest` files alone need no nest
server. The zip goes to `folder` (the Desktop by default) as `<name>.zip`. Without `name` it is named after the
first nest, or `RFQ` and the date when `genericPartNames` or `replaceCustomer` hides names. An
`exclude` name in none of the nests is refused, and so is a package, or its list of original
names, that is there already unless `overwrite` is given. With `genericPartNames` the original
names are also recorded as a [past package](nest-packages.md#past-packages), on the nest server in
Database mode. The result lists the parts, sheets per nest, the internal name list's path, where the
names are kept and what to check before sending. Tests: `tests/OpenNest.Server.Tests/McpExportPackageTests.cs`.

## Annotations

Every tool, the session tools included, sets a title and all four MCP hints on its
`[McpServerTool]` attribute, and `tools/list` publishes them as the tool's `annotations`, so a
client can tell a read from a write without reading the description. They say what the code
does:

- **Read-only** (`readOnlyHint: true`), changing nothing in the session, in a file a user keeps
  or on the nest server: `inspect_plate`, `check_nest`, `list_machines`, `estimate_nest`, `estimate_set`,
  `search_library_drawings`, `get_library_drawing`, `search_sets`, `get_set`, `plan_release`,
  `get_release`, `search_server_nests`, `get_server_nest` and `read_bom`. The two estimates,
  `list_machines` and `read_bom` count although reading the shared
  settings in Database mode may refresh this PC's cached copy of them
  (`%APPDATA%\OpenNest\SharedSettings`): that file is a copy of what was read, not something a
  call changes, as an HTTP GET stays safe when a cache stores its answer.
- **Adds only** (`destructiveHint: false`): `create_drawing`, `import_drawing`, `plan_cutting` (it changes no plate; a new proposal replaces only the pending
  one), `create_set`, `list_posts` and `compare_programs`. `list_posts` and `compare_programs`
  change no nest, file or server record but are not read-only, because they load and construct
  every post processor DLL in the folder their `postsDir` names, and a client that runs read-only
  tools without asking must not be steered into running code from any folder.
- **Destructive** (`destructiveHint: true`), every other tool, because it can remove or replace
  something:
  - in the session: `load_nest`, `new_nest` and `import_bom` (the whole session), `update_nest` (the nest's info,
    machine and plate defaults), `update_plate` (a plate's settings), `clear_plate`, `delete_plate`,
    `apply_cutting_plan` (part programs), `set_plate_outline` (a plate's outline and size),
    `create_plate` (the nest's material, when `material` is given), `autonest_plate` (the
    empty plate's quantity becomes 1, dropping the stock codes of its other sheets),
    `auto_cutoffs`, `add_cutoff`, `place_part`, `fill_plate` and `pack_plate` (they trim the plate's cut-offs again), `remove_cutoffs`,
    `move_part`, `remove_parts`, `update_drawing`, `remove_drawing`,
    `insert_library_drawings` (the material and thickness of a nest without them) and `autonest_job` (the drawings' required quantities and, with `sheets`, the nest's plate
    options);
  - a file: `save_nest` replaces an existing file without asking; `export_plate`,
    `export_drawing`, `post_nest`, `export_package` and `import_bom` only with `overwrite`; `print_nest` replaces its output PDF;
    `test_engine` its result file;
  - on the nest server: `add_library_drawing` (with `revise`), `update_library_drawing`,
    `update_set`, `update_server_nest`, `update_server_nest_drawings` and `renest_server_nest` (a
    dry run writes nothing, but the hints describe the tool, not one call), `make_nests` (when it
    merges into a Draft), `save_server_nest` (a loaded nest's next revision), `import_bom` (with
    `setName`, a library drawing's next revision) and `undo_release`.
- **Idempotent** (`idempotentHint: true`) where the same call again changes nothing further:
  every read-only tool, and every writing tool except `new_nest`, `create_plate`, `delete_plate`, `remove_cutoffs`, `remove_parts`,
  `move_part`, `place_part`, `remove_drawing`,
  `fill_plate`, `pack_plate`, `insert_library_drawings` (quantities add up), `add_library_drawing`
  (`allowDuplicate` adds another), `make_nests`, `renest_server_nest`, `save_server_nest` (each
  call saves a revision), `test_engine` and `export_package` (generic names record
  a past package each time). A repeat is refused (a drawing or set of that name exists, the
  plate is occupied, the proposal was used, the release is already
  undone), finds nothing to change, or writes the same thing again (a saved or posted file
  differs only in its time stamp).
- **`openWorldHint` is false for every tool.** The session and local files are a closed domain,
  and so are the nest server and MaterialLedger: each is the one address this PC's settings
  name, holding the shop's own records. No tool follows a caller's URL or reaches the web.

`tests/OpenNest.FrontEnd.Tests/McpToolAnnotationTests.cs` fails when a tool leaves a hint or its
title unset, and pins the read-only and adds-only lists, so a new tool is classified from its
code before it is registered.

## Session setup

These tools set up the nest in the MCP session (`SessionNestTools.cs`, `SetupTools.cs`) through the
code the desktops use, so a nest made here matches one made there. They only read the saved machines
and nest defaults (the server's shared copies once it holds them): no machine file is written, not
even the built-in machine on a PC with none, and no nest number is taken. Every value is checked
before anything changes.

- `list_machines` lists each machine's name, id, post, units, materials with grades, thicknesses
  and plate sizes; `material` shortens the list.
- `new_nest` replaces the session with what File > New makes (`NewNestSource.CreateDefaultNest`):
  the nest defaults, their machine (or the one named) with its clamps and support grid, and, for a
  material and thickness, the machine's spacing. Units other than the defaults' convert them. The
  nest has no plates, its name stays blank unless given, and Made By is left blank. The answer says
  whether the machine has cutting settings for the material and thickness.
- `update_nest` changes the info, machine and plate defaults as Nest > Edit and Nest > Machine do
  (`NestInfoValues`, `MachineSettingsSource.ApplyMachine`). A new machine, material or thickness
  brings the machine's [spacing](machine-cutting-defaults.md#spacing); a spacing given in the same
  call wins. A new machine also brings its support grid but not its clamps. `cutProcess` must be one
  the machine's post offers for the material and thickness. Units change, converting the plate
  defaults, clamps and thickness, only while the nest has no drawings, plates or plate options. A
  changed machine, material, thickness or process drops a pending `plan_cutting` proposal, and the answer
  names the plates whose applied plan was made for the old one. A new `material` in `create_plate` does both too.
  `commonLineUsage` sets when `autonest_job`, `autonest_plate`, the desktop's Auto Nest and
  `renest_server_nest` may use [common lines](common-line-cutting.md). The session's two tools take the kerf
  from the template plate's cutting settings, and `renest_server_nest` from the first of the saved plates' that
  has one, unless those are for another job, else from the nest's machine (`CommonLineSettings`),
  and answer with the number of groups made or that no kerf is known. `fill_plate` and `pack_plate` place none.
- `create_plate` takes every omitted setting from the nest's plate defaults, with the clamp rail
  resolved for the plate's size.
- `update_plate` changes one plate as Edit Plate does (`PlateEditValues`), plus its grain angle in
  degrees. Size and quadrant are refused on a plate with parts, cut-offs, grain marks placed by hand
  or an outline, and every change on a sheet a repeated layout used up. Lowering a repeated layout's
  quantity frees the empty sheets it no longer uses. Unlike the desktop, an empty
  plate's new settings do not become the nest's defaults; `update_nest` changes those.

`plan_cutting` takes its settings from the first of these it finds, and its first line names the one
used:

1. `cuttingParametersPath`, a cutting settings JSON file.
2. The planned plates' own saved settings, when they all carry the same ones and those are for the nest as
   it is now (`MachineSettingsSource.CuttingSettingsMismatch`): recorded for its machine, material, grade and
   thickness, with the kerf its process gives, or the machine's when there are processes to choose from and this one
   gives none. Settings that do not say what they were
   recorded for, as from a file made by hand, are used too.
3. The nest's machine, when it has the nest's material and thickness
   (`MachineSettingsSource.SavedMachineCuttingSettings`: "machine Fiber 1 · Mild Steel A36 0.25 in").

`settings` forces the machine's (`machine`, even on planned plates) or the plates' own (`plate`)
and cannot be combined with a file. When the plates' settings are passed over, a note says why and the
machine's are used; when the machine has none, planning is refused. `settings: plate` uses them all the same,
with a warning. A machine thickness can leave settings such as tabs and pierce
unset; those come from this PC's last cutting settings, or the built-in defaults, in the nest's
units, when it has none.
Edits the desktop kept on this PC for the same machine, material and thickness win over the
machine's, as they do there. A note under the first line says when either applies. With none of the
three, planning is refused with the cause.

`autonest_job` keeps clear of the template plate's clamps on every sheet: each offered size gets the
clamp rail resolved for it, sheets it adds carry the clamps, and an empty plate with other clamps is
not used as stock. Clamps taken off as a last resort are recorded on the plate and named in the answer.

Tests: `tests/OpenNest.FrontEnd.Tests/McpSessionSetupToolsTests.cs`,
`McpClampNestingTests.cs`, `McpCommonLineNestingTests.cs` and `McpPlanCuttingSettingsTests.cs`.

## Editing the layout

These tools edit the session's nest as the desktops do, through the same code. Each checks everything
before it changes anything and refuses a nest that [Has Been Cut](cut-nests.md). An edit puts an applied
plan [out of date](cutting-planner.md#plan-status-after-apply) where it would on the desktop and drops a
pending `plan_cutting` proposal for the plate. The session has no undo. Plates, parts and cut-offs are
numbered from 0, as `inspect_plate` lists them, and coordinates are the ones it shows.

The setup, nesting and cutting tools refuse a cut nest too: `update_nest`, `create_plate`, `update_plate`,
`delete_plate`, `clear_plate`, `set_plate_outline`, `fill_plate`, `pack_plate`, `autonest_plate`, `autonest_job` and
`apply_cutting_plan`. Change its status in the desktop, or with `update_server_nest` and load it again.
`new_nest` and `load_nest` still replace it. Tests:
`tests/OpenNest.FrontEnd.Tests/McpCutNestRefusalTests.cs`.

### Cut-offs

The rules are those of [automatic cutoffs](automatic-scrap-cutoffs.md); the tools are in `CutOffTools.cs`.
New cut-offs get the clearance, overtravel, minimum piece and direction the nest's machine has for its
material and thickness, and the head lock last chosen in the desktop on this PC unless `headLockOvercut`
is given (0 turns it off). No choice made here is remembered.

- `auto_cutoffs` plans one plate or every occupied one (`AutomaticCutOffBatch`) with the dialog's defaults
  (`AutomaticCutOffSession`). A blocked plate or an outlined sheet refuses the whole call. `dryRun` only
  reports. It lists each plate's new cut-offs and notices; calling it again adds nothing.
- `add_cutoff` adds one line (`CutOffEdits`). Without limits it stops at the first cut-off it crosses, as
  Sheet Cut-Off does, unless `fullLength`. Unlike the desktop it refuses a line that would cut nothing or
  that lies on an existing cut-off. An outlined sheet takes manual cut-offs. It does not check
  clamps; `check_nest` does.
- `remove_cutoffs` removes the listed ones or all.

`inspect_plate` lists the cut-offs with the stretches each is cut in, and leaves their pieces out of the
part count. The pieces keep their places in its parts list, marked, because they are in the cut order.

Tests: `tests/OpenNest.FrontEnd.Tests/McpCutOffToolsTests.cs`.

### Parts

`move_part`, `place_part` and `remove_parts` (`PartTools.cs`) work through the desktops' plate edits
(`PlateEdits`). A position is the lower-left corner of the part's bounding box, lead-ins included; a turn
keeps that corner, as on the desktop.

- **Rules.** A placement is first tried on a copy of the plate and checked by the rules Auto Nest's layouts
  are checked by (`NestLayoutCheck.EditViolations`): edge spacing or outline, clamps, grain marks placed by
  hand, part spacing and common lines; and, when the part is turned or new, by its drawing's rotation
  limits. The desktop lets a part go anywhere and reports it later; here a placement that breaks a rule is
  refused with what it breaks, unless `allowInvalid`, which lists it as warnings. Only problems of the
  moved or new part count, not those other parts already have. A part with no closed outline cannot be
  checked, so it is refused too.
- **Common lines.** Moving or turning a member takes its whole group along, as selecting it on the desktop
  does. `remove_parts` removes a group only whole: it refuses and names the members left out.
- **Lead-ins** move and turn with their part, locked or not, and are not made again.
- **Display-only parts and cut-off pieces** are refused, also for removal; `clear_plate` still removes them.
  `drawing` removes a drawing's copies but leaves display-only ones.
- **Cut-offs** are trimmed around the parts again with the settings they were last cut with.
- `place_part` may go past the drawing's required quantity; the answer gives both numbers. The new part is
  last in the cut order.

Tests: `tests/OpenNest.FrontEnd.Tests/McpPartToolsTests.cs`.

### Filling a plate

`fill_plate` and `pack_plate` (`NestingTools.cs`) add parts to what a plate holds.

- **Nothing is placed over anything.** The strategies do not look at the parts already on a plate, so every
  layout is certified against them, the clamps, the grain marks placed by hand, the part spacing and the work
  area (`PlateFillService.CertifyClear`). Parts that fail are left out and counted in the answer.
  `pack_plate` then packs the copies left out into the free rectangles beside the plate's parts. When nothing
  is left the answer says `nothing placed`.
- **`area`** is in plate coordinates with a plate's axes: `x` and `y` of the lower-left corner, `width` along Y
  and `length` along X. `inspect_plate` prints remnants the same way, so one can be given back unchanged. The
  area is clipped to the work area and refused when none of it is inside.
- **`remnants`** fills each empty region in turn. Regions overlap, so what is still free in one is found again
  after every fill. `quantity` limits the parts per region.
- **Cut-offs** are trimmed around the new parts, and a pending `plan_cutting` proposal for the plate is dropped.
  `clear_plate` keeps a plate's cut-offs and cuts them whole again. `autonest_plate` and `autonest_job` refuse a
  plate with cut-offs; `remove_cutoffs` takes them off.

Tests: `tests/OpenNest.FrontEnd.Tests/McpFillCertificationTests.cs` and `McpCutOffTrimTests.cs`.

### Drawings

`update_drawing` and `remove_drawing` (`DrawingTools.cs`) change the nest's drawings, never the library.

- `update_drawing` sets what the desktop's Drawing Properties sets (`DrawingProperties`: required quantity,
  priority, cut first, allow common line, formed, tread side, name, customer) and the rotation limits Auto Nest's grid
  shows. Without fields to change it shows the current ones. A name another drawing has is refused. A
  changed cut-first setting drops a pending cutting plan; as on the desktop, no setting puts an applied
  plan out of date.
- **Rotation limits** are in degrees counterclockwise from the drawing as imported. `rotationStart` alone
  allows that one rotation; with `rotationEnd` and `rotationStep`, every step from the start through the
  end. `allow180` also allows each of those turned half way. `anyRotation` removes the limits (in the file,
  a zero step means any rotation). Placed parts are not turned; the answer counts those outside new limits.
  `load_nest` and `inspect_plate` show the limits of drawings that have them.
- **The nesting tools keep the limits.** `autonest_plate` and `autonest_job` plan with them. The strategies
  behind `fill_plate` and `pack_plate` also try pairs that ignore them, so when their layout breaks the
  limits the tool places a plain lattice within them instead (`PlateFillService.FillWithinRotation`), or the
  parts that kept them when those are more, and says so.
- `remove_drawing` deletes a drawing. While plates hold its parts it asks for `removeParts=true`, which
  stands for the desktop's confirmation, and then removes them from every plate as Delete Drawing does.

Tests: `tests/OpenNest.FrontEnd.Tests/McpDrawingToolsTests.cs`.

### Checking the nest

`check_nest` (`ValidationTools.cs`) is the desktop's Nest > Validate Nest: the
[pre-post review](post-verification.md) without a post, for one plate or all, in the report `post_nest`
prints. It changes nothing and needs no plan. Its first line gives the outcome; when any check could not
be made that is `INCOMPLETE`, never clear. Then come the findings, each plate's plan status, and every
drawing's required and nested quantity over all plates. Findings are an answer, not a failed call. In them
plates and parts are numbered from 1, as in the desktop and `post_nest`. Checks that need the post (its cut
order, overcuts it cannot write, rapids joined around skipped marks) are left to `post_nest`, which checks
afresh on every call.

Tests: `tests/OpenNest.FrontEnd.Tests/McpCheckNestTests.cs`.

## BOM import

`read_bom` lists a BOM workbook's rows, matched to drawing files, and the nests they would make,
without changing anything. `import_bom` makes them: one `.nest` file each in `outputFolder`, or, for a
BOM of one material and thickness, the session's nest. Neither needs a nest server. With `setName`,
`import_bom` makes a drawing set on the nest server instead, uploading new drawings and revisions to
the library, for `plan_release` and `make_nests`. If a library write fails partway, the error names the
drawings already stored; importing again reuses them. If the set's own save is not confirmed, the
error says so and `search_sets` tells whether it is there. Each answer lists under
`Drawings to check` any drawing read from a paper-space layout
([which block is read](extract-part.md#which-block-is-read)); it is imported all the same.

Overrides, refusals and differences from the desktop are in [BOM import](bom-import.md#mcp). Tests:
`tests/OpenNest.FrontEnd.Tests/McpBomToolsTests.cs` and, against the in-process server,
`tests/OpenNest.Server.Tests/McpImportBomTests.cs`.

## Session estimate (`estimate_nest`)

`estimate_nest` (`src/OpenNest.Mcp/Tools/EstimateTools.cs`) is a local session tool, not a
nest server tool: it estimates the nest in the MCP session (machine time and sheet use per
plate and per drawing, and money from the shop rates) through `NestEstimator` and returns JSON. It is read-only: it changes
neither the session nor the nest server. Plates without a current cutting plan are planned on an
in-memory copy, and it reads the nest's machine as the desktop does (`MachineLookup`), except
that it never writes the built-in machine into an empty Machines folder; the one file it may
touch is this PC's cached copy of the shared settings (see [Annotations](#annotations)). Parameters and the JSON shape are in
[nest estimates](nest-estimates.md#mcp-estimate_nest); tests are in
`tests/OpenNest.FrontEnd.Tests/McpEstimateToolsTests.cs`.

## Set estimate (`estimate_set`)

`estimate_set` (`src/OpenNest.Mcp/Tools/EstimateSetTools.cs`) quotes drawings as Make Nests
would nest them, without releasing anything: session drawings by name and, in Database mode,
library `sets` and `libraryDrawings` taken as `plan_release` takes them. For the library it only
reads (sets, drawing records and packages): no nest is saved, no release recorded, no nest
number allocated and no drawing or set changed. Each group is nested fresh, never merged into a
Draft nest as `make_nests` may, so sheet counts can differ when such a Draft exists. Parameters and the JSON shape are in
[nest estimates](nest-estimates.md#mcp-estimate_set); tests are in
`tests/OpenNest.FrontEnd.Tests/McpEstimateSetToolsTests.cs` and, against the in-process
server, `McpNestServerToolsTests.EstimateSet_QuotesALibrarySet_AndWritesNothingToTheServer`.

## Example

```text
search_sets {"search": "rack"}
plan_release {"sets": [{"set": "1001 A01 Rack", "quantity": 12}]}
make_nests {"sets": [{"set": "1001 A01 Rack", "quantity": 12}],
            "notes": "1001-88R: 12 racks",
            "sheetSizes": ["12x72", "48x96", "60x120"]}
search_server_nests {"search": "1001-88R", "hideSuperseded": true}
get_server_nest {"nest": "N26-0001"}
print_nest {"nest": ["N26-0001"], "what": "parts"}
load_nest {"nest": "N26-0001"}
plan_cutting {}
apply_cutting_plan {}
save_server_nest {}
renest_server_nest {"nest": "N26-0001", "sheetSizes": ["72x144"]}
update_server_nest_drawings {"nest": "N26-0001", "drawings": ["1001 A01 PT01"]}
update_server_nest_drawings {"nest": "N26-0001", "drawings": ["1001 A01 PT01"],
                             "save": true, "revision": 2}
undo_release {"release": "<id from make_nests>"}
```

## Tests

`tests/OpenNest.Server.Tests/McpNestServerToolsTests.cs` runs the tools against the in-process
server (sets by name, a two-material release on two sheet sizes with server-named drafts,
a merge, guarded re-nests, loading a saved nest into the session, a refused and a partial undo). Never point development or tests
at the production nest server.
