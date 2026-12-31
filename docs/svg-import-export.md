# SVG import and export

`OpenNest.IO.Svg` reads and writes SVG alongside DXF and DWG. Everything goes through `CadImporter`, so an SVG drawing behaves like any other import after loading. `.svg` is not in `DrawingFileIndex`: BOM imports still look for DXF and DWG only.

## Scale

A DXF's numbers are taken as drawing units. An SVG's are not, so import converts to `CadImportOptions.DrawingUnits` (the nest's units in the desktop app) and never guesses.

The root element states a real-world size only when `width` or `height` uses an absolute unit: `in`, `cm`, `mm`, `Q`, `pt` or `pc`. Then:

- With a `viewBox`, inches per user unit is the page size over the view box size. Mismatched aspect ratios fit uniformly, as browsers do, unless `preserveAspectRatio` starts with `none`.
- Without one, a user unit is a CSS pixel, 1/96 inch.

Everything else does not count: a missing size, percentages and `px` or bare numbers. `px` is excluded on purpose, because a CSS pixel is 1/96 inch but Illustrator writes px at 72 per inch.

With no stated size, `CadImportOptions.SvgUserUnitsPerInch` supplies the scale, and without it the import throws `InvalidDataException`. A stated size always wins over that option. The desktop app asks with `SvgScaleForm`, which shows the size each choice produces; the console takes `--svg-units-per-inch` (`--cad-units mm` sets the drawing units) and MCP's `import_drawing` takes `svgUnitsPerInch`.

## What import reads

Import takes path centerlines: `path`, `rect` (with rounded corners), `circle`, `ellipse`, `line`, `polyline`, `polygon`, `g` and `use`. Stroke widths and fills are ignored, but stroke colors are kept (see below). Transforms are applied before an entity type is chosen, so a circle under a non-uniform scale becomes an ellipse.

- SVG's Y axis points down, so import negates Y. The view box origin is not subtracted, which keeps OpenNest's own exports at their original coordinates.
- Circular arcs stay arcs. Ellipses go through `EllipseConverter`, and Bézier curves are sampled and fitted by `SplineConverter`, both within 0.001 in or 0.025 mm.
- Malformed path data fails the import instead of importing part of a shape.
- A Bézier curve that ends where it starts is dropped, with a warning, when its subpath draws anything else: it would pinch off the outline at one point and import as a hole no cut can make. Boxes.py draws one at each inside corner when its burn (kerf) is above 0, and that burn also enlarges every part, so the warning asks for burn 0. A loop that is its subpath's whole drawing stays.
- A straight segment that turns straight back along the one before it leaves only their net line, so an overshoot past a corner and back (Boxes.py does this at its corners) does not break the outline when collinear lines are merged. A segment that returns exactly to the previous one's start keeps that line, as a slit cut there and back.
- A subpath with no `Z` that draws at least three segments and ends within 0.02 in (0.5 mm) of its start is closed with a line, with a warning. Boxes.py leaves out an outline's last corner when its burn is above 0 (a gap of burn × √2), and an open outline could not hold its part's holes when the file is separated. A wider gap, or a shorter path, stays open.
- Elements with `display` none or `visibility` hidden or collapse are skipped, as are definition elements such as `defs` and `clipPath`. `<style>` sheets are read only for class strokes (see below), so CSS-class hiding is not honored.
- Text, images, nested `svg`, `use` of a `symbol`, and shapes sized in percentages are skipped and listed in `CadImportResult.Warnings`.
- Layers come from `data-layer`, an Inkscape layer label, or the `id` of a top-level group (Illustrator). `RAPID` and `PLATE` are dropped, so an exported plate reads back as its parts; `ETCH` and `SCRIBE` import as etch marks (see [etch marks](etch-marks.md)).
- Each entity keeps its stroke color as `Entity.Color`, so the CAD Converter's **Colors** filter lists them and an unticked color leaves the outlines and the [part search](separate-parts.md). Generators use colors for kinds of line: Boxes.py strokes outer cuts black, inner cuts blue and etching green, and its green rings drawn round holes would read as holes with a separate part in each. The stroke comes from the inline `style`, then `.class` rules in the file's `<style>` sheets (the last rule wins), then the `stroke` attribute, and is inherited from groups; a `use` gives its stroke to the content it copies. Hex, `rgb()`/`rgba()` and CSS color names are read, with alpha dropped. A stroke import cannot read (`currentColor`, a gradient) inherits the parent's; with no stroke, `none` or black, an entity takes its layer's color, white (black is a page's default ink, as a DXF's color 7 is, and would not show on the CAD Converter's dark view). Lines and arcs merge only with others of the same layer and color, and duplicate circles collapse only when they share a color, so two colors drawn over each other both stay. Colors never change geometry, and only Boxes.py's change roles: in a file whose comment or `<metadata>` says "Created with Boxes.py", green `rgb(0,255,0)` and cyan `rgb(0,255,255)` strokes (its `ColorMode.ETCHING` and `ETCHING_DEEP`) import on `ETCH`, keeping their color. Elsewhere an etch needs an `ETCH` or `SCRIBE` layer.
- The file's DTD may parse, because older Illustrator files declare namespaces in one, but external fetches are off and entity expansion is capped.
- An element's `<title>` (not the root's) is kept in `CadImportResult.Labels` as a name for the region its geometry covers. Labels never change geometry; they name the parts when the CAD Converter [separates a file](separate-parts.md). A group with no title but exactly one visible `<text>` among its direct children takes that text as its label instead, so Boxes.py sheets (each piece a group holding its name, such as "Wall 1") name their parts. Layer groups (`data-layer` or an Inkscape layer) never do, since their text is a note, not a name. The text is still not imported as geometry, but it is not reported as skipped.
- Each `line` on a `BEND` layer is a bend, as a center line on a DXF's `BEND` layer is (or on its layer 0, where one-layer exporters mark bends only by a `CENTER`-type linetype; such a line imports only as the bend, never also as cut geometry; one with no bend note that lies on a solid line of layer 0 is a sketch traced over the outline and is neither, and so is a center-type arc on a solid arc there; a linetype named in mixed case, such as the `SLD-Center` of SolidWorks drawings, also draws the centerlines of holes and views, so on layer 0 it marks a bend only beside a bend note that gives the angle; a bend line drawn twice is one bend); nothing else there is read. Its `data-bend-direction` (`up` or `down`), `data-bend-angle` (degrees), `data-bend-radius` (scaled like the line) and `data-bend-note` fill in the bend when present. `CadImportOptions.DetectBends` false ignores them; the detector choice does not apply.

## What export writes

`ExportProgram`, `ExportPlate` and `ExportEntities` write one `<g data-layer>` per layer; the `ExportEntities` overload that takes bends adds a `BEND` group with each bend's `line` and `data-bend-*` attributes, plus its note as text for people. `width` and `height` are in the given units and match the `viewBox`, so one user unit is one drawing unit and the file needs no scale prompt. Arcs stay `A` commands. The plate outline and edge spacing go on `PLATE`. Plate export leaves out the rapids DXF draws between parts. MCP's `export_plate` and `export_drawing` write the same files (`export_plate` takes `forLaserSoftware` for the laser-software SVG below).

### For laser software

`SvgExportOptions.LaserSoftware` writes a file to cut from directly in hobby laser software such as LightBurn, which makes one cut layer per stroke color and ignores `data-layer`. File > **Export Plate...** and **Export All Plates...** offer it as **SVG for laser software, e.g. LightBurn (*.svg)**. In the Avalonia app only **Export All Plates...** offers it: its **Export Plate...** picker chooses a format by extension, and `.svg` stays the plain export.

- `CutAndMarksOnly` leaves out what is never cut: `PLATE`, `RAPID`, `DISPLAY`, `DISPLAY PERIMETER` and `TAB`.
- `LaserLayerColors` strokes from LightBurn's palette: `CUT` with its leads and `COMMON LINE` C00 black, `SCRIBE` C01 blue, `BREAK` C02 red, and any other layer the next color from C03 in order of first appearance.

Units and arcs are written as in the default export, so the file still needs no scale prompt. The palette values are not yet checked against a LightBurn install.

## CAD Converter export

**Export...** writes the current drawing with `CadExporter`: DXF R14 to 2018, DWG 2004 to 2018 or SVG. Entities keep their layers. Bends go on `BEND` as `CENTER` lines with an MText note such as `UP 90° R 0.06`, the form `SolidWorksBendDetector` reads, so importing the file again gives back the same bends; a line picked as a bend is written only as that bend. Etch marks go on `ETCH`; import keeps them, except the bends' own dashes, which it drops and makes again from the bends. Files before 2007 write non-ASCII note characters as `\U+XXXX` escapes. ACadSharp cannot write DWG 2007, and its DWG R14 and 2000 output loses entities and layers, so those are not offered.

The CAD Converter writes the drawing's source entities, and `Drawing.Bends` are stored in that same source frame, so its export needs no mapping.

## Exporting a drawing's program with its bends

A drawing's program is not in the source frame. `CadImporter.BuildDrawing` moves it so the first pierce is at the origin and keeps that move in `Source.Offset`, and a program may also be turned (`Program.Rotation`, about the origin). The bends stay in the source frame. Writing `ConvertProgram.ToGeometry(drawing.Program)` beside `drawing.Bends` therefore puts every bend line off the part by the offset (and the turn).

- `CadExporter.ExportDrawing(path, drawing, units, version, options)` writes the program geometry with its bends mapped into the program's frame, to DXF, DWG or SVG by extension as `Export` does. Rapids are never written. Etch marks are written on `SCRIBE` unless `DrawingExportOptions.IncludeMarks` is off (for a file whose part numbers or bend letters should not be seen). `CadExporter.DrawingGeometry` returns the same entities and bends without writing them.
- `Drawing.ToProgramFrame(point)` and `Drawing.BendsInProgramFrame()` are the one implementation of the mapping: subtract `Source.Offset`, then turn by the program's rotation (`turned: false` leaves the turn off). `BendLabels` places and lays out its bend letters with them. They return copies; the drawing's bends are never changed.
- `CadExporter.Export(path, entities, bends, ...)` takes the two separately, and they must be in the same frame: source entities with `Drawing.Bends`, or program geometry with `BendsInProgramFrame()`.

`DrawingExportTests` exports drawings with an offset and turned 0°, 90° and 33° to each format, reads them back with `CadImporter`, and checks that every bend line ends on the cut outline where the source has it.
