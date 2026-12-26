# Nesting engines

Whole-job engines implement `INestingEngine.Solve(NestJob)` and are selected by name through
`NestingEngineRegistry`. Every automatic nesting front end validates engine output the same way;
see [automatic nesting and validation](automatic-nesting.md).

## Built-in engines

Engines are named for the jobs they suit, not for how or by whom they were built. Raster is the
exception, named for its method: what it offers is a quick first plan, and speed alone does not mark
out a kind of job. The whole-job engines' code lives in
`src/OpenNest.Engine/NestingEngines/<Name>/`, their tests in
`tests/OpenNest.Engine.Tests/NestingEngines/`. Lattice, Strip and the Remnant strategies are fill
code (`src/OpenNest.Engine/Fill/`, `src/OpenNest.Engine/Strategies/`) that whole jobs run through
`src/OpenNest.Engine/Jobs/Placement/`.

| Engine | Best for | Method |
|---|---|---|
| Default | Any job; used when no engine is named | Runs Irregular, Rectangles, Circles and Raster, plus Vertical Remnant and Horizontal Remnant on a job of one part type, checks each layout with the layout check and keeps the best: valid first, then fewest unplaced parts, then lowest salvage-credited cost, then the largest compactness offcut, then the largest free strip at any size; remaining ties go to the earlier candidate in the order Irregular, Rectangles, Circles, Raster, Vertical Remnant, Horizontal Remnant |
| Rectangles | Plain and near-rectangular plates | Each part packed as the box of its material at its minimum-area rotation, using a maximal-rectangles free list, plus packings seeded with a pinwheel of one part type when it holds more than any grid or guillotine layout; the sheet that finishes the job is also squeezed into a shorter or narrower bin; stock chosen sheet by sheet by salvage-credited look-ahead cost, and the whole job also run large parts first with the small parts filling their sheets' gaps |
| Circles | Round parts: blanks, washers, flanges, gears by their tip circle | Each part packed as its minimum enclosing circle at centers tangent to two of walls, placed discs and clamp keep-outs, with hexagonal and square lattice seeds; bids only when every part is round; stock chosen as Rectangles does, plus whole-job runs preferring each stock and a tail re-plan |
| Irregular | Irregular profiles | No-fit-polygon frontier packing with gap filling, best-fit pairs and Lattice blocks, searched over six whole-job strategy variants and a tail re-plan, then rationed-block, [large-first](nesting/irregular.md#large-first-variants), [grouped](nesting/irregular.md#grouped-variants) and [banded](nesting/irregular.md#banded-variant) variants, the [thinnest sheets again](nesting/irregular.md#thin-sheets), [value correction](nesting/irregular.md#value-correction), [sheet reduction](nesting/irregular.md#sheet-reduction), a [last-sheet squeeze](nesting/irregular.md#last-sheet-squeeze) and an [interlocked last sheet](nesting/irregular.md#interlocked-last-sheet), with each new best plan's [last sheet banded](nesting/irregular.md#last-sheet-bands); under a [time limit](nesting/plans-and-time-limits.md#time-limits) a quick plan first and seeded variants until the limit (see [Irregular search order](nesting/irregular.md#irregular-search-order)) |
| Raster | A fast first plan of irregular parts | Each part rotation rasterized as a bit mask of its material grown by half the part spacing; coarse raster no-fit maps propose positions over the sheet and a grid four times finer settles each one; the job decoded greedily in 48 variants (orders, rotation sets, leftmost or frontier positions) and once offering every variant's sheet each round, stock chosen as Rectangles does, best by Default's ranking kept; in Default it runs second and ranks after Irregular, Rectangles and Circles, ahead of the remnant strategies |
| FlatBar | Flat bar: parts about as wide as the bar | Each stock read as a bar and cut in one row: the CutList packer and a best-fill search on part lengths less their self-nesting gain, then a slide-left pass that nests shaped ends and refills freed length; stock chosen bar by bar by whole-plan cost |
| Lattice, Strip, Vertical Remnant, Horizontal Remnant | Many copies of a few parts | The fixed placement strategies behind interactive fill; Lattice is the multi-phase lattice fill (linear, pairs, rectangle best-fit, remainder; rectangle best-fit also tries Rectangles' unequal-block pinwheels; the pairs phase fills the strip its grid leaves with rows of pairs when they hold more than single parts, and also tiles herringbone pairs: the part turned so a hull edge lies along a sheet axis, nested into its own row, with every other row reversed), and the remnant strategies run it ranked to keep the largest drop. In whole jobs, all four place a plate with any fixed or bounded part rotation by the rotation-aware ordered placer instead |

Each engine's plain description (`NestingEngineInfo.Description`) is shown beside its name in the
desktop engine lists. The main-window selection also picks Fill Area's strategy; a selection that
is not one of the four fill strategies (Lattice, Strip, Vertical Remnant, Horizontal Remnant) leaves
Fill Area on Lattice, and its tooltip says so.

When the job keeps parts one way (`NestJobOptions.PartOrientation`), the pipeline turns copies back
to their type's most common orientation on each sheet after the engine, wherever they fit in place;
the engines search as before. See [keeping parts one way](part-orientation.md).
Without it every engine runs as described here.

### How each engine works

| Page | Covers |
|---|---|
| [Irregular](nesting/irregular.md) | No-fit polygons, pairs, Lattice blocks, the search passes and their order |
| [Rectangles](nesting/rectangles.md) | Large parts first, squeezing the last sheet, pinwheel seeds |
| [Lattice, Strip and Remnant fills](nesting/lattice.md) | The interactive fill strategies and how they place leftovers |
| [Raster](nesting/raster.md) | The two raster grids and how a part is placed |
| [Circles](nesting/circles.md) | Tangent packing of round parts |
| [Flat bar](nesting/flat-bar.md) | One-row cut lists with nested ends |
| [Filling cutouts](nesting/filling-cutouts.md) | Parts placed inside other parts' holes, before any engine runs |
| [Plans and time limits](nesting/plans-and-time-limits.md) | Progress plans, alternatives and wall-clock limits |

### Default

On a job of one part type Default also runs Vertical Remnant and Horizontal Remnant, after Raster
and before Circles and Irregular, last in tie-break order: such jobs are often cut so the drop
beside or above the parts can be kept, and the remnant strategies leave the widest one. Their
layouts are offered like any candidate's (see [best plan so far](nesting/plans-and-time-limits.md#best-plan-so-far)), so Auto Nest
can show a right-edge and a top drop side by side. A job of more than one part type gets no result
from them. Sheets whose drops are all narrower than the minimum salvage dimension tie on cost and
compactness offcut; the larger free strip, measured the same way with no minimum, then decides.

Neither Irregular nor Rectangles wins every job, even within its own lane, so Default runs both
rather than choosing by part shape; Rectangles adds little time and is also the fallback when an
Irregular layout fails the check. Default runs Rectangles first, then Raster, then the remnant
strategies, then Circles, then Irregular, so a search stopped early already holds a valid plan, an
irregular one within seconds from Raster, and Irregular can keep searching last; it chooses only
after all have run, in the order Irregular, Rectangles, Circles, Raster, Vertical Remnant,
Horizontal Remnant, so the run order never changes the choice and Raster wins only with a strictly
better score. A candidate that throws is skipped. Default routes the whole job: engines cannot share
a sheet, so a job mixing plain and irregular parts goes to both engines whole. Circles bids only on
round jobs (see [Circles](nesting/circles.md)), so a job mixing round and other parts has Irregular,
Rectangles and Raster as its candidates; the remnant strategies take only jobs of one part type.

## Irregular stock

A stock whose `NestPlateStock.Outline` is set (see [irregular stock](irregular-stock.md)) is
filled only by Irregular: its usable material (the outline less obstacles, eroded by the largest
edge spacing) becomes the `FrontierPacker`'s `PackBoundary`, built once per stock per solve on
the stock's spacing cache, with the rectangular work area as the packer's bounds. Rectangles,
Circles and FlatBar place nothing on it (`SheetByStock` skips it, their fit tests say no), the
single-plate fill strategies skip it in the runner, and Default keeps Irregular's layout when
it is the only valid one. The layout check rejects a part outside the outline or over an
obstacle, so a plug-in that ignores the outline is caught as any other invalid layout.

## Rectangular clamp zones

Whole-job Rectangles and Irregular exclude each stock's rectangular clamp zones, expanded on all
sides by its clamp clearance (`NestPlateStock.ClampClearance`: the rail's own `Clearance`, else the
bottom edge spacing). Part spacing is not added to clamp clearance; interactive fills, pushes and
the layout check use the same clearance. The fill strategies and pushes hold parts at least the
layout check's spacing slack (0.0005) off a zone whose clearance is smaller, zero included: the
check's keep-out is then the bare zone, and its outlines, rounded to a 0.0001 grid, could put a
flush edge inside it. Default runs and validates both lanes as usual. Empty clamp collections leave
the existing packing path unchanged; clamps never become requested or placed parts.

Every `Plate`, including plates the engine builds from stock, stores clamp zones relative
to the sheet's lower-left corner; `NestPlateStock.ClampZones` carries them in the signed
placement frame of part coordinates. Code that compares a plate's zones with parts, cuts
or motions maps them through `ClampZoneFrame.ToPlacement`, which reproduces the stock's
zones exactly; reading `Plate.ClampZones` bounds directly is wrong in quadrants 2-4.

Irregular prepares static rectangle obstacles and their cached no-fit polygons once
per stock per solve, separately from the part-spacing cache. Every orientation's initial
free region excludes these obstacles, including extra orientations introduced by pairs
or Lattice blocks. Blocks still size their proposals from work-area/placed-part rectangles;
member free regions determine whether the whole proposal can actually fit around clamps.
Open notches and material between clamps remain available. Inflated synthetic rectangles
are enclosed on the existing clipping grid before NFP preparation, retaining at least one
grid interval per axis so positive sub-grid clamps cannot disappear. Existing arc/grid
safety margins, covered-hole certification and cancellation apply without relaxed tolerances.

Rectangles blocks each clamp's keep-out out of its free list. When part spacing is so
large that the spacing-adjusted block would invert, it blocks a zero-width line at the
clamp edge facing the sheet interior instead: parts on that side keep the exact clearance
and the unavoidable extra exclusion falls toward the nearer sheet edge. Keep-outs narrower
than 0.001" on either axis are judged by a tolerance-free rectangle test
(`KeepOutOverlap`) in layout validation, interactive fill and the overlap check, so they
can neither crash validation nor be called clear.

Desktop clamp editing, the stock-size resolution of a nest's clamp rail, last-resort clamp
removal and the other clamp-aware tools are described in
[automatic nesting](machine-clamps.md). Other engines and
plug-ins have not gained clamp-aware placement from this change.

## Repeating completed layouts

Rectangles and Irregular can skip repeated sheet searches after selecting one nonempty layout
whose normal sheet search has completed. The repeat count includes the first physical copy and
is limited by the scarcest requirement on that layout, remaining finite stock and the remaining
physical `MaxPlates` allowance. Parts absent from the layout keep their demand. A salvage-worthy
offcut does not prevent repetition: completion means the engine found no further supported
requested placement, not that no geometric packing exists.

Fast-forwarding applies only while exactly one stock entry remains available. Different stock
IDs count as alternatives even at identical dimensions. Irregular's forced-first-stock tail trial
still counts **all** remaining stock entries, not just that trial's restricted shortlist; it commits
the forced first sheet once when alternatives remain and resumes ordinary stock selection.
Candidates that cannot pass the existing candidate validator retain ordinary one-sheet allocation.
Cancellation never certifies a layout and is checked during physical-copy expansion.

Both engines continue automatically with residual demand in the same solve, including when a
layout's repeat count is one. There is no per-layout stop, confirmation or opt-in mode. Rectangles
retains both Global/Ordered packing modes and its priority guard. Irregular retains demand-dependent
singles, pairs and blocks, variant ordering and its existing work-budget semantics; saved work can
allow additional variants to run, so this is not a promise of historical pose equality.

Raw `NestJobResult` output remains one entry per physical sheet, with fresh placements and unique
instance indices, physical stock usage and physical progress counts. Irregular also retains each
physical copy in its working plan: its last-one-to-three-sheet improvement can return the removed
tail's finite stock, repack that demand, and replace just those copies while keeping the prefix.
Default inherits these fast paths by running the two engines; other engines and external plug-ins
keep their existing search behavior. Quantity-bearing presentation is a separate validated-pipeline
representation; repeating does not bypass whole-job validation or change cutting programs.

## Renamed engines

The registry maps names used by earlier releases (the first two shipped as plug-ins) so saved
desktop selections, scripts and API requests keep working:

| Old name | Now |
|---|---|
| `Opus55NestingEngine` | Irregular |
| `RectanglesNestingEngine` | Rectangles |
| `StockLadder` | Default |
| `Fill` | Lattice |

In v0.3.0 and earlier, `Default` was the multi-phase fill engine now named Lattice. `Default` now
names the choosing engine above, so saved selections, scripts and API requests that name it get
that engine. Fill-strategy calls (interactive fill, `PlateFillService`, console fill without
`--autonest`, MCP fill tools) still read `Default` and `Fill` as Lattice.

StockLadder, a greedy constrained-first engine kept out of the desktop list, was retired
because Default matched or beat it on every benchmark job, with and without salvage credit and
mixed sheet sizes. Every whole-job engine chooses among the offered stock sizes.

Gpt6Astra and Qwen38FlashNext are no longer shipped and have no alias. Once their DLLs are
deleted, a saved selection of either falls back to the default engine with the usual status-bar
warning; until then it runs the leftover plug-in (see [plug-ins](#plug-ins)).

## Common lines

Engines do not know about common lines. When the job's `NestJobOptions.CommonLineUsage` is on,
`NestPipeline` solves up to twice more, with each part that allows it offered as kerf-gap pairs (a
compound part): once with as many pairs as each quantity allows and once with about half the copies
paired, skipping a second trial that would pair the same counts. It expands the placed pairs into
parts plus explicit `NestJobCommonLine` groups and keeps a trial only when the level's ranking
prefers it; see [automatic placement](common-line-cutting.md#automatic-placement). Off asks the
engine exactly what it asked before. An engine or plug-in may return groups itself on
`NestJobPlateResult.CommonLines`; `NestLayoutCheck` holds members to the kerf only through that list
and only when the job allows common lines. Benchmark a level with `--common-lines <level> --kerf
<k>` against `--common-lines off`, reporting placed parts and absolute nested area.

## Solve log

To see where Default spends its time and what each part of it contributes, set
`OPENNEST_NEST_LOG` to a directory before starting any front end (desktop, console, MCP, benchmark
or server worker):

```powershell
$env:OPENNEST_NEST_LOG = "$env:TEMP\nest-log"; dotnet run -c Release --project src/OpenNest.Benchmark -- <jobs> --engines Default --parallel 1
```

Each Default solve writes `nest-<time>-<pid>-<n>.jsonl`, one event per line with `t`
(milliseconds since the solve started) and `event`, and a `.summary.txt` beside it. One Auto Nest
may solve more than once (trials by the pipeline), so it may write several. Only Default starts a
log: an engine chosen by name writes none. Utilization is part material over whole-sheet area.

| Event | What it records |
|---|---|
| `job` | Options, parts (quantity, area, size) and stocks |
| `candidate.start`, `candidate.finished`, `candidate.failed`, `candidate.noResult` | Each engine's time, validity and violations, unplaced parts, cost, per-sheet utilization |
| `default.betterPlan`, `default.chosen` | When the best plan improved; the winner, why, and its cost margin over the runner-up |
| `irregular.start`, `irregular.passStart`, `irregular.pass`, `irregular.skip` | Orientations per part type; each pass's time, work and whether it changed the plan; what was skipped and why |
| `irregular.decode` | Each whole-job decode: strategy, time, work, sheet trials, band patterns built, cost and per-sheet utilization |
| `irregular.tailReplan`, `irregular.reduceSplit`, `irregular.bandLastSheet`, `irregular.squeeze`, `irregular.interlock` | Whether each improvement attempt packed and what it saved |
| `rectangles.run`, `rectangles.chosen` | The cost-first and large-first runs |
| `raster.variant`, `raster.invalidVariant`, `raster.chosen` | All decode variants, best first |
| `circles.noBid`, `circles.run`, `circles.tailImproved` | Why Circles did not bid, or its runs |
| `solve.aborted` | Last line of a solve that was canceled or failed |

Lines are written as they happen, so a search stopped at a time limit keeps its log. The log only
observes; the variable never changes a layout. Logging adds scoring and file work, so take
benchmark timings without it.

## Changing an engine

Use the [engine benchmarking guide](performance/engine-benchmarking.md) for the command,
candidate-sheet controls, and comparison procedure.

- A change lands only when it beats the engine's current result on `OpenNest.Benchmark` for the
  jobs that engine targets, with every layout valid. Report cost, validity, unplaced parts and time.
- Placement must be deterministic: no clocks, unseeded randomness or environment variables. Budget
  work by counting it; wall time may stop work only through the cancellation token.
- Layouts must also match across platforms. Call `PortableMath` (`OpenNest.Math`) for Sin, Cos,
  Tan, Atan, Atan2, Asin and Acos in Core, Engine, IO and Data: `System.Math` calls the C runtime,
  whose last bit differs between Windows and Linux, and that bit was enough to nest the same job
  differently. `PortableMathTests.LayoutProjects_UsePortableTrigOnly` fails on a runtime call.
- Keep each engine's tests passing, including `EngineContractTests<TEngine>` (quadrants, overflow,
  priority, cancellation, stock and plate limits, determinism). Every layout in those tests is
  checked with `NestLayoutCheck`, the benchmark's validator.
- Engines may share code. Move a helper into shared Engine code when a second engine needs it,
  rather than copying it.

## Plug-ins

External engines still load from an `Engines/` folder beside the desktop, console, MCP or benchmark
executable. A plug-in implements `INestingEngine` with a public parameterless constructor and
registers under its CLR type name. A plug-in whose name matches a built-in engine, or a renamed
engine's old name, is skipped: a leftover `OpenNest.Engine.Opus55.dll` cannot shadow Irregular.
Leftover Gpt6Astra or Qwen38FlashNext DLLs still load as ordinary plug-ins until deleted.

## Cost basis and heuristic limits

`NestPlateStock.Cost` is nullable, immutable and per physical sheet. Every available stock must have
a finite positive cost, or all must omit it. Omitted costs preserve area scoring. The original
constructor and area-valued `NetSheetArea` retain their units. `NetSheetCost` applies proportional
salvage to explicit costs; geometric area still controls fit, utilization and material ordering.

Rectangles uses net cost in sheet trials and remaining-material estimates. Irregular
uses it in look-ahead, strategy comparison and equivalent-demand tail replacement.
Default compares valid equally fulfilled results by generic job score.
Fixed Lattice/Strip/remnant strategies rank priority fulfillment first, then net cost
for priced stock (gross area for legacy unpriced stock), then existing stable ties.
None guarantees globally optimal purchasing or explores every combination of patterns.

Without salvage credit, which desktop Auto Nest applies only when offering several plate sizes,
every complete layout on one stock costs the same. Default, Rectangles, Circles, Raster and
Irregular then break exact cost ties by `NestJobCost.CompactnessOffcut` (Irregular only after
preferring fewer sheets): the largest full-width or full-length edge offcut, measured as salvage
credit measures it but whatever the salvage rate. Unlike salvage credit, which gives nothing
without a positive minimum salvage dimension, the tie-break then counts any offcut; with a
minimum, only offcuts meeting it count. An outlined sheet has no offcut. Larger wins, summed over
a job's sheets. It is never part of
the cost, so it cannot outrank a cheaper layout or change a reported cost. Where offcuts tie, as
when every drop is narrower than the minimum, Default and Circles (and time-limited solves, which
rank as Default does) then take the larger free strip: the same offcut measured with no minimum.

`NestJobOptions.OffcutCut` narrows which strips count, for salvage credit and this tie-break alike:
`CutOffAxis.Horizontal` counts only the full-width strips at the bottom and top (the drop cut off
the end of a sheet), `Vertical` only the full-length ones at the sides. Unset, the largest of the
four counts. Set it when the leftover must come off one way, for example a shop that keeps only end
drops or a benchmark that scores the used length along one axis. Only benchmark manifests and code
that builds `NestJobOptions` directly can set it so far; the API, desktop, Console and MCP do not
offer it, and the desktop's expected-remnant display still shows the largest strip. Fixed strategies
keep their own no-salvage tie-break and ignore it.
