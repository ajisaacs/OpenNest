# Automatic nesting from the console and MCP

Both run the shared pipeline described in [automatic nesting](automatic-nesting.md).

Console and MCP load jobs plug-ins from `Engines/` beside their executable.

## Console

Console `--autonest` uses the jobs engine named by `--engine` (Default when omitted) against one physical sheet unless `--max-sheets <n>` allows more. `--stock WxL[:cost],...` offers those sizes instead of the selected plate's size, each unlimited and built from the selected plate's spacing, quadrant and clamp rail; costs are all-or-none and a cost summary is printed for valid results. The selected plate's old parts are replaced by the first layout only after acceptance, further layouts are inserted as new plates right after it (with its grain and cutting parameters), and other plates are unchanged.

Default demand is each drawing's required quantity less the copies on other plates; the selected plate's own parts do not count, because they are replaced. As on the desktop, a drawing without a required quantity is left out, and when no drawing has one the job nests one of each. If other plates already hold everything required, the run exits 2 without saving. `--quantity <n>` overrides all of this with `n` copies of each drawing, and `--drawing <name>` limits the job to that drawing.

With the default of one sheet, demand that does not fit is reported as `Unplaced:`; raise `--max-sheets` for larger jobs. A partially fulfilled, valid result may be saved; a successful placement is not a claim that all demand was met. `--check-overlaps` checks every committed plate.

`--outline <file>` (DXF, DWG or SVG) makes the target plate an irregular sheet (see [irregular stock](irregular-stock.md)): the file's largest closed contour is the sheet, other closed contours are obstacles, and the plate's size becomes the outline's bounds. It needs `--autonest` (fill strategies fill rectangles only) and is honored by the Irregular engine, or Default through it; other engines place nothing on the sheet. A DXF or DWG outline with nothing in model space is refused, naming the layout it would have been read from. A drawing input read from a paper-space layout is imported with `Warning: <file>: Read from the layout ...` on stderr; MCP's `import_drawing` adds the same text on a `Warning:` line and `set_plate_outline` refuses such an outline.

Invalid output is printed and rejected with exit code 2 without saving or posting. `--allow-invalid` explicitly accepts representable layout violations. Malformed output, more physical sheets than `--max-sheets`, and zero placements are never saved by this path. `--max-sheets` and `--stock` without `--autonest`, or with malformed values, exit 1 before solving. Unknown engines exit 1. `--autonest --keep-parts` rejects an occupied target: use the plain interactive fill path for existing obstacles instead.

## MCP

### Session tools

The MCP session holds one nest (`NestSession.Nest`), empty until a tool adds to it. `create_plate` adds a plate to that nest, which gives the plate the nest's units and support bed; its `material` sets the nest's material, which every plate shares. `import_drawing` and `create_drawing` add a drawing to it and are refused, changing nothing, when a drawing of that name is already in the session: a nest keeps one drawing per name.

`load_nest(nest)` loads a nest from a `.nest` file or from the nest server: the argument is read as a file when it ends in `.nest` or is a rooted path (a rooted `.cnc`/`.nc` path that a loaded post reads back is rebuilt from the program, read with `readWith` from `postsDir`; see [reading posted programs back](posted-program-import.md)), and otherwise as a saved nest's id or exact name (Database mode; see [MCP nest server tools](mcp-nest-server-tools.md)). Either way it replaces the whole session, including plates and drawings created in it (it reports how many it replaced), drops a pending cutting proposal and answers with the same summary after a first line naming the file or the server record. A file that cannot be read as a nest is an `Error:` and leaves the session as it was.

`save_nest`, `save_server_nest`, `post_nest` and `estimate_nest` use that nest itself, so a saved file keeps every header value of a loaded nest. `save_nest`'s `name` renames the session's nest; without it an unnamed nest is saved under the file's name, for that file only.

### Single-sheet tools

MCP `autonest_plate` requires an empty target without cut-offs. The stdio server serializes all tool calls sharing its mutable session, so another request cannot change drawings or occupy a target during a solve. A tool reports a failure as a line starting with `Error:`, and the server marks that result `isError` (see [failed calls](mcp-nest-server-tools.md#failed-calls)). `allowInvalid` defaults to false. It reports violations and makes no changes on rejection, including with an override when the output is unrepresentable or contains multiple sheets. `engine` defaults to Default, and its description lists the built-in engines with what each suits.

Fill tools (`fill_plate` and `pack_plate`) remain separate and default to the Lattice strategy. `fill_plate(plateIndex, drawingName, quantity=0, engine?, area?, remnants=false)` fills the whole plate's work area by default, only the rectangle `area` (x, y, width along Y, length along X; clipped to the work area) when given, or each empty remnant region with `remnants` (quantity then caps each remnant); giving both `area` and `remnants` is refused and changes nothing.

MCP `pack_plate` and `autonest_plate` report each requested drawing's newly placed count and remaining quantity, indexed by request; partial fulfillment is explicitly warned about. Per-sheet ratios are not enforced or required: an uneven sheet is acceptable if the remaining quantities are placed elsewhere in the nest. These two plate tools operate on a single selected plate and do not automatically finish a multi-sheet job; callers can use `autonest_job` for that.

### Drawing lists

`pack_plate`, `autonest_plate` and `autonest_job` take the drawings as `items`, an array of `{"drawing": exact session drawing name, "quantity": n}` (quantity 1 when omitted), so a name may hold a comma. In `pack_plate` and `autonest_plate` the quantity is how many to place in that call; in `autonest_job` it is the total wanted in the whole session. An empty list, an entry without a name, an unknown drawing, a drawing listed twice and an ambiguous drawing name are refused before placement. A zero-quantity pack request places zero parts for that drawing; negative quantities are rejected, and the autonest tools require positive ones.

### `autonest_job`

`autonest_job(plateIndex, items, engine?, noNewPlates=false, sheets?)` is the whole-session completion path. Each item's quantity is the total wanted in the whole session, not how many to add: copies already nested (physical plate quantity included) are subtracted and only the rest goes on newly proposed sheets.

Without `sheets`, the selected empty cutoff-free plate supplies stock size, spacing, quadrant, grain and cutting settings; other empty plates with equivalent persisted settings may be reused first, then additional matching plates are created as needed.

`noNewPlates=true` caps physical stock by the number of existing matching empty plates, not the number of grouped output layouts or their old repeat quantities. Exact repeats still attach once with their total quantity; redundant empty entries remain unchanged and are normally omitted on save. Empty entries consumed by those physical copies are reserved by their populated layout in the live MCP session and cannot be offered again or filled by another nesting tool while that owner remains populated. Clearing or removing the owner (including replacement by `load_nest`) releases only its surviving placeholders; clearing or deleting a placeholder does not release the owner's other copies or another layout's reservations. Genuinely unused entries remain available. No automatic deletion of user plates occurs. No new layout entries are created in this mode.

The request uses the independently validated `NestPipeline` and commits only when every requested quantity is met; invalid, incomplete, canceled or unknown-engine proposals leave existing plates and counts unchanged. A no-placement solver result is not proof that geometry cannot fit. `pack_plate` and `autonest_plate` remain single-sheet operations.

`autonest_job` also takes `timeLimitSeconds`: the engine runs under `DeadlineNestingEngine` and the
best valid plan it reported by then is the proposal (an engine with none by then is an error and
nothing is committed); fitting parts into other parts' cutouts takes up to half of the limit, and a job that
needs a second solve (see [time limits](nesting/plans-and-time-limits.md#time-limits)) can take longer than it; omitted, the search runs to the end. When the client asks for progress the
tool sends MCP progress notifications with the best plan so far, on every improved plan and at
least every 15 seconds.

For finite mixed-size inventory, supply `sheets` as an array, for example `{"plateIndex":0,"items":[{"drawing":"large","quantity":1},{"drawing":"small","quantity":1}],"engine":"Rectangles","sheets":[{"width":60,"length":120,"quantity":1},{"width":48,"length":96,"quantity":2}]}`. Width and length have the same units and orientation as `create_plate`.

Every row's positive integer `quantity` is the total physical sheets available for this solve, including any compatible pre-created empty plates; it is never a `Plate.Quantity` repeat multiplier or additional stock. The selected plate supplies common spacing, edge spacing, quadrant, grain and cutting settings, but is reused only if its size matches a chosen sheet. Other compatible empty sheets can be reused; occupied or cutoff-bearing sheets cannot. Only needed different-sized sheets are created.

Duplicate size pairs, nonpositive or nonfinite dimensions, unusable work areas, nonpositive quantities, an empty list and excessive total inventory are refused before solving. `sheets` cannot be combined with `noNewPlates=true`. Omit `sheets` to retain the previous single-size behavior.

Successful output reports `stock-0`, `stock-1`, etc. in input order with physical used/remaining counts, reused/created layout counts, plus committed session layout index to stock ID and per-drawing totals. Stock is request-local, not a persistent purchasing catalog. Unused empty templates may be omitted by the `.nest` writer on save.

### Deleting and inspecting plates

MCP `delete_plate(plateIndex)` removes only a sheet with no parts and no cutoff definitions, whether it was loaded or created in the session. Occupied, cutoff-bearing and invalid indices are refused without changing the session. After deletion every later index shifts down by one; check the plates with `inspect_plate` before further edits. This is session cleanup, not a data purge or a save-time option. `save_nest` lists all session plates in its response, but the `.nest` writer omits empty cutoff-free plates from the serialized file unless one carries clamp settings or clamp removals the saved defaults cannot recreate; reloading may therefore have fewer plates than the response says. There is no opt-in switch to preserve empty plates in the file.

`inspect_plate(plateIndex, includeParts=false, maxParts=50, checkOverlaps=false)` is read-only: it always returns the plate's size, spacing, utilization, drawing breakdown and remnants, then the placed parts list and the overlapping-pair report when asked for.

### Engine development harness

`test_engine` builds and runs `OpenNest.Console` in a configured, trusted checkout.
It is a developer tool, registered only in Debug builds of `OpenNest.Mcp`: a Release
build or publish does not list it. The `TestTools` class still compiles in Release so
the Windows acceptance run keeps testing its child-process handling.
`nestFile` is required; there is no machine-specific sample default. Drawing,
plate and output arguments are unchanged. The response is the console's stdout, then
its stderr under `=== Errors ===`; a nonzero exit adds `Error: process exited with code N`
and a harness failure answers `Error: running test harness: ...`, so both are marked as
failed calls. Relative nest/output paths resolve from the MCP
server's working directory, before launching the checkout's console.

The existing .NET host configuration accepts:

- `EngineHarness:SourceRoot`: required absolute checkout path containing
  `src/OpenNest.Console/OpenNest.Console.csproj`.
- `EngineHarness:DotnetPath`: optional existing absolute executable path;
  defaults to the dotnet host in the active .NET installation, never a PATH search.
- `EngineHarness:TimeoutSeconds`: positive integer, default **120**, maximum
  2147483. The single deadline covers build/run, process exit and both concurrent
  output drains. MCP request cancellation uses the same bounded path.

For environment variables, use `EngineHarness__SourceRoot`,
`EngineHarness__DotnetPath` and `EngineHarness__TimeoutSeconds`. These are
server/operator settings, not caller-supplied executable or checkout overrides.

Timeout/cancellation returns a clear error, kills the owned live process tree,
waits up to five additional seconds for direct-process cleanup, and closes local
pipe readers. Cleanup failures are reported. A descendant already detached when
its parent exits cannot reliably be found by `Process.Kill(entireProcessTree)`;
it may remain alive, but inherited pipe writers cannot hold the tool open.
The harness does not scan for or kill unrelated processes. Windows process-tree
semantics still need Windows runtime acceptance; the private process regressions
also execute on Linux without customer nest files.
