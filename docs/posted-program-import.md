# Reading posted programs back

A post can read programs back: the ones it writes, and programs written for the same machine by
other software. The program is rebuilt as a nest, which can be re-posted, planned again or
compared with another program for the same layout. Only the
[CI Fiber post](cincinnati-ci-fiber-post-output.md#reading-programs-back) reads programs today;
the Cincinnati CL post does not.

Code: `src/OpenNest.Core/CNC/Reading/` (model, nest builder, comparison) and each post's reader.

## Pieces

- **`IPostedProgramReader`** (Core), optional beside `IPostProcessor`. `Recognize` scores a
  file's first 8 KB from 0 to 1; `Read` parses a whole file into a `PostedProgram`. A reader never
  throws on a line it does not know: it records a warning with the line number and goes on. Only a
  file with no motion at all fails (`PostedProgramReadException`). Understood dialect differences,
  such as a code another program writes and this post does not, are notes, each kind once.
- **`PostedProgram`**: sheets with size and quantity, parts in cut order, and every cut with its
  pierce, sheet-absolute moves split into lead-in, cut, lead-out and scribe layers, the cutting
  condition as written, the compensation side, the restart label and whether the head is raised
  before its rapid. Cuts that belong to no part (cut-offs, shared common-line cuts) are kept in
  order in a part marked `IsSheetCuts`.
- **`PostedProgramFiles`**: finds the loaded post that reads a file (named, or the highest
  `Recognize` score) and merges the files of a nest posted one program per sheet.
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
- Left out, each with a warning: cuts that belong to no part and uncompensated open cuts
  (cut-offs, shared common-line cuts), parts with no cut moves. A part whose cuts are not
  contiguous is placed where it first appears, with a warning. A closed cut with no compensation
  warns once that the paths may already be offset by the kerf.
- A head raise in the program is not marked on the rebuilt part unless
  `PostedNestBuildOptions.MarkHeadRaises` is set (no front end sets it): a post whose head raise
  block is blank refuses a nest with a marked rapid. So posting a rebuilt nest unchanged writes
  the same moves but none of the program's head raises, and pre-post verification warns of the
  rapids they covered.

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
anything. The rebuilt nests leave out cut-offs and shared common-line cuts, so the estimates do
too; the lengths and rapids above count them.

The text report lists at most 200 rows per list; `ToCsv` writes one row per pair and per
unmatched contour.

## Front ends

- **Console:** a `.cnc`/`.nc` input that a loaded post reads is rebuilt as the nest and never
  filled (fill options are refused); `--plan-cutting` plans every sheet of it, and `--post`,
  `--output` and `--no-save` work on it as on a loaded nest. Its posted copy defaults to
  `<input>-opennest.cnc`, and a CNC output that would replace the program input or the
  `--compare-program` file is refused. `--read-with <post>` names the reader.
  `--compare-program <file>` compares the program the run posts (with no `--post`, the program
  input) with that file; `--compare-csv <file>` also writes the CSV. Both are checked before
  anything is planned, saved or posted. For example, to plan a nest another program cut and
  compare:

  ```sh
  OpenNest.Console theirs.cnc --plan-cutting --cutting-params settings.json \
    --post "Cincinnati CI Fiber" --post-output ours.cnc --compare-program theirs.cnc --no-save
  ```

- **MCP:** `load_nest` rebuilds a program's nest into the session (`readWith`, `postsDir`);
  `compare_programs` compares two program files. It changes no nest or file, but is not marked
  read-only because it loads the post DLLs in `postsDir`, as `list_posts` does.

## Verification

- [Builder tests](../tests/OpenNest.Tests/CNC/Reading/PostedNestBuilderTests.cs): shared drawings
  for moved and turned copies, name splits, winding, marks, warnings, and a nest posted with the
  CI Fiber post and replayed that cuts every pierce and move of the program in order.
- [Comparison tests](../tests/OpenNest.Tests/CNC/Reading/PostedProgramComparisonTests.cs).
- The CI Fiber reader's tests: see [its post page](cincinnati-ci-fiber-post-output.md#reading-programs-back).

Real programs carry customer part names and paths: keep them, and any report made from them, out
of the repository. Tests that need one read its path through `TestConfig` and skip without it.
