# Plate heat map

`OpenNest.Core/CNC/Thermal/PlateHeatSimulation.cs` estimates how heat builds up in the sheet
while a [cut simulation](cut-time-estimates.md) plays. The Cut Simulator shows it under the cut
trail (Heat: Now or Peak so far). It is a display and analysis aid: no sequencer uses it yet, and
it never changes the plate.

## Model

- A grid over the plate's bounds, 0.5 in (12 mm) cells by default, made coarser on sheets that
  would need more than 400,000 cells. Each cell holds its temperature rise above ambient.
- Heat in: while the torch is on (cuts and pierces), `AbsorbedPower` watts go into the cell under
  the torch, in proportion to the time spent there. Scribes add nothing.
- Conduction: explicit finite differences between the four neighbors of the same piece, with the
  time step kept below the stability limit and at most 1 s. Sheet edges are insulated.
- Loss: convection from both faces at `SurfaceCoefficient` (W/m²·K).
- Pieces: when a closed contour finishes, a cutout (an interior contour by the CI Fiber rule the
  timeline already uses) removes its slug's cells and their heat; a part's outside contour
  separates its cells from the skeleton, so no heat crosses the kerf. Only skeleton cells change,
  so a part nested in a cutout stays its own piece. Open contours (cut-offs, breaks) change
  nothing.
- Material from the nest's material name and grade (`ThermalMaterial.ForName`: stainless,
  aluminum, otherwise mild steel); thickness from the nest.

Not modeled: radiation, heat into the slats, pierce power differing from cutting power, the
heat carried off by the melt beyond `AbsorbedPower`, kerf width and warping. The absorbed power
(1000 W by default) is an uncalibrated guess, so the temperatures are relative; use them to
compare cut orders of one plate, not as real values.

## Display

The simulator colors the field against the 99.5th percentile of the whole cut's peaks: a pierce
puts its energy into a single cell, and scaling to that cell would hide the areas where heat
builds up. Cells whose slug fell away are transparent.
