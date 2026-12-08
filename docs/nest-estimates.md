# Nest estimates

A nest's cost estimate is built from pure Core pieces that take plain inputs (a plate, a finished
`CutSimulation`, `CutParameters`); they never read machine, material or shop-rate configuration,
which the desktop layer resolves into those inputs. This page holds the rules each piece follows.

## Per-part time (`OpenNest.Estimating.PlateTimeBreakdown`)

`PlateTimeBreakdown.From(simulation, plate)` splits one copy of a plate's simulated time over its
parts. The simulation must come from that plate (same part count, or `ArgumentException`).

- **Own steps.** Each step's duration goes to the part named by its `PartIndex`, by kind: `Cut`,
  `Pierce` (with a count), `Etch` (scribe moves) and `Travel` (rapids). Travel into a part is the
  part's; the first part carries the rapid from the origin.
- **Etch** is whatever the simulation timed: with `CutParameters.SkipScribe` the etch-only
  contours are not in the simulation, so `Etch` is zero. An estimate times them
  (`SkipScribe = false`) because they cost machine time; Calculate Cut Time skips them by default.
- **Cut-offs** get no line. Their steps (cuts, pierces and travel) are reported as `CutOffs`
  and spread over the plate's other parts in proportion to `Drawing.Area` (`CutOffShare`).
- **Clamp removal** (`Plate.ClampRemovalMinutes`, which `Timing.CalculateTime` adds once per
  sheet) is reported as `Clamps` and spread the same way (`ClampShare`).
- **Spreading** rounds each share down to whole ticks and gives the remainder to the part with
  the largest area (the first of equals), so the shares sum to the pool exactly. Areas that are
  negative or not finite weigh nothing; when every area is zero the pool is split equally. A
  plate holding only cut-offs has no lines, and its time stays in `CutOffs` and `Clamps`.
- **Common lines** ([common-line cutting](common-line-cutting.md)): the time of each shared span
  is split evenly between the two parts that share it, whichever program cuts it. For every intact
  or broken group, the spans `CommonLineGeometry.Check` derives now are matched against straight
  cutting steps (`Cut`, `Display` or `CommonLine` layer; leads and arcs never count) of the span's
  two parts: a compensated edge lies half a kerf off the span's centerline, an older program's
  `CommonLine` cut on it, both within `CommonLineGeometry.GapTolerance`. The overlapping fraction
  of the step's duration is shared, and half of it (whole ticks, the odd tick staying) moves from
  the cutting part's `Cut` to its partner's. Two copies of one drawing are two parts and split the
  same way. On a plate that cuts its lines twice each member cuts its own edge, so the halves
  swap and roughly cancel. Pierces and leads stay with the part that makes them.
- **Quantity.** Every time is per copy. `Quantity` is the plate's; `TotalForQuantity` and
  `PartTotalForQuantity(part)` multiply by it.
- **Invariant.** The parts' totals sum exactly (in ticks) to `Total` = the simulation's
  `TotalTime` plus `Clamps`, and `Total × Quantity` equals `Timing.CalculateTime(plate, parameters)`
  for the parameters the simulation was built with.

## Material share (`OpenNest.Estimating.PlateMaterialShare`)

`PlateMaterialShare.From(plate)` splits a sheet over its non-cut-off parts: each part's `Share`
is its `Drawing.Area` over the sum of those parts' areas, so scrap is carried in proportion.
Shares sum to 1 and are per copy (`Quantity` is the plate's). Cut-offs get none. An empty plate
has no shares; when the areas sum to zero the sheet is split equally. `Utilization` is
`Plate.Utilization()`, which the nest report shows the same way.

`Drawing.Area` is the outer shape minus every other shape, so it undercounts a drawing with
several separate bodies or islands inside holes. Utilization reads it the same way.
