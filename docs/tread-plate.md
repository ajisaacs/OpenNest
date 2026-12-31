# Tread plate

Tread plate (floor, diamond or checker plate) has its raised pattern on one side, so a part cut
from the wrong side can come out mirrored. A drawing carries the side its tread is on, reports and
the plate view show it, and posting warns where it looks wrong. Nothing here blocks posting or
changes nesting, cutting or programs. `TreadPlate` (Core) holds the shared rules.

## The side

`Drawing.TreadSide` is `Up`, `Down` or `NotSet`, for the part as it is shown and cut.

- **Import** reads it from the file's notes: `TREAD SIDE UP`, `TREAD SIDE DOWN`, `TREAD DOWN` and
  the like, in any case and on any layer (`TreadPlate.ReadNotes`, `DxfTreadNote`). No such note, or
  notes that disagree, leave it not set, and so does one that names both sides or says not to.
  Without the word SIDE the direction must be on the same line with no number after it, so a stair
  tread's bend note is not taken for one. SVG files, notes inside blocks, leader texts and lettering
  drawn as lines are not read.
- **By hand** it is set in the CAD Converter (**Tools > Tread Side**), in Drawing Properties, or
  with MCP `update_drawing`.
- **Flip** swaps it, and the drawing's own note then reads the other side.
- It is saved in the nest ([file format](nest-file-format.md#drawing-tread-side)) and in library
  packages, and kept by split pieces and separated parts. Updating from the library keeps a side
  set in the nest when the revision has none, swapped when only one of the two is flipped.

## When it matters

A nest is tread plate when its material's name or grade says tread, floor plate, diamond plate or
checker plate, or A786 (`TreadPlate.IsTreadPlate`); a nest with no material goes by each drawing's
own. For any other material nothing below appears but one [warning](#warnings-before-posting).

The side matters for a part that comes out different the other way up (`TreadPlate.SideMatters`):
one that is formed after cutting, etched, or has no [line of symmetry](part-symmetry.md), holes
included. Labels Plan Cutting etches do not count.
The plate view remembers each drawing's answer until its program changes (`TreadSideLabel`), since
finding a line of symmetry can take a quarter second; each report and check looks again, once per drawing.

## Matching drawings

The side is not geometry (`DrawingPackage.GeometryKey` leaves it out), so a library drawing saved
before sides were read still matches its file. Only on tread plate does it count:

- pasting parts whose drawing has another side in the target nest is refused, naming both sides; a
  copied side that is not set takes the nest's;
- importing a BOM into a set makes a new library revision when the file names another side than the
  stored drawing, or it had none;
- a nest package lists the same outline up and down as two parts.

## Where it shows

`TREAD UP`, `TREAD DOWN`, or `TREAD SIDE NOT SET` when it matters and nobody set it:

- the part printout, as a band above the material. With a side set it stands in for
  `Cut bottom side up.`, which could read as the opposite;
- each plate page of the nest report, beside material and thickness;
- the plate view of both desktops, above the plate's upper-left corner;
- printed part and library labels, before the material, only when the side is set.

A plate's label comes from the parts it matters for; the others follow them. Parts that need both
sides make it `TREAD SIDES MIXED`. Display-only parts and cut-offs do not count.

## Warnings before posting

`PostVerificationKind.TreadSide`, from `TreadSideReview`:

- a drawing whose side matters is not set, once per plate;
- one plate has parts that need the tread up and parts that need it down;
- a plate has a part cut tread side up, and the nest's machine is not marked **Cuts tread side up**
  (`MachineConfig.CutsTreadUp`, off by default), or the nest has no machine. A head that cannot
  follow the tread can crash into it, so this one does not depend on whether the side matters;
- a plate not cut from tread plate has parts with a tread side set, once per plate: the material may
  be entered wrong, and then none of the others would show.

All of them are accepted like any other warning, once per post, as for counterweights cut from scrap
tread plate, whose side does not matter.

The third comes from the machine (`PostMachineValues.CutsTreadUp`), so Validate Nest and MCP
`check_nest` leave it to posting.
