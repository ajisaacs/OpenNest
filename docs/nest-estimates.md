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
  swap and roughly cancel. Pierces and leads stay with the part that makes them. Only derived
  spans are split: pocket and notch edges the owner cuts as its holes stay the owner's, and a
  step only partly on a span shares only that part.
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

## Entry points

### `OpenNest.Desktop.Estimating.NestEstimator`

`NestEstimator.Estimate(nest, options, token)` times a nest per plate and per drawing, with no
money. It runs on the caller's thread and never changes the nest.

- **Parameters** (`CutParametersFor`): `options.CutParameters` (in the nest's units, or
  `CutParameters.Default`'s values in them), with the machine's acceleration and its process
  rates for the nest's thickness (`CutTimeProcess`), and `SkipScribe = false`. Without a
  machine every other value is the base's.
- **Plans.** A plate whose plan is Ready or Unverified (`PlatePlanStatus`) is timed as it is
  (`Planned`). A plate with no plan stamp whose parts already carry lead-ins (imported, older
  or hand-sequenced; `Part.HasManualLeadIns`, cut-offs aside) is timed as sequenced, as it would
  be posted, and never re-planned, which would change its order and leads: `AsSequenced` when
  every part has lead-ins, else `Unplanned` with the count. Any other occupied plate is planned on one in-memory copy of the whole nest
  (`NestSnapshot.Capture(nest).Restore()`, every plate kept so indexes match) as MCP
  `plan_cutting` and `apply_cutting_plan` plan, accepting warnings (the copy is only timed, never
  posted), and the copy's plate is timed (`PlannedForEstimate`). The settings are
  `options.CuttingParameters`, else the plate's saved ones, else the machine's leads for the
  nest's thickness (`MachineCuttingDefaults.ApplyTo`). The planner's part-order timing uses the
  estimate's parameters. A plate that cannot be planned, or with `PlanUnplanned = false`, is
  timed as it is (`Unplanned`, with the reason): its leads are missing, so its time is low.
- **Plates**: every occupied plate, or `options.PlateIndices`. Each gives its quantity, plan,
  `PlateTimeBreakdown`, `PlateMaterialShare` and utilization; a plate that cannot be simulated
  has no time.
- **Drawings** (by reference; cut-offs left out). A copied drawing maps back to the nest's by
  name (a nest's drawing names are distinct), not by part position, since cut-offs are
  regenerated when the copy is read. A plate of the copy whose drawings do not each match one
  of the nest's (or whose part count differs) is not planned: it is timed as it is
  (`Unplanned`) with a warning. Per drawing:
  instances × plate quantity, each kind of time and pierces summed over every copy and per
  piece, and sheet-equivalents (Σ share × plate quantity). Unplaced = required minus the copies
  on every plate of the nest, so a plate filter does not hide them; drawings with unplaced
  copies are listed even when no estimated plate holds them.
- **Totals** sum the timed plates over their quantities; the drawings' totals sum to them
  exactly unless a plate holds only cut-offs. `IsPlanned` is false when any plate is
  `Unplanned` (timed without leads, so low); `IsComplete` is false with any unplaced copy,
  `Unplanned` plate or untimed plate, so a quote can gate on it. Warnings name unplanned
  plates, unplaced parts, untimed plates and drawings with no area.

### MCP `estimate_nest`

Estimates the session's nest (the loaded nest, or a nest of everything in the session) and
returns JSON; it never changes the session (a nest of everything in it leaves each plate's
support bed as it was) and never writes to the nest server. The nest's machine is found as
the desktop finds it (`MachineLookup`: the server's shared machines in Database mode, else
this PC's), but without writing: `MachineSettingsSource.FindSavedMachine` reads this PC's
machine files and, unlike the desktop, never writes the built-in machine into an empty
Machines folder. Parameters: `plateIndex` (-1 for all), `planUnplanned`
(default true), base `feedrate`, `holeFeedrate`, `etchFeedrate`, `rapidFeedrate`,
`pierceSeconds` (else `CutParameters.Default`; process rates win) and
`cuttingParametersPath` for planning. Times are seconds:

```json
{
  "isComplete": true, "isPlanned": true, "units": "in",
  "cutParameters": { "feedrate": 80, "holeFeedrate": 80, "etchFeedrate": null, "rapidFeedrate": 300,
                     "pierceSeconds": 0.5, "acceleration": true, "processRates": "Process rates from ..." },
  "totals": { "seconds": 0, "cut": 0, "pierce": 0, "pierceCount": 0, "etch": 0, "travel": 0,
              "cutOffs": 0, "clamps": 0, "sheets": 2, "unplaced": 0 },
  "drawings": [ { "name": "1001 A01 PT01", "required": 4, "nested": 4, "unplaced": 0, "sheetEquivalents": 2,
                  "total": { "seconds": 0, "cut": 0, "pierce": 0, "etch": 0, "travel": 0, "cutOffShare": 0, "clampShare": 0 },
                  "pierceCount": 4,
                  "perPiece": { "seconds": 0, "cut": 0, "pierce": 0, "pierces": 1, "etch": 0, "travel": 0,
                                "cutOffShare": 0, "clampShare": 0, "sheetEquivalents": 0.5 } } ],
  "plates": [ { "index": 0, "quantity": 2, "plan": "plannedForEstimate", "planVerified": true, "planNote": null,
                "utilization": 0.06, "timed": true,
                "perSheet": { "seconds": 0, "cut": 0, "pierce": 0, "pierceCount": 2, "etch": 0, "travel": 0,
                              "cutOffs": 0, "clamps": 0 },
                "seconds": 0 } ],
  "warnings": []
}
```

`plan` is `planned`, `plannedForEstimate`, `asSequenced` or `unplanned`.
