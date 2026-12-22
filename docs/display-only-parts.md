# Display-only parts

A part's right-click menu has **Display Only**, which makes the selected parts display only, or
cut again. `Part.DisplayOnly` is saved per placement. A display-only part stays on its plate and
covers the sheet, but the machine never cuts it.

## Covers the sheet

A display-only part is material like any other part. Auto Nest on current plates
(`PlateLeftoverFill`), Fill, Fill Area, Push and Expand Spacing keep other parts off it. The
overlap, part-spacing and edge checks hold parts to it, before posting too, and so do the
pre-post reviews of locked and drawing-pinned leads, pierce zones and leads around nested
parts. Cut-offs leave a gap around it. The plate is not blank (`Plate.IsBlank`).

## Never cut or counted

- **Plan Cutting** plans only `Plate.CutParts` (every part but display-only ones). Apply keeps
  display-only parts after every cut part and leaves their programs as they are.
  `PlateCuttingState` records the flag, so toggling it after capture makes a proposal stale.
  The plan stamp writes `D;` for a display-only part, and only for one, so plates without them
  keep their stamps. Toggling the flag puts a plan out of date.
- **Posts** write only `Plate.CutParts`. A plate holding only display-only parts is not posted.
  Pre-post verification skips their own lead, pierce, support, rapid and nested-order checks.
- **Quantities** leave them out (`Part.IsProduced`): a drawing's nested quantity, part counts,
  utilization, cut time, estimates, the nest report, part labels and package part lists.
  Auto Nest therefore places that copy again elsewhere. Remove Unused Drawings keeps a drawing
  that only display-only parts use.

`Plate.SetDisplayOnly` is the only way to toggle the flag of a part on a plate. It moves the
part's count in or out of its drawing's nested quantity, so nothing is counted twice. A part
gets the flag before it is added to a plate: when a nest is read, when a part is cloned or
pasted, and when Update Drawings replaces a part. Each of these keeps the flag.

## Never moved

Display-only parts can still be selected, deleted and toggled back. Dragging, nudging, stepping,
rotating, pushing, aligning, Expand Spacing and Fix Spacing move only the other selected parts.
An alignment may line parts up with a display-only part. Center Parts refuses while the plate
holds a display-only part: it cannot move, and shifting the rest could land them on it. Lead-ins
cannot be placed on a display-only part.

## Limits

- A cut-off or a common-line member cannot be made display only. Common-line commands ignore
  display-only parts.
- Plan Cutting does not see a display-only part, so neighbors' planned lead-ins and pierces
  do not avoid it. The pre-post reviews report a locked or drawing-pinned lead, a pierce
  inside its pierce zone, or a lead around a nested part that reaches it.
- The WinForms plate draws it hatched, with no cut number, pierce points, cut direction or
  rapids.
- An older OpenNest ignores `displayOnly` and would cut and count the part. Do not post such a
  nest from an older version.
