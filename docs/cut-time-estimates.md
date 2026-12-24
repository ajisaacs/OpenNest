# Cut-time estimates

Nest > Calculate Cut Time, Plate > Simulate Cutting, the [cost estimate](nest-estimates.md)
and the [nest report](nest-reports.md) share one timing model
(`src/OpenNest.Core/CNC/CutSimulation.cs`, `ContourTiming.cs`, `MotionPlanner.cs`), and the last-used settings are shared through `SavedCutTimeSettings` (`OpenNest.Desktop`), which
both desktop apps read and write in the user settings. Both apps word the timing through
`CutTimeReport` and play the simulator through `CutSimulationPlayback`.

The simulator's **Skip pierces in playback** (`CutSimulationPlayback.SkipPierces`, remembered as the
`CutSimulatorSkipPierces` user setting, off by default) only changes how playing spends wall time: the
playhead jumps over each pierce step. The timeline, the shown time and total, scrubbing and the heat
model are unchanged.

In the WinForms app, while the simulator is open, a left click on the plate (with the Select tool, in place of
selecting parts) pauses at the time the tool passes nearest the click (`CutSimulation.TimeNearest`,
within 6 pixels). Cuts, scribes and pierces win over travel; where passes overlap (common lines,
overcuts, a lead-out over its lead-in) the one nearest the current time wins.
A click off the toolpath does nothing.

## Inputs

- **Outside feed, hole feed, rapid and pierce** from the Calculate Cut Time window or the
  simulator. Calculate Cut Time opens straight to the times, filled with the values below; its
  boxes override them and the times follow (`TimingForm`, `TimingDialog`). Reset puts back the
  values it opened with. Inch rates are per
  minute; millimeter rates are per second (the existing `Timing.CalculateTime` convention).
- **Thickness process rates.** When the nest's machine (Nest > Machine) keeps
  [process rates](machine-cutting-defaults.md#process-rates) for the nest's material and
  thickness (`MachineCuttingDefaults.Find(machine, nest)?.Process`, the same tolerant match as the
  leads), Calculate Cut Time, both simulators, the cost estimate and the nest report use them (`CutTimeProcess`, in
  OpenNest.Desktop). Plan Cutting uses them only for the opt-in
  heat-aware part order (`HeatStartLimit` above 0), and only in the desktop Plan Cutting
  panels (WinForms and Avalonia) and when an
  estimate plans a plate on its in-memory copy (`NestEstimator`); MCP `plan_cutting` and the
  console time that order with `CutParameters.Default`. The order times with only the outside feed, rapid
  and pierce of the combined parameters (`CuttingPlanRequest.CutTimes`), plus the head raise time, so the hole and etch feeds
  do not reach it; plans without a start limit ignore them. Field by field, a rate that is set
  wins over this PC's saved value: feed, hole feed (a blank one uses the process feed when that is set), etch
  feed and pierce. Unset fields fall back exactly as before; etch feed comes only from the process
  (no PC setting), so without one scribes run at the outside feed. A nest whose machine or
  thickness sets no rates gets exactly the parameters it did before. Rates are converted from the
  machine's units to the nest's (`ProcessConfig.ConvertFeed`: 1 in/min = 25.4/60 mm/s), then
  clamped to the cut-time boxes' range (feeds 1 to 9999, pierce up to 100 s, `CutTimeEntry`) so
  every consumer times a nest with the same values; the Process tab refuses values outside that
  range. A box showing fewer decimals than a converted rate (40 mm/s is 94.488 in/min, shown as
  94) keeps the exact rate until the user changes the box (`CutTimeEntry.Entered`). The
  windows fill their boxes with the process rates and show "Process rates from *machine* for
  *material thickness*". The boxes the process filled are never saved as this PC's values, even
  when edited: an edit times that run only, and the saved value stays as it was (the built-in
  defaults when nothing was saved), so one thick nest does not change the times of every other
  (`SavedCutTimeSettings.Remember`). Boxes the process left alone are saved as before.
- **Rapid speed.** `MachineConfig.RapidFeedrate`, when the nest's machine sets it, replaces the
  saved rapid for every material and thickness (`CutTimeEntry.Rapid`), converted and clamped like
  the process feeds. It too only fills the box: an edit times that run, and this PC's saved
  rapid stays as it was.
- **Head raise time.** `MachineConfig.HeadRaiseSeconds` (General tab, **Head raise time**, 0 to 60 s):
  what raising and lowering the head adds to one rapid (`CutParameters.HeadRaiseTime`). Not set, the
  default, adds nothing. Like the acceleration it always comes from the nest's machine and has no
  cut-time box. The opt-in heat-aware part order weighs a jump at this time and counts it as time
  the sheet cools; not set, it weighs a jump at 2 s and counts nothing.
- **Skip etch-only contours** (on by default) leaves out contours that only scribe, as the
  CI Fiber post's `SkipScribe` does, and joins the travel around them.
- **Acceleration** always from the nest's machine (Nest > Machine; `MachineConfig.Motion` in
  Tools > Machine Configuration, in the machine's units and converted to the nest's), through
  `SavedCutTimeSettings.ToCutParameters(nest, machine)` or, for an estimate,
  `NestEstimator.CutParametersFor`. A nest with no machine, or one no longer on file, is timed
  at full speed. There is no separate machine choice: the `CutTimeMachine` user setting older
  versions saved is ignored.
- A machine with no saved motion values uses `MotionConfig.Placeholder`: about 0.5 G cutting,
  1 G travel and a 0.001 in (0.025 mm) corner deviation. These are stand-ins, not measured
  values, and Calculate Cut Time labels such a machine "(placeholder acceleration)".

## Model

- Moves are walked in plate cutting order. Cut, Display, lead-in/out and Break moves cut; cutting
  strategies emit contour moves on Display, and the posts cut them. Rapids and Tab spans are
  head-up travel, and suppressed moves are left out. A cut that follows travel gets a pierce
  dwell. Scribes are not pierced.
- Contours follow the posts' perimeter rule (`ContourWinding.Perimeters`): a cut-off, each part's contour enclosing the largest bounding box (sampled
  without its lead moves), or another closed contour that none holds takes the outside feed, whichever way it is wound and even when it
  stops short of its start at a tab. Everything else, including open pieces and a supplied blank's cutouts, takes the hole feed.
  Scribe/etch moves take `CutParameters.EtchFeedrate` (same units as the feed); when it is unset
  or zero they run at the outside feed.
  The CI Fiber post writes no feeds, so these are stand-ins for the controller's process tables
  until calibrated.
- Each cutting run (between a pierce and the next travel) starts and ends at rest. Travel moves
  are planned separately and also go from rest to rest.
- Each move follows a trapezoidal profile: it accelerates, cruises at the feed and decelerates. A
  move too short to reach the feed peaks where the two ramps meet.
- Corner speed uses the junction-deviation formula `v² = a·δ·sin(θ/2) / (1 − sin(θ/2))`. A zero
  deviation stops at every corner. Collinear joints do not slow.
- Arcs are capped at the centripetal limit `√(a·r)`, using the cut acceleration.
- A backward pass and then a forward pass keep every speed change within the acceleration
  (Grbl-style lookahead).

Not modeled: jerk (S-curves), controller-specific lookahead limits, feeds from controller
process tables beyond the outside/hole/etch split, and power ramping. With real controller values, expect roughly 5–15% error. Calibrate by comparing
a known program against the machine's own run time.

The plate time is the simulation total plus clamp-removal minutes, times the plate quantity.
Distances and counts in the timing window come from the same steps, so its cut length includes
lead-ins and lead-outs.

## Time breakdown

The timing window's headline, split bar and Breakdown, Drawings, Plates and Parts tabs all come from `CutTimeAnalysis`
(`src/OpenNest.Core/Estimating/CutTimeAnalysis.cs`), worded by `CutTimeReport` for both desktops.
It sums the same simulation steps by kind, so its total equals `Timing.CalculateTime` exactly:

- **Cut, outside** and **Cut, holes**: cutting moves by the perimeter rule above, leads excluded.
- **Lead-ins and lead-outs**: `Leadin`/`Leadout` moves, at their lead's Feed % of their contour's
  feed (`Motion.FeedPercent`, kept on the step as `CutSimulationStep.FeedPercent`; 100 by default).
- **Pierce**, **Etch** (scribe moves; zero when etch-only contours are skipped) and **Travel (rapid)**.
- **Travel, head raised**: rapids marked with `HeadRaise.Marker` or `HeadRaise.SafetyMarker` (or the arrival of a marked
  sub-program call), flagged on the step as `CutSimulationStep.HeadRaised`. Each
  counts its XY travel plus the machine's head raise time (above), half before the move and half after,
  while the simulator's head stands still (`CutSimulationStep.RaiseTime`). Short rapids are not exempt:
  the mark alone decides.
- **Clamp removal**, once per sheet.
- **Of which acceleration and corners**: each motion step's time over its distance at the
  programmed feed, head raise time left out. It is already inside the lines above and is not added to the total.

Each part's line holds its own program's steps, travel into it included; cut-offs are listed as
parts and marked, and common-line spans stay with the part that cuts them. The cost estimate's
`PlateTimeBreakdown` is built on this analysis and, on top of it, spreads cut-offs and clamps over
the parts and splits common lines ([nest estimates](nest-estimates.md)).
Plate lines show one sheet and the total over the plate's quantity; each table copies as
tab-separated text.
