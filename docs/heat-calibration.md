# Heat map calibration

The [plate heat map](plate-heat-map.md) runs on three estimates in `ThermalParameters`:
`AbsorbedPower` (1000 W), `SurfaceCoefficient` (20 W/m²·K) and `ContactCoefficient`
(200 W/m²·K). This procedure records a real plate cooling with a FLIR ONE and fits the three
to it. The model is linear in the absorbed power, so for each pair of coefficients the best
power is a least-squares scale; the coefficients are searched over a grid.

## Equipment

- A FLIR ONE (USB `09cb:1996`, 160x120) on a Linux laptop, through a USB extension if the
  laptop must stay clear of the machine. `scripts/flir-heat-logger/flir_heat_logger.py` needs
  Python 3 and libusb-1.0 only, and root (or a udev rule) to open the camera.
- Matte black high-temperature paint or masking tape for the probe spots (emissivity about 0.95),
  and a contact thermocouple to check one spot's absolute reading.

Glass and polycarbonate laser windows are opaque to the camera's 8-14 µm band, so it cannot see
through a closed enclosure: the plate is recorded once the door opens. A CO2 laser's 10.6 µm
falls inside that band; point the camera at a CO2 machine only with the beam off. The standard
FLIR ONE reads to about 120 °C; readings above `maxCelsius` (115 by default) are left out.
Bare, cold-rolled, stainless and aluminum sheet read far too cold: tape or paint every spot used.

## Recording

1. Put tape or paint spots on the skeleton at known plate coordinates: some beside parts cut
   last, some a few inches away, one over a slat and one between slats if the bed matters.
2. Mount the camera above the sheet, still, so the spots are in frame.
3. Start the logger and leave it running until the plate is near ambient:

   ```sh
   sudo python3 -I scripts/flir-heat-logger/flir_heat_logger.py record run1
   ```

   It prints the center, min and max temperature every 2 s. To mark a moment, type its label
   and press Enter. Mark `baseline` with the door open and the cold sheet in view (the ten
   seconds before it set each spot's ambient), `cut start` when the program starts, and
   `cut end` when the last cut finishes. Ctrl-C stops; `--duration S` stops on its own.
   `--interval` (0.5 s) sets how often a frame is kept.
4. Read the spots' pixels from a frame:

   ```sh
   python3 -I scripts/flir-heat-logger/flir_heat_logger.py snapshot run1 run1.png --seconds 300
   python3 -I scripts/flir-heat-logger/flir_heat_logger.py probe run1 63 48 --emissivity 0.95
   ```

   The snapshot is enlarged five times with a grid line every 10 pixels (bold every 40), counted
   from the top-left. `probe` prints a pixel's 3x3 mean over the recording, with the marks, to
   check against the thermocouple.

A session holds `session.json` (format 1: marks as unix times, the Planck constants, the record
layout), `frames.bin` (per frame: float64 unix time, float32 shutter kelvin, then 160x120 uint16
raw counts row by row from the top) and `status.jsonl` (the camera's status per frame, including
`ffcState`). The camera recalibrates against its shutter on its own every few minutes; frames
taken meanwhile (`FFC_PROGRESS`, shutter `FFC`) read degrees off and are not kept, so a recording
has a gap of about a second each time. The Planck constants are typical FLIR ONE values, not this camera's own; the fit uses
rises above each spot's baseline, which cancels a constant offset, and the thermocouple checks
the scale.

## Calibration file

Next to the session, write a JSON file naming what was cut. Paths are relative to it; plate
coordinates are in the nest's units, from the plate's origin as OpenNest shows it.

```json
{
  "nest": "run1.nest",
  "plate": 1,
  "recording": "run1",
  "emissivity": 0.95,
  "interval": 5,
  "probes": [
    { "name": "A", "pixel": [63, 48], "plate": [12.5, 30.0] },
    { "name": "B", "pixel": [101, 52], "plate": [24.0, 30.0] }
  ]
}
```

Optional: `cutEnd`, `baseline`, `cutStart` (mark labels, defaulting to "cut end", "baseline" and
"cut start"), `from` and `to` (marks bounding the fitted frames; from the cut end to the last
frame by default), `maxCelsius`, and `feedrate`, `holeFeedrate`, `rapidRate` (in the nest's
units: inches per minute, or millimeters per second) and `pierceSeconds` for the cut simulation; set those to the machine's, since a
frame's model time is the modeled cut's end plus its time after the recorded `cut end`. The test
reports the recorded and modeled cut times when `cut start` is marked.

## Fitting

```sh
OPENNEST_HEAT_CALIBRATION="run1.json;run2.json" \
  dotnet test tests/OpenNest.Tests/OpenNest.Tests.csproj -c Release \
  --filter "FullyQualifiedName~HeatCalibrationTests.HeatCalibration_Fit" --logger "console;verbosity=detailed"
```

Several files are fitted together. `OPENNEST_HEAT_SURFACE` and `OPENNEST_HEAT_CONTACT` override
the coefficients searched (`5,10,15,20,30,45` and `0,50,100,200,400,800,1600`; the contact
search is skipped when no plate has a support bed). The test prints every pair ranked by RMS
miss with its fitted power, then each probe's mean and worst miss under the best. A best pair at
the edge of the grid means the search should extend past it. Only spots cooled the way the
model assumes fit well: a spot on a part cut free, or where slag pools, will miss.

`HeatCalibrationTests.Fit_RecoversThePowerAndSurfaceLossARecordingWasMadeWith` checks the fit
on a recording made from the model itself.

Fitted values go into the `ThermalParameters` defaults, with the plates and machine they came
from noted in [plate heat map](plate-heat-map.md).
