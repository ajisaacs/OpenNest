# Hypertherm Phoenix post output

`OpenNest.Posts.HyperthermPhoenix` writes programs for a Hypertherm EDGE Pro / Phoenix control
driving an HPR260XD plasma. This page describes what the post writes today.

## Files

- One program per plate that has parts to cut. Posting to `dir/JOB.CNC` writes
  `dir/JOB_001.CNC`, `dir/JOB_002.CNC`, ...; a one-plate nest still gets `_001`.
- The `_NNN` number counts posted plates, not plate positions in the nest: empty plates are
  skipped and take no number. A nest of a plate with parts, an empty plate and another plate
  with parts writes `JOB_001.CNC` and `JOB_002.CNC` only.
- The post only writes its own files. Posting the same name again with fewer plates leaves the
  older, higher-numbered files in the folder (`JOB_003.CNC` from an earlier three-plate post
  stays); delete them by hand before running the job.
- Every program is rendered in memory and every refusal is checked before any file is opened,
  so a refused post leaves existing programs unchanged.
- Posting to a stream works only for a one-plate nest.
- Bytes: plain ASCII, no BOM, CRLF after every line including the last (`M02`).

## Header

```
(N26-0001)                       nest name
(DATE : 12-21-26)                MM-DD-YY
(OPENNEST 0.9.1 REV 12 BY PAT)   what posted it, see [posted by](post-source.md)
(MATERIAL = Mild Steel, 1/4)     process material name and thickness label
(THICKNESS = .25)                the process row's thickness (what the cut chart runs)
(PLATE SIZE = 60 X 120 )         plate Y extent X its X extent, with a space before ')'
(AMPERAGE = 130)
G20
G91
M19 (Cancel All Stations)
G92X0.Y0.
M51 (HEIGHT SENSOR ON)
```

Text from names (the nest name, the material name and thickness label) is cleaned before it
goes into a comment: `(` and `)` become `[` and `]`, so the comment cannot end early, and any
character that is not printable ASCII (accented letters, tabs) becomes `-`. A nest named
`JOB (A) é` is written `(JOB [A] -)`.

A plate with etch marks adds, after `M51 (HEIGHT SENSOR ON)`, the process selection and the
plasma station, then its marks (see [Etch marks](#etch-marks)):

```
G59 V502 F34
G59 V503 F<material code>
G59 V504 F<amps>
G59 V505 F<gas code>
G59 V506 F1
G59 V507 F<thickness code>
G43X<kerf> (Kerf)
M36T1 (Select Plasma Process)
M37T1 (Activate Plasma 1)
```

Without marks the header ends at `M51 (HEIGHT SENSOR ON)`.

The program origin is the plate origin; X runs along the plate length.

## Etch marks

Every mark on the plate (a contour cut entirely on the scribe layer) is etched before the first
cut, in the plate's part order and each part's own order:

```
G00X..Y..                        incremental rapid to the mark start
F120                             the post settings' Mark feed, before every mark
M09                              marker on
G01/G02/G03 ...                  the mark's moves
M10                              marker off
```

After the last mark comes `G40`, then the first cut's `G00`. Since marks move ahead of the cuts,
the posted order differs from the placed order on a plate whose marks are not already first;
the pre-post checks report the rapid sequence as unverified for this post.

## Each contour

Cuts follow the marks in the plate's part order (cut-offs stay where they are), each part's
holes before its outside as the part program orders them. The process block is repeated before
every contour:

```
G00X..Y..                        incremental rapid to the pierce point
G59 V502 F34
G59 V503 F<material code>
G59 V504 F<amps>
G59 V505 F<gas code>
G59 V506 F1
G59 V507 F<thickness code>
G43X<kerf> (Kerf)
G59 V600 F<arc voltage>
G59 V601 F<pierce time>
G59 V602 F<pierce height %>
G59 V603 F<cut height>
G59 V604 F<transfer height %>
G41 or G42                       closed contours only
M07 or M07 HS                    M07 HS: a part's first cut, with M07 HS on new part
M50 (HS OFF)                     holes; True Hole holes write M50 N (or M50)
M50 N                            holes, when the process has Freeze holes
F<feed> (... Lead-in ...)        outsides; holes, see below
G01/G02/G03 ...                  lead-in
F<feed> (Contour <n> ...)        see below; none on cut-offs and open cuts
G01/G02/G03 ...                  contour
M50 H-<early off> (Early Off)    holes with an Early Off distance
M50 (Head Freeze External)       where the contour closes, see below
G01/G02/G03 ...                  overcut, lead-out
M08 or M08 RT                    see Retract to transfer height
G40                              after every cut, compensated or not
M51(FREEZE OFF)                  holes, when the process has Freeze holes
M51 (HS ON)                      holes, and outsides that got Head Freeze
```

The post tracks the height control's state as ProNest's Phoenix post does (CFF `[AHCON]`,
`[FORCE AHCON]`, `[AHCOFF]`, l.8143-8183): every `M50` variant (`M50 (HS OFF)`, `M50 N`, Early
Off, Head Freeze) turns it off, and a cut that left it off turns it back on with exactly one
`M51` after its `M08` / `G40` (CFF torch off, kerf off, then `[FORCE AHCON]`, l.10897-10908). It
is never written when height control is already on, so there are never two `M51`s in a row: a
Freeze-holes hole ends with `M51(FREEZE OFF)` alone, a closed outside without a Head Freeze, an
open cut and a cut-off write none, and a head-locked cut-off's `M51(FREEZE OFF)` after its
locked stretch is its only one.

A hole that follows another hole also gets `M50 (HS OFF)` right after its `G00`, before the
process block, as the machine's own programs write it. The first hole after the header, the
marks or any other cut does not.

- **Compensation.** G41 leaves the part right of travel, G42 left of it. The side comes from the
  contour's actual winding, so the kerf is always in the scrap. Open cuts (cut-offs, common-line
  shared cuts, open slits and open-outline parts: any cut whose path does not return to its
  start within 0.001 in, lead-in and lead-out aside) get no compensation and are never treated
  as holes (no `M50 (HS OFF)`, no internal feed). A closed contour that tabs split into open
  pieces is not an open cut: every piece keeps the closed contour's G41/G42 side and is posted
  as part of the outside or the hole it came from (a tabbed hole's pieces never use True
  Hole). The pieces are rejoined in program order, each tab bridging the end of one piece to
  the start of the next; a tab on the contour's closing edge (the last edge, back to where the
  contour starts after its lead-in) closes the contour too, and tabs inside a hole call are
  rejoined the same way. Only the piece that reaches the end of the contour gets the Early Off
  (holes) or Head Freeze (before the lead-out). When a closing-edge tab is followed by a
  lead-out, the lead-out alone cuts nothing of the part and is not pierced; a piece that is
  only a lead-in is cut with no compensation and no feed words. A tabbed piece the post cannot
  rejoin into its closed contour is refused (see [Refusals](#refusals)).
- **Feeds.** A hole gets `F<internal feed> (Contour <n> Internal Feedrate)` before its lead-in,
  so the lead-in runs at the hole's feed, as ProNest's Phoenix post writes it (its lead-in feed
  is the cut chart's Lead In Feedrate, else the profile's feed: CFF `[GET FEEDRATE]`,
  l.7694-7736). A True Hole whose row has a **Lead-in feed** gets
  `F<lead-in feed> (Internal Lead-in Feedrate)` before the lead-in and the hole feed after it,
  at the start of the circle. The lead-in moves themselves are written as drawn. A
  closed outside contour gets `F<external feed> (External Lead-in Feedrate)` before its lead-in
  and `F<external feed> (Contour <n> External Feedrate)` before the contour itself. Cut-offs and
  other open cuts get no feed word at all: the control runs them at its cut-chart feed, as the
  machine's own programs do. `<n>` counts contours from 1 within the program. A process with
  **Write feeds** off writes no feed words on any cut, and no Early Off or Head Freeze either.
  A process with **Hole feeds written** off (and Write feeds on) writes the outside feeds but
  no feed word on holes; Early Off and Head Freeze are still written. A True Hole is the
  exception: its row's Feed is written even when the process has **Hole feeds written** off.
- **Lead feed.** A lead whose Feed % is below 100 runs at that share of its contour's own cut
  feed: the outside feed on an outside, the hole's feed (size class or True Hole Feed) on a
  hole. An outside's lead-in gets `F<outside feed x %> (External Lead-in Feedrate)`; a hole's
  lead-in gets `F<hole feed x %> (Internal Lead-in Feedrate)` before it and the hole feed after
  it, as a True Hole lead-in feed does (a True Hole row's filled **Lead-in feed** wins over the
  %). A lead-out gets `F<cut feed x %> (Lead-out Feedrate)` before its first move, and after
  that cut's `M08` / `G40` / `M51` the cut's feed is put back with `F<cut feed> (Restore
  Feedrate)`, so a later cut that writes no feed word never runs at the slow lead-out feed. At
  100 % a lead writes exactly what it did before, and no lead feed word is written where the
  cut gets no feed words (Write feeds or Hole feeds written off, cut-offs and open cuts).
- **M07 HS.** With the process's **M07 HS on new part** ticked (off by default), the first cut
  of each part (a cut-off counts as a part) gets `M07 HS`, forcing an initial height sense,
  as ProNest's post does on a part change (CFF `[HS CODE]`, l.10677); every other cut gets
  `M07`. Off, every cut gets `M07` and the control's own IHS skip distance decides.
- **Hole size.** A round hole (its contour, lead-in and lead-out aside, is arcs about one centre
  turning a full 360 degrees) is sized by its diameter; any other hole by the longer side of its
  bounding box.
- **Hole feeds.** With no **Hole feeds** row for the process's material, thickness and amps a
  hole cuts at the process's Hole feed. Otherwise the first row, in table order, whose Max size
  is at least the hole's size sets the feed to the Outside feed times its Factor (a hole exactly
  at a row's Max size belongs to that row); a hole larger than every row cuts at the Outside
  feed. See [Hole feeds](#hole-feeds).
- **True Hole.** With the process's **True Hole** box ticked and a **True Hole** row for its
  material, thickness and amps, a round hole no larger than the row's Max diameter is posted
  with the True Hole values: its process block carries the True Hole V503, V505, V600-V604 and
  G43 kerf, and its feed is the True Hole feed (no feed word when that feed is empty). A hole
  narrower than the process thickness is cut as a normal hole: the cut chart's True Hole
  classes start at 1 x thickness. A True Hole hole turns height control off with `M50 N`
  (no comment) after its `M07`, as ProNest does where the chart's True Hole class has Disable
  AHC = 2 (CFF `[AHCOFF]`, l.8171-8183); with the row's **M50 N** box unticked it writes plain
  `M50`. The torch-off `M50 (HS OFF)` written before the process block of a hole that follows
  a hole stays in that form on a True Hole too. A circle within 0.001 in of **Max diameter**
  counts as a True Hole. Freeze holes adds no second `M50 N` on a True Hole. Larger
  holes, non-round holes and every hole of a process whose box is not ticked keep the process's
  own values. See [True Hole](#true-hole).
- **Early Off.** A True Hole uses its True Hole row's Early Off, or the process's when the
  row's is empty; 0 in the row is off. When the process has an Early Off distance (not empty,
  not 0) and writes feeds, every hole gets `M50 H-<distance> (Early Off)` where its path first
  returns to the hole's start: after the last contour move, before any overcut and the lead-out
  (or at the end of the hole when it has neither). Outside contours never get it.
- **Head Freeze.** When the process writes feeds, a hole or closed outside contour with an
  overcut or a lead-out gets `M50 (Head Freeze External)` at the same point, where the path
  returns to the contour's start (right after Early Off on a hole). A contour with neither gets
  none; cut-offs and open cuts never do.
- **Freeze holes.** With the process's **Freeze holes** on, every hole gets `M50 N` right after
  its `M07` / `M50 (HS OFF)`, holding the torch height for the whole hole, and
  `M51(FREEZE OFF)` (no space) after its `G40` as its one `M51`.
- **Head-locked cut-offs.** A cut-off whose overcut past the plate edge runs with the head
  height locked gets `M50 N` before the locked stretch and `M51(FREEZE OFF)` (no space) after
  it, before `M08`. Like every cut-off it has no compensation and no feed word.
- **Retract to transfer height.** With the process's **Retract to transfer height** on, a cut
  ends with `M08 RT` instead of `M08` when the straight rapid from its end to the next cut's
  pierce crosses no contour already cut (its own outline aside). Never after the last cut, an
  open cut or a cut-off, nor before a cut-off. Etch marks are not cuts here.
- **Tail.** `M19`, `M50`, `M02`.

## Motion and numbers

- Everything is incremental: X/Y are the move's delta, I/J the arc center minus the arc start.
  Absolute positions are rounded to 3 decimals first and each delta is taken between rounded
  positions, so the moves never drift from the geometry.
- G02 is a clockwise arc, G03 counterclockwise. The control reads an arc block with no X/Y
  motion as a full circle, so an arc whose rounded end equals its rounded start, or is level with
  it (the same angle from the center), is never one block: a full or near-full circle (turning
  more than half a turn) is written as four 90-degree arcs from its start point, and a sliver of an
  arc as a line. A line or rapid that rounds to no motion is dropped.
- Coordinates (X, Y, I, J, header thickness): at most 3 decimals, trailing zeros trimmed, a
  leading zero dropped and a whole number keeping its dot: `X0.`, `Y59.`, `.125`, `-.25`.
- Process values (G59 F words, G43 kerf): leading zero kept and no forced dot: `F34`, `F1.99`,
  `F0.11`, `G43X0.071`. Feed words have at most one decimal, trailing zeros trimmed (`F150`,
  `F52.8`); so does the mark feed.
- Every number rounds half away from zero, as the machine's own programs do: a thickness of
  0.3125 is written `.313` and 0.0625 is `.063`.

## Post settings

The post settings have five sections: **Processes**, **Hole feeds**, **True Hole**,
**Marking** and **Machine**. Thicknesses, sizes and the kerf are in inches; feeds in inches per minute.

### Processes

The **Process table** holds one row per cut-chart process. The first row whose Material matches
the nest's material name (ignoring case) and whose Thickness is within 0.001 in is posted. When
several rows share a material and thickness (two amperages, for example), a nest picks one with
**Process** in **Nest > Edit** (see [Choosing the amperage](#choosing-the-amperage)); one that
picks none uses the first. The columns:

- **Material**, **Thickness (in)**, **Thickness label**: what the row matches and what the
  `(MATERIAL = ...)` and `(THICKNESS = ...)` header comments show.
- **Amps** (V504), **Material code** (V503, text so it can carry a suffix such as `1.99`),
  **Gas code** (V505), **Thickness code** (V507), **Kerf (in)** (G43), **Arc voltage** (V600),
  **Pierce time (s)** (V601), **Pierce height %** (V602), **Cut height (in)** (V603) and
  **Transfer height %** (V604): written in the process block before every contour.
- **Outside feed** and **Hole feed**: the feed for outside contours and for holes. Holes can
  be slowed further by the [Hole feeds](#hole-feeds) table.
- **Write feeds**: off writes no feed words at all, so the control cuts at its cut-chart feed;
  Early Off and Head Freeze are left out too.
- **Hole feeds written**: off leaves the feed word off normal holes only; outside cuts and True
  Holes keep theirs.
- **Early Off**: stops the arc this far before the end of each hole. Empty or 0 is off. A True
  Hole row can set its own.
- **Freeze holes**: holds the torch height for the whole hole (`M50 N` ... `M51(FREEZE OFF)`).
- **M07 HS on new part**: writes `M07 HS` (forced initial height sense) on each part's first
  cut. Off by default.
- **Retract to transfer height**: ends a cut with `M08 RT` when the rapid to the next cut
  crosses nothing already cut (see Retract to transfer height above).
- **True Hole**: tick it to cut small round holes with the [True Hole](#true-hole) row for this
  material, thickness and amps. Unticked, the True Hole row is ignored. Ticked on a process
  with no matching True Hole row, it has no effect.

The shipped table has 35 rows for Mild Steel (11GA to 1 3/8) and Stainless Steel (3/16 to 3/4);
open the post settings for their values. Mild Steel 3/4 260 A has two rows: the cut chart's
standard process first (Material code 1, kerf .135, cut height .14, arc voltage 159, pierce and
transfer height 250 %, pierce time 0.6 s, 90 in/min, as ProNest posts 3/4), then the Fine
Feature process (Material code 1.97, kerf .163, 80 in/min) the machine ran before. To post Fine
Feature, pick it for the nest, or move its row above the standard one to make it the default.
**True Hole** ships ticked on every
row that has a True Hole row (Mild Steel 1/4 and 3/8 130 A, 1/2 130 and 260 A, 5/8 and both
3/4 260 A rows); the True Hole rows ship with **Lead-in feed** empty, because the chart's lead-in
feed changes with the hole diameter, so the lead-in runs at the True Hole Feed.
Stainless Steel 3/4 130 A pierces for 1.3 s, as the cut chart gives.

Freeze holes ships on for Mild Steel 11GA 80 A, Mild
Steel 5/8 130 A and Stainless Steel 3/4 130 A; Hole feeds written ships off for Mild Steel
11GA 80 A and Mild Steel 1/2 260 A, as the machine's own programs cut them.

The shipped thickness codes (V507) follow what the machine has run, not the Phoenix V9.76
manual's table: 11GA posts `V507 F27` (the manual lists 48) and 1 3/8 posts `V507 F42` (the
manual lists 41). The thickness code, like every process value, must match the control's cut
chart: check it there before the first job on a new process.

### Choosing the amperage

Eleven of the mild steel rows (10GA to 3/4 at 80, 130 or 260 A) come from Hypertherm's cut chart
for the HPR260XD and have not been run on the machine. They follow the machine's own rows, so no
nest cuts with one unless it is picked.

The process is chosen per nest, for all its sheets. The kerf, feeds and pierce time of the chosen row
are what planning, common lines and cut times use too (`IPostProcessChoices.ProcessRates`,
`MachineSettingsSource.LinkedMachine`); the nest's machine supplies only what the row leaves to the
control. Changing it moves nothing: the control applies the kerf. The status bar's process label
changes it too, and warns when common lines or the part spacing no longer fit the new kerf.

**Nest > Edit** shows a **Process** list when the nest's machine posts with this post and the
table has more than one process for the nest's material and thickness: *Default: 260 A*, *260 A*,
*130 A*. Two rows with the same amperage show their material code (*260 A (Fine Feature, material
code 1.97)*). The nest stores the choice (`Nest.CutProcess`) as the row's amps and material code,
such as `130/1.97`, so it follows the row wherever the row is in the table. *Default* follows the
table's first row, also when the table changes later. Rows with the same amps and material code
count as one process, the first of them. The desktop, MCP `post_nest` and console `--post` all
post the nest's choice; its hole feeds and True Hole rows follow, since they match by amps.

A changed material or thickness keeps the choice in the dialog when the new one has it, and
otherwise shows *Default*. A choice the table no longer has stays listed as *(not in the post's
settings)*, and posting is refused until another is picked or the row is back: the post never cuts
at an amperage the nest did not ask for.

### Hole feeds

Each row is a hole-size class for one material, thickness and amps: **Material**, **Thickness
(in)**, **Amps**, **Max size (in)** and **Factor**. A row applies to the process row with the
same material (ignoring case), thickness (within 0.001 in) and amps. For a hole, the first such
row in table order whose Max size is at least the hole's size (diameter for a round hole,
longer bounding-box side otherwise) wins, and the hole cuts at the Outside feed times its
Factor. Keep each process's rows in rising Max size. A hole larger than every row cuts at the
Outside feed; a process with no rows cuts holes at its Hole feed.

### True Hole

Each row holds the True Hole cut-chart values for one material, thickness and amps:
**Material code**, **Gas code**, **Kerf (in)**, **Arc voltage**, **Pierce time (s)**,
**Pierce height %**, **Cut height (in)**, **Transfer height %**, **Feed**, **Lead-in feed**
(optional: the feed before the hole's lead-in; empty uses Feed), **Early Off** (optional: empty
uses the process row's, 0 is off; ships with the cut chart's .083 at 130 A and .111 at 260 A),
**Max diameter (in)** and
**M50 N** (ticked by default: the hole's height control goes off with `M50 N`; unticked,
`M50`). True Hole cuts round holes from the process thickness up to Max diameter.
The first row matching the process row is used, and only when that process row's
**True Hole** box is ticked: then a round hole no larger than Max diameter gets these values in
its process block and the row's Feed (no feed word when Feed is empty). Non-round holes and
larger holes keep the process row's values. A process with no row here has no True Hole.

### Marking

**Mark feed** is the feed written before each etch mark.

### Machine

**Maximum table X** (72) and **Maximum table Y** (144) are the largest plate the table takes, in
inches; 0 turns a check off. The table's long side is Y, so a 72 x 144 sheet is nested with its
144 along Y. A sheet nested the other way is refused, and the message says to turn it with
**Plate > Rotate**. The check compares the plate's size, not the cuts: a lead or overcut past the
edge does not count, and stock over the limit is refused until the limit is raised.

## Check before writing

Every program is read back (`PhoenixProgramReader`) and compared with its plate
(`PhoenixReadBackCheck`) before any file is written, so one that would cut something else is refused
and existing files are left alone. The refusal names the program, cut, part and line.

- **Motion.** Every mark and cut, in order: its pierce, and each move's end, arc center, direction
  and length at the posted 3 decimals.
- **Compensation.** G41, G42 or none, against the side worked out from the part's outline with its
  tabs filled in, separately from how the post rejoins tabbed pieces.
- **State.** No rapid with the torch or compensation on or height control off, no cut with the torch
  off, height control off past the plate's edge on a head-locked cut-off, `G20`/`G91`/`G92` before
  the first pierce, and an end with the torch off at `M02`. A line the post does not write is refused.

It does not check process values, feeds, Early Off or Head Freeze, or `M08 RT`. It takes contours
from the same `PostContours` as the writer, so it proves the program was written as planned, not that
the plan is right. It reads only this post's own programs; it cannot rebuild a nest from one.

## Pre-post checks

The post does not yet declare which pre-post verification it supports, so the checks before
posting still run but report the posted rapid sequence as unverified for this post, and posting
needs that acknowledged. Output is the same either way.

## Refusals

The post refuses, before writing anything:

- a nest whose material and thickness have no row in the process table (the message names them
  and points to the process table in the post settings);
- a nest whose chosen process is not in the table for its material and thickness (see
  [Choosing the amperage](#choosing-the-amperage));
- a millimeter nest (inch programs only);
- a plate larger than the table (see [Machine](#machine));
- common lines placed for another kerf than the nest's process cuts: the parts sit one kerf
  apart, so another amperage would cut them to the wrong size;
- a plate that cuts a common line once: this post cannot write single-pass common lines, so
  the message says to set the plate to cut its common lines twice, replan, then post;
- a rapid Plan Cutting marked to raise the head: this control's programs have no head raise.
  For a safety raise (a rapid longer than "Safety raise rapids over:", 12 in by default, so set
  it to 0 before planning for this post), the message says to set
  that field under Head raise to 0 (Plan Cutting > Leads & Tabs…), then Replan and Apply. For a
  rapid over parts already cut, it says to clear "Keep current part order" and Replan so the
  rapids avoid cut parts;
- a nest with no parts to cut;
- a lead whose Feed % is outside 10-100 % (only a hand-edited nest holds one): the message names
  the part and says to Replan and Apply in Plan Cutting to place its leads again;
- a part with a tabbed closed contour whose pieces the post cannot rejoin (for example a tab
  followed by a new lead-in): it cannot tell which side to compensate the pieces, so rather
  than post them uncompensated or on a guessed side it names the part and asks to move the tab
  off the contour's closing edge or out of the hole call, or to remove it;
- a process row whose values cannot be written as they are: a blank Material code; a Gas code,
  Thickness code, Kerf, Arc voltage, Pierce height %, Cut height or Transfer height % of 0 or
  less; a negative Pierce time or Early Off; and, when Write feeds is ticked, an Outside feed,
  Hole feed, hole feed Factor or Max size of 0 or less. With True Hole ticked, the matching True
  Hole row needs a Material code; a Gas code, Kerf, Arc voltage, Pierce height %, Cut height,
  Transfer height % and Max diameter above 0 (Max diameter at least the process
  thickness); a Pierce time of 0 or more; an Early Off of 0 or more, or empty (and a Feed and a
  Lead-in feed above 0 or empty). A plate with etch marks needs a Mark feed above 0. The
  message names the process,
  the table and the column to fix.
