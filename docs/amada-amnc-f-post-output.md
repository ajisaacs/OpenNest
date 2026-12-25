# Amada AMNC-F post output

`OpenNest.Posts.AmadaAmncF` writes programs for Amada lasers with the AMNC-F control.

**This post was written from the manual. It hasn't been run on a machine yet.** Every program says
so at the top until **Note that the post is untried** is cleared in the post settings.

The source is Amada's *CNC Laser Machine (AMNC-F) Programming Manual*, LASER-AMNC-F PRO-E01-200406
(2004), which names the LC-α, LC-β, LC-θ and FO machines. The page numbers below are that manual's;
the manual itself isn't in this repository. Newer Amada controls, such as the AMNC 3i and 4ie on the
fiber lasers, aren't covered by it. Compare a program from the machine before using this post on one.

## Before the first program

1. **Fill in Material tables.** `M102` names a table in the control's cutting parameter database, and
   the name must match exactly. Only the manual's example (`SUS0.078`) ships. A nest whose material
   and thickness have no row is refused.
2. **Pick the cut conditions** (`E1` to `E10`) for outside edges and holes. Both ship as `E1`.
3. **Compare with a program the machine already runs**: the header, `M100`/`M102`/`M103` order, the
   end of the program, and where X0 Y0 sits on the sheet.
4. Dry run it with the beam off, then cut one part and measure it.

## Program

One program per plate that has parts to cut, in plain ASCII with CRLF line ends. One plate goes to the
chosen file; more become `JOB-1.cnc`, `JOB-2.cnc` and so on. A plate cut more than once says
`(RUN n TIMES)`. Loading and pallet changes are left to the operator.

```
O0001(N26-0001)                 program number and nest name
(DATE : 12-24-26)
(POST WRITTEN FROM THE MANUAL - NOT RUN ON A MACHINE YET)
(SHEET = 120. X 60. IN)
G20                             inches; G21 for millimeters
G130                            axes home, which sets the coordinates (I-7, I-47)
G90
M100                            laser mode on
M102(SUS0.078)                  material table
(PART 1001-88R)
E1                              cut condition
G00G41X6.Y6.                    rapid to the pierce, compensation on
M103                            head down, pierce, cutting mode on
G01X6.5Y6.
G03X6.5Y6.I-0.5J0.
M104                            beam off, head up
G00G40                          compensation off
M101                            laser mode off
G50                             home, end of program
%
```

A [posted-by](post-source.md) comment follows the date when the front end supplies one.

- **Coordinates** are absolute from the plate origin, with up to four decimals and always a decimal
  point. `I` and `J` run from the arc's start (I-12). A full circle ends where it starts.
- **Home position:** changing units resets the coordinates, so `G20`/`G21` must be followed by `G92` or
  `G130` (I-7). With **Home X** and **Home Y** set, the post writes `G92` with them instead of `G130`.
  Read them off the control at home: a wrong value shifts every cut.
- **Kerf, feeds, power, gas and pierce** come from the material table. The post writes no `F`, `D` or
  `G31`, so a lead's Feed % has no effect.
- **Common lines cut twice** need the material table's beam offset to be half the kerf they were placed
  with. The post can't read the table, so check it.
- **Kerf side:** `G41` when the part is right of travel, `G42` when it is left. Pieces of a tabbed
  contour keep the whole contour's side. Cut-offs and open cuts get neither.
- **Head raise:** each contour ends with `M104`, which lifts the head, so every rapid is made head up.
- **Etch marks** are left out until **Etch marks (E)** names a condition that only marks. They then use
  `M103A0`, which skips the pierce. Grain marks aren't written.
- **Cut-offs** stop at the nominal far edge, because the post has no code to lock the head height past it.

## Refusals

Nothing is written when the post refuses. It refuses:

- a material and thickness with no row, or a row with a blank name or parentheses in it;
- a cut condition outside 1 to 10, a program number outside 1 to 8999, or only one home position;
- a plate larger than the table, when a maximum is set;
- a plate that cuts common lines once;
- a part with etch marks and cuts in one path;
- a cut-off segment that starts past the far sheet edge;
- a nest with no parts to cut.

## Not confirmed

- That each contour may have its own `M103`/`M104`. The manual describes it (I-25), but its examples
  cut a whole part inside one pair.
- That the control accepts `G130` in place of the examples' `G92`.
- Whether program files need `;` at the end of each block. The manual prints it as the control's
  end-of-block sign, and the post writes a line end only.
