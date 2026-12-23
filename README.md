# OpenNest

A Windows desktop application that nests sheet metal parts on plates for CNC cutting. It imports DXF, DWG and SVG drawings and exports layouts as DXF, SVG or G-code.

<p>
  <a href="screenshots/screenshot-plate-view.png"><img src="screenshots/screenshot-plate-view.png" width="860" alt="OpenNest - seven drawings nested on a 60x120 plate with a ready cutting plan"></a>
</p>

## Features

- **Import / export** — import DXF, DWG (via ACadSharp) and SVG drawings and Excel BOMs, with bend-line detection, or draw built-in parametric shapes. Export plates as DXF, SVG or post-processed G-code, and single drawings from the CAD Converter as DXF, DWG or SVG with their bends. [SVG import and export](docs/svg-import-export.md).
- **Nesting** — automatic multi-plate, multi-material jobs, interlocking pair evaluation, and built-in or plug-in engines. [Choose an engine](docs/nesting-engines.md).
- **Plate operations** — manual sheet cut-offs; [plate- or nest-wide automatic scrap cut-offs](docs/automatic-scrap-cutoffs.md) that cut the skeleton into strips sized for your scrap hopper while keeping a reusable tail; oversized-part splitting (straight, weld-gap tabs or spike-groove); interactive editing; and spacing-aware pushes that can slide along or away from touching parts.
- **Visual overlap check** — View > Overlap Check highlights shared material on the active plate, including a part lying wholly inside another (cutouts are respected, so a part in a hole is not an overlap), with area shading, pair markers and hover details, and rechecks it after every layout edit. [Usage and limitations](docs/geometry/visual-overlap-check.md).
- **Cut simulator** — Plate > Simulate Cutting replays the active plate in cut order. The torch traces each cut, rapid and pierce at the feed rates, rapid rate and pierce time you set, with play/pause, scrubbing, 1×–250× speed, a click on the plate to jump to when the torch passes there, and jumps to the previous/next part (Page Up/Down) or cutout (Ctrl+Left/Right). Parts the torch has not reached stay grayed. A heat map (Heat: Now or Peak so far) estimates how heat builds up in the sheet as it is cut, cooled by air and the support slats or grid, and shows the temperature rise under the cursor; set the heat input on the Settings tab. The model is uncalibrated: use it to compare cut orders on one plate, not as real temperatures ([heat model](docs/plate-heat-map.md)). The simulator and Calculate Cut Time both use separate outside and hole feeds, can skip etch-only contours as the CI Fiber post does, and apply the acceleration and corner limits of the nest's machine from Machine Configuration (placeholder values until you enter the controller's). [Timing model](docs/cut-time-estimates.md).
  <br><a href="screenshots/screenshot-heat-map-now.png"><img src="screenshots/screenshot-heat-map-now.png" width="280" alt="Cut simulator heat map showing the temperature rise at the current moment"></a>
  <a href="screenshots/screenshot-heat-map-peak.png"><img src="screenshots/screenshot-heat-map-peak.png" width="280" alt="Cut simulator heat map showing the peak temperature rise reached so far"></a>
- **CNC output** — configurable lead-ins/outs and tabs; [support-bed checks that tab only the parts the grid or slats can't hold level](docs/support-tabs.md); contour editing; etched part-number labels with grain-based bend group letters, so parts needing the same press brake angle correction can be formed together ([label box](docs/label-box.md)); user-defined G-code variables (`$name` → machine variables from `#200`); and plug-in post-processors, with Cincinnati CL (CL-707/800/900/940/CLX), Cincinnati CI Fiber, Hypertherm Phoenix (EDGE Pro plasma, HPR260XD) and Gravograph IS included. [Pre-post verification](docs/post-verification.md) checks for overlaps, missing lead-ins, rapid crossings, parts closer than the part spacing and parts off the plate, and any warning must be acknowledged each time you post.

## Requirements

- Windows 10+ for the desktop app; the console, API, shared desktop library (`OpenNest.Desktop`) and most test projects build on Linux/macOS too. `OpenNest.Avalonia` is an early cross-platform desktop prototype, not yet a usable replacement.
- [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0) to build from source.

Prebuilt Windows downloads are on [GitHub Releases](https://github.com/ajisaacs/OpenNest/releases), or [build from source](#build-test-run) to run the latest code.

- **`OpenNest.vX.Y.Z.win-x64.zip`** — self-contained, so no separate .NET install is needed: extract the whole archive into a new folder and run `OpenNest.exe`. It does not update itself; to update, close OpenNest and extract the new release into a new folder.
- **`OpenNest-win-Setup.exe` or `OpenNest-win-Portable.zip`** — these update automatically. They download new releases in the background and restart only when you agree. Updates come from GitHub Releases or, in Database mode, from the nest server's mirror first; a feed URL you set yourself overrides both ([auto-update](docs/auto-update.md)).

## Build, Test, Run

```bash
git clone https://github.com/ajisaacs/OpenNest.git
cd OpenNest
dotnet build OpenNest.sln                                       # full solution (Windows)
dotnet test tests/OpenNest.Engine.Tests/OpenNest.Engine.Tests.csproj  # cross-platform engine tests
dotnet test tests/OpenNest.Tests/OpenNest.Tests.csproj                # core/engine/IO/API tests
dotnet test tests/OpenNest.Desktop.Tests/OpenNest.Desktop.Tests.csproj # shared desktop library tests
dotnet test tests/OpenNest.IO.Tests/OpenNest.IO.Tests.csproj           # import/export and .nest file tests
dotnet test tests/OpenNest.Server.Tests/OpenNest.Server.Tests.csproj   # nest server tests
dotnet test tests/OpenNest.FrontEnd.Tests/OpenNest.FrontEnd.Tests.csproj # console/MCP/API integration
dotnet run --project src/OpenNest/OpenNest.csproj                   # desktop app (Windows)
dotnet run --project src/OpenNest.Avalonia/OpenNest.Avalonia.csproj # cross-platform prototype
```

`OpenNest.WinForms.Tests` (desktop-assembly tests) runs on Windows only. For every push to master and every pull request that changes more than docs, CI runs it on a GitHub-hosted Windows runner, and runs `OpenNest.FrontEnd.Tests` on both Linux and Windows.

### Quick start

1. File > New.
2. Import drawings through the CAD Converter (layer and color filtering, per-entity exclude and cut/etch/display-only roles, bend detection, G-code preview), or create built-in shapes.
3. Set the plate size, material, quadrant and spacing.
4. Run Auto Nest to arrange the parts.
5. Optionally add cut-off lines and set the cut order with Plan Cutting or Sequence by Path (cut-offs are cut before the parts they cross). Then save the `.nest`, export DXF or SVG, or post-process to G-code.

Review part spacing before cutting, especially for interlocking pairs. See [pair-spacing checks and current limitations](docs/geometry/pair-spacing.md).

## Command-Line Interface

```bash
dotnet run --project src/OpenNest.Console -- part.dxf --size 60x120               # fill one plate
dotnet run --project src/OpenNest.Console -- part1.dxf part2.dxf --size 60x120 --autonest
dotnet run --project src/OpenNest.Console -- job.nest                             # re-fill a nest file
dotnet run --project src/OpenNest.Console -- job.nest --no-fill --plan-cutting --all-plates
```

| Option | What it does |
|--------|--------------|
| `--size WxL` | Set the plate size; required when the input is drawings only (no `.nest`). |
| `--autonest` | Run validated whole-job nesting; one sheet unless `--max-sheets <n>` allows more. |
| `--engine <name>` | Choose a whole-job engine with `--autonest`, or a fill strategy without it. |
| `--quantity <n>` | Limit parts placed (0 means unlimited). With `--autonest`, nest `n` of each drawing instead of its required quantity. |
| `--spacing <value>` | Override part spacing. |
| `--template <path>` | Read plate defaults from a nest file. |
| `--output <path>` | Set the output nest path. |
| `--check-overlaps` | Check the result for overlaps. |
| `--no-fill` | Keep a loaded nest as it is, for example to plan cutting or post it. |
| `--plan-cutting` | Plan and apply cutting (part order, contours, entries, lead-ins); see [cut planning](docs/cutting-planner.md#console-and-mcp). |
| `--cutting-params <path>` | Cutting settings JSON for `--plan-cutting`; otherwise the plates' saved settings are used. |
| `--post [name]` | Run a post-processor after nesting: the one named, or the one set on the nest's machine. |
| `--no-save` | Skip saving the nest. |
| `--allow-invalid` | Explicitly keep a representable invalid `--autonest` result; otherwise it is rejected. |

Run `dotnet run --project src/OpenNest.Console -- --help` for the complete options and their defaults.

## Project Structure

Production projects live in `src/` and test projects in `tests/`; `docs/` holds the developer contracts, `help/` the user guides, [`machines/`](machines/README.md) machine configurations to import and `scripts/` the build, test and release tooling.

See [src/README.md](src/README.md) for what each project does. Most test suites are cross-platform; `OpenNest.WinForms.Tests` is Windows-only.

## Nesting Engines

All nesting engines (Default, Irregular, Rectangles, Circles, Raster and FlatBar) and fill strategies are built in. Default runs Irregular, Rectangles, Circles and Raster (plus the remnant fill strategies on a job with one part type) and keeps the best valid whole-job layout. The others, and plug-ins, suit particular jobs; see [which engine to use](docs/nesting-engines.md). Desktop Auto Nest, console and MCP autonest, and the API all check results, including plug-ins' results, through the same validation pipeline. [Automatic nesting and validation](docs/automatic-nesting.md) explains how callers handle invalid results.

## File Format

`.nest` files are ZIP archives containing drawing programs, metadata, plates, and placements. Saved nests retain each part's lead-ins, lead-outs, tab gaps, and locks, plus the plate's cutting settings. Changing a drawing's geometry removes obsolete cutting paths from its parts; name, quantity, and color edits preserve them. See the [file-format reference](docs/nest-file-format.md) for compatibility and recovery behavior.

## Supported Formats

| Format | Import | Export |
|--------|--------|--------|
| DXF | Yes | Yes |
| DWG | Yes | Yes (single drawings, CAD Converter) |
| SVG | Yes | Yes |
| Excel BOM | Yes | No |
| G-code | Cincinnati CI Fiber programs only (console and MCP) | Yes (post-processors) |
| `.nest` | Yes | Yes |

SVG import reads files from design generators such as [Boxes.py](https://github.com/florianfesti/boxes), which makes around 200 laser-cut boxes, trays and drawers from a few dimensions; see [Designs from Boxes.py](help/docs/cad-converter.md#boxes-py) in the user guide.

## Keyboard Shortcuts

In the plate view:

| Key or mouse | Action |
|--------------|--------|
| Scroll wheel | Zoom in or out at the pointer |
| Middle-drag | Pan |
| `F` | Zoom to fit |
| `Ctrl+Right` / `Ctrl+Left` | Next / previous plate |
| Middle-click | Rotate the selection 90° |
| `Shift`+scroll | Rotate the selection by the rotation increment (`F6`); add `Ctrl` for a tenth of it |
| Arrow keys | Nudge the selection by the offset increment (`F5`). With **Calculated distance** ticked, move it by its own size plus part spacing, so it lands one part spacing from where it was (it always moves, even off the plate) |
| `X` or `Shift+Left` | Push the selection left until it meets a part or the plate edge |
| `Shift+X` or `Shift+Right` | Push right |
| `Y` or `Shift+Down` | Push down |
| `Shift+Y` or `Shift+Up` | Push up |
| `Ctrl+F` | While placing a part, fill the largest empty area around the pointer with it |
| `Delete` | Delete the selected parts |
| `Ctrl+Z` / `Ctrl+Y` | Undo / redo |
| `Ctrl+P` | Resize the plate to fit its parts |

## Status & License

Actively developed; core workflows run end-to-end from DXF import to G-code. Contributions welcome. MIT licensed — see [LICENSE](LICENSE).
