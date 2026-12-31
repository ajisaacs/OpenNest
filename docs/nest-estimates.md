# Nest estimates

A nest's cost estimate is built from pure Core pieces that take plain inputs (a plate, a finished
`CutSimulation`, `CutParameters`, `CostRates`); they never read machine, material or shop-rate
configuration, which the desktop layer resolves into those inputs. This page holds the rules each
piece follows. Minimum charges, adjustments and quotes are not here: a separate quoting system
owns them.

## Per-part time (`OpenNest.Estimating.PlateTimeBreakdown`)

`PlateTimeBreakdown.From(simulation, plate)` splits one copy of a plate's time over its parts for
costing. The simulation must come from that plate (same part count, or `ArgumentException`). It
is summed by Calculate Cut Time's own analysis ([time breakdown](cut-time-estimates.md#time-breakdown)),
kept as `Analysis` (a `PlateCutTime`: cut-offs as their own parts, common lines with the part
that cuts them, nothing spread); the simulation itself is read only to split common lines and is
not kept. The spreading below happens here, in the costing layer, never in `CutTimeAnalysis`.
`Quantity` is the plate's when it was timed.

- **Own time.** Each part's `PartTime.Own` is a copy of its `PartCutTime.Time` (`CutTimeTotals`):
  outside and hole cutting, leads, pierces (with a count), etch, travel and head-raised travel,
  with their distances. `Cut` (outside, holes and leads), `Pierce`, `Etch` and `Travel` (both
  kinds) read from it. Travel into a part is the part's; the first part carries the rapid from
  the origin.
- **Etch** is whatever the simulation timed: with `CutParameters.SkipScribe` the etch-only
  contours are not in the simulation, so `Etch` is zero. An estimate times them
  (`SkipScribe = false`) because they cost machine time; Calculate Cut Time skips them by default.
- **Cut-offs** get no line. Their time (cuts, pierces and travel) is reported as `CutOffs`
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
  `CommonLine` cut on it, both within the group's gap tolerance (`CommonLineGroup.Tolerances`). The overlapping fraction
  of the step's duration and length is shared, and half of it (whole ticks, the odd tick staying)
  moves from the cutting part's outside cut (or hole cut, for a step the simulation marks as a
  hole) to its partner's; `Analysis` keeps the time where the program cuts it. Two copies of one drawing are two parts and split the
  same way. On a plate that cuts its lines twice each member cuts its own edge, so the halves
  swap and roughly cancel. Pierces and leads stay with the part that makes them. Only derived
  spans are split: pocket and notch edges the owner cuts as its holes stay the owner's, and a
  step only partly on a span shares only that part.
- **Quantity.** Every time is per copy. `Quantity` is the plate's; `TotalForQuantity` and
  `PartTotalForQuantity(part)` multiply by it.
- **Invariant.** The parts' totals sum exactly (in ticks) to `Total` = `Analysis.PerSheet.Total`
  (the simulation's `TotalTime` plus `Clamps`), and `Total × Quantity` equals
  `Timing.CalculateTime(plate, parameters)` and Calculate Cut Time's total for the same
  parameters.

## Material share (`OpenNest.Estimating.PlateMaterialShare`)

`PlateMaterialShare.From(plate)` splits a sheet over its non-cut-off parts: each part's `Share`
is its `Drawing.Area` over the sum of those parts' areas, so scrap is carried in proportion.
Shares sum to 1 and are per copy (`Quantity` is the plate's). Cut-offs get none. An empty plate
has no shares; when the areas sum to zero the sheet is split equally. `Utilization` is
`Plate.Utilization()`, which the nest report shows the same way.

`Drawing.Area` is the outer shape minus every other shape, so it undercounts a drawing with
several separate bodies or islands inside holes. Utilization reads it the same way.

## Money

### Rates (`OpenNest.Data.ShopRates`)

The shop's rates are a [shared setting](shared-settings.md) (`shop-rates`, key `default`; in
File mode `%APPDATA%\OpenNest\shop-rates.json`). Values are the shop's own: never commit real
ones; tests and docs use made-up rates.

```json
{
  "version": 1,
  "machines": { "Laser 1": { "hourlyRate": 100, "packingPerPound": 0 },
                "Laser 2": { "hourlyRate": 150, "setupMinutes": 20 } },
  "materials": [ { "name": "Mild Steel", "grade": "", "pricePerPound": 0.5 } ],
  "materialMarkup": 1.25,
  "laborRate": 40,
  "setupMinutes": 12,
  "remnantCredit": { "enabled": false, "salvageRate": 0.5, "minimumDimension": 12 },
  "handling": { "loadMinutesPerSheet": 3, "onePersonMinutes": 0.25, "twoPeopleMinutes": 1.5, "craneMinutes": 5,
                "twoPeoplePounds": 50, "cranePounds": 150, "flimsyRatio": 400 }
}
```

- `machines` is keyed by machine name (matched ignoring case and repeated spaces); an hourly
  rate of zero means none. Machine money is the estimated time at that rate: there is no
  efficiency factor. An `efficiency` saved by older versions (which divided the time by it) is
  kept in `MachineRate.Unknown` on load and save but never applied, so a shop's old rate is not
  lost before anyone folds it in. While a machine's rate holds one that older versions applied
  (`MachineRate.StoredEfficiency`: finite, above zero and not 1), the estimate warns
  ("Shop rates for 'Laser 1' still hold efficiency 0.8, which estimates no longer apply; fold it
  into the hourly rate (100 / 0.8 = 125).", `NestEstimator.EfficiencyWarning`) without
  touching `IsComplete`, and Shop Rates shows the same notice with **Fold into hourly rate**.
  Folding is close to, not exactly, the old money: older versions divided only the cutting time
  by efficiency, while the folded rate also prices setup and idle, so those come out higher.
- `machines.<name>.packingPerPound` (default 0, off): money per pound of finished parts for
  packing them to ship (skidding and wrapping), for a machine that stands for an outside laser
  shop whose quotes include it. A negative or non-finite value reads as 0. Older versions keep
  it as an unknown field and write it back.
- `machines.<name>.setupMinutes` (optional): setup minutes per program on that machine,
  overriding the shop-wide `setupMinutes`, for machines whose setup differs (a CO2 with a manual
  lens and nozzle change against a fiber that sets up in minutes). Missing, negative or
  non-finite means "use the shop-wide value"; zero is a real override (no setup on that
  machine). It is written only when set; older versions keep it as an unknown field.
- `weightUnit` (`"kg"`, written only for kilograms; any other text is pounds): the unit the shop
  types and reads weights in. It changes only what the Shop Rates dialog and estimates show: every
  stored price, packing rate and weight limit stays in pounds, so workstations on an older version,
  which keep the field without reading it, still calculate the same money.
- `materials`: a price per pound per material and grade; an empty grade prices every grade of
  that material without its own (`FindMaterialPrice`).
- `materialMarkup` (default 1) multiplies material money. `laborRate` pays for `handling`; zero
  means labor is not charged separately (handling money is zero, not unknown), for shops whose
  hourly rates already pay the operators. `ShopRates.LaborRate` is a plain number, so a missing
  or negative `laborRate` reads as zero too: "not set" and zero are the same. The estimate charges `setupMinutes` once per nest, even when the nest posts as a program for each sheet.
- `handling` (every field zero by default): minutes to load one sheet and to unload one part
  by each class, and the limits that pick the class: `twoPeoplePounds` and `cranePounds` (part
  weight) and `flimsyRatio` (long side ÷ thickness); zero turns a limit off. The Shop Rates
  dialog refuses a crane weight not above a set two-people weight. Older versions keep the
  whole `handling` object as an unknown field.
- `remnantCredit` (off by default): `salvageRate` (0 to 1) and `minimumDimension` (inches,
  converted for millimeter nests).
- Reading never throws: a missing or unreadable document is no rates, and so is a field of the
  wrong JSON type (a rate written as text), which makes the whole document unreadable; a number
  out of range is dropped on its own (a negative rate reads as unset, a markup not above zero as 1).
  Unknown fields are kept on save. Desktop code reads and saves them through
  `MachineSettingsSource.LoadShopRates`/`SaveShopRates`; `SharedSettingsSource.ShopRatesSource()`
  says where they save and whether that is read-only.

### Sheet cost (`OpenNest.Estimating.SheetCost`)

One sheet's cost comes from the first of (`SheetCostBasis`):

1. `PlateCost`: the plate's own `Plate.Cost` (zero is a customer-supplied sheet);
2. `NestDefault`: the nest's `PlateDefaults.Cost`, only for a plate of the default size either way
   round (within 0.01 in), since a per-sheet price does not fit another size;
3. `Weight`: sheet area (`Plate.Area()`, inside an outline) × nest thickness × density × the
   material's price per pound. Density is the nest material's own, else the machine catalogs'
   for its name and grade (`MaterialDensityLookup`, the nest report's sheet weight); it is pounds
   per cubic inch, so a millimeter volume is converted to cubic inches first;
4. `None`: no money for the plate's material, only its area shares, and a warning.

The nest's stock-option prices (`plateOptions[].cost`) are not used: they are Auto Nest
scores in caller-consistent units, not necessarily money.

### Charge full sheet and stocked sheets

A sheet charged in full gives its parts its whole cost, with no remnant credit: its drop is not
reusable stock (a custom-ordered oversize sheet or a grade the shop does not stock).
`Plate.ChargeFullSheet` decides when set; when null (automatic, `NestEstimator.ChargesFullSheet`)
it is on only when `NestEstimator.IsStockedSheet` is false. A stocked sheet is judged from the
only stock list OpenNest has, the Plate Sizes the nest's machine lists for its material and
thickness (Machine Configuration):

- unknown (null, so automatic is off) without a machine or a material, or when the machine lists
  sizes for no grade of the material in that thickness;
- for a graded nest, not stocked when it lists sizes for another grade but none for the nest's
  grade (or the grade is not on file), or when the plate's size, either way round (0.01 in), is
  not one of the grade's sizes;
- for an ungraded nest, not stocked when the plate's size is not one of any grade's sizes (never
  judged by the first grade alone);
- stocked otherwise.

There is no inventory of stocked grades or sizes beyond that list, so a machine without Plate
Sizes leaves automatic off.

### Unload class (`OpenNest.Estimating.PartUnload`)

Each part comes off the sheet as `UnloadHandling.OnePerson`, `TwoPeople` or `Crane`.
`PartUnload.Classify(pounds, longSide, thickness, limits, override)` takes the drawing's
`Drawing.UnloadOverride` when set (`Overridden`); otherwise a crane above `CranePounds`, two
people above `TwoPeoplePounds` or when `longSide / thickness` is above `FlimsyRatio` (long and
flimsy, however light), else one person. A limit of zero is off; a weight equal to a limit is
not above it; an unknown weight meets no weight limit. The estimator (`NestEstimator.UnloadFor`)
weighs a part as `SheetCost.SheetPounds(Drawing.Area, nest thickness, units, density)` with the
density a sheet is weighed with, and takes the long side from the bounding box of the program's
material as drawn (marks left out, so an etched label beside the part does not lengthen it), so
the ratio is in the nest's units on both sides. Every part of a drawing unloads the same way;
a plate of the planning copy is judged by its original drawing. When weight limits are set and
a placed drawing's weight is unknown (no density or thickness), a warning names it.

### Plate money (`OpenNest.Estimating.PlateCostBreakdown`)

`PlateCostBreakdown.From(material, time, sheet, rates, chargeFullSheet, remnantArea, setupShare, unloadOf, poundsOf)` takes the
plate's `PlateMaterialShare`, its `PlateTimeBreakdown` (null when untimed), the `SheetCost`, plain
`CostRates` (`HourlyRate`, `MaterialMarkup`, `SetupMinutes`, `SalvageRate`, `LaborRate`,
`LoadMinutes`, the three unload minutes and `PackingPerPound`), the drop's area, the plate's
share of the setup, each part's unload class (null: one person) and each part's weight in pounds
(null: unknown; read only with a packing rate):

- **Remnant credit** per sheet = sheet cost × salvage rate × drop area ÷ sheet area (the formula
  of Engine's `NestJobCost.NetSheetCost`), only when the salvage rate is above zero and the sheet
  is not charged in full; zero otherwise. The estimator takes the drop from
  `PlateRemnant.Expected` (a full-span cut-off's drop, else the largest edge offcut; an outlined
  sheet has none), both sides at least the minimum dimension. Net sheet cost = cost − credit.
  The salvage rate and minimum dimension are the shop rates' `remnantCredit` settings, not the
  nest's own `SalvageRate` and `MinimumRemnantDimension` (Auto Nest's), so the credited drop can
  differ from the `expectedRemnant` a plate is saved with ([nest file format](nest-file-format.md#expected-remnants)),
  which uses the nest's minimum.
- **Material** = net sheet cost × markup × quantity, each part its area share.
- **Machine** = the plate's whole time (cut-offs and clamps included) × quantity × hourly
  rate, each part its own `PartTime.Total` the same way.
- **Setup** = setup minutes ÷ 60 × hourly rate × the plate's `setupShare` (0 to 1, default 1),
  where `NestEstimator.RatesFor` takes the setup minutes from the machine's `setupMinutes` when
  it has one, else the shop-wide value, and the hourly rate is that machine's;
  each part its area share. The estimator charges setup once per nest: the machine
  is set up once and the operator starts each next sheet (a pallet change, reloading a single table,
  or the next sheet's program), so there is one setup however many plates or copies it cuts. Each plate with parts carries its sheet area × quantity share
  of it, weighed against every plate in the nest, so estimating some plates charges only their
  share; a plate without parts carries none.
- **Handling** = loading plus unloading at the labor rate. Loading is `LoadMinutes` × quantity
  (every sheet cut), each part its area share. Unloading is each part's class minutes ×
  quantity. This is labor; the machine time it holds up is **Idle** below. Minutes of zero
  cost zero with or without a labor rate, so a shop that sets no handling keeps its totals. A labor rate of zero charges nothing for the minutes (money zero,
  totals stay numbers); the estimator says so in an informational warning ("Labor rate is 0:
  loading and unloading are not charged separately.") that does not touch `IsComplete`. Only
  minutes without a labor rate (`CostRates.LaborRate` null, which `RatesFor` gives only for a
  negative or non-finite rate) give null money and a warning. `LoadMinutes`/`UnloadMinutes`
  report the time over every copy. Handling also holds **packing** = each part's weight ×
  `PackingPerPound` × quantity (`PackingCost`, `PartCost.Packing`), zero without a packing rate.
  With one, a part whose weight is unknown makes packing, handling and the totals null, and the
  estimator warns. The estimator weighs a part as it does for its unload class
  (`PartUnload.Pounds`: drawing area × nest thickness × density).
- **Idle** = the machine's wait for handling, at the hourly rate, figured for the table of the
  nest's machine (`MachineConfig.TableType`, Tools > Machine Configuration > General > Table;
  `NestEstimate.TableType`; `MachineIdle.For` picks the model and `PlateCostBreakdown.WithIdle`
  applies it). A machine with no table type, an unknown one, or no machine at all is two-pallet,
  so its estimate is the same as before table types existed. A machine file holds `tableType`
  only once one was set (`"singleTable"`, or `"twoPallet"` after a change back, so the shared
  settings' replace guard never sees it dropped); a value this version does not know is kept
  as written.
  - **Single table** (no pallet changer, `SingleTableIdle`): nothing is handled while a sheet
    cuts, so the machine stands through every load and unload and each sheet's idle is its own
    load and unload minutes; `IdleMinutes` equals `LoadMinutes + UnloadMinutes`. Handling is
    still charged at the labor rate on top. The wait is charged to its causes as on two pallets:
    a plate's load wait to its parts by area, its unload wait by each part's unload minutes. A
    sheet's cut time does not enter, so an untimed plate's idle is exact and priced (never
    approximate, never zero); its own machine cost and total stay null. Every sheet counts,
    the first load and the last unload included.
  - **Two pallets** (shuttle, the default, `PalletIdle`): the wait at pallet changes when
    handling outlasts a cut. While sheet k cuts, the operator unloads sheet k − 1 and loads
    sheet k + 1; when that takes longer than sheet k's cut, the machine waits the difference.
    The first sheet loads before the program (setup) and the last sheet unloads after it, so
    neither makes the machine wait. Each wait is charged to the sheets that caused it, split by
    the unload and load minutes: a plate's load wait goes to its parts by area, its unload wait
    by each part's unload minutes. A sheet whose cut time is unknown (its plate could not be
    timed) counts as cutting in no time, so the handling beside it is all wait: an upper bound,
    never an understatement, that keeps the neighbors' costs known
    (`PalletSheetIdle.Approximate`), and a warning names the plates whose idle is approximate
    and may be high. The untimed plate's own machine cost and total stay null.

  On either table the estimated plates' sheets run in plate order, each plate's copies together,
  and `IdleMinutes` is over every copy. A wait without an hourly rate gives null money. No
  handling minutes means no wait. Estimating some plates (`PlateIndices`, MCP `plateIndex`) runs
  only those sheets, as if they were their own program; plates left out do not separate them.
- A part's values are over every copy, setup once; they sum to the plate's when it has parts.
  A missing sheet cost, hourly rate or time gives null money, never zero, and a null makes every
  total that includes it null.

## Entry points

### `OpenNest.Desktop.Estimating.NestEstimator`

`NestEstimator.Estimate(nest, options, token)` times and prices a nest per plate and per drawing.
It runs on the caller's thread and never changes the nest.

- **Parameters** (`CutParametersFor`): `options.CutParameters` (in the nest's units, or
  `CutParameters.Default`'s values in them), with the machine's acceleration, head raise time, its rapid speed
  when it sets one (`CutTimeEntry.Rapid`) and its process rates for the nest's thickness (`CutTimeProcess`), and `SkipScribe = false`. Without a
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
  instances × plate quantity, `Time` (the parts' `Own` times by kind, summed over every copy),
  the cut-off and clamp shares, per-piece values, and sheet-equivalents (Σ share × plate quantity). Unplaced = required minus the copies
  on every plate of the nest, so a plate filter does not hide them; drawings with unplaced
  copies are listed even when no estimated plate holds them.
- **Money**: `options.ShopRates`, else the stored rates read only (`NestEstimator.LoadShopRates`:
  the server's in Database mode, the last copy read while offline, else this PC's file; never
  created). That fallback reads storage.json and the server afresh on each call, so front ends
  that estimate repeatedly pass rates from their own `MachineSettingsSource`. `RatesFor` resolves the `CostRates` for the nest (`options.Machine`'s name, else the
  nest's saved machine name), `SheetCostFor` each plate's sheet cost (catalog densities from
  `options.Materials`), `ChargesFullSheet` its choice, and each `PlateEstimate.Cost` is its
  `PlateCostBreakdown`. `DrawingEstimate` adds `MaterialCost`, `MachineCost`, `SetupCost`,
  `TotalCost` and their per-piece values (null for a drawing no estimated plate holds);
  `NestEstimate` adds `Rates`, `UnloadLimits`, `SheetsCost`, `RemnantCredit`, `MaterialCost`,
  `MaterialMarkupCost` (what the markup adds to the net sheets cost), `MachineCost`,
  `SetupCost`, `LoadMinutes`, `UnloadMinutes`, `HandlingTime`, `LoadCost`, `UnloadCost`,
  `HandlingCost`, `IdleMinutes`, `IdleTime`, `IdleCost` and `TotalCost` (material, machine,
  setup, handling and idle). `DrawingEstimate` also carries its `Unload` (`PartUnload`),
  `LoadCost`, `UnloadCost`, `HandlingCost`, `HandlingCostPerPiece`, `IdleCost` and
  `IdleCostPerPiece`. Warnings name a machine without an hourly rate, plates without a
  sheet cost, handling minutes without a usable labor rate or at a labor rate of zero, plates whose idle is approximate beside an
  untimed plate, drawings whose weight is unknown while
  weight limits are set, and unreadable stored rates.
- **Totals** sum the timed plates over their quantities. `Breakdown` sums each timed plate's
  `Analysis.Total`: the same `CutTimeTotals` Calculate Cut Time shows, so its total and every
  kind match the timing window for the same nest and parameters. The drawings' totals sum to them
  exactly unless a plate holds only cut-offs. `IsPlanned` is false when any plate is
  `Unplanned` (timed without leads, so low); `IsComplete` is false with any unplaced copy,
  `Unplanned` plate or untimed plate, so a quote can gate on it. Warnings name unplanned
  plates, unplaced parts, untimed plates and drawings with no area.

### WinForms: Nest > Cost Estimate, Tools > Shop Rates, plate costs

- **Cost Estimate** (`CostEstimateForm`) captures a `NestSnapshot` of the open nest on the UI
  thread and runs `NestEstimator.Estimate` on the restored copy with `Task.Run` (Cancel stops
  it), so the open nest is never read off the UI thread or changed, planning included. Options:
  this PC's saved cut-time values (`SavedCutParameters.Load`), the nest's machine, the catalogs'
  materials and the rates `MachineSettingsSource.LoadShopRates` reads (their status names
  missing or unreadable rates). What it shows comes from the toolkit-neutral
  `CostEstimateReport` (`OpenNest.Desktop.Estimating`): totals (handling and idle time and money;
  the rates line ends with ", single table" for a single-table machine, and the Idle column's
  tooltip, `IdleNote`, explains the idle for the machine's table;
  material as steps: sheets cost, the remnant credit as a negative line only while the credit is on
  and the markup as a signed line only when it is not 1, down to a **Material** subtotal, labeled
  **Material (with markup)** with a markup; the markup line is the difference of the rounded lines,
  so the shown steps always add up; each line's `CostEstimateTotalStyle` and `StartsGroup` tell a
  front end how to indent, gray and rule it), drawing rows (each time per piece split by kind in its tooltip, the unload
  class with its weight and ratio, handling split into loading and unloading, idle money) and plate rows,
  the Time tab's rows (`CutTimeReport.BreakdownRowsFor(estimate.Breakdown)`, the timing window's
  Breakdown tab), status and rates lines, warnings and the tab-separated
  copy. Unknown money is `MoneyText.Unknown` (a dash), never zero. Saving Shop Rates from it
  runs the estimate again.
- **Shop Rates** (`ShopRatesForm`, rules in `ShopRatesEdit`) lists every machine on file, then
  rated machines no longer on file; saves only rows that were rated or set a rate; refuses
  negative values, a markup not above 0, a salvage rate outside 0 to 1 and a crane weight
  not above a set two-people weight; keeps
  `ShopRates.Unknown` and each machine's `MachineRate.Unknown`; and is read-only, Save disabled, when `ShopRatesSource()` says so.
  While a machine's rate holds a stored efficiency it shows the notice under **Machines** (a
  label, hidden otherwise) with **Fold into hourly rate**, which sets each such machine's typed
  rate to rate ÷ efficiency to the cent and drops the key (`ShopRatesEdit.FoldEfficiencies`);
  nothing is saved until Save. **Weights in** picks pounds or kilograms
  (`ShopRates.WeightUnit`) and converts the prices, packing rates and limits as typed
  (`ShopRatesEdit.ConvertTo`); Save stores them in pounds.
- **Plate > Edit** edits `Plate.Cost` (blank is null; an untouched box keeps the exact value) and
  `Plate.ChargeFullSheet` (Automatic, Yes, No), showing what Automatic resolves to and the cost a
  blank box gives (`PlateCostContext.FromSavedSettings`). Those hints read the shared settings as
  last read (`SharedSettingsSource.Cached`), so opening the dialog never waits on the nest server,
  and read machines without writing any (`FindSavedMachine`, `LoadSavedMaterials`). **Nest > Edit**'s Defaults tab edits
  `PlateDefaults.Cost` (`NestInfoValues.DefaultSheetCost`, part of its undo key). Both are
  recorded by the dialogs' existing undo steps.
- **Drawing Properties** (both desktops, `DrawingProperties.Unload`) sets
  `Drawing.UnloadOverride`: Automatic (shop rates), 1 person, 2 people or Crane.

### MCP `estimate_nest`

Estimates the session's nest (the one nest every session tool works on: a loaded
nest with whatever was created on top of it) and returns JSON; it never changes the session
and never writes to the nest server. The nest's machine is found as
the desktop finds it (`MachineLookup`: the server's shared machines in Database mode, else
this PC's), but without writing: `MachineSettingsSource.FindSavedMachine` reads this PC's
machine files and, unlike the desktop, never writes the built-in machine into an empty
Machines folder. The server keeps one `SharedSettingsSource` (disposed with the host) behind
`MachineLookup` and `ShopRatesLookup`, so the shared copy is re-read only when it is more than a
couple of minutes old; each re-read refreshes this PC's cached copy
(`%APPDATA%\OpenNest\SharedSettings`), as the desktop's does. That cache is a copy of what was
read, so `estimate_nest` and `estimate_set` are still annotated read-only
([MCP annotations](mcp-nest-server-tools.md#annotations)).

The tool's description carries only what an agent needs to choose it, call it and read the
result; the pricing model above and the rules below are the contract.

Parameters: `plateIndex` (0-based; -1 for every occupied plate), `planUnplanned` (default true),
`feeds` (one optional object of base feeds, each optional: `{feedrate?, holeFeedrate?,
etchFeedrate?, rapidFeedrate?, pierceSeconds?}` in the nest's units, in/min or mm/s; else
`CutParameters.Default`; the machine's process rates for the nest's material and thickness, and
its rapid speed, win over them, and the head raise time is the machine's; etch is always timed) and
`cuttingParametersPath` for planning (omitted: each plate's saved settings, else the machine's
leads for the nest's thickness). It takes no rates: money comes from
the stored shop rates (read only; unreadable rates add a warning). Times are seconds; money is
rounded to four decimals and null where unknown. Weights and rates per weight are in pounds whatever
`shopWeightUnit` (the unit the shop reads them in, `lb` or `kg`) says:

```json
{
  "isComplete": true, "isPlanned": true, "units": "in", "tableType": "twoPallet",
  "cutParameters": { "feedrate": 80, "holeFeedrate": 80, "etchFeedrate": null, "rapidFeedrate": 300,
                     "pierceSeconds": 0.5, "headRaiseSeconds": null, "acceleration": true, "processRates": "Process rates from ..." },
  "rates": { "hourlyRate": 100, "materialMarkup": 1.25, "setupMinutes": 12, "remnantSalvageRate": 0,
             "laborRate": 40, "packingPerPound": 0, "shopWeightUnit": "lb", "loadMinutesPerSheet": 3,
             "unloadMinutes": { "onePerson": 0.25, "twoPeople": 1.5, "crane": 5 },
             "unloadLimits": { "twoPeoplePounds": 50, "cranePounds": 150, "flimsyRatio": 400 } },
  "totals": { "seconds": 0, "cut": 0, "pierce": 0, "pierceCount": 0, "etch": 0, "travel": 0,
              "cutOffs": 0, "clamps": 0,
              "breakdown": { "outsideCut": 0, "holeCut": 0, "leads": 0, "pierce": 0, "pierceCount": 0, "etch": 0,
                             "travel": 0, "headRaisedTravel": 0, "headRaiseCount": 0, "clamps": 0,
                             "accelerationLoss": 0 },
              "sheets": 2, "unplaced": 0,
              "handling": { "loadMinutes": 6, "unloadMinutes": 1 }, "idleMinutes": 0,
              "cost": { "sheets": 0, "remnantCredit": 0, "material": 0, "machine": 0, "setup": 0,
                        "load": 0, "unload": 0, "packing": 0, "handling": 0, "idle": 0, "total": 0 } },
  "drawings": [ { "name": "1001 A01 PT01", "required": 4, "nested": 4, "unplaced": 0, "sheetEquivalents": 2,
                  "unload": { "handling": "onePerson", "overridden": false, "pounds": 7.09, "lengthRatio": 40 },
                  "total": { "seconds": 0, "cut": 0, "pierce": 0, "etch": 0, "travel": 0, "cutOffShare": 0, "clampShare": 0 },
                  "pierceCount": 4,
                  "perPiece": { "seconds": 0, "cut": 0, "pierce": 0, "pierces": 1, "etch": 0, "travel": 0,
                                "cutOffShare": 0, "clampShare": 0, "sheetEquivalents": 0.5 },
                  "cost": { "material": 0, "machine": 0, "setup": 0, "load": 0, "unload": 0, "packing": 0, "handling": 0,
                            "idle": 0, "total": 0,
                            "perPiece": { "material": 0, "machine": 0, "setup": 0, "packing": 0, "handling": 0, "idle": 0,
                                          "total": 0 } } } ],
  "plates": [ { "index": 0, "quantity": 2, "plan": "plannedForEstimate", "planVerified": true, "planNote": null,
                "utilization": 0.06, "timed": true,
                "perSheet": { "seconds": 0, "cut": 0, "pierce": 0, "pierceCount": 2, "etch": 0, "travel": 0,
                              "cutOffs": 0, "clamps": 0, "breakdown": { "outsideCut": 0, "...": 0 } },
                "seconds": 0,
                "cost": { "sheetCost": 0, "basis": "weight", "chargeFullSheet": false, "remnantCredit": 0,
                          "netSheetCost": 0, "material": 0, "machine": 0, "setup": 0, "loadMinutes": 0,
                          "unloadMinutes": 0, "load": 0, "unload": 0, "packing": 0, "handling": 0, "idleMinutes": 0, "idle": 0,
                          "total": 0 } } ],
  "warnings": []
}
```

`tableType` is the table the idle was figured for, from the nest's machine: `twoPallet` (also
with no machine, one not on file or a value this version does not know) or `singleTable`, where
`idleMinutes` equals the load and unload minutes ([Idle](#plate-money-opennestestimatingplatecostbreakdown)).
`plan` is `planned`, `plannedForEstimate`, `asSequenced` or `unplanned`; `basis` is `plateCost`,
`nestDefault`, `weight` or `none`; `unload.handling` is `onePerson`, `twoPeople` or `crane`
(`pounds` and `lengthRatio` are null when unknown). `totals.breakdown` and each plate's `perSheet.breakdown` are
the time by kind of motion as Calculate Cut Time shows it (cut-offs in their own motions, nothing
spread); `accelerationLoss` is already inside the motion times and not added to the total.

`totals`, each drawing's `total` and `cost`, and each plate's `seconds` and `cost` are over every
copy of each plate (its `quantity`), except a plate's `sheetCost`, `remnantCredit` and
`netSheetCost`, which are per sheet; `perSheet` is one copy and `perPiece` one part. `plates[].index`
is 0-based, as `inspect_plate` numbers plates, while the warnings number plates from 1.
`isComplete` is false with unplaced parts, an unplanned plate or an untimed plate, and `isPlanned`
is false with any `unplanned` plate, whose time is low because it has no leads.

## Estimating a set

`NestEstimator.EstimateSet(items, library, options, progress, token)` (`OpenNest.Desktop.Estimating`;
an overload takes items only) quotes drawings and quantities: a dry run of Make Nests that saves
nothing. It runs on the caller's thread, takes `IProgress<SetEstimateProgress>` (each nested
group's `Nesting`, then `Estimating`; `GroupIndex` and `GroupCount` count every group, refused ones
included, though those report nothing) and a cancellation token, and needs no WinForms, MCP or
nest server.

**It always nests each group fresh.** The desktop's Make Nests by default merges a group into the
newest Draft nest of the same material and re-nests the combined demand (`ReleasePanel.TargetOf`);
`EstimateSet` never merges, so its sheet counts can differ from what Make Nests would give for the
same set when such a Draft exists.

- **Items** (`SetEstimateItem`: a `Drawing` and a quantity), drawings outside the library such as
  session drawings. Each item's group values (material, grade, thickness, units, cut type) are the
  ones set on it, else the drawing's library link, else its own material (thickness: none; units:
  inches; cut type: laser). A drawing listed twice, a cut-off or a quantity outside 1 to
  `SetReleaseRules.MaxDrawingQuantity` throws `ArgumentException` naming the drawing.
- **Library** (`SetEstimateLibrary`): `Sets` (`SetReleasePlanLine`, sets read from the server and
  their kits), `Drawings` (`SetReleaseDrawingLine`, library drawings on their own), `IncludeArchived`
  and `Packages` (each library drawing's geometry by id). They go to `SetReleasePlan.Build` exactly
  as Make Nests passes them, so its limits and messages apply: at most `MaxSetLines` sets of at most
  `MaxQuantity` kits, set members at their quantity times the kits with no further cap. Items count
  with the library drawings on their own against `MaxDrawingLines`. Only the drawings of groups that
  will be nested need a package; `NestEstimator.PlanSet(items, library)` returns the plan without
  nesting, so a caller reads only those.
- **Grouping** is Make Nests' own: each item becomes a stand-in `DrawingLibraryRecord`, a drawing
  on its own, and `SetReleasePlan.Build` groups them with the library lines, so keys
  (`SetReleasePlan.GroupKey`), order, merged quantities and refusals (no material or thickness,
  two drawings with one name) are the same. A refused group is not nested: its lines are
  unplaced. Each group's `SetReleaseGroup.Warnings` (archived drawings ticked back in) and the
  archived drawings left out are in the warnings.
- **Nests.** Each group gets a throwaway nest made as File > New makes Make Nests' nests
  (`NewNestSource.CreateDefaultNest`: the nest defaults in the group's units, the defaults'
  machine with its clamps, support grid and spacing for the group's material and thickness),
  never numbered, with status Quote. The lines' drawings are copied into it through a nest
  archive, so the caller's drawings never change.
- **Stock.** `SheetSizes` (every group) or `GroupSheetSizes` (by key, winning) in the group's
  units: one size is the only sheet, several are offered together as plate-size options.
  Otherwise Make Nests' stock: the machine's Plate Sizes for the group's material and thickness
  (`MachineCuttingDefaults.ApplyPlateSizesTo`, as the desktop's Make Nests applies them), else
  the nest defaults' plate.
- **Auto Nest** is `ReleaseRenest.RunHeadlessAsync` with no MaterialLedger stock (so no stock
  codes) and `Nest.DefaultMinimumRemnantDimension`, on `EngineName`, else the engine last chosen
  on the desktop (`EngineSelection`, else engine-selection.json), as Make Nests uses; a saved engine
  that is not available falls back to Default with the desktop's warning. `TimeLimit` wraps the engine in
  `DeadlineNestingEngine` (each solve keeps the best valid layout found by then; Default and
  Irregular search for the whole limit); without it the result is Make Nests' own. A solve that
  throws (a time limit with no valid layout throws `TimeoutException`) leaves the group without
  plates and its `Error` set; a solve that keeps no layout leaves it without plates and the reason
  in `Note`. Either way the group is not nested: it has no estimate.
- **Estimate.** Each group's nest is estimated with `NestEstimator.Estimate` (planned on a copy;
  the returned nest stays unplanned) with `options.Estimate` and the group's machine, so times,
  money and warnings are those of estimating that nest. Shop rates are read once when not given,
  and the machines' materials are the density catalog when none is given. `Estimate.CutParameters`
  must be in every nested group's units, and `Estimate.CuttingParameters`, which carry no units,
  need every nested group in one unit system (leave them null for a set whose nested groups mix
  units). Refused groups do not count.
- **Settings.** `NestDefaults` and `Machines` left null are read as Make Nests reads them, without
  writing (`MachineSettingsSource.LoadSavedNestDefaults`, `LoadSavedMachines`, which never seeds
  the built-in machine; in Database mode the server's shared copies). A caller that passes
  defaults, machines, engine and shop rates reads no settings.
- **Result** (`SetEstimate`): `Groups` (`SetEstimateGroup`: key and group values, `Refusal`,
  `Error`, Auto Nest's `Note`, `Warnings`, the throwaway `Nest`, `IsNested`, its `NestEstimate`
  (null when not nested, so the group shows no time or money rather than zero), `Sheets`, and its
  lines), `Drawings` (`SetEstimateDrawing` per item, then per library drawing in the order the sets
  and drawings on their own first list it: `Item` or `LibraryItem`, `Name`, requested, placed and
  unplaced quantity, time, money and sheet-equivalents per piece, and the copy's
  `DrawingEstimate`), totals (time, sheets, unplaced, money) and warnings, each prefixed with its
  group. Time, sheets and money totals are null when any group was not nested (refused, Auto Nest
  failed or kept no layout), and money also when any group's is unknown: a partial sum would read
  as a complete price. `IsComplete` is false with any unplaced copy, any group not nested, or an
  incomplete group estimate. A caller may save a group's nest; nothing is saved by default.

### MCP `estimate_set`

Quotes session drawings by exact name (`drawings: [{drawing, quantity, material?, grade?,
thickness?, cutType?}]`, a drawing of the loaded nest or an imported one; `cutType` is `laser`,
`waterjet` or `plasma`) and, in Database mode, library `sets: [{set, quantity}]` (kits) and
`libraryDrawings: [{drawing, quantity}]` (ids or exact names, as `plan_release` takes them;
`includeArchived`, default false, leaves archived drawings out). A session drawing's group values
are the ones given, else its library link's, else its
own material, else the session nest's (material, thickness and units). Library sets and drawings
go to `SetReleasePlan` as Make Nests passes them (same limits and messages), and only the
packages of groups that will be nested are read, each copied as `LibraryDrawingInsert` copies it;
the server is only read. Also `sheetSizes` (WIDTHxLENGTH for every group),
`timeLimitSeconds`, `engine`, the `feeds` object of `estimate_nest` (in the drawings' units) and `cuttingParametersPath` (both refused
when the groups to nest mix inches and millimeters; refused groups do not count). Nest defaults and machines come from the host's `MachineSettingsSource`
without writing; money from the stored shop rates. `machine` (an id, or an exact name with case
ignored; an ambiguous name is refused with the ids) nests, times and prices every group on that
machine instead of the nest defaults' one: its Plate Sizes, leads, process rates, shop-rate
hourly rate and table type (each group's `estimate.tableType`). It replaces the machine on an in-memory copy of the nest defaults, so the stored
defaults never change. It changes neither the session nor the server:

```json
{
  "isComplete": true,
  "totals": { "seconds": 0, "sheets": 2, "unplaced": 0, "handlingSeconds": 0, "idleSeconds": 0,
              "cost": { "sheets": 0, "remnantCredit": 0, "material": 0, "machine": 0, "setup": 0, "packing": 0, "handling": 0,
                        "idle": 0, "total": 0 } },
  "drawings": [ { "name": "1001 A01 PT01", "group": "MILD STEEL|A36|0.25|Inches|Laser", "requested": 6, "placed": 6,
                  "unplaced": 0, "sheetEquivalents": 0.2,
                  "perPiece": { "seconds": 0, "cost": 0, "sheetEquivalents": 0.0333 } } ],
  "groups": [ { "key": "MILD STEEL|A36|0.25|Inches|Laser", "material": "Mild Steel", "grade": "A36", "thickness": 0.25,
                "units": "in", "cutType": "laser", "isComplete": true, "refusal": null, "error": null,
                "note": "Nested on 1 sheet, 20% used.", "nested": true, "engine": "Default", "sheets": 1, "unplaced": 0,
                "estimate": { "...": "the estimate_nest JSON of the group's nest" } } ],
  "warnings": []
}
```

A group that was refused or failed to nest has `"nested": false` and `"estimate": null`, and the
totals' `seconds`, `sheets` and `cost` values are then null.
