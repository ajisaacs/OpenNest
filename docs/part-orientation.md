# Keeping parts one way

Whoever unloads a sheet stacks each part's copies on a skid, and every copy lying differently from
the rest has to be turned first. The engines turn copies freely: a column of plates alternating half
turns can hold no more parts than one laid all one way. `Nest.PartOrientation` (`PartOrientation`,
saved as `partOrientation`) lets a nest ask for its turned copies to be turned back after nesting,
wherever they fit.

- `Any` (the default): nothing runs after the engine. Every layout is unchanged, byte for byte.
- `OneWay`: after the engine, `OrientationTidy` turns copies back to their type's most common
  orientation on each sheet where they fit in place. The engines themselves search as before.

The WinForms Auto Nest dialog sets it (Plates tab, "Minimize rotations") and the nest keeps
the last choice Auto Nest ran with; both desktops' Nest Defaults ("Minimize rotations") set it
for new nests, and Avalonia's Auto Nest uses the nest's choice.
`NestJobOptions.PartOrientation` carries it to the pipeline: Make Nests, re-nests and MCP
`autonest_job` use the nest's choice, while Console `--autonest`, MCP `autonest_plate` and
`OpenNest.Api` do not pass it and nest as `Any`. A server job carries it too, with no
new job version: the worker's search does not depend on it, and the desktop turns copies back when
it replays the worker's answers (see [server nesting](server-nesting.md)).

## Turned copies

`OrientationMix` classes a copy's rotation by its material, cutouts included: two rotations are
the same orientation when the turned material matches within a few thousandths (0.002 in job
units, or 1/10,000 of the part's longer side when larger), so a plain rectangle turned a half
turn, or a square turned a quarter, is not turned at all. A plate with an off-center hole is.

On each sheet, a part type's copies outside its most common class are its turned copies. Sheets
are counted apart: the copies on one sheet are stacked together, and a part may lie one way on one
sheet and another way on the next.

## Turning copies back

`NestPipeline` runs `OrientationTidy.Apply` on a valid layout before binding it, for the engine's
final answer and for a plan the user stops on alike, and after any cutout bundles are expanded.
For each sheet and part type it takes the most common class (ties: the class of the copy placed
first on the sheet) and the rotations that class already lies at there, most used first. Each turned copy is tried at those
rotations with its new box centered on its old one, then at each of the old box's corners, and is
moved at the first pose where:

- its box stays inside the box the sheet's parts filled before the pass, so the drop, its salvage
  credit, compactness and the automatic cut-off are unchanged (a quarter turn that would only fit
  reaching into the drop stays turned);
- its box stays in the stock's work area and clear of its clamp zones (each grown by the clamp
  clearance);
- on an outlined sheet, its material lies in the usable outline;
- it clears every nearby part by the part spacing, judged with `NestLayoutCheck.Clears`, the
  stricter clearance engines are certified with.

A copy turned back can make room for another, so each sheet gets a second pass when the first
turned anything. Common-line group members never move: their shared edges depend on how each
lies. Copies nested into each other, such as paired triangles, do not fit turned back and keep
their turns, so the pass removes only turns the layout did not need. Sheets, parts and part
order stay; only turned copies move, and only within the parts' old extent.

The whole tidied result must then pass `NestLayoutCheck.Violations`; if it does not, the result
is returned as the engine gave it. The pass can never add a sheet, drop a part or make a layout
invalid. The `orientationTidy` trace event records the turned counts before and after.

## Not covered

- Plans shown while the search runs are shown untidied; the plan the user stops on is tidied when
  it is accepted.
- Engines do not avoid turning copies; a turned copy that needs room its old box does not have
  (a bar turned a quarter, say) stays turned.
- Ctrl+F fill, the plate-fill strategies and the leftover fill of Auto Nest's **Current
  plates only** and **Current, then new** (the parts added beside parts already on a plate)
  do not run the pass; the whole-job stage on empty and new plates does.
- Mirror images are different parts, never turned copies: engines do not mirror parts.
