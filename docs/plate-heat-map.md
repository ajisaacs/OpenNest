# Plate heat map

`OpenNest.Core/CNC/Thermal/PlateHeatSimulation.cs` estimates how heat builds up in the sheet
while a [cut simulation](cut-time-estimates.md) plays. The Cut Simulator shows it under the cut
trail (Heat: Now or Peak so far). It is a display and analysis aid and never changes the plate;
Plan Cutting's opt-in heat weight orders parts with a cheaper estimate of the same physics ([Sequencing](#sequencing)).

## Model

- A grid over the plate's bounds. Unless `CellSize` is set, cells start at 0.5 in (12 mm) and
  halve, down to 1/16 in (1.5 mm), while the whole run (cells times time steps) stays within
  60 million cell updates, about a tenth of a second. Halving costs up to sixteen times
  the work, since diffusion shortens the time step with the cell's area, so small plates and short
  cuts get fine cells and full sheets keep 0.5 in. Any size is made coarser on sheets that would
  need more than 400,000 cells. Each cell holds its temperature rise above ambient. Finer cells
  hold the torch's heat in less metal, so cells along the cut read hotter; compare cut orders at
  one cell size.
- Heat in: while the torch is on (cuts and pierces), `AbsorbedPower` watts go into the cell under
  the torch, in proportion to the time spent there. Scribes add nothing.
- Conduction: explicit finite differences between the four neighbors of the same piece, with the
  time step kept below the stability limit and at most 1 s. Sheet edges are insulated. A rise
  below 1e-30 °C is set to zero: the front of the spreading heat would otherwise pass through
  subnormal floats, which make each step several times slower. It changes no cell above about
  1e-18 °C.
- Loss: convection from both faces at `SurfaceCoefficient` (W/m²·K), plus, when
  `ThermalParameters.SupportBed` is given, contact with the bed through the bottom face at
  `ContactCoefficient` (W/m²·K) times each cell's share of area over the bed. The share is the
  overlap of the cell with each slat's top (`SupportSlats.SlatsIn`) or with a square pad
  `GridContactSize` wide (0.125 in / 3 mm by default) around each grid point
  (`SupportGrid.PointsIn`), placed for the plate's quadrant as the beds mirror themselves; it
  is not snapped to cells, so slats narrower or wider than a cell count their true area. The
  nominal bed is used, without registration shifts. Each cell decays by an exponential factor
  per step, which stays stable however strong the contact. A part cut free still rests on the
  bed and keeps losing heat to it; a dropped slug has no heat left. Without a bed (or with a zero
  `ContactCoefficient`) the model is exactly the air-only model.
- Contact default: 200 W/m²·K. A sheet resting dry on slats, often over slag, conducts poorly
  (a few hundred W/m²·K when the slat is cold), and the slats warm up under a long cut. The slats
  are not given a temperature of their own; the default is a lower effective value standing in
  for that. An estimate to calibrate, like `AbsorbedPower`.
- Pieces: when a closed contour finishes (within half a cell, so a tab's gap counts as closed), a
  cutout (an interior contour by the posts' perimeter rule the timeline already uses) removes its
  slug's cells and their heat; a part's perimeter separates its cells from the skeleton, so no
  heat crosses the kerf. Only skeleton cells change, so a part nested in a cutout stays its own
  piece. Open contours (cut-offs, breaks) change nothing.
- Material from the nest's material name and grade (`ThermalMaterial.ForName`: stainless,
  aluminum, otherwise mild steel); thickness from the nest.

Not modeled: radiation, the slats' own temperature (they are an infinite sink at ambient behind
an effective coefficient), less air loss from the bottom face where slats cover it, pierce power differing from cutting power, the
heat carried off by the melt beyond `AbsorbedPower`, kerf width and warping. The absorbed power
(1000 W by default) is an uncalibrated guess, so the temperatures are relative; use them to
compare cut orders of one plate, not as real values.

## Playback and seeking

Each step runs a vector of cells at a time, with the links between neighbors of one piece
precomputed as 1 or 0 whenever the pieces change; grids of 65,536 cells or more split each
step across processors. Neither changes a result bit.

A straight run from the start (one never stopped short of a full step) keeps checkpoints of the
temperatures, peaks and event cursors, about every 500,000 cell updates and within 32 MB, more
widely spaced on large grids. The simulator's first run to the end, made to set the color
scale, lays them down. Going back in time, or more than eight steps ahead, resumes from the
latest checkpoint that a straight run to the target passes, so a seek steps through at most one
checkpoint's interval (about a millisecond on a small plate) instead of the whole run, and gives
exactly the state a straight run from the start gives. The pieces are rebuilt from the event
cursor rather than stored. Playing forward frame by frame continues from the current state, as
before.

## Display

The simulator colors the field against the 99.5th percentile of the whole cut's peaks: a pierce
puts its energy into a single cell, and scaling to that cell would hide the areas where heat
builds up. Cells whose slug fell away are transparent. Cool cells are translucent, so while the
layer shows, every cut or cutting part is filled with one neutral gray set apart from the sheet
color instead of its drawing color, which would shift the scale's hues; outlines, numbers, pending
parts and selection keep their usual look. The simulator passes the plate's support
bed, and its heat label says whether the sheet is cooled by air only or by air and the slats
(or support grid).

## Sequencing

Plan Cutting's part order spreads the heat when the cutting parameters set `HeatWeight` (seconds
of travel per °C, 0 = off, saved per material and thickness on the Tabs & Pierce tab). The order
is still Plan Cutting's: it cuts the parts in blocks or from two fronts and moves to a cooler block
when the estimated heat outweighs the travel; a move across parts already cut raises the head
(`HEAD RAISE`, counted as heat raises). See [heat blocks](cutting-planner.md#heat-blocks). This
simulation only scores finished plans; the order uses a cheaper estimate, ported from the
sequencer removed earlier:

- Each finished part leaves a Gaussian blob of its energy (`AbsorbedPower` times its torch-on
  time), as wide as the part to begin with (a quarter of its squared diagonal), widening by 4αΔt
  and fading with the surface loss; only the latest 200 parts count.
- Torch-on time comes from each part's cut length and pierces at the Cut Simulator's feeds and
  pierce time (`CutParameters`, this PC's saved values in the desktop, `CutParameters.Default`
  elsewhere), and travel time at its rapid rate.

Measured with `HeatOrderMeasurementTests` (opt-in, `OPENNEST_HEAT_PLATES`), default timing
(100 in/min cut, 300 in/min rapid, 0.5 s pierce), against the plan with the weight off. The zone
metric is the hottest average over each 4 in square during the cut, as a percentile over zones:

| Plate | Weight | Travel | Cut time | Heat raises | Zone P95 | Zone P75 |
|-------|--------|--------|----------|-------------|----------|----------|
| Dense small parts (121 parts, 0.12 in) | 0.03 | +162% | +7.8% | 25 | −30% | −30% |
| | 0.1 | +237% | +11.4% | 37 | −37% | −37% |
| | 0.3 | +338% | +16.2% | 57 | −34% | −34% |
| 130 parts, 0.25 in | 0.1 | 0 | 0 | 0 | 0 | 0 |
| | 1 | +51% | +5.1% | 41 | −10% | −11% |
| 110 parts, 0.12 in, locked programs | 0.03 | +98% | +1.4% | 0 | −23% | −13% |
| | 0.1 | +303% | +4.4% | 0 | −29% | −24% |

No plan gained a fallback head raise. Thin sheets of dense small parts gain most; thick sheets,
where the sheet carries the heat away faster than the order moves, barely change below a weight of
1. Parts with locked programs cannot carry a raise, so the order reaches them head-down. Above
about 0.3 the extra jumps stop helping. Calibrate the absorbed power and feeds against FLIR
thermal-camera readings before tuning further.
