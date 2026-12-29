# Cincinnati CI Fiber Post Output Reference

Project-written summary of `OpenNest.Posts.CincinnatiCIFiber`, not a vendor
manual or a machine-operation guide. For the separate CL-series post, see
[Cincinnati output](cincinnati-post-output.md).

Controller reference used during development: Beckhoff *TF5200 | TwinCAT 3 CNC
Programming manual*, version 1.33, May 19, 2026
(`TF5200_programming_manual_en.pdf`), and Cincinnati's *CNC Codes Handbook*
(Programming Manual, rev 1.0, January 12, 2023) with LaserNST CI FIBER 8K sample
programs, supplied by Cincinnati on October 19, 2026. Obtain the applicable documentation from
Beckhoff and Cincinnati. Vendor PDFs and full-text extracts stay outside source
control; redistribution permission has not been established.

## Output contract

The current [writer](../src/Posts/OpenNest.Posts.CincinnatiCIFiber/CIFiberProgramWriter.cs)
uses the Cincinnati machine-sample convention, not a generic TF5200 laser API:

- Header: nest/configuration/date/[posted by](post-source.md)/material comments; `V.E.MATERIAL`, `V.E.THICKNESS`,
  `V.E.X_SIZE`, `V.E.Y_SIZE`, `V.E.SHEET_WEIGHT` and `V.E.UNIT`. The weight is left out when the
  material's density is not known (see [sheet weight](#sheet-weight)).
- Startup: `G90`, `L PROGRAMSTART.NC`, then `P3=V.E.R3`, `$GOTO NP3:`, and `N0:`.
- Parts follow plate order. `V.E.R4` identifies the part within its sheet;
  numbered contour labels and `V.E.R3` count up through the program for restart
  lookup (they restart at 1 in each per-sheet program).
- Each contour: `/L "L0"` (pierce), restart number, rapid to pierce, the cutting condition for the
  contour's size (`/L "L4"`, `"L3"` or `"L2"`, see [cutting conditions](#cutting-conditions)),
  `G41` or `G42`, linear lead-in, `/L "L6"` (nozzle cooling), cutting moves, and `/L "ZHSOFF"`
  (laser off, height sensing off). See [macro meanings](#macro-meanings). A lead's Feed % is not
  written: the machine's lead macros set lead feeds. The cut-time estimate still uses it.
- Etch marks are left out by default; see [etch marks](#etch-marks).
- The perimeter is the part's contour with the largest bounding box, as
  `ShapeProfile` picks it, plus any other closed contour that no contour holds (a drawing of
  separate pieces); the others are holes. A supplied blank's outline is never cut, so all of its
  contours are holes. Compensation follows the
  Cincinnati CNC Codes Handbook (rev 1.0, G-codes): `G41` leaves the product
  right of travel and `G42` leaves it left. The post picks whichever puts the
  kerf in the scrap for the way each contour runs: imported drawings (perimeter
  CW, holes CCW) get `G41` throughout, and a contour wound the other way gets
  `G42`. Cincinnati's LaserNST samples cut both perimeter and holes CCW, so they
  use `G42` on the perimeter and `G41` on holes, the same kerf sides. Paths that
  enclose no area count as holes with `G41`.
- Tail: `/L "L0"`, `L PROGRAMEND.NC`, the pallet-change code (`L CHANGE_PALLET.NC`), `M30`,
  and `%`.
- Several sheets go into one program by default; see [several sheets](#several-sheets).
- Motion endpoints are sheet-absolute XY. Arc `I`/`J` are offsets from the arc
  start, matching the G162 convention; the post does not explicitly emit G162.
- Parts and sheet cut-offs post in the plate's cut sequence (`Plate.Parts`
  order, as set by Plan Cutting or Set Sequence). A cut-off is not moved after
  the parts. Each segment is an open
  line with no lead-in: rapid to its start, `/L "L4"`, `/L "L6"`, the `G1`,
  and `/L "ZHSOFF"`. No `G41`/`G42` is selected, because the line is the beam
  centerline and has no inside or outside. Whether the `L4` macro runs
  correctly without a following lead-in move has not been confirmed on the
  machine.
- A head-locked cut-off overcut (see
  [automatic cutoffs](automatic-scrap-cutoffs.md#head-locked-overcut-at-the-far-edge))
  writes the `Head height lock` block before the overcut's `G1` and the
  `Head height unlock` block where the program unlocks: after the overcut, or,
  for a segment started at the far edge, after the rapid back and before the
  `G1` toward the origin. Both blocks are blank by default. While either is
  blank the post leaves the locked overcut out, so the cut stops at the nominal
  far edge (oversize stock stays attached there) and pre-post verification warns;
  a segment started at the far edge cannot be shortened that way and is refused
  (`HeadHeightLock.EnsurePostable`). Whether `ZHSOFF` and the
  next contour's `L0` keep a locked head down for the rapid back is unconfirmed.
- A rapid Plan Cutting marked to raise the head, over parts already cut (see
  [the cutting planner](cutting-planner.md#safest-route-fallback-when-the-search-runs-out))
  or because it is long (see [the long-rapid safety raise](cutting-planner.md#long-rapid-safety-raise),
  on by default at 12 in), writes the `Head raise` block just before its `G0`; a marked hole call raises before
  its hole's first `G0`. The block is blank by default,
  and a nest with a marked rapid is refused while it is blank. Which block raises the
  head on the CI Fiber (whether `L "L0"` without block delete does) is unconfirmed;
  enter and verify it on the machine.
- Common lines cut once: see [common lines](#common-lines) below.
- Contour geometry comes from Core's shared `PostContours` (`OpenNest.CNC.Posting`):
  hole subprograms and incremental programs are flattened to sheet coordinates,
  and it picks the perimeter (never a scribe mark) and each contour's kerf side
  (common-line shared cuts and remainders as described below).
  Suppressed moves are omitted; a cut that resumes after them starts a new contour
  pierced where they end, which this post refuses without a lead-in rather than
  cutting a chord across the gap.
- Files use UTF-8 without a BOM and CRLF lines. Coordinates and arc offsets default to
  four decimal places with trailing zeros trimmed; the dimensional header values keep the
  machine sample's three, zeros retained. At three decimals, rounding each endpoint and
  arc offset separately left small arcs up to 0.0016 in off their own radius (a replay of
  four shop jobs, December 2026); four keeps them within 0.0001 in. The controller's
  circle-endpoint tolerance is unconfirmed.

## Macro meanings

Each `/L "<name>"` line calls a machine macro; the names are settings. Their meanings come from three
sources: Cincinnati's CNC Codes Handbook, Cincinnati's own programs, and a code list received
12/18/2026, not yet confirmed by Cincinnati.

| Macro | Meaning | Where the post calls it | Source |
|---|---|---|---|
| `L0` | Piercing subroutine | Before the rapid to each through-cut, between sheets and before the end macro | Handbook ("piercing information") and the code list |
| `L1` | Etch/marking setup | In place of `L0`, before the rapid to each etch mark | Code list only |
| `L2` | Small contour cutting parameters | Before the lead-in of a small contour | Code list; Cincinnati's programs use it on small holes |
| `L3` | Medium contour cutting parameters | Before the lead-in of a medium contour | Code list; Cincinnati's calibration program uses it on 0.5 in holes and 0.25 x 1 in cutouts |
| `L4` | Large contour cutting parameters | Before the lead-in of a large contour, cut-offs and common-line cuts | Handbook ("large parameter", laser emission active) and the code list |
| `L6` | Nozzle cooling | After each lead-in, where Cincinnati's programs call it | Code list only. Earlier versions of this page called it the main cut; that was a guess |
| `L7` | Etch/marking execution | After the rapid to each etch mark, before its moves | Code list only |
| `ZHSOFF` | Laser emission off, height sensing off | At the end of each contour and etch mark | Handbook ("laser emission deactive") and the code list. It does not raise the head |

The code list changes no output: it names what the post already writes where Cincinnati's programs
write it. `L6` stays after the lead-in because that is where every Cincinnati program calls it.

## Cutting conditions

The post picks the condition macro by each contour's size, whether it is a hole or an outside:

| Size | Macro | Setting |
|---|---|---|
| Over **Large contours above** (0.75 in) | `L4` | **Large contour condition** |
| Between the two limits | `L3` | **Medium contour condition** |
| Up to **Small contours up to** (0.375 in) | `L2` | **Small contour condition** |

A contour at a limit, or up to 0.002 in over it, gets the smaller condition, so rounded coordinates do
not split holes of one size. Its size (`CIFiberContourSize`) goes by the
area inside it: the diameter of the circle with the same area, which for a circle is its own
diameter. A 0.25 x 1 in cutout counts as 0.56 in. An outline
that stops short of its start by a tab counts as closed, so a tab does not change its condition: the gap
may be up to a tenth of the cut's length, with the cut not running back the way it came. A path that
stays open (a break cut, a piece between two tabs, a U however narrow) counts as its longer side, since it encloses nothing. Lead moves and an overcut past the start do not count. The
limits are always in inches; a millimeter nest is converted. Cut-offs, common-line remainders and
shared cuts always get the large condition. `L6` follows the lead-in in every case.

Where this comes from:

- The code list received 12/18/2026: `L2`, `L3` and `L4` are small, medium and large contour
  cutting. It gives no sizes.
- Another CAM system's post settings for this machine: contours over 0.2 in get condition 4, 0.2 in
  and under condition 3, and condition 2 has its limit left blank.
- Cincinnati's CNC Codes Handbook calls `L0` the piercing information subroutine and `L4` the large
  parameter subroutine with laser emission active, and uses `L4` for both the hole and the outside
  in its example.
- Cincinnati's August 2026 production nest uses `L2` on the holes examined, 0.14 to 0.16 in, and
  `L4` on the perimeters. Their October 2026 sample uses `L4` on a 1 in hole and on its outside.
- Cincinnati's calibration program, posted for .060 mild steel (June 2026) and .105 stainless (December
  2026) with the same conditions, and their hole test (May 2026) use all three:

  | Closed contour | Size by area | Macro |
  |---|---|---|
  | Circles from 0.05 to 0.3 in; 0.25 in square | up to 0.3 in | `L2` |
  | Circles from 0.4 to 0.7 in; 0.25 x 1 in cutouts | 0.4 to 0.7 in | `L3` |
  | Circles and squares from 1 in; the outsides | from 1 in | `L4` |

Cincinnati's programs agree with each other: size decides, and area is the measure that fits. The
0.25 in square and the 0.25 x 1 in cutout have the same width but different conditions, and that cutout and
the 1 in circle have the same length but different conditions. The default limits sit between the sizes
seen, 0.3 to 0.4 in and 0.7 to 1 in, and nothing seen changes with thickness between .048 and .105.
Once Cincinnati gives the exact limits, set **Small contours up to** and **Large contours above**;
setting both the same leaves medium out. The calibration program also cuts open lines
up to 4 in long with `L2` and no lead-in; this post keeps `L4` for long open cuts.

The size limits were once saved as `LargeAboveSize` and `SmallUpToSize` (before that `FastAboveSize`
and `SlowUpToSize`) and measured a contour's narrow width. Those saved limits are dropped for the
defaults above. `LayerFast` and `LayerSlow` still load as **Large contour condition** and **Small
contour condition**.

Versions before December 2026 wrote `L2` for every hole and `L4` for every perimeter. Settings saved
by them still load: `LayerExteriorLeadin` becomes the large condition and `LayerInteriorLeadin` the
small one, so a saved `L2` now reaches only small contours. The old size limits are dropped, and
an `M50` saved as the pallet change becomes `L CHANGE_PALLET.NC` (see
[configuration and boundaries](#configuration-and-boundaries)). Every other saved setting is kept, so a
saved **One program per sheet** stays on until it is cleared.

## Etch marks

With **Leave out etch marks** cleared, each part's marks are written before its holes and outside,
one block per mark:

```text
N12:
/L "L1"
V.E.R3=12
G0X3Y3
/L "L7"
G1X5Y3
/L "ZHSOFF"
```

`L1`, the etch setup, stands in place of `L0` before the rapid, and `L7`, the etch itself, in place
of the contour condition after it. A mark has no lead-in (one stored with a lead-in starts where that
ends) and no `G41`/`G42`, and it has its own restart label. Both macro names are settings (**Etch
setup**, **Etch**).

The code list received 12/18/2026 names `L1` etch/marking setup and `L7` etch/marking execution.
Another CAM system's program for this machine calls them in the same places but writes the second
as `/L "7"`; this post always writes `/L "L7"`. Neither is confirmed by Cincinnati, so marks are left out by
default: a missing mark is harmless and easy to see, while a wrong macro could cut the mark into
the part.

A mark never runs through the cut macros. A path that mixes etch and cut moves is refused, whether
or not marks are left out. Plan Cutting already puts a part's marks first. For a nest where it did
not, pre-post verification says that the order changes. When marks are left out, a head raise marked
for a mark's rapid is written for the next contour instead, since the head travels straight there.
Pre-post verification checks that straight rapid: it warns when one with no raise crosses a part
already cut, or is longer than the plan's safety raise distance (see
[skipped etch marks](post-verification.md#skipped-etch-marks)).

With marks written, a plate set to etch the grain on its drops gets those marks first, as part 1's
leading marks, so later restart labels move up by their count; a long rapid out to them or back to
the first part takes `HeadRaiseCode`, and the post refuses the nest without one. See
[grain marks on drops](grain-marks.md).

## Several sheets

By default one program cuts the whole nest: every plate in nest order, each as often as its
quantity, with a pallet change between sheets. Five of one layout is five sheets in the program,
marked `( Layout 1 - 2 of 5 )` and so on. (The [Cincinnati CL post](cincinnati-post-output.md) does
the same with a main program that calls each layout's sub-program once, with an `L` repeat count for its quantity. Here each sheet is
written out, because a restart needs its own label for each cut on each sheet.)

**Not confirmed by Cincinnati and not yet run on the machine:** the lines between two sheets. The
program says so in its header until **Note that the sheet change is untried** is cleared. They are
what running one program per sheet back to back would do:

```text
( PART END )
/L "L0"
L PROGRAMEND.NC
L CHANGE_PALLET.NC
V.E.R3=57
V.E.R4=1
V.E.MATERIAL = "MSN"
V.E.THICKNESS = 0.135
V.E.X_SIZE = 120.000
V.E.Y_SIZE = 60.000
V.E.SHEET_WEIGHT = 275.66
V.E.UNIT = 1
G90
L PROGRAMSTART.NC
V.E.R3=57
V.E.R4=1
( Sheet number - 2 )
```

- **End and start macros between sheets** drops `L PROGRAMEND.NC`, `G90` and `L PROGRAMSTART.NC`.
- **Sheet values between sheets** drops the `V.E.*` values. Sheets of different sizes are then
  refused.
- **Pallet change code** is the `L CHANGE_PALLET.NC` line. Blank, a program of several sheets is refused, since the next
  sheet would be cut on top of the last.
- **Pallet change after last sheet** writes the code at the end of the program too.

Restart:

- Contour labels and `V.E.R3` count up through the whole program, so each names one cut on one
  sheet. `V.E.R4` and the part comments start over on each sheet.
- `V.E.R3` and `V.E.R4` are set to the next sheet's first label and part right after the pallet
  change, and again after the start macro in case it resets them. Otherwise a stop before that
  sheet's first cut would restart at the last cut of the sheet that just left. This does not cover a
  stop during the swap itself: check which sheet is in the machine before restarting there.
- A restart jumps past the sheet changes, so the start macro would see the first sheet's size. When
  sheets differ in size, the header gives it the right one: `$IF V.E.R3 >= <label>`, the two size
  values, `$ENDIF`, for each change of size. This is also untried. It relies on `V.E.R3` being 0 at a
  normal start: if the last run's number is still there until the start macro clears it, a normal run
  would start with the wrong size. Keep sheets of different sizes in separate programs until
  Cincinnati answers question 3 below.
- The handbook lists `V.E.R3` and `V.E.R4` as 0 to 9999. A program that needs more is refused before
  anything is written, with the number it needs. Turn on **One program per sheet**, or split the
  sheets between nests.

With **One program per sheet** on, each layout is a complete program: `JOB.cnc` becomes `JOB-1.cnc`,
`JOB-2.cnc`, ... when there is more than one. A repeated layout is written once, and its header says
how often to run it (`( RUN THIS PROGRAM 5 TIMES - 5 SHEETS )`). This matches Cincinnati's samples,
which hold one sheet each, and is the fallback until the sheet change has been proven. Posting to a
stream always makes one program, so it rejects several layouts in this mode. Plates without parts
are never posted.

## Common lines

A [common line cut once](common-line-cutting.md#cutting-each-shared-line-once) posts in plate
order, member by member, each member's holes first:

- **Owner's outside**: the part that cuts a common line starts its outside on it. With no span
  cut before it, it is a normal closed perimeter (`G41`/`G42` from its travel), whose straight
  lead-in runs up the shared edge's axis, so the common line is its first cut.
- **Remainder** (an open contour after a `COMMON LINE REMAINDER` comment): the normal contour
  form with the large condition, `/L "L4"`, `G41` for a clockwise perimeter or `G42` for a
  counterclockwise one (the side its whole perimeter would get), the straight lead-in, `/L "L6"`,
  the open path and `/L "ZHSOFF"`. A member's closed contours are then all holes; the post picks
  no perimeter among them. An owner whose outside stops in an earlier member's kerf writes each
  of its pieces this way.
- **Shared cut** (`CommonLine` motions, programs planned before the owner cut its own edge): the
  cut-off form with a real lead-in, no `G41`/`G42`.

**Not yet confirmed on a machine** (see [common-line cutting](common-line-cutting.md)):

- compensation start-up on a remainder whose lead-in starts in void (the kerf the owner's cut
  opened) and runs along it, and on the owner's lead-in collinear with its shared edge;
- compensation cancel where a remainder ends in that kerf, and that the next contour starts
  uncompensated, since the post writes no `G40` (the macros cancel compensation);
- whether `L4` runs correctly before an older program's uncompensated shared cut, as for cut-offs.

Verify these on a test pair before production use.

## Configuration and boundaries

See [CIFiberPostConfig](../src/Posts/OpenNest.Posts.CincinnatiCIFiber/CIFiberPostConfig.cs)
for macro names, material mappings, unit codes, precision, and table limits.
The post is named for the machine family; table size belongs in configuration.
In the desktop app these settings open in a sectioned editor (Machine, Sheets,
Material, Program output, Cutting conditions, Macros) with a material-code table; values are
validated and saved only when OK is pressed.

The material-code table maps "Mild Steel" to `MSN` and "Stainless Steel" to `SSN`, the
codes Cincinnati's handbook uses. A nest with no material at all posts with **Default material code** (`MSN`). A nest whose material has no row is refused, and that
includes steel under another name: the [Cincinnati CL post](cincinnati-post-output.md)'s
cut libraries call it "Carbon Steel", which has no row here. One name per material keeps
the gas rows below from being missed for the other name, where the plain row would
quietly give nitrogen's code. Saved settings keep their own table, so a PC or nest server
that already has settings needs rows added or removed there.

- Assign linear lead-ins before posting, including circular holes. The writer
  rejects missing or arc-first lead-ins. Its conservative rule cites the G238
  compensation-selection restriction in TF5200 §13.2.4.1; do not generalize it
  to every controller compensation mode.
- `/L` calls are skippable; `L PROGRAMSTART.NC` and `L PROGRAMEND.NC` are not.
  Macro bodies, process settings, restart handling, and compensation cancellation
  belong to the machine configuration. The post does not emit an explicit G40.
- `InchUnitCode` defaults to `1`; `MetricUnitCode` defaults to `0` but remains
  unconfirmed. Table limits compare directly with nest dimensions, without unit
  conversion. Do not assume changing the unit code establishes metric support.
- `PalletChangeCode` defaults to `L CHANGE_PALLET.NC`, which Cincinnati's own pallet test (June 2026)
  calls over and over from one program with no stop for the operator. That test cuts nothing and
  bypasses the table interlock, which this post never does, so it does not show the call working
  between two cut sheets. Settings saved before this default hold the `M50` they started with, which loads as
  the call; an `M50` saved since is kept, unless an older
  version sharing the settings saves them again. Cincinnati's August 2026 program ends `L PROGRAMEND.NC`,
  `M50`, `M30`, and their CNC Codes Handbook calls M50 "Table In" and M51 "Table Out". The swap
  expects the waiting pallet to be loaded. Their June and October 2026 programs end with `M30`
  and no pallet change; clear **Pallet change after last sheet** to match.
- **Untried on a machine:** the lines between sheets are inferred, not observed. Prove them on the
  machine before production, or turn on **One program per sheet**.
- All programs are generated and every sheet is validated before any file is
  written, so a failed file post writes nothing. A failed stream post may leave
  partial output; discard it. Successful generation and tests do not establish
  that a program is safe to run on a particular machine.

### Assist gas

A material cut with more than one gas gets a row per gas, with the gas after a comma:

| Material name | Machine code |
|---|---|
| Mild Steel | `MSN` |
| Mild Steel, Air | `MSA` |

The gas is the nest's [cut profile](machine-cutting-defaults.md#cut-profiles)'s, else the nest's own
assist gas, else the one the nest's machine holds for the material and thickness (Machine
Configuration, **Assist gas**). A profile's lens, nozzle and gas are written as a comment after the
material, such as `( LENS 7.5 NOZZLE 2.0 GAS O2 )`, and a profile the machine lacks is refused. The row for the material and that gas wins;
without one, or when no gas is known, the material's own row is used. So a table that names no gas
gives one code whatever the gas, as it did before the post read the gas. Leave the plain row out,
and a gas with no row of its own is refused. Case and the spaces around the comma do not matter;
the gas must be spelled as in Machine Configuration (`N2`, `O2`, `Air`).

The post ships no gas rows, and never builds a code from the gas: `MSA` above is the machine
owner's reading of the third letter, which Cincinnati has not confirmed (see
[open questions](#open-questions)).

### Sheet weight

**Sheet weight** (on by default) writes each sheet's weight after its size:

```text
V.E.Y_SIZE = 60.000
V.E.SHEET_WEIGHT = 275.66
V.E.UNIT = 1
```

It is the whole sheet (an outlined sheet's outline area) times the nest's thickness and the
material's density, with two decimals as in Cincinnati's programs. The density is the nest
material's, else the one in the machine material catalogs, as in the nest report. With no density
or no thickness the line is left out, as it was before; the machine has not been seen to need it.
Inch nests write pounds, which matches the weights in Cincinnati's inch programs. Millimeter nests
write kilograms, which is a guess: no metric program from this machine has been seen.

The line is also written wherever the sheet's size is: between sheets, and in the header's restart
lines for a sheet of another size. Settings saved by an older version may hold the retired
`EmitSheetWeight`, which wrote a weight of 0; it is ignored.

### Machine values

A post is given only the nest, and the assist gas per thickness and the material catalogs belong to
the machine. So the desktop app, the MCP server and the console hand both to the post before each
post (`IPostProcessorMachineAware`, `MachineCuttingDefaults.PostValuesFor`).

## Check before writing

Every program is read back with the reader below and compared with the nest before any file is
written (`CIFiberReadBackCheck`), so a program that would cut something else is refused and an
existing file is left alone. For each sheet layout, in order, it compares the size and quantity,
and for each cut the pierce, the compensation side, any planned head raise, and every move's end,
arc center, direction and length, within the posted decimals. Units and thickness are compared once.

The refusal names the sheet layout, cut and part. A setting that changes what the program means,
such as a macro name used for two purposes, can cause it.

It does not check the cutting conditions, the restart numbers, the lines between sheets or what
the machine's macros do, and it takes each part's contours from the same `PostContours` the
writer uses, so it proves the program was written as planned, not that the plan is right.

An arc so short that its rounded end is, or is level with, its rounded start is written as a line: the control could
read it as a full circle. A full circle is written ending exactly where it starts, even when the two
points would round apart.

## Reading programs back

The post also reads CI Fiber programs (`.cnc`, `.nc`) back into a posted program
(`CIFiberProgramReader`, `IPostedProgramReader`): its own output and programs other software writes
for the machine, so the two can be compared. It inverts the contract above with the current
settings' macro names, unit codes and material codes:

- The header's `V.E.*` values give the material (named through the material-code table, a gas
  row giving the assist gas too; a code with no row is kept as written, with a warning), thickness,
  sheet size and units. The `$IF` restart blocks are skipped, so they never change a sheet's size.
- Each cut runs from `L0` (or `L1` for a mark) to `ZHSOFF`: moves before `L6` are its lead-in, moves
  after the path returns to where the lead-in ended are its lead-out, and moves after `L7` are etch.
  A cut with no `G41`/`G42` that does not close is open (a cut-off or a shared common-line cut).
- Parts come from the part comments and `V.E.R4`; a part whose every cut is open is a cut-off and
  reads as sheet cuts. With no part comments at all, closed cuts are grouped by which encloses
  which. Repeats of one layout (`Layout k - i of n`) that cut the same fold into one sheet cut that
  many times; `RUN THIS PROGRAM n TIMES` sets the quantity of a one-sheet program.
- Other software's habits are read too: modal moves, `G91`, `G161`, lowercase, spaces between
  words, `;` comments, `G141`, `G40`, `M104 Z2.0` (read as a head raise), `M50` or
  `L CHANGE_PALLET.NC` as the pallet change whichever one is set, no `L6` (the lead-in ends
  where the path first reaches the point it closes on) and a missing `ZHSOFF`. A line it does not
  understand becomes a warning with its line number; only a file with no motion at all is refused.
- The configured **Head height lock** and **unlock** blocks, and `G32`/`G33` (read as lock and
  unlock), mark the cut they touch (`HeadHeightLocked`): a lock between cuts marks the next cut, an
  unlock between cuts the last. The rebuilt nest leaves such cuts out rather than cut a far-edge
  overcut unlocked.

## Open questions

Nothing below has run on the machine. The evidence is the production nest this post follows
(Cincinnati, August 20, 2026), the October 2026 Cincinnati samples and handbook named above, and
another CAM system's post settings and output for the same machine, and a code list received
12/18/2026, not yet confirmed by Cincinnati.

| # | Question | Evidence | This post now | If the answer differs |
|---|---|---|---|---|
| 1 | Exactly what sizes divide small (`L2`), medium (`L3`) and large (`L4`) contours? | See [cutting conditions](#cutting-conditions). By area, Cincinnati's programs use `L2` up to 0.3 in, `L3` from 0.4 to 0.7 in and `L4` from 1 in, the same on .060 and .105. | `L2` up to 0.375 in, `L3` up to 0.75 in, `L4` above. | Set **Small contours up to** and **Large contours above**. |
| 2 | Are `L1` (etch setup) and `L7` (etch) right? Does `L1` cancel the compensation of the cut before it, as `L0` is assumed to? | The code list received 12/18/2026, and one other CAM system's program, which writes `"7"`. | Marks left out; `L1` and `L7` when they are turned on. | Change **Etch setup** and **Etch**. |
| 3 | What goes between two sheets of one program? Must `PROGRAMEND.NC` and `PROGRAMSTART.NC` run around the swap, and the `V.E.*` values be written again? Where is `V.E.R3` reset: in one of those macros, or by the control before the program starts? | None: every Cincinnati program seen holds one sheet. | Both, as separate programs would. See [several sheets](#several-sheets). | Clear **End and start macros between sheets** or **Sheet values between sheets**. |
| 4 | Does `L CHANGE_PALLET.NC` swap the pallets between two cut sheets, does `PROGRAMEND.NC` already swap them, and should a swap follow the last sheet? | Cincinnati's pallet test calls `L CHANGE_PALLET.NC` and no `M50`. August nest: `M50`, `M30`. June and October samples: `M30` only. | `L CHANGE_PALLET.NC` between sheets and after the last. | Change **Pallet change code** or clear **Pallet change after last sheet**. |
| 5 | Should `G141` follow `G41`/`G42`? | October samples: after every `G41`/`G42`. August nest: never. Not in the handbook. What it does is [known](#answered-from-the-controller-manual). | Never written. | Write it after `G41`/`G42` if required. |
| 6 | What raises the head before a rapid, and how high? Is `M104 Z2.0` valid? | The machine owner reads `ZHSOFF` as Z height sensing off, which leaves the head at its height. `L0` precedes every rapid, and the August nest calls it once more before the end macro, so `L0` probably raises the head. That nest has rapids up to 47 in and writes nothing extra for them. Another CAM system's program writes `M104 Z2.0` before some rapids; it is not in the handbook, which lists M20 as tool down and M21 as tool up. | Never written. **Head raise** is blank, so a nest with a marked rapid is refused. | If it raises the head, it becomes the **Head raise** default. |
| 7 | Are `G32` and `G33` defined on this machine? | Another CAM system's program writes them around a cut-off. Not in the samples, and [not the controller's standard codes](#answered-from-the-controller-manual). | Never written. **Head height lock** and **unlock** are blank, so the post leaves the locked overcut out. | If the machine defines them to lock the head height, fill those settings. |
| 8 | Is 9999 the limit for restart labels? | Samples: labels and `V.E.R3` count up through the sheet. Handbook: 0 to 9999. Labels must be unique, as [the manual's jump rule](#answered-from-the-controller-manual) shows. | Count up through the program; more than 9999 is refused. | None expected. |
| 9 | What do `PROGRAMSTART.NC`, `PROGRAMEND.NC`, `L0`, `L2`, `L3`, `L4`, `L6` and `ZHSOFF` contain? Is `L6` nozzle cooling, and is after the lead-in the right place for it? | Handbook: `L0` is piercing information, `L4` the large parameters. The code list: see [macro meanings](#macro-meanings). The bodies live on the machine. | Assumes each contour's macros reset compensation (no `G40`) and that `L0` cancels the layer. | Answers 1 to 3, 6, 7 and the items below. |

### Answered from the controller manual

These come from the Beckhoff TF5200 programming manual (Beckhoff Information System, read
December 14, 2026). They say what the controller does with a standard code, not what Cincinnati's
macros or M codes do, and none has been tried on the machine.

- **`G141`** selects contour masking and `G140` deselects it, the initial state ("Selecting/deselecting
  TRC contour masking (G140/G141)"). With compensation active, the controller leaves out a contour
  element that is too small for the tool radius, to avoid violating the contour. It is modal and stays
  selected after `G40`. Whether Cincinnati wants it written is question 5.
- **Restart labels must be unique.** A `$GOTO` whose label is not yet known searches from its own
  line to the end of the program ("The $GOTO statement"). The manual describes no error for a label
  defined twice, so `$GOTO NP3:` at the top of a program reaches the first label with that number. A
  program that starts its labels over for each part would restart in the first part. The manual also
  gives a configured limit on stored labels; past it the controller warns and searches again on each
  jump.
- **`G33` is thread cutting, and there is no `G32`,** in the manual's list of G functions. Around a
  cut-off they are not standard codes, so they mean something only if the machine builder defined
  them.
- **A quoted name after `L` is a macro name** ("Parametric subroutine call"). `L "L4"` calls the
  subroutine the macro `L4` names, or a subroutine called `L4` when no such macro is defined. Where
  the machine defines the names is not known; `PROGRAMSTART.NC` is the likely place.

Also unconfirmed, but not asked:

- **Sheet weight:** every Cincinnati program seen, and the handbook's example, sets
  `V.E.SHEET_WEIGHT`, in pounds in the inch programs. This post writes it when it knows the
  material's density (see [sheet weight](#sheet-weight)). What reads the value, and whether a
  program without it loads, is not known.
- **Assist gas:** every program seen is `MSN`, and the handbook's example is `SSN`. The machine owner
  reads the third letter as the gas (`N` nitrogen, so `MSO` oxygen and `MSA` air); Cincinnati has not
  confirmed it. This post takes the code for a material and gas from its table (see
  [assist gas](#assist-gas)) and ships rows for nitrogen's codes only.
- **Restart on a sheet of another size:** the header's `$IF` lines (see
  [several sheets](#several-sheets)).
- **`L4` without compensation** before a cut-off or an uncompensated common-line cut (see
  [output contract](#output-contract)).
- **Metric:** `MetricUnitCode` `0` is a guess.

## Verification

[Output-contract tests](../tests/OpenNest.Tests/CincinnatiCIFiber/CIFiberPostProcessorTests.cs)
cover a square with a hole, kerf side for either winding, coordinate
transforms/formatting, lead-in rejection,
cut-off sequencing and output, table bounds, suppression/scribe handling, and
one program per sheet.
[Condition tests](../tests/OpenNest.Tests/CincinnatiCIFiber/CIFiberConditionTests.cs) cover the size
limits, the size measure and settings saved by older versions;
[etch tests](../tests/OpenNest.Tests/CincinnatiCIFiber/CIFiberEtchTests.cs) the mark blocks and their
order; [skipped-mark tests](../tests/OpenNest.Tests/Diagnostics/SkippedMarkRapidTests.cs) the check of
the rapids that replace marks left out; [multi-sheet tests](../tests/OpenNest.Tests/CincinnatiCIFiber/CIFiberMultiSheetTests.cs) plate
quantity, the lines between sheets, restart labels and the 9999 limit;
[machine-value tests](../tests/OpenNest.Tests/CincinnatiCIFiber/CIFiberMachineValuesTests.cs) the
material code by assist gas and the sheet weight.
[Replay tests](../tests/OpenNest.Tests/CincinnatiCIFiber/CIFiberReplayTests.cs) read the posted
program back as the machine would (absolute moves, arc `I`/`J` from the arc start, `G41`/`G42`)
and check that it cuts the shared contours' pierces, moves and arcs, keeps the kerf in the scrap,
and is the same whether part and hole programs are stored absolute or incremental. They prove the
post writes the planned path, not that the controller accepts its codes.
[Reader tests](../tests/OpenNest.Tests/CincinnatiCIFiber/CIFiberReaderTests.cs) read posted
programs back and check every cut against that replay, and read made-up programs in other
software's habits.
[Common-line post tests](../tests/OpenNest.Tests/CommonLines/CommonLinePostTests.cs) hold a golden
program for a planned two-part pair (the owner's perimeter starting on the common line, and the partner's remainder), the remainders'
compensation side for either winding, and the refusals of posts without support.
[Sample regression tests](../tests/OpenNest.Tests/CincinnatiCIFiber/CIFiberSampleRegressionTests.cs)
post a nest rebuilt from a Cincinnati machine sample, whose parts carry the
sample's own pierce, lead-in and cut moves. Posted unchanged, the program body
must match the sample line for line (macro, G41/G42 side, lead-ins and cuts).
The fixture stays outside the repository and the tests skip when
`test-config.json` does not point at it. Run:

```sh
dotnet test tests/OpenNest.Tests/OpenNest.Tests.csproj --filter FullyQualifiedName~CincinnatiCIFiber
```

Keep this summary aligned with the implementation and tests. Cite the relevant
manual section for controller rules and distinguish those rules from
Cincinnati-specific macros and behavior observed in a machine sample.
