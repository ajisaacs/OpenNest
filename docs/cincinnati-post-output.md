# Cincinnati Post Output Reference

Reference for the G-code structure emitted by `OpenNest.Posts.Cincinnati`.
Every code listed here maps to a section in the Cincinnati Laser Programming
Manual (EM-423 R-02/11). Section numbers in parentheses (e.g. `§1.52`)
refer to that edition. The current manual for the CL-900 series fiber lasers
is EM-574 (N-02-18, control software 8.6); its LASER NC PROGRAMMING chapter
(pp. 7-119 to 7-171) is cited by page, e.g. `EM-574 p. 7-121`. Where the two
differ, EM-574 wins. Obtain the applicable manual from Cincinnati; vendor
manuals are not bundled because redistribution permission has not been established.

This is a project-written implementation reference, not a replacement for the
machine's programming, operating, or safety documentation. Keep vendor PDFs and
full-text extracts outside source control; do not re-add them without permission.
For the separate CI Fiber post, see [CI Fiber output](cincinnati-ci-fiber-post-output.md).

If you add a new emission in the post, either cite the manual section it maps
to, or flag it here as a known custom extension. "Custom code" in this project
means something that is not documented in the manual but that the Cincinnati
control is known to accept — none exist today and we should not introduce any
without confirming the control behavior.

## Overall file structure

A generated file contains, in order:

1. **Main program** (`CincinnatiPreambleWriter.WriteMainProgram`)
   Preamble (with a [posted by](post-source.md) comment after the date), unit/mode setup, `M42`, initial library, variable-declaration call,
   `M50` when **Pallet exchange** is `StartAndEnd`, then one
   `N<layout> M98 P<sheetSubNum> [L<quantity>]` call per plate layout (the `L` repeat
   count only when the plate's quantity is above 1), `M42`, and `M30` to end. With
   **Lower pallet function** on, `M43` is written before `GOTO1` (so it runs
   before the first move, even when the operator restarts at a sheet) and
   `M44` after the last sheet call. The nesting software manual (Common
   Posting Options 2, p. 24) only posts `M43`; the closing `M44` is a shop
   choice so the mode is not left on after the program.

2. **Variable declaration sub-program** (`CincinnatiPreambleWriter.WriteVariableDeclaration`)
   Machine variables (`#number = value`) used across the nest, terminated
   with `M99`.

3. **Sheet sub-programs** (`CincinnatiSheetWriter.Write`), one per unique plate
   layout. A sheet sub-program contains the cutting sequence for a whole
   plate, either with features inlined or with `M98` calls into part
   sub-programs. Parts, cut-offs included, post in plate order, which is the
   cut sequence set by Plan Cutting or by hand (**Manual Sequence** or
   **Sequence by Path**); the post
   never reorders them.

4. **Part sub-programs** (`CincinnatiPartSubprogramWriter.Write`), one per
   unique posted part toolpath, only emitted when `Config.UsePartSubprograms`
   is enabled. Parts share a sub-program only when they have the same drawing
   name and their normalized programs (lead-ins, hole calls and suppression
   included) post identically, so parts of one drawing and rotation with
   different lead-ins get their own sub-programs.

5. **Hole sub-programs** (`CincinnatiPartSubprogramWriter.Write` reused with a
   `"HOLE"` label), one per unique posted hole toolpath. Calls are matched to
   sub-programs by their program reference, never by call id: lead-in planning
   numbers holes 1, 2, ... within each drawing, so ids collide across drawings.
   Hole programs are stored incremental; the post writes absolute-mode copies
   (everything posts under `G90`) and leaves the nest's programs unchanged.

Sub-program bodies start with a `:<subNum>` label and end with `M99`.

The file is ASCII text with no byte-order mark (EM-574 p. 7-158). The control
ends a comment at the first `)` (p. 7-159), so names and other text placed in
comments have `(` and `)` replaced by `[` and `]`, and any non-ASCII or
control character replaced by `?` (`CoordinateFormatter.CommentText`).
Coordinates never post as `-0`.

The post reads part programs through absolute-mode copies and never changes the
nest: an incremental part program stays incremental after posting.

### Order and pre-post verification

Within a part (and within each hole sub-program) the post writes etch features
before cut features, keeping each group in program order (`FeatureUtils.ClassifyAndOrder`).
When a program opens with a cut and no rapid, the post inserts a rapid to the
program's origin, where that cut starts (after a hole call, to the point where the
contour closes). It drops rapids with nothing to cut. Part sub-programs add a rapid to each
part's toolpath corner and back, and smart rapids blend rapids off the straight line.
The post declares that it preserves the placed order to
[pre-post verification](post-verification.md#selected-post-and-cut-order)
(`CincinnatiPlacedOrder`) only when, for the nest and settings being posted, none of
these changes a motion: part sub-programs and smart rapids off, and each part's and
hole's posted motions exactly equal to its placed ones. Plan Cutting already cuts a
part's scribes first, so planned nests qualify; otherwise posting warns that the
final rapid sequence is unverified. Output is the same either way.

A plate set to etch the grain on its drops gets those marks as its first etch features, before
the first part, and the rapid on to that part takes the safety raise when it is longer than the
plate's safety raise distance; see [grain marks on drops](grain-marks.md).

### Sheet header

Each sheet sub-program re-anchors the work frame with `G92 X#5021 Y#5022`
(§1.92; `#5021`/`#5022` are the machine X/Y system variables), loads the cut
library with `G89 P<library>` (§2.89) when one resolved, and raises the head
with `M47`. When `Config.UseLineNumbers` is on it then posts
`GOTO<FeatureLineNumberStart>( Goto Feature )` (§5.5), which targets the
sheet's first feature line; the operator edits it to restart at another
feature. Without line numbers there is no target, so no `GOTO` is posted.

### Suppressed moves

Moves with `Motion.Suppressed` set are not cut, as in the CI Fiber post and the
cut simulation. When cutting resumes after a suppressed run, the post ends the
feature and starts a new one with a rapid to the run's end point, so the gap is
crossed with the beam off. Rapids left with nothing to cut, and hole calls whose
moves are all suppressed, are dropped.

### Cut library selection

`MaterialLibraryResolver` picks the first `MaterialLibraries` entry matching the
nest material, thickness within 0.001 and assist gas (the nest's
[cut profile](machine-cutting-defaults.md#cut-profiles)'s gas, else `Nest.AssistGas`,
else `Config.DefaultAssistGas`). Before the configuration dialog opens,
`PrepareForNest` pre-selects that same entry as `SelectedLibrary`, or clears the
selection when nothing matches; it never substitutes another gas or thickness.
`UseMachineValues` then selects the profile's own library when it names one, else
the entry for the profile's gas. A `SelectedLibrary` the operator then picks
overrides auto-resolution. Without a profile the post does not read the
thickness's gas, so existing nests post as before. A profile's lens, nozzle and
gas are written as a comment after the material (`( LENS 7.5 NOZZLE 2.0 GAS O2 )`),
and a profile the machine lacks is refused.

In the desktop app these settings open in the same sectioned editor as the CI
Fiber post (Program output, Sheets, Libraries, Process, Kerf, Head raise,
Feedrates, Sub-programs, Variables). The library and arc-feedrate lists are
editable tables, a cleared box leaves an optional distance unset (null), and
values are validated and saved only when OK is pressed.

## Feature blocks

A "feature" is a single contour: lead-in → cut moves → lead-out. Each feature
block in a sheet or sub-program output follows this order
(`CincinnatiFeatureWriter.Write`). A lead's Feed % is not written: the machine's lead
macros set lead feeds. The cut-time estimate still uses it.

1. `G0 X_ Y_` — rapid to the pierce point (§1.00).
2. Optional part-name comment, only on the first feature of each part.
3. `G89 P<library>` — load process parameters (§2.89). `P` is a library file
   name; the `(...)` trailing comment carries speed-class info. With no
   resolved library the post refuses the nest before writing anything; only with
   **Require libraries** cleared does it write `(WARNING: No library found)` instead,
   and the control then cuts with whatever library it loaded last.
4. `G84` (cut) or `G85` (etch / no-pierce) — pierce and start cut, or start
   cut without pierce (§2.84 / §2.85).
5. `M130 (ANTI DIVE OFF)` — disable anti-dive, only when **Anti-dive off while
   cutting** (`UseAntiDive`, on by default) is set (§3.130; EM-574 p. 7-146).
   Anti-dive (`M131`) is the control's default: the head holds its height where it
   finds no material. With `M130` it keeps lowering until it finds material, which
   lets it follow thin, warped or fluttering sheet but can dive it into a hole it
   crosses while cutting.
6. Contour moves:
   - `G41` (left) or `G42` (right) kerf compensation on the first cut move
     (§1.41 / §1.42), suppressed for etch features. The side comes from Core's
     shared `PostContours` winding rule, the same one the CI Fiber post uses:
     whichever keeps the kerf in the scrap for the way the contour runs. Imported
     drawings (perimeter CW, holes CCW) get `G41` throughout; a contour wound the
     other way gets `G42`. The perimeter is the part's cut feature with the
     largest bounding box, plus any other closed feature that none holds (a drawing
     of separate pieces); contours in a hole sub-program, and every cutout of a
     supplied blank, are always holes.
     Paths that enclose no area, such as cut-off lines, keep `G41`.
     With **Kerf compensation** set to `PreApplied` no `G41`/`G42`/`G40` is
     written; the post offsets the path itself instead (see
     [Pre-applied kerf](#pre-applied-kerf)).
   - `G1 X_ Y_ [F<feedvar>]` — linear cut move (§1.01). Feedrate references a
     machine variable such as `#148` and is emitted only when it changes.
   - `G2 X_ Y_ I_ J_ [F<feedvar>]` (CW) or `G3` (CCW) — arc (§1.02 / §1.03).
     `I`/`J` are incremental offsets from the current position to the center.
     A full circle is written `G2 I_ J_ [F<feedvar>]` with no `X`/`Y`: the
     control then ends it exactly at its start, whereas an end point that differs
     from the start by any rounding is cut as a tiny arc (EM-574 p. 7-121).
7. `G40` — cancel kerf compensation (§1.40), only if it was applied.
8. `M35` (or `M135` if SpeedGas is enabled) — beam off (§3.35 / §3.135).
9. `M131 (ANTI DIVE ON)` — re-enable anti-dive after the beam is off, only with
   the same setting (§3.131; EM-574 p. 7-146).
10. Head raise before the rapid to the next feature, unless this is the last
    feature on the sheet (§3.47). See [Head raises](#head-raises-m47).

### Head-locked cut-off overcuts

A cut-off with a head-locked overcut (see
[automatic cutoffs](automatic-scrap-cutoffs.md#head-locked-overcut-at-the-far-edge))
writes `HeadHeightLockCode` where its program locks the head and
`HeadHeightUnlockCode` where it unlocks, each as its own block inside the feature
loop: after the pierce, between cut moves. A feature that ends with the head
locked gets no head raise, so the rapid back along the overcut keeps the head
down; the next feature pierces at the nominal edge and then unlocks before it cuts
toward the origin. Both codes are empty by default. While either is empty the
feature writer leaves the locked overcut out, so the cut stops at the nominal far
edge (oversize stock stays attached there) and pre-post verification warns
(`PostVerificationKind.HeadLockSkipped`). A segment started at the far edge cannot
be shortened that way and is refused before anything is written
(`HeadHeightLock.EnsurePostable`). The codes and the machine's behavior when it
pierces, beams off or rapids with the head locked are unconfirmed; enter and
verify them on the machine before relying on the overcut.

## Head raises (M47)

Every raise is written at the end of the feature it follows, before the rapid
that leaves it, and there is exactly one raise per rapid. The block is chosen
in this order (`CincinnatiHeadRaise`):

1. `M47 P<SafetyHeadraiseDistance> (Safety Headraise)` when Plan Cutting marked
   the rapid as long (a `SAFETY HEAD RAISE` comment before it, or before the hole
   call it arrives at; see
   [the long-rapid safety raise](cutting-planner.md#long-rapid-safety-raise)), or
   plain `M47` when `SafetyHeadraiseDistance` is cleared. The post measures no
   rapid for it: which rapids are long is the plan's decision, set by **Safety
   raise rapids over** in Cutting Parameters (12 in by default), so a plate
   posted without a plan gets no safety raises. `P` is in thousandths of the
   program unit: thousandths of an inch under `G20`, of a millimeter under `G21`
   (`P2000` = 2 in, or 2 mm in metric). The control accepts `P0`–`P10000` in inch
   and `P0`–`P254000` in metric (EM-574 p. 7-144). The setting's maximum of 100000
   is above the inch limit and below the metric one; it is left as is.
2. Otherwise `M47` when Plan Cutting marked the rapid to pass over parts already
   cut (a `HEAD RAISE` comment before it, or before the hole call it arrives at; see
   [the cutting planner](cutting-planner.md#safest-route-fallback-when-the-search-runs-out)),
   whatever the M47 mode: block delete must not skip it.
3. Otherwise the M47 mode for the feature just cut: `ExteriorM47` after a
   part's exterior, `InteriorM47` after anything else.
   - `Always`: `M47`.
   - `BlockDelete`: `/M47`; the operator can skip it with block delete (§5.6).
   - `Auto`: `M47` when the rapid travel to the next pierce exceeds
     `M47OverrideDistanceThreshold` (program units), `/M47` when it does not.
     With no threshold, `Auto` always posts `M47`.
   - `None`: no raise.

The exterior is the cut feature whose cut moves (lead-in and lead-out moves
excluded) span the extents of all of the part's cut moves; etch features and
hole calls are never exterior, and a part whose outline is cut in several
features has no exterior. The raise after a part sub-program call follows
`ExteriorM47`. These rules are this project's interpretation of the settings,
not vendor-documented behavior.

Hole calls (see below) write `M47`, or the safety raise when the next rapid is
marked as long, after `G52 X0 Y0` regardless of the M47 mode.

**Use smart rapids** (`G121`) is off by default. With it on, the control replaces
each single `G0` between cuts with a blended high-feed move whose path is curved
and may leave the straight line (§2.121; EM-574 p. 7-137), so Plan Cutting's and
pre-post verification's straight-line rapid checks no longer describe the path cut.
The control allows `G121` only when the cut library's process parameters have no
pierce time and no precut dwell, and it builds a smart rapid only where a single
`G0` sits between `M35` and the next `G84`/`G85`. Whether the `M131` and `M47`
blocks this post writes between them stop it from doing so is unconfirmed.

## Table size

**Maximum table X** and **Maximum table Y** (post settings, **Sheets**) are the largest plate
the table takes, length by width, in program units. The post refuses a nest with a larger plate
to cut before writing anything. Both ship as 0, which checks nothing, because the machines this
post drives have different tables: enter yours.

## Machine setup checks

These are control settings and operating rules the post depends on but cannot
check:

- **Library feedrate `#148`.** Feed moves reference `#148` (`F#148`,
  `F[#148*#128]`). `G89` writes the library's cut feedrate into `#148` only when
  the control's General Configuration has **Set Global Variable** checked with
  Variable No. 148 (EM-574 p. 7-163). Without it `#148` keeps whatever an earlier
  program left in it.
- **Library files.** Each `G89 P<library>` names a process parameter file that
  must exist in the control's Material folder (default `C:\CncLsr32\Material`;
  EM-574 p. 7-134).
- **Lower pallet function (`M43`/`M44`).** `M43` mode survives `M30`, reset and
  power off; only a program with `M44` ends it, and anything over 1 in (25 mm)
  tall must be off the lower pallet before `M44` runs (EM-574 p. 7-142/7-143). The
  `M44` this post writes at the end of the program runs while the cut sheet is
  still on the pallet, so with tall material either clear it before that block or
  leave the setting off and run a separate `M44` program after unloading.

## Sub-program call patterns

There are two distinct call-site patterns, depending on whether the call
targets a whole-part sub-program or a hole sub-program.

### Part sub-program call (`WriteSubprogramCall`)

Used when `Config.UsePartSubprograms` is enabled. The tool physically rapids
to the corner of the part's toolpath, G92 sets that position as the local
origin, and the sub-program executes in its own local coordinate frame. After
it returns, the tool is wherever the sub-program's last feature ended, so the
head is raised, the tool rapids back to local `0,0` (the corner) and G92 gives
that point its sheet coordinates again.

```
G0 X<left> Y<bottom>          ; rapid to the toolpath corner (§1.00)
( PART: <name> )
G92 X0 Y0                     ; set local origin at current position (§1.92)
M98 P<partSubNum> (<name>)    ; call the part sub-program (§3.98)
M47                           ; head raise for the rapids that follow (§3.47)
G0 X0 Y0                      ; back to the corner (§1.00)
G92 X<left> Y<bottom>         ; restore the sheet coordinate system (§1.92)
```

The last part on a sheet stops after `M98`: nothing moves before the next
sheet re-anchors with `G92 X#5021 Y#5022`. The sub-program's last feature
posts no raise, so the raise after the call is the only one before the rapids,
chosen by the [head raise](#head-raises-m47) rules.

This pattern uses G92 rather than G52 because hole calls inside a part
sub-program use G52 themselves, and a nested G52 would replace the part shift
instead of adding to it.

### Hole sub-program call (`CincinnatiHoleCallWriter.Write`)

Used for the `SubProgramCall` codes that a `ContourCuttingStrategy` emits for
each circular hole. Unlike parts, we do **not** want a physical rapid to the
hole center before calling — the sub-program's first rapid is the lead-in to
the pierce point, and the machine should travel directly from the previous
feature's end to that pierce.

```
G52 X<hole.x> Y<hole.y>       ; shift local origin to hole center (§1.52)
( PART: <name> )              ; only when the hole is the part's first feature
M98 P<holeSubNum>             ; call the shared hole sub-program (§3.98)
G52 X0 Y0                     ; restore the original coordinate system (§1.52)
M47                           ; head raise unless this is the last feature (§3.47)
```

`<hole>` is the hole center in the calling program's frame: the part location
plus the call offset in a sheet sub-program, or the call offset alone inside a
part sub-program (whose frame is already the part's). A hole call followed by
a long rapid takes the safety head raise on that call's `M47`, as an ordinary
feature would.

G52 specifies the new origin in the current work coordinate system and — per
§1.52 — "does not move the cutting nozzle". The hole sub-program is written
in hole-local coordinates (origin at the hole center, produced by
`ContourCuttingStrategy`), so its first `G0 X_ Y_` resolves to `hole + local`
in absolute terms. That is the first physical motion, and it takes the tool
straight from wherever it was to the lead-in pierce point. G52 X0 Y0 cancels
the shift after `M99` returns control.

## G-code reference

These are every G/M code the post emits, grouped by category. Anything here is
documented in the programming manual. Anything not here should be audited the
next time the post is edited.

### Motion modes and contouring

| Code | Description | Manual |
| --- | --- | --- |
| `G0 X_ Y_` | Rapid traverse | §1.00 |
| `G1 X_ Y_ F_` | Linear feedrate move | §1.01 |
| `G2 X_ Y_ I_ J_ F_` | Clockwise arc; `G2 I_ J_ F_` for a full circle | §1.02; EM-574 p. 7-121 |
| `G3 X_ Y_ I_ J_ F_` | Counter-clockwise arc; `G3 I_ J_ F_` for a full circle | §1.03; EM-574 p. 7-121 |

### Units and coordinate mode

| Code | Description | Manual |
| --- | --- | --- |
| `G20` | Inch mode | §1.20 |
| `G21` | Metric mode | §1.21 |
| `G90` | Absolute mode | §1.90 |

### Common lines

The post cannot write a [common line cut once](common-line-cutting.md#cutting-each-shared-line-once):
it compensates (or, in `KerfMode.PreApplied`, offsets) every feature from its own winding, so a
shared cut would be compensated into a part and a remainder could not be offset on its
perimeter's side. It refuses such a nest before writing anything. Set the plate to cut its common lines twice and replan to post it here.

### Kerf compensation

| Code | Description | Manual |
| --- | --- | --- |
| `G40` | Cancel kerf compensation | §1.40 |
| `G41` | Kerf compensation, left side | §1.41 |
| `G42` | Kerf compensation, right side | §1.42 |

### Pre-applied kerf

With **Kerf compensation** set to `ControllerSide` (the default) the control offsets the path
from `G41`/`G42` and its kerf table. With `PreApplied` the post writes no compensation codes and
offsets each compensated feature by half the plate's kerf (`Plate.CuttingParameters.Kerf`) to
the side `G41`/`G42` would have used, so the kerf stays in the scrap:

- The whole feature after the pierce rapid (lead-in, contour, overcut, lead-out) moves to that
  side: lines shift sideways, arcs keep their center and change radius.
- Outside corners are rounded with an arc of half the kerf around the original corner, as the
  control does under `G41`/`G42`, and posted at the feed of the lines they join (not a
  small-radius arc feed); inside corners trim both neighbors to where they meet.
- Leads never trim the contour. A line lead-in ends where the contour's offset starts and a line
  lead-out starts where it ends; an arc lead that does not meet the offset contour is joined by
  an outside-corner arc. A contour that closes on its start vertex comes back to that same
  offset point (arc at an outside corner, trimmed meet at an inside one); with an overcut, an
  inside start corner is entered at the trimmed meet instead of the wall. So no edge is left
  uncut or gouged, and a hole with a radial line lead-in still posts as a full circle.
- The pierce stays where it was planned. A line lead-in starts at it; any other first move keeps
  its offset start and a short move from the pierce reaches it, so a contour or cut-off with no
  lead-in keeps its first edge parallel.
- Cut-offs are offset like the other open paths `ControllerSide` compensates with `G41`; their
  head-height lock and unlock codes stay where the cut-off places them.
- Etch features and hole calls (`M98`) are not offset; the hole sub-programs they call are.

The post refuses the nest, before writing anything, when any plate with parts has no positive
kerf, or when plates carry different kerfs (part and hole sub-programs are shared between
plates, so they hold one offset). It refuses a feature it cannot offset safely, naming the part:
an arc or a feature (a slot, a corner gap) not larger than the kerf allows, a path that turns
straight back on itself, a cut that runs on past an inside start corner without retracing its
first edge, a rapid inside one cut (tabs, gaps), program variables in the path, an
arc lead that meets the contour at an inside corner, or a head-height lock code at a corner the
offset rounds. Move the lead-in or change the contour, or set Kerf compensation to
`ControllerSide`, to post it.

### Work coordinate systems

| Code | Description | Manual |
| --- | --- | --- |
| `G52 X_ Y_` | Temporary local work coordinate offset. Does not move the tool. `G52 X0 Y0` cancels. | §1.52 |
| `G92 X_ Y_` | Sets the current tool position to `(X, Y)` in the work coordinate system, implicitly redefining the WCS origin. | §1.92 |

### Exact stop

| Code | Description | Manual |
| --- | --- | --- |
| `G61` | Exact stop mode | §1.61 |

### Cutting operations (custom Cincinnati G-codes)

| Code | Description | Manual |
| --- | --- | --- |
| `G84` | Pierce and start cut | §2.84 |
| `G85` | Start cut without pierce (used for etch) | §2.85 |
| `G89 P<file>` | Load process parameters from a library file | §2.89 |
| `G121` | Enable non-stop cutting (Smart Rapids); needs no pierce time or precut dwell | §2.121; EM-574 p. 7-137 |

### Program flow

| Code | Description | Manual |
| --- | --- | --- |
| `M30` | End of main program with rewind | §3.30 |
| `M98 P_` | Sub-program call. **Takes only `P` and `L` — not `X`/`Y`.** | §3.98 |
| `M99` | Return from sub-program | §3.99 |

### Machine state

| Code | Description | Manual |
| --- | --- | --- |
| `M35` | Beam off | §3.35 |
| `M42` | Retract Z-axis | §3.42 |
| `M43` / `M44` | Lower Pallet Special Function on / off (optional machine feature) | Nesting software manual p. 24; EM-574 p. 7-142/7-143 |
| `M47 [P<dist>]` | Raise Z-axis, optionally by a distance (`P` in 0.001 in or 0.001 mm) | §3.47; EM-574 p. 7-144 |
| `M50` | Switch pallets | §3.50 |
| `M130` | Anti-dive off | §3.130; EM-574 p. 7-146 |
| `M131` | Anti-dive on (control default) | §3.131; EM-574 p. 7-146 |
| `M135` | Discharge current off (keeps assist gas on) | §3.135 |

### Comments, labels, and block delete

| Syntax | Description | Manual |
| --- | --- | --- |
| `(text)` | Inline comment | §5.4 |
| `:<number>` | Sub-program label | §3.98 |
| `/<block>` | Block delete — operator can toggle the line off | §5.6 |
| `N<number>` | Line number, used by M99 P / GOTO targets | §5.5 |

## System variables referenced

| Variable | Description | Manual |
| --- | --- | --- |
| `#148` | Default cut feedrate variable (used in `F#148`) | §2.89 |
| `#5021` | Current machine X position | §6 (table of system variables) |
| `#5022` | Current machine Y position | §6 (table of system variables) |

Project-defined variables start at `Config.SheetWidthVariable` /
`Config.SheetLengthVariable` and at `Config.UserVariableStart`. Those ranges
are documented in `CincinnatiPostConfig.cs`.
