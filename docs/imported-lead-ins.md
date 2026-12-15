# Imported lead-ins

Some drawings arrive with their lead-ins already cut into the program. Each contour rapids
to a pierce point in scrap, cuts a straight line to the contour, goes all the way around and
cuts the same line back, all as ordinary cut moves. Nests converted from an older nesting
system are the known source. OpenNest has no way to tell that line from the part's geometry:

- Remove Lead-ins leaves it, because it removes only lead-ins OpenNest applied.
- The contour touches itself where the line meets it, so material capture refuses the part
  ("Material boundaries overlap, touch or self-intersect"), the overlap check is incomplete
  and Plan Cutting can only offer an unverified plan, which cuts the line and adds its own
  lead-in on top.

**Nest > Remove Imported Lead-ins...** removes those lines. It lists each drawing that has
them, with how many cutouts and outside contours are affected and which plates hold its
parts, and changes nothing until the list is confirmed. The parts stay where they are.
Lead-ins already applied to those parts are removed with them (locked ones too), since they
were built on the old contours, so the plates need Plan Cutting again; an applied plan reads
Out of date, or Not planned when no part on the plate keeps a lead-in. The plan and post
stamps of those plates are superseded (`CuttingPlanStamp.Supersede`, as Update Drawings does):
neither records program content, so a plate planned again at the same poses would otherwise
read as posted with a CNC file that still cuts the lines. It is one Undo step, "Remove
Imported Lead-Ins". Nothing is removed on open, on import or by the planner: the
[cutting planner](cutting-planner.md#best-effort-fallback-for-imperfect-geometry) never
repairs a source contour on its own. A nest marked Has Been Cut refuses the command, as it
does every edit (see [cut nests](cut-nests.md)).

Only the nest's copy of a drawing changes. A drawing library entry or source file still has
the lines, so Update Drawings brings them back.

## What is removed

`ImportedLeadIns` (`src/OpenNest.Core/ImportedLeadIns.cs`) reads a drawing's program as runs
of cut moves, a run being the moves between two rapids. A run has an imported lead-in when
all of this holds:

- every move is on the cut layer and none is suppressed;
- it starts with a straight line and ends with a straight line back to its start (within
  `Tolerance.Epsilon`);
- the moves between them form a closed loop (within the planner's closure tolerance, so the
  result is a contour Plan Cutting reads as closed);
- the line is at least 0.0004 long;
- the line lies in scrap: inside a cutout, or outside an outside contour. A loop inside an
  odd number of the program's other closed material loops is a cutout;
- the line meets its own loop only at its end, the pierce point is clear of the loop, and the
  line touches no cut or mark of any other run.

Removing it drops the two lines. The rapid before the run now ends where the loop starts and
the rapid after it leaves from there (in an incremental program the lines' moves are added to
those rapids), so no other position in the program moves, and the program's origin and
`Source.Offset` stay. A run with no plain rapid beside it gets a rapid in the line's place.

## What is left alone

Anything that is not exactly that shape stays as drawn, without a warning:

- a line that runs into the part's material (from outside into the part, or from a cutout
  outward): that is a slit;
- an arc lead-in, a lead-out that does not retrace the lead-in, an overcut;
- a line that crosses or touches another contour or an etch mark;
- an open contour, or a line cut out and back on its own;
- a contour interrupted by a comment or another non-motion code;
- a program with sub-program calls;
- any line within the extent of cut runs that are not closed contours (an outside contour
  with a lead-in of its own, a micro-joint or a gap, or a slit): such runs may be pieces of a
  contour around the line, and then which side of its loop is scrap is unknown. A drawing
  whose outside contour is not one closed run therefore keeps all its lines;
- a program with a position that is not a finite number.

A drawing with such geometry still plans as before. Edit it in the CAD Converter or fix it
at the source.

## Calling it

- `ImportedLeadIns.Find(nest)` reports without changing anything;
  `ImportedLeadIns.Remove(nest)` removes and returns the same report. A changed drawing gets
  a new `Program` instance (the old one is not edited), so the best-fit and fill caches,
  which lapse when a drawing's program instance changes, do not serve the old geometry. Every
  part placed from it is rebuilt with `Part.Update`, which keeps its location and rotation.
  A plate with a rebuilt part loses its cut-off safety raises once no part has lead-ins, and
  has its cut-offs regenerated when a line outside a part was removed.
- `ImportedLeadIns.Count(program)` and `Remove(program)` work on one program in place; a
  caller holding it in a drawing calls `Drawing.ProgramChanged` afterwards.
- The desktop command is `NestCommands.RemoveImportedLeadIns` (`OpenNest.Desktop`), which
  records the undo step; a nest with nothing to remove records none, and a read-only nest
  rolls the step back and reports nothing removed.
