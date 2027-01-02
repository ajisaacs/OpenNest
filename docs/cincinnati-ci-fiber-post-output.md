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
- File: programs are saved as `.nc`, the only extension the control's program list shows (see
  [where the programs go](post-verification.md#where-the-programs-go)).
- Startup: `G90`, `L PROGRAMSTART.NC`, then `P3=V.E.R3`, `$GOTO NP3:`, and `N0:`. With **Start at
  the last zero** on, a move comes before the start macro; see [where a program starts](#where-a-program-starts).
- Parts follow plate order. `V.E.R4` identifies the part within its sheet;
  numbered contour labels and `V.E.R3` count up through the program for restart
  lookup (they restart at 1 in each per-sheet program).
- Each contour: `/L "L0"` (pierce setup), restart number, rapid to pierce, the cutting condition for the
  contour's size (`/L "L4"`, `"L3"` or `"L2"`, see [cutting conditions](#cutting-conditions)),
  `G41` or `G42`, lead-in, `/L "L6"` (cool point), cutting moves, and `/L "ZHSOFF"`
  (laser off, compensation canceled, head lifted). See [macro meanings](#macro-meanings). A lead's Feed % is not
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
- Tail: `/L "L0"`, `L PROGRAMEND.NC`, `M30` and `%`. The end macro swaps the pallets itself when
  the control is set to, so the post writes no pallet change there.
- Each sheet layout is its own program by default; see [several sheets](#several-sheets).
- Motion endpoints are sheet-absolute XY. Arc `I`/`J` are offsets from the arc
  start, matching the G162 convention; the post does not explicitly emit G162.
- Parts and sheet cut-offs post in the plate's cut sequence (`Plate.Parts`
  order, as set by Plan Cutting or Set Sequence). A cut-off is not moved after
  the parts. Each segment is an open
  line with no lead-in: rapid to its start, `/L "L4"`, `/L "L6"`, the `G1`,
  and `/L "ZHSOFF"`. No `G41`/`G42` is selected, because the line is the beam
  centerline and has no inside or outside. The `L4` macro pierces where it is
  called, so it needs no lead-in; Cincinnati's calibration program starts its open cuts the same way.
- A head-locked cut-off overcut (see
  [automatic cutoffs](automatic-scrap-cutoffs.md#head-locked-overcut-at-the-far-edge))
  writes the **Head height: Lock** code **Lock before edge** (0.4 in by default) inside the
  nominal far edge, so a sheet a little short is still under the nozzle, then one `G1` to
  the overcut's end and `/L "ZHSOFF"`. It never unlocks past the edge, where the head would
  drop looking for a sheet. A segment started at the far edge is two cuts, both pierced at
  that inside point: the locked overcut, then the cut toward the origin, with the
  **Head height: Unlock** code before its `G1`. A segment no longer than the distance is one
  locked cut from its near end. The control's own macros are `L16` (lock) and
  `L15` (unlock), entered by name like the others and written as `/L "L16"` and `/L "L15"`;
  its skeleton programs lock 10 mm before the far edge the same way.
  Neither has been tried from OpenNest, so both blocks are blank by default. While either is
  blank the post leaves the locked overcut out, so the cut stops at the nominal
  far edge (oversize stock stays attached there) and pre-post verification warns;
  a segment planned from the far edge is cut the other way instead, from its near end to
  the nominal far edge, with the rapids to and from it marked to raise the head and its own
  warning (`IPostVerificationSupport.ReversesFarEdgeStarts`). `ZHSOFF` lifts the head, so a
  locked head does not stay down for the rapid back.
- A rapid Plan Cutting marked to raise the head, over parts already cut (see
  [the cutting planner](cutting-planner.md#safest-route-fallback-when-the-search-runs-out))
  or because it is long (see [the long-rapid safety raise](cutting-planner.md#long-rapid-safety-raise),
  on by default at 12 in), needs no code of its own: `ZHSOFF` lifts the head after every cut, by the
  material's lift height (see [macro meanings](#macro-meanings)). To go higher, enter an **Extra raise** macro (`L#`) or code; it is
  written just before the marked rapid's `G0`, and for a marked hole call before its hole's first `G0`. The
  block is blank by default, and nothing is written then.
- With **Lift less on short travels** on, a cut followed by a short, clear travel gets a lower lift;
  see [short travels](#short-travels).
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

Each `/L "<name>"` line calls a machine macro; the names are settings. The meanings below were read from
the macro files on the machine's control (December 29, 2026). The control writes these files from the
material library, one set per material and thickness, so powers, speeds, heights and kerf come from
the material selected there and never from this post.

| Macro | What it does | Where the post calls it |
|---|---|---|
| `L0` | Sets the pierce heights, focus and head lift for the next cut. It moves nothing and does not pierce | Before the rapid to each through-cut and before the end macro |
| `L1` | Sets the mark height, focus and head lift for the next etch mark | In place of `L0`, before the rapid to each etch mark |
| `L2`, `L3`, `L4` | Pierce where the head stands, then turn the laser on with the small, medium or large cutting values, including the kerf radius | Before the lead-in of a contour of that size; `L4` for cut-offs and common-line cuts |
| `L6` | Cool point: laser off, a delay, laser on. Does nothing for a material without one | After each lead-in, where Cincinnati's programs call it |
| `L7` | Lowers the head and turns the laser on with the marking values, with no pierce | After the rapid to each etch mark, before its moves |
| `ZHSOFF` | Laser and gas off, `G40` and `G140`, then lifts the head by the material's lift height while the next rapid may already run | At the end of each contour and etch mark |

So the post needs no `G40`, and no `G141`: `L2`, `L3`, `L4` and `L7` each end by selecting it. Every one of these macros but `L6`
also puts the units back to what `V.E.UNIT` says (1 inch, 0 metric).

**Kerf:** `G41` and `G42` offset by the kerf radius of the selected material's small, medium or large
values. A material whose radius is 0 there is cut on the line, so its parts come out small and its
holes large by the beam's width. Check it on the control before judging a part's size.

## Cutting conditions

The post picks the condition macro by each contour's size, whether it is a hole or an outside:

| Size | Macro | Setting |
|---|---|---|
| Over **Large contours above** (0.9 in) | `L4` | **Pierce and cut, large** |
| Between the two limits | `L3` | **Pierce and cut, medium** |
| Up to **Small contours up to** (0.375 in) | `L2` | **Pierce and cut, small** |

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
  2026) with the same conditions, their hole test (May 2026) and a stainless nest (December 2026) use
  all three:

  | Closed contour | Size by area | Macro |
  |---|---|---|
  | Circles from 0.05 to 0.3 in; 0.25 in square | up to 0.3 in | `L2` |
  | Circles from 0.4 to 0.73 in; 0.25 x 1 in cutouts; a rounded cutout 0.81 x 0.86 in | 0.4 to 0.83 in | `L3` |
  | Circles and squares from 1 in; the outsides | from 1 in | `L4` |

Cincinnati's programs agree with each other: size decides, and area is the measure that fits. The
0.25 in square and the 0.25 x 1 in cutout have the same width but different conditions, and that cutout and
the 1 in circle have the same length but different conditions. The default limits sit between the sizes
seen, 0.3 to 0.4 in and 0.83 to 1 in, and nothing seen changes with thickness between .048 and .105.
Once Cincinnati gives the exact limits, set **Small contours up to** and **Large contours above**;
setting both the same leaves medium out. The calibration program also cuts open lines
up to 4 in long with `L2` and no lead-in; this post keeps `L4` for long open cuts.

The size limits were once saved as `LargeAboveSize` and `SmallUpToSize` (before that `FastAboveSize`
and `SlowUpToSize`) and measured a contour's narrow width. Those saved limits are dropped for the
defaults above, and a **Large contours above** saved at its first default, 0.75, becomes 0.9 (also a 0.75 chosen since, if an
older version sharing the settings saves them again). `LayerFast` and `LayerSlow` still load as the **Pierce and cut, large** and **Pierce and cut,
small** codes.

Versions before December 2026 wrote `L2` for every hole and `L4` for every perimeter. Settings saved
by them still load: `LayerExteriorLeadin` becomes the large condition and `LayerInteriorLeadin` the
small one, so a saved `L2` now reaches only small contours. The old size limits are dropped, and
an `M50` saved as the pallet change becomes `CHANGE_PALLET.NC` (see
[configuration and boundaries](#configuration-and-boundaries)). Every other saved setting is kept, so
**One program per sheet** stays off where it was saved off, though it is on by default.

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

The macro files on the control confirm both (see [macro meanings](#macro-meanings)). Another CAM system's
program for this machine calls them in the same places but writes the second as `/L "7"`; this post
always writes `/L "L7"`. No mark from this post has run on the machine yet, so marks are left out by
default: a missing mark is harmless and easy to see, while a wrong one could cut into the part.

A mark never runs through the cut macros. A path that mixes etch and cut moves is refused, whether
or not marks are left out. Plan Cutting already puts a part's marks first. For a nest where it did
not, pre-post verification says that the order changes. When marks are left out, a head raise marked
for a mark's rapid is written for the next contour instead, since the head travels straight there.
Pre-post verification checks that straight rapid: it warns when one with no raise crosses a part
already cut, or is longer than the plan's safety raise distance (see
[skipped etch marks](post-verification.md#skipped-etch-marks)).

With marks written, a plate set to etch the grain on its drops gets those marks first, as part 1's
leading marks, so later restart labels move up by their count; a long rapid out to them or back to
the first part takes `HeadRaiseCode` when it is set. See
[grain marks on drops](grain-marks.md).

## Short travels

`ZHSOFF` lifts the head after every cut by `V.P.Z_LIFT`, in millimeters, which `L0` sets to the
material's lift (1 in for most). **Lift less on short travels** (under **Head lift**, off by default)
writes a lower value after `L0`:

```text
N1:
/L "L0"
/V.P.Z_LIFT=6.35
V.E.R3=1
G0X4Y7
```

The value holds for the lift at the end of that one cut, because the next `L0` sets the material's
again. **Short travel lift** (0.25 in by default, 0.1 to 1) is the lift; keep it below the
material's, which it replaces, and **Short travels up to** (2 in)
the longest travel that counts, from the end of one cut to the next pierce. Both are in inches, for
millimeter nests too.

Every other travel keeps the material's lift:

- one that touches anything already cut on the sheet or runs inside it (`CutsSoFar`), the hole just cut
  included. So a hole with a lead-out, which ends inside its slug, always gets the full lift. A part's
  open cuts, such as an outline cut in pieces around its tabs, count as the whole box around them. The
  slits that lead-ins and lead-outs leave in the scrap do not count;
- one Plan Cutting marked to raise the head;
- to or from an etch mark, a cut-off or a common-line cut, and the last travel on a sheet.

The head height lock (`L16`) cannot do this. It only stops height following, which `ZHSOFF` does
itself just before it lifts.

**Not yet run on the machine.** Dry run it with the laser off, then try scrap:

- The check follows the beam's path, not the width of the head. A part tipped up beside the path can
  still be hit.
- The materials read from the control pierce at 0.4 in or higher. With a lower lift the head may still
  rise when it reaches the next pierce, perhaps standing still, so time it against the full lift.

## Where a program starts

`PROGRAMSTART.NC` takes the head's position as the sheet's zero, so the operator jogs the head to the
sheet's corner before each program. **Start at the last zero** (off by default) moves it there instead,
before the start macro:

```text
G90
$IF V.E.R3 == 0
#ROTATION OFF
G90 G71 G53
G00 Z0
G00 X V.E.X_WORK_OFFSET Y V.E.Y_WORK_OFFSET
$ENDIF
L PROGRAMSTART.NC
```

Run on the machine for a full day of production (12/31/2026).

- The start macro saved the last zero in `V.E.X_WORK_OFFSET` and `V.E.Y_WORK_OFFSET`, in millimeters
  of machine position. The move copies the control's own programs: rotation off, `G53` for machine
  coordinates in millimeters, head up, then the rapid. The start macro sets the work offset and the
  units afterwards.
- A restart (`V.E.R3` above 0) skips it: the start macro restores the saved zero itself, and the head
  stays where it stopped.
- The head goes wherever the last program started. After a program that started somewhere else (a
  test piece, a remnant), post once with the setting cleared and set the head at the corner by hand.
- Whether the saved zero survives switching the control off is unconfirmed: check where the head goes
  on the first program of the day.
- With the control's edge finding on, the search starts from the last zero. Edge finding has run on the
  machine (12/31/2026). It saves its own zero, 5 mm inside the corner it found, so after turning it off,
  post once with this setting cleared and set the head at the corner by hand.

## Several sheets

By default (**One program per sheet** on) each layout is a complete program: `JOB.nc` becomes `JOB-1.nc`,
`JOB-2.nc`, ... when there is more than one. A repeated layout is written once, and its header says
how often to run it (`( RUN THIS PROGRAM 5 TIMES - 5 SHEETS )`). This is the form that has cut a good
part on the machine. Each program takes the
head's position as its zero when it starts, so put the head at the sheet's corner first. The pallets
swap at the end when the control's pallet swap option is on and the pallet is marked ready. Posting to
a stream always makes one program, so it rejects several layouts in this mode. Plates without parts
are never posted.

It is also the only form whose sheets can be told apart on the control's screen. Going by the screen
software (December 2026), its drawing plots every move in the file at once. It ignores sheet comments, pallet
changes and `M30`, and has no setting to show one sheet, so the sheets of one program are drawn on top
of each other. That changes only the drawing, not what is cut.

### One program for every sheet

With **One program per sheet** off, one program cuts the whole nest: every plate in nest order, each as often as its
quantity, with a pallet change between sheets. Five of one layout is five sheets in the program,
marked `( Layout 1 - 2 of 5 )` and so on. (The [Cincinnati CL post](cincinnati-post-output.md) does
the same with a main program that calls each layout's sub-program once, with an `L` repeat count for its quantity. Here each sheet is
written out, because a restart needs its own label for each cut on each sheet.)

**Not yet run on the machine:** the lines between two sheets. The program says so in its header until
**Note that the sheet change is untried** is cleared. They follow from the control's own macro files
(December 29, 2026):

```text
( PART END )
M00
#FLUSH WAIT
$IF V.E.TOP_TABLE_IN == 0
$IF V.E.BOTTOM_TABLE_IN == 0
#MSG SYN HMI ["NO PALLET DETECTED IN THE MACHINE - PROGRAM STOPPED"]
M71
M30
$ENDIF
$ENDIF
P60=V.E.TOP_TABLE_IN
P61=V.E.BOTTOM_TABLE_IN
G90 G71
L CHANGE_PALLET.NC
#FLUSH WAIT
G04 0.5
#FLUSH WAIT
$IF V.E.TOP_TABLE_IN != P61
#MSG SYN HMI ["PALLETS DID NOT SWAP - CHECK WHICH SHEET IS IN THE MACHINE"]
M71
M30
$ENDIF
$IF V.E.BOTTOM_TABLE_IN != P60
#MSG SYN HMI ["PALLETS DID NOT SWAP - CHECK WHICH SHEET IS IN THE MACHINE"]
M71
M30
$ENDIF
G90 G70
V.E.PART_NO=0
V.P.PART_NO=0
V.E.R3=57
V.E.R4=1
( Sheet number - 2 )
```

- **`M00`** waits for the operator to press start: check that the next sheet is loaded and the area is
  clear. The end macro swaps only when its swap option is on and the operator has marked the pallet
  ready; calling `CHANGE_PALLET.NC` directly skips both checks. **Stop before each pallet change** drops the line.
- **The first check** ends the program when the control sees neither pallet in the machine, since
  `CHANGE_PALLET.NC` would return without swapping. **The checks after it** end the program unless the
  other pallet is now in: going by the control's logic, a swap interrupted at the wrong moment can bring
  the same pallet back and return as usual. Either way the next sheet would be cut on top of the last.
  They hold for any **Pallet change** code, so a code that does not swap the two pallets stops there.
  A stop turns the fume extraction off (`M71`) and leaves `V.E.R3` at the last sheet's last cut.
- **`G71`** is there because `CHANGE_PALLET.NC` lifts the head to `Z1`, meaning millimeters. In inches
  that is past the axis limit. `G70` puts an inch program back; a millimeter one gets `G71`.
- **The zero:** `PROGRAMSTART.NC` takes the head's position as the sheet's zero, so it runs once and
  every sheet uses the first one's. Load each sheet in the same place on its pallet. The control's
  edge finding runs in that macro too, so it finds the first sheet only: use **One program per sheet**
  with it.
- `PROGRAMEND.NC` also runs once, after the last sheet.
- **`V.E.PART_NO` and `V.P.PART_NO`** start over with the sheet's part numbers. The control compares
  them for its stop at each part. Pre-piercing (off in every material file seen) is not supported in a
  program of several sheets: its macro finds its place by restart number, and those run on from sheet
  to sheet.
- The sheet's size and weight are written after the change when the next sheet is another layout.
- The **Pallet change** code, `CHANGE_PALLET.NC`, is written as the `L CHANGE_PALLET.NC` line. Blank, a program of several sheets is
  refused.

Cincinnati's own nesting software writes `L PROGRAMEND_2.NC` and `L PROGRAMSTART_2.NC` between
sheets (December 2026). Those two files were not on the machine, so this post does not call them.

Restart:

- Contour labels and `V.E.R3` count up through the whole program, so each names one cut on one
  sheet. `V.E.R4` and the part comments start over on each sheet.
- `V.E.R3` and `V.E.R4` are set to the next sheet's first label and part right after the pallet
  change. A stop before that, at `M00` or during the swap, still holds the last cut of the sheet
  before. With that sheet still in the machine, a restart repeats its last cut and goes on to the swap.
  With the next sheet already in, it would make that cut on the new sheet and then swap the finished one
  back in. Check which sheet is in; if it is the next one, set `V.E.R3` to its first label (the `N`
  number after its `( Sheet number )` comment) before restarting. The control's stop at each part may
  then miss that sheet's first parts, since `V.E.R4` still holds the last sheet's part. With neither
  pallet fully in, finish or undo the swap by hand first.
- A restart keeps the zero the first sheet was started with.
- A restart jumps past the sheet changes, so the start macro would see the first sheet's size. When
  sheets differ in size, the header gives it the right one: `$IF V.E.R3 >= <label>`, the two size
  values, `$ENDIF`, for each change of size. This is also untried. `PROGRAMEND.NC` sets `V.E.R3` back
  to 0, so only a program that was stopped early leaves a number there; set it to 0 to start over.
- The handbook lists `V.E.R3` and `V.E.R4` as 0 to 9999. A program that needs more is refused before
  anything is written, with the number it needs. Turn on **One program per sheet**, or split the
  sheets between nests.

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
- compensation cancel (`ZHSOFF`) where a remainder ends in that kerf.

Verify these on a test pair before production use.

## Configuration and boundaries

See [CIFiberPostConfig](../src/Posts/OpenNest.Posts.CincinnatiCIFiber/CIFiberPostConfig.cs)
for macro names, material mappings, unit codes, precision, and table limits.
The post is named for the machine family; table size belongs in configuration.
In the desktop app these settings open in a sectioned editor (Machine, Sheets,
Material, Program output, Cutting conditions, Head lift, Macros) with a material-code table; values are
validated and saved only when OK is pressed. **Macros** lists every code the post writes in one
table (`PostCodeGrid`), in program order under **Program**, **Each cut**, **Etching** and **Head height**. Only
the code can be edited, and the selected row's full help shows below. Any post gets the table by
marking its text settings with `PostCode`. **Pallet change** and
the **Head height** codes take an `L#` macro or a `.NC` program by name: `L16` is written as `/L "L16"` and
`CHANGE_PALLET.NC` as `L CHANGE_PALLET.NC`. Anything else is written as typed, so a macro with another kind of
name needs its whole line, such as `/L "ZHSOFF"`. These four are saved as the whole line, because 0.9.0 and
earlier may share the settings and write the saved text as it is.

The material-code table maps "Mild Steel" to `MSN`, "Mild Steel, O2" to `MS`, "Stainless Steel"
to `SSN` and "Aluminum" to `AL`, the codes in the control's library. A nest with no material at all posts with **Default material code** (`MSN`). A nest whose material has no row is refused, and that
includes steel under another name: the [Cincinnati CL post](cincinnati-post-output.md)'s
cut libraries call it "Carbon Steel", which has no row here. One name per material keeps
the gas rows below from being missed for the other name, where the plain row would
quietly give nitrogen's code. Saved settings keep their own table, so a PC or nest server
that already has settings needs rows added or removed there.

- Assign lead-ins before posting, including circular holes; the writer rejects a contour without one.
  The control moves the beam over by the kerf radius during the first move after `G41`/`G42`. That move
  may be a line or an arc in the control's default selection mode, `G139`, which no macro or program
  seen changes. No program with an arc lead-in has been run yet.
- `/L` calls are skippable; `L PROGRAMSTART.NC` and `L PROGRAMEND.NC` are not.
  Macro bodies, process settings, restart handling, and compensation cancellation
  belong to the machine configuration. The post does not emit an explicit G40.
- `InchUnitCode` defaults to `1`; `MetricUnitCode` defaults to `0`, which the
  macros read as metric; no metric program has been run. Table limits compare directly with nest dimensions, without unit
  conversion. Do not assume changing the unit code establishes metric support.
- `PalletChangeCode` defaults to `CHANGE_PALLET.NC`, which the control's pallet swap button and its
  `PROGRAMEND.NC` run. It checks which pallet is in and swaps it for the other with M50 to M53, with
  the table interlock bypassed while it moves. Settings saved before this default hold the `M50` they
  started with, which loads as the call; an `M50` saved since is kept, unless an older version sharing
  the settings saves them again. `M50` alone only moves the table in. The retired settings
  **Pallet change after last sheet**, **End and start macros between sheets** and **Sheet values between
  sheets** are ignored when they are found.
- **Untried on a machine:** the lines between sheets are worked out from the macros, not observed. Prove them on the
  machine before turning **One program per sheet** off for production.
- All programs are generated and every sheet is validated before any file is
  written, so a failed file post writes nothing. A failed stream post may leave
  partial output; discard it. Successful generation and tests do not establish
  that a program is safe to run on a particular machine.

### Assist gas

A material cut with more than one gas gets a row per gas, with the gas after a comma:

| Material name | Machine code |
|---|---|
| Mild Steel | `MSN` |
| Mild Steel, O2 | `MS` |
| Mild Steel, Air | `MSA` |

The gas is the nest's [cut profile](machine-cutting-defaults.md#cut-profiles)'s, else the nest's own
assist gas, else the one the nest's machine holds for the material and thickness (Machine
Configuration, **Assist gas**). A profile's lens, nozzle and gas are written as a comment after the
material, such as `( LENS 7.5 NOZZLE 2.0 GAS O2 )`, and a profile the machine lacks is refused. The row for the material and that gas wins;
without one, or when no gas is known, the material's own row is used. So a table that names no gas
gives one code whatever the gas, as it did before the post read the gas. Leave the plain row out,
and a gas with no row of its own is refused. Case and the spaces around the comma do not matter;
the gas must be spelled as in Machine Configuration (`N2`, `O2`, `Air`).

The post ships one gas row, `Mild Steel, O2`, and never builds a code from the gas: `MSA` above is
the machine owner's reading of the third letter, which Cincinnati has not confirmed (see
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
and for each cut the pierce, the compensation side, any head raise block the settings ask for, and every move's end,
arc center, direction and length, within the posted decimals. A head lift set where
[short travels](#short-travels) do not allow it is refused. Units and thickness are compared once.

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
  `L CHANGE_PALLET.NC` as the pallet change whichever one is set, `PROGRAMSTART_2.NC` and
  `PROGRAMEND_2.NC` around each sheet, `G70` and `G71` (coordinates are converted to the program's units until a macro puts them back), no `L6` (the lead-in ends
  where the path first reaches the point it closes on) and a missing `ZHSOFF`. A line it does not
  understand becomes a warning with its line number; only a file with no motion at all is refused.
- The configured **Head height** **Lock** and **Unlock** codes, and `G32`/`G33` (read as lock and
  unlock), mark the cut they touch (`HeadHeightLocked`): a lock between cuts marks the next cut, an
  unlock between cuts the last. The rebuilt nest leaves such cuts out rather than cut a far-edge
  overcut unlocked.

## Open questions

One sheet cut in the form above came out right on December 29, 2026, with no etch marks, cut-offs or sheet
change. Nothing else below has run on the machine. The evidence is the production nest this post follows
(Cincinnati, August 20, 2026), the October 2026 Cincinnati samples and handbook named above, and
another CAM system's post settings and output for the same machine, and a code list received
12/18/2026, not yet confirmed by Cincinnati.

| # | Question | Evidence | This post now | If the answer differs |
|---|---|---|---|---|
| 1 | Exactly what sizes divide small (`L2`), medium (`L3`) and large (`L4`) contours? | See [cutting conditions](#cutting-conditions). By area, Cincinnati's programs use `L2` up to 0.3 in, `L3` from 0.4 to 0.83 in and `L4` from 1 in, the same on .060 and .105. | `L2` up to 0.375 in, `L3` up to 0.9 in, `L4` above. | Set **Small contours up to** and **Large contours above**. |
| 2 | Answered: `L1` and `L7` are the etch setup and the etch. | The macro files. | Marks left out until one has been run; `L1` and `L7` when they are turned on. | |
| 3 | Do the lines between two sheets work on the machine? | Worked out from the control's macros; Cincinnati's own nesting software calls `PROGRAMEND_2.NC` and `PROGRAMSTART_2.NC`, which were not on it. | One program per sheet, so none are written. With that off, see [one program for every sheet](#one-program-for-every-sheet). | Keep **One program per sheet** on. |
| 4 | Answered: `CHANGE_PALLET.NC` swaps the pallets, and `PROGRAMEND.NC` calls it when the control's swap option is on and the pallet is marked ready. | The macro files and the control's logic. | With **One program per sheet** off, the call between sheets, and none after the last. | |
| 5 | Answered: `G141` need not be written. | The condition macros and `L7` select it, and `ZHSOFF` cancels it. | Never written. | |
| 6 | Is the lift after each cut enough for a long rapid over cut parts? | `ZHSOFF` lifts the head by the material's lift height, 0.25 to 1 in in the library. `M104 Z2.0`, which another CAM system writes, is in none of the macros. | The lift is the raise: a marked rapid is written with no extra code. The lift runs while the rapid starts moving. | Enter a code in **Extra raise**, under Macros. |
| 7 | Are `G32` and `G33` defined on this machine? | Another CAM system's program writes them around a cut-off. They are in none of the macros, and [not the controller's standard codes](#answered-from-the-controller-manual). The macros stop height following with `Z[DIST_CTRL OFF NO_MOVE]` and start it with `M20`. | Never written. The **Head height** **Lock** and **Unlock** codes are blank, so the post leaves the locked overcut out. | Try `/L "L16"` and `/L "L15"`, the control's own macros, on scrap; make them the defaults once they have worked. |
| 8 | Is 9999 the limit for restart labels? | Samples: labels and `V.E.R3` count up through the sheet. Handbook: 0 to 9999. Labels must be unique, as [the manual's jump rule](#answered-from-the-controller-manual) shows. | Count up through the program; more than 9999 is refused. | None expected. |
| 9 | Answered: what `PROGRAMSTART.NC`, `PROGRAMEND.NC` and `CHANGE_PALLET.NC` contain. | The macro files; see [one program for every sheet](#one-program-for-every-sheet). | Start and end macros once a program. | |

### Answered from the controller manual

These come from the Beckhoff TF5200 programming manual (Beckhoff Information System, read
December 14, 2026). They say what the controller does with a standard code, not what Cincinnati's
macros or M codes do, and none has been tried on the machine.

- **`G141`** selects contour masking and `G140` deselects it, the initial state ("Selecting/deselecting
  TRC contour masking (G140/G141)"). With compensation active, the controller leaves out a contour
  element that is too small for the tool radius, to avoid violating the contour. It is modal and stays
  selected after `G40`. The machine's macros select it.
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
  subroutine the macro `L4` names, or a subroutine called `L4` when no such macro is defined.
  `PROGRAMSTART.NC` defines them, from files the material library writes.

Also unconfirmed, but not asked:

- **Sheet weight:** every Cincinnati program seen, and the handbook's example, sets
  `V.E.SHEET_WEIGHT`, in pounds in the inch programs. This post writes it when it knows the
  material's density (see [sheet weight](#sheet-weight)). What reads the value, and whether a
  program without it loads, is not known.
- **Material codes:** the control's library uses `MSN` (mild steel, nitrogen), `MS` (mild steel, oxygen),
  `SSN` (stainless, nitrogen) and `AL` (aluminum, nitrogen), each followed by the thickness in
  millimeters to one decimal. This post ships a row for each (see
  [assist gas](#assist-gas)); how the control picks a material from `V.E.MATERIAL` and
  `V.E.THICKNESS` is not known.
- **Restart on a sheet of another size:** the header's `$IF` lines (see
  [one program for every sheet](#one-program-for-every-sheet)).

## Verification

[Output-contract tests](../tests/OpenNest.Tests/CincinnatiCIFiber/CIFiberPostProcessorTests.cs)
cover a square with a hole, kerf side for either winding, coordinate
transforms/formatting, lead-in rejection,
cut-off sequencing and output, table bounds, suppression/scribe handling, and
one program per sheet.
[Condition tests](../tests/OpenNest.Tests/CincinnatiCIFiber/CIFiberConditionTests.cs) cover the size
limits, the size measure and settings saved by older versions;
[etch tests](../tests/OpenNest.Tests/CincinnatiCIFiber/CIFiberEtchTests.cs) the mark blocks and their
order; [short-travel tests](../tests/OpenNest.Tests/CincinnatiCIFiber/CIFiberShortTravelTests.cs) which
travels get the lower lift; [skipped-mark tests](../tests/OpenNest.Tests/Diagnostics/SkippedMarkRapidTests.cs) the check of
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
