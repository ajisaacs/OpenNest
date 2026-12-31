# Reading posted programs back

A post can read programs back: the ones it writes, and programs written for the same machine by
other software. The program is rebuilt as a nest, which can be re-posted, planned again or
compared with another program for the same layout. Only the
[CI Fiber post](cincinnati-ci-fiber-post-output.md#reading-programs-back) reads programs today;
the other built-in posts do not.

Code: `src/OpenNest.Core/CNC/Reading/` (model, nest builder, comparison) and each post's reader.

## Pieces

- **`IPostedProgramReader`** (Core), optional beside `IPostProcessor`. `Recognize` scores a
  file's first 8 KB from 0 to 1; `Read` parses a whole file into a `PostedProgram`. A reader never
  throws on a line it does not know: it records a warning with the line number and goes on. Only a
  file with no motion at all, or one on which a pattern match runs out of time, fails
  (`PostedProgramReadException`). A timeout's message names the time limit, the text, the pattern
  and the method that ran the match (`MatchTimeouts.Describe`), and the timeout stays attached as
  the inner exception; a start that cannot be scored in time scores 0. Understood
  dialect differences, such as a code another program writes and this post does not, are notes,
  each kind once.
- **`PostedProgram`**: sheets with size and quantity, parts in cut order, and every cut with its
  pierce, sheet-absolute moves split into lead-in, cut, lead-out and scribe layers, the cutting
  condition as written, the compensation side, the restart label and whether the head is raised
  before its rapid. Cuts that belong to no part (cut-offs, shared common-line cuts) are kept in
  order in a part marked `IsSheetCuts`.
- **`PostedProgramFiles`**: finds the loaded post that reads a file (named, or the highest
  `Recognize` score), reads it once and records the SHA-256 of the exact bytes parsed
  (`PostedProgram.Sha256`), and merges the files of a nest posted one program per sheet.
  `ChangedSince` tells whether a file no longer holds what was read from it.
- **`PostedNestBuilder`**: the nest. See [the nest it builds](#the-nest-it-builds).
- **`PostedProgramComparison`** and **`PostedProgramComparisonReport`**: two programs side by
  side. See [comparing two programs](#comparing-two-programs).

## The nest it builds

- One plate per sheet, at the sheet's size and quantity; the nest takes the program's name (else
  the file name), units, material, thickness and assist gas.
- One part per posted part, in the program's order, which is the plate's cut sequence. No cutting
  plan is stamped, so the plates read Not planned.
- Parts share a drawing when they have the same name (case ignored) and every path of one lies on
  the other's within the tolerance after a move and a turn of 0, 90, 180 or 270 degrees. Where a
  path starts, which way it runs and how its moves are split do not matter. The tolerance is
  0.002 in (0.05 mm), since programs are posted to three or four decimals. A same-named part of
  another shape gets `name-2`, `name-3`; unnamed parts are `Part 1`, `Part 2`. Mirror images and
  parts at other angles are separate drawings.
- The drawing program is built as a DXF import builds one: the perimeter (the closed cut with the
  largest bounding box) clockwise, holes counterclockwise, open paths and marks as they run, no
  lead-ins. Marks are on the scribe layer.
- Each part keeps the program's own pierces, lead-ins, cuts and lead-outs as its saved, unlocked
  cutting program, so posting the nest unchanged writes the same moves, and Plan Cutting or Remove
  Lead-ins replaces them. A part's pose comes from its bounding box, so the clean drawing sits
  within the program's rounding of the posted paths.
- An uncompensated open cut in a part (a shared common-line cut, a slit) stays in the part's
  program on the common-line layer, so it posts on the beam centerline as before, but not in its
  drawing.
- Cuts that belong to no part (cut-offs), and a part of nothing but open cuts, become a part of
  their own, after the parts the program cut before them (`PostedNestBuildResult.SheetCuts`): a drawing of just those paths, named as the program names them (else
  `Sheet n cuts m`), and the program's own moves as its locked cutting program. It is not an
  OpenNest cut-off: nothing regenerates, trims or moves it, and `Plate.CutOffs` stays empty. Its
  drawing has no material, so pre-post verification cannot check it and reports it as
  incomplete; posting needs the risks acknowledged. Everything that skips only `IsCutOff`
  drawings sees it as a part: a saved rebuilt nest gives it a printed label, a DXF in an export
  package and a share of the estimates.
- An open cut's lead-in that is not one straight move (which the post cannot write as one) is
  cut as part of the line: the same path, uncompensated.
- A cut the program makes with the head height locked or unlocked before or during it
  (`PostedCut.HeadHeightLocked`: a cut-off's overcut past the far sheet edge) is left out, with a
  warning naming how many. Where the lock starts and ends is not kept, and a sheet-cut part is not
  an OpenNest cut-off, whose lock the post would write, so posting it would cut past the edge with
  the height sensing on.
- Also left out, each with a warning: parts with no cut moves. A part whose cuts are not contiguous is
  placed where it first appears, with a warning. A closed cut with no compensation warns once that
  the paths may already be offset by the kerf.
- Every head raise in the program is marked on the rapid before that cut (`HeadRaise`), so
  posting the nest unchanged raises where the program did. The CI Fiber post writes no raise while its
  **Extra raise** code is blank, leaving those rapids to the machine's lift after every cut.
  `PostedNestBuildOptions.MarkHeadRaises = false` leaves them out.

### Planning a rebuilt nest

Plan Cutting plans only parts with material, so it refuses a sheet-cut part. `PostedSheetCuts`
sets them aside before planning and puts them back after: cut after every part, in the program's
order, and, once a plan is applied, with every rapid in them marked to raise the head, because
the parts around them were planned anew and nothing planned the rapids to them. Putting them
back after Apply leaves the plate's plan Out of date in the desktops, since the plan does not
cover them. The Console does this for `--plan-cutting` and says so, and that the order changed
when the program cut some sheet cuts earlier. Nothing else does: the MCP's `plan_cutting` and the
desktop's Plan Cutting (on a rebuilt nest saved by the Console) refuse it, saying
"Scribe-only or noncutting source drawings are outside this route slice" for the sheet-cut part.

Plan Cutting regenerates every unlocked part's program from its drawing, so a part's shared
common-line cuts are lost when it is planned: the rebuilt nest has no `Plate.CommonLines` group
for the planner to cut them from.

## Comparing two programs

`PostedProgramComparison.Compare(a, b)` pairs sheets by index and reports, per sheet and in total
(each layout once, and again times its sheet quantity):

- parts, cuts by kind and by condition, pierces, etch marks;
- cut, lead-in, lead-out, etch and rapid length. Rapids run from one cut's end to the next cut's
  pierce on a sheet; the rapid from the sheet origin to the first pierce is reported on its own;
- head raises, and the longest rapid without one.

Contours are paired by geometry, whatever their start point or direction: corners and arc
centers within the tolerance after joining collinear lines and same-circle arcs, then, for what is
left, by centroid, bounding box and length (a "near" match). For each pair it reports how far the
pierce moved, the lead-in lengths, whether direction, compensation and condition agree, and the
contour's position among the sheet's matched contours in each program; unmatched contours are
listed. Order agreement is the share of pairs at the same position, the mean and largest position
difference, and a rank correlation.

`PostedProgramEstimates.Rows` adds estimated times for both programs, each from its rebuilt nest
with one set of feeds, converted to each program's units. The front ends use
`CutParameters.Default`, placeholder feeds: only the difference between the two programs means
anything. The estimates count sheet cuts and shared common-line cuts, as the lengths above do.

The text report lists at most 200 rows per list; `ToCsv` writes one row per pair and per
unmatched contour.

## Front ends

- **Console:** a `.cnc`/`.nc` input that a loaded post reads is rebuilt as the nest and never
  filled (fill options are refused); `--plan-cutting` plans every sheet of it, and `--post`,
  `--output` and `--no-save` work on it as on a loaded nest. Its posted copy defaults to
  `<input>-opennest` with the post's extension, and a CNC output that would replace the program input or the
  `--compare-program` file is refused. `--read-with <post>` names the reader.
  `--compare-program <file>` compares the program the run posts (with no `--post`, the program
  input) with that file; `--compare-csv <file>` also writes the CSV. Both are checked before
  anything is planned, saved or posted. Every program read prints its SHA-256, the report shows
  both, and a warning is printed before and after the report when the program input changed after
  it was read or the `--compare-program` file changed while the run planned and posted. For
  example, to plan a nest another program cut and compare:

  ```sh
  OpenNest.Console theirs.cnc --plan-cutting --cutting-params settings.json \
    --post "Cincinnati CI Fiber" --post-output ours.cnc --compare-program theirs.cnc --no-save
  ```

- **MCP:** `load_nest` rebuilds a program's nest into the session (`readWith`, `postsDir`) and
  remembers the file's SHA-256; `compare_programs` compares two program files and warns when
  either is the file the session's nest was rebuilt from and it has changed since. It changes no
  nest or file, but is not marked read-only because it loads the post DLLs in `postsDir`, as
  `list_posts` does.

In Database mode both read a program with the settings the nest server holds for the post, as they
post with them ([shared settings](shared-settings.md)); otherwise with this PC's.

## Verification

- [Builder tests](../tests/OpenNest.Tests/CNC/Reading/PostedNestBuilderTests.cs): shared drawings
  for moved and turned copies, name splits, winding, marks, warnings, sheet cuts and head raises
  (kept through posting and reading back), setting sheet cuts aside for planning, and a nest
  posted with the CI Fiber post and replayed that cuts every pierce and move of the program in
  order.
- [Front-end tests](../tests/OpenNest.FrontEnd.Tests/PostedProgramFrontEndTests.cs): a program
  with a cut-off posted again byte for byte, and planned with its cut-off unchanged after a head
  raise; hashes and the changed-file warning.
- [Comparison tests](../tests/OpenNest.Tests/CNC/Reading/PostedProgramComparisonTests.cs).
- The CI Fiber reader's tests: see [its post page](cincinnati-ci-fiber-post-output.md#reading-programs-back).

Real programs carry customer part names and paths: keep them, and any report made from them, out
of the repository. Tests that need one read its path through `TestConfig` and skip without it.
