# Automatic nesting pipeline

`NestPipeline.Run` is the shared whole-job boundary in `OpenNest.Engine`:

1. Snapshot caller requirements and stock into a `NestJob`.
2. Resolve the selected name through `NestingEngineRegistry` (built-ins and plug-ins use the same path).
3. Bundle parts that fit other parts' enclosed cutouts into their frames ([filling cutouts](nesting/filling-cutouts.md)); a refused or less complete bundled trial is replaced by the ordinary solve.
4. Run the engine without mutating caller drawings or plates.
   When the job's common-line level is on, solve once more with eligible parts offered as kerf-gap pairs and keep that layout only by the level's ranking ([automatic common-line placement](common-line-cutting.md#automatic-placement)).
5. Check returned placements with the independent `NestLayoutCheck` used by the benchmark (for bundles, again after expanding them to physical frames and inserts).
6. When the job keeps parts one way (`NestJobOptions.PartOrientation` `OneWay`), turn copies back where they fit, keeping the untidied layout if the tidied one fails the layout check ([keeping parts one way](part-orientation.md)).
7. Consolidate exact ordered nonempty layouts only when the entire result is valid, then bind each layout to the caller's drawing references; the caller decides whether to commit it.

`NestStockBuilder.FromTemplate` snapshots sheet options and spacing settings for multiple-sheet jobs.

`SinglePlate` offers exactly one physical sheet, regardless of the legacy plate repeat quantity, with the plate's grain marks placed by hand kept out after its clamps (the MCP `autonest_plate` and the Console's single-sheet `--autonest` use it; the Console's multiple-sheet run refuses a target holding marks, as every sheet copies its stock).

`NestPipelineCommit.ApplyToEmptyPlates` applies accepted desktop proposals to blank (`Plate.IsBlank`: no parts, no grain marks placed by hand) or new plates with the checked size, quadrant, spacing and total-copy quantity semantics. Quantity is set before parts are attached, so drawing counts multiply exactly once. It never fills occupied plates; `ApplyToStockPlates` commits a result solved on the nest's own empty plates onto exactly those plates.

Related pages: [nesting engines](nesting-engines.md), [machine edge clamps](machine-clamps.md),
[console and MCP](automatic-nesting-console-mcp.md) and [stock from MaterialLedger](material-ledger.md).

## Repeated layouts and physical sheets

Raw `NestJobResult` remains expanded: one entry per physical sheet, with physical stock usage and original instance indices. `NestPipelineResult.Raw` is not rewritten. Valid exact duplicates in the newly generated proposal become one `ProposedPlate` with positive `Quantity` (total copies, including the first; default one). Its three-field constructor/deconstruction remains supported. `PlateIndex` retains the first raw occurrence, and proposed layouts retain first-occurrence order.

Identity includes stock ID and exact stock settings plus the **ordered** requirement IDs and IEEE bits of X, Y and rotation. Instance indices do not affect grouping. Different same-name drawings, reordered parts, near-equal poses, signed zero differences, or different stock entries stay separate. No rounding, geometric equivalence or merging with existing occupied plates/cutting programs is performed. Empty sheets and all invalid-but-representable proposals stay ungrouped, preserving physical review indices; unknown requirements and nonfinite poses remain unkeepable. Drawing and bound-program freshness checks still apply to every grouped layout and its correspondence to the raw physical sheets.

Layout-entry count is not physical-sheet count: sum layout quantities for sheets, and multiply each layout's part counts, area, cutting time and costs by its quantity. `.nest` already stores `Plate.Quantity`; no file-format change is required. Exact output grouping does not itself remove engine searches.

## Desktop Auto Nest

Every engine selected in **Nest > Auto Nest** uses the pipeline. Part-First and its sorting controls are removed. Leftover space on occupied sheets is filled by the **Plates** choice below or the interactive Fill Area/remnant tools; neither is whole-job nesting.

With **Plates: New plates** (the default; the dialog always opens on it), Auto Nest starts on empty/new sheets and does not change existing populated plates.

**Plates** (`NestPlateSource`, run by `CurrentPlatesNest`) chooses which plates the run may use:

- **New plates**: the original behavior above, unchanged.
- **Current plates only**: no plate is created. First `PlateLeftoverFill` fills the free space beside the parts already on each occupied plate with the fill strategy (Options' fill strategy, as Ctrl+F fill uses): items by priority, then larger first, into the largest free rectangles, each proposal certified clear of the parts there, other new parts and the clamps.

  That order decides which parts still fit, so `LeftoverFillSearch` repeats the fill with the items in other orders: each item first, each last, then changes to the best order so far, until 60 orders in a row bring nothing better or every order was tried. Priority ranks the layouts, not the orders: a layout is better when it places more part area at the highest priority where the two differ, then on fewer plates, then with the larger free strip on the last one. The orders are the same on every run.

  The free rectangles count each part's whole bounding box as full, so what they leave unplaced then goes to a polygon pass (`LeftoverPolygonFill`): the work area less the keep-outs (clamps, grain marks and the cut-off keep-outs below) and the real outline of every part already there or just added, grown by the part spacing (their cutouts count as full), is the Irregular engine's `PackBoundary`, packed by its `FrontierPacker` as an outlined sheet is, so parts reach the notch of an L-shaped part, the room between curved edges or under a bounding box's overhang. A part whose largest inscribed disk has no room in that space is skipped before packing, so slivers between packed parts cost nothing. Each of the engine's variants packs it and is certified like the fills; the one certifying the most part area at the highest item priority where they differ is kept (ties keep the earlier variant).

  At part spacing 0, rounding can leave neighbors a hair apart. Before the final layout check,
  `SeamCloser` closes gaps up to 0.0007: it moves the new parts against each other and against the
  parts already there, which stay, so those shared edges coincide. A new part with nothing beside it
  to the left (or below) also shifts by a hair when that lets more edges meet; if that breaks a
  rule, it is tried without. If those break a rule too, the seams are closed with care: no part is
  moved past another, a clamp or another keep-out it faces, which leaves the seams beside parts in
  each other's way open. If every try breaks a rule, the parts stay as they were placed. The
  polygon pass cuts every outline to its part's exact box there (`FlushSides`), so it packs straight
  sides at most 0.0005 apart, whether the neighbor is new or already on the plate, and keeps its
  margin only on curves, slants and notches. Its parts first move on their own; if that breaks a
  rule, they move together with, or stay with, the parts their boxes interlock with.

  Gaps wider than 0.0007 stay open. Most are room the part sizes leave (a 3.88 part between a sheet
  edge and one that starts at 3.89), a part resting on a neighbor's curve, slant or notch, a part
  turned to an odd angle, or a straight edge inside a notch, where parts keep 0.0055 from the edge.
  Now and then a fill leaves a part up to a few thousandths short of a neighbor it could reach: the
  free rectangles leave some such gaps, and the polygon pass cannot slide a part into a slot exactly
  its size.

  Every proposal is then checked by `NestLayoutCheck` with the existing parts held fixed (only new parts, and their pairs with existing parts, are reported). It skips outlined plates and plates holding cut-off parts that no definition regenerates.

  On a plate with cut-offs, every line that splits off a piece (`CutOff.Separators`) must still do so after the commit (`PlateLeftoverFill.SeparatorKeepOuts`): new parts keep off a band along each such line and off each drop it frees with no part on it (the side holding no part along the line's span; of parallel lines over one span, only the outermost frees the drop, and the strips between are skeleton scrap), both reaching the larger of the part spacing and the cut-off part clearance from the line. Other cut-off lines are no obstacle: the commit regenerates the cut-offs around the new parts in their sequence places, then moves only the separating lines after the new parts (`PlateSequencing.PlaceCutOffs`); every other part and segment keeps its place. A plate repeated `Plate.Quantity` times uses that many copies of each part it receives.

  Then the remaining demand is one whole-job solve with the chosen engine on the nest's empty plates, one sheet per plate with that plate's size, outline and clamps, no salvage, committed onto exactly those plates. The untouched trailing sheet the nest keeps ready (still at the nest defaults) is not a current plate; one you resized or set up is.

  Grain marks placed by hand are kept out like clamps, held off by the clamp clearance, so no part is etched: the leftover fill treats each mark's box as one more keep-out (`InteractiveClamps.PlacementZones`), and an empty plate's stock carries them after its clamps (`DrawingJobMapper.FromPlate(..., grainMarkKeepOuts: true)`, zones named `grain-mark-n`). The commit writes only clamps back to the plate, never removes a mark's keep-out as a last-resort clamp removal, and refuses a plate whose marks changed since the proposal. The stock options do not apply.
- **Current, then new**: current plates as above, then the ordinary new-sheet request (stock options, salvage, ledger) for what remains.

New sheets never go onto an empty plate holding grain marks placed by hand (`Plate.IsBlank`): every new sheet is laid out on the template's stock, and the marks belong to that one plate, so New mode starts a fresh plate after it, as do Avalonia's `AutoNestJob` and the MCP `autonest_job` (which refuses such a plate as its template). Current plates mode, and the MCP `autonest_plate`, nest on it around the marks.

Each stage asks only for what earlier stages placed less. New sheets go onto the untouched trailing sheet or newly created plates, never onto an empty plate you set up. As in New mode, an empty plate that receives a layout is cut once: its `Plate.Quantity` is reset to 1. The progress window offers each stage's top layouts to pick from. The proposal is reviewed once, unless one stage ran and the user picked its layout (parts already on a plate show in one gray, and existing plates are titled "Plate N (existing)"), and kept in one undo record; a plate that changed in the meantime refuses the whole commit. Whole-job placements still never go onto an occupied plate. Leftover fill makes no common lines; the whole-job stages keep the dialog's choice. Nest on the server lays out new plates only and runs only built-in engines, so it is disabled unless Plates is New plates and a built-in engine is selected.

The dialog shows parts and stock side by side. **Choose from these sheet sizes** (the stock options) offers sheet sizes and salvage settings; minimum salvage size is part of that section, not a Part-First option. When enabled, its grid keeps a blank last row for adding another size (`W x L`) and cost, including after loading saved options. Unused blank rows are not offered as stock. The maximum remains 100 physical sheets per run.

Progress is owned and modal so the input drawings cannot be edited while a worker uses them. Stop or closing progress cancels and discards the whole proposal. The dialog waits for the worker to finish. **Use This Layout** (below) is the only way to end the search early with something to keep, and what it keeps is validated like any result. A plug-in that ignores the cancellation token cannot commit its late result.

Auto Nest never draws its parts on the plate view before they are kept: its result is a set of sheets, possibly of several sizes, not parts on the current plate. Ghost (preview) parts on the plate view mean only "what this plate gets if you accept now", and stay with interactive Fill and the remnant tools.

Instead the progress window shows **Top layouts**: up to three layouts as cards, the engine's best so far first. A card draws every sheet of its layout side by side at one scale, identical sheets once with their count, each captioned with size, part count, utilization and its free strip, which is also dimensioned on the sheet: the distance from the parts to the right edge when they were packed in vertical strips, or to the top for horizontal strips (the left edge or the bottom in the quadrants whose origin is on the other side; whichever strip has more area is the one shown, and an outlined sheet shows none). The card's title line totals the layout and gives the last sheet's free strip, the usable drop.

An engine reports a plan with `NestJobStage.PlanImproved` and `NestJobProgress.Plan`; `NestPipeline` adds `PlanSheets`, parts on detached drawings built from the job geometry, so nothing touches the caller's drawings or quantities. The plan is unvalidated and may be replaced. An engine may also report plans that lost to its best (`NestJobStage.PlanAlternative`); the window keeps the best layout of each family (sheet count, sheet sizes and free-strip direction) other than the best's, so the cards are real alternatives, such as the same job on one 60 x 120 sheet instead of one 48 x 144, or packed toward the left edge and toward the bottom, not near copies. Layouts beside parts already on the plates all share those plates, so there the drawing placed first also tells families apart.

Engines try the same packing on every sheet size it fits, so an arrangement (the same parts at the same poses relative to each other on every sheet, in any order) counts only on the least sheet area it was reported on: the best layout on a longer sheet is never an alternative, nor is any other layout already known on a smaller sheet, shown or not; the family's next layout takes its place. A run may then offer fewer than three. The alternatives are ordered by parts placed, then fewer sheets, less sheet area and the larger free strip.

Default, Irregular, Rectangles, Circles, Raster and the fixed-strategy engines (Lattice, Strip and the two Remnant engines, which show the sheets committed so far, growing a sheet at a time) report plans (see [nesting engines](nesting/plans-and-time-limits.md#best-plan-so-far)); FlatBar and plug-ins that report none show the strip empty until the review.

Any card can be used. Click a card to select it (the best stays selected until you do) and choose **Use This Layout**, or double-click the card: during the search this stops it; when the search finishes with more than one layout the window stays open, titled **Nesting Finished**, until a layout is used or **Discard** drops them all. A search that ends with a single layout goes straight to the review.

Make Nests runs offer the same cards: using one during the search stops it and goes on with that layout, so a good enough layout need not wait for the search to finish. A Make Nests search that finishes with more than one layout counts down 5 seconds in the status line, then uses the engine's result and goes on to the next nest; picking a card stops the countdown, so the window waits for **Use This Layout** or **Discard** (which, like Stop, stops the release).

The layout used goes through the same validation and binding as the engine's result (`NestJobProgress.AcceptPlan`), so a layout that breaks a rule shows the validation report below; last-resort clamp removal applies only to the engine's own result.

After a valid result, or an invalid one kept in the validation report, a review window shows the final sheets in the same strip with totals, the supplied-cost summary and every unplaced drawing, count and reason. **Keep** (Enter) commits the whole proposal; **Discard** (Escape) applies nothing.

Every invalid result shows the validation report before any plates are changed:

- **Discard** is the default button and the Escape action. No proposed parts or sheets are applied.
- **Keep anyway** requires an explicit click and keeps the entire representable proposal, then enables Overlap Check.
- Malformed output (unknown requirements or nonfinite poses) is not keepable. It cannot be faithfully represented as the proposed layout; no partial/truncated proposal is offered.

Overlap Check displays material overlaps, not every spacing/stock/rotation failure in the report. A layout passing validation may still be incomplete; completeness and stop reason are separate from geometric validity.

## Filler sets

`FillerSearch` finds the most sets of filler parts that fit beside the parts already on the nest's plates, where a set holds each filler's ratio (1 and 1, or 1 and 2). **Nest > Fill Remaining Space** runs it through `FillRemainingSpace` (`OpenNest.Desktop`), on every plate that holds parts or only the plate shown. **Keep** goes through `CurrentPlatesNest.ProposeFill` and `Commit` as one undo record, which also raises each filler's Required to its nested count when the fill takes it past the order. `LeftoverFillSearch` favors part area, so asked for plenty of two parts it can give one of them all the space.

- The search asks `LeftoverFillSearch` for whole sets, starting from the free area over the area of one set. It asks for fewer until a layout is accepted, using the part area a refused layout placed as the next estimate, then for more. After a request that breaks the layout rules, once a layout is found, the gap up to that request is halved until it closes, and nothing at or past the fewest sets that broke the rules is asked for again. Until one is found, which can take long when every plate breaks the rules, it asks for one set fewer at a time. On repeated plates it skips a set count that asks every plate for the same copies as one already tried. The fill is a heuristic, so two requests that fail do not end the search. One filler is asked for once, for all the free area could hold; its ratio does not change the layout, only how many sets it counts as.
- A layout is accepted when it keeps the layout rules and no filler goes past one more set, so 7 and 8 is fine at 1 and 1, and 7 and 9 never is. Most sets wins, then the most part area past them, then the first found. Every part order the leftover search tries is considered, not only the one with the most part area.
- Counts are physical copies over all plates. A plate repeated `Plate.Quantity` times takes that many of a part at once, so the extras may reach one more set per copy of the most repeated plate that has room for a filler.
- Only new copies count when a filler is also a part already placed. The plates' part and edge spacing are used as they are, and the plates are not changed. The leftover fill's rules above apply, including the plates it skips. Before searching, each plate is tried with one copy of each filler, then two, as the fill can miss with one where two go in; a plate where none goes in within the layout rules is left out. A full plate repeated many times then does not loosen the ratio, and one whose own parts overhang the edge spacing does not have every layout refused. The first request that still breaks the layout rules starts a second search without the plates that break them when filled. The first search then goes on from the second's result, keeping the layout with more sets, then with more part area past them; the two are not added up. A filler whose drawing has no area places nothing.
- **Renest with Fillers**, in the fill's review, runs `FillerRenest`: each plate's own parts and the fillers go through `NestPipeline` as one job on that plate's one sheet, asking for what is missing to one more whole set. A layout counts only when it is valid, places every part and keeps every clamp. A plate that fails is not asked again, since a solve takes minutes and in trials no larger request fitted after a miss. Parts never move to another plate. `FillerRenest.WhyNot` leaves out plates whose cut-offs, common lines, display-only parts, lead-ins (Plan Cutting's included) or switched-off drawing pins a new layout would lose. A plate the engine throws on keeps its fill, and the user is told. Stop keeps the best so far. The commit (`CurrentPlatesNest.ProposeRenest`) replaces the plate's parts and refuses a plate whose parts or sheet settings changed.
- **Room for** in the dialog is the same search with that part as the only filler, so it equals what **Fill** then places. The form runs up to four counts at once off the UI thread (one per four processor threads, never two of the same part), ticked parts first, and keeps the counts for every plate and for the plate shown apart. The counts share only the caches kept per drawing, so they come to the same numbers as one at a time. Closing the dialog cancels the running counts and waits for them, as the nest may change afterwards.

## Unplaced parts

Unplaced demand is never dropped silently. `NestPipelineResult.Unplaced` lists every requested copy the proposal leaves unplaced, by requirement (caller drawing) and `NestUnplacedReason`, counted from the returned placements rather than engine metadata:

- `NoStockFits`: the part's material bounds exceed every offered sheet's work area at each sampled legal rotation (up to 16; automatic rotation keeps its quarter turns).
- `FrameUnplaced`: the copy was reserved inside a cutout of a frame copy the engine did not place (see [filling cutouts](nesting/filling-cutouts.md)).
- `StockExhausted`, `PlateLimitReached`: from the engine's stop reason.
- `NoPlacementFound`: the engine found no position; this does not prove none exists.
- `ProposalNotKeepable`: the proposal cannot be kept, so all demand is listed.

An incomplete but valid proposal is keepable like any other; keeping it is still an explicit action. Desktop Auto Nest lists each unplaced drawing, count and reason in its review before committing (the drawing list keeps showing remaining quantities); Console `--autonest` writes `Unplaced:` lines to standard error; MCP `autonest_plate` adds `Unplaced:` lines and `autonest_job` names the reasons when it refuses an incomplete proposal; the API returns `NestResponse.Unplaced` by request part ID. This check does not replace pre-post CNC verification.

In Database mode, **Nest on the server** sends the job to the nest server's worker instead;
the progress window shows the worker's best plan so far as its one layout (alternatives
stay on the worker, and there is nothing to pick), and the review and Keep are
unchanged. Results can be reopened later from **Nest > My Server Jobs**. See [server nesting](server-nesting.md).

The selected engine is saved in `%APPDATA%\OpenNest\engine-selection.json`.
Selection is restored after plug-ins load. A saved name from an earlier release
maps to the engine that replaced it (see [nesting engines](nesting-engines.md)).
If the saved engine is unavailable, Default is selected and the status bar
reports the fallback; startup does not replace the saved missing-engine preference.

## Integration constraints

Callers must hold drawings and target state stable from snapshot through attachment. Do not append whole-job placements to an occupied target or flatten multiple returned sheets onto one plate: that would commit a layout different from the one checked. Do not trust arbitrary engine fulfillment metadata as a substitute for counting returned placements.

Interactive fills are outside this contract and still use `PlateFillService`. The benchmark invokes the same independent validator.

The pre-pipeline multi-plate orchestrator and plate-size optimizer have been removed from `OpenNest.Engine`; this is a source and binary break for external code that called them. Whole-job callers use `NestPipeline.Run` (or implement `INestingEngine` as a plug-in); multiple stock sizes and salvage credit are expressed as job stock and `NestJobOptions`.

## .NET API and saved responses

Set `NestRequest.Engine` to a registered engine name; null retains `PlacementStrategy` / legacy `Strategy` behavior. Library hosts own plug-in discovery via `NestingEngineRegistry.LoadPlugins` before calling the API. Explicit request requirement IDs are preserved in response fulfillment even when multiple requirements use the same source DXF.

The API returns a detached proposal. `ValidationStatus` is `Valid`, `Invalid`, or `Unrepresentable`, and `Violations` lists the problems. Representable invalid proposals retain their parts for caller review; unrepresentable proposals contain no sheets. Consumers must inspect validation before applying, quoting or posting the proposal. `Status` describes fulfillment, not acceptance: counts, stock usage and completeness are derived from returned placements rather than trusting plug-in summary metadata.

Response archive schema 5 adds `Unplaced`; earlier archives load it empty (not recorded). Schema 4 records grouped-layout semantics. `SheetCount` is the physical sum of `Nest.Plates[*].Quantity`; fulfillment, stock usage, utilization (part area / physical sheet area), cutting time and costs are quantity-weighted. `PlateStockMappings[*].PlateIndex` indexes the actual materialized `Nest.Plates` layout entries, so mappings may be fewer than `SheetCount`. Schema 3 and unversioned archives still load unchanged: no regrouping or metadata reinterpretation occurs. Validation status and violations remain persisted; older archives without validation metadata load with null status, which is not a successful check. Saving a proposal archive does not authorize CNC posting.

## Verification

`dotnet test tests/OpenNest.FrontEnd.Tests/OpenNest.FrontEnd.Tests.csproj` exercises Console, MCP and API rejection/override, cancellation, physical-sheet settings, response IDs and archive round-trips. It targets `net8.0` and runs on Linux, macOS and Windows. It is included in the solution; CI runs it on Linux and again in the Windows desktop test job. Desktop interaction tests remain in Windows-only `OpenNest.WinForms.Tests`.

## Stock costs

The Auto Nest sheet sizes accept a generic **per physical sheet** Cost. Enter positive
finite costs on every active row in one common unit (purchase price, area, or another
consistent scalar). All-zero rows retain legacy area scoring: zero means unspecified,
not free stock. Negative/nonfinite costs and mixed zero/positive rows are rejected
before solving. The blank add row is ignored.

MCP `autonest_job` accepts optional `cost` on each `sheets` row, alongside `width`,
`length` and positive finite `quantity`. API `NestRequestPlate.Cost` uses the same
nullable contract: omit every cost for area scoring, or supply strictly positive
finite values for every available row. Explicit zero is invalid in these requests.
Engine stock with quantity zero is unavailable and does not select the cost mode.
MCP continues to reject duplicate sizes; API/engine stock IDs keep independent inventory.

With prices, gross sheet cost is the supplied value. Salvage is still computed from
the largest qualifying material-edge offcut; net cost is
`Cost * (NetSheetArea / SheetArea)`. Set desktop salvage rate to zero for purchase-price
comparisons. Entering prices preserves the selected salvage settings. MCP and API
currently disable salvage. Without prices, scores retain their existing area units;
whole-job engines break exact cost ties by the compactness offcut (see
[cost basis](nesting-engines.md#cost-basis-and-heuristic-limits)), and fixed strategies retain
their legacy no-salvage area tie-break.

Desktop reports gross cost, estimated salvage credit and net score. MCP reports
`basis`, each stock's used physical count, supplied cost and gross subtotal, plus
gross total, estimated salvage credit and net score. API exposes these under `Costs`
(`Basis`, `Stock`, `GrossTotal`, `SalvageCredit`, `NetScore`) and persists them in
quote archives. For example, two sheets costing 25 each report gross total 50;
with salvage disabled, credit is 0 and net score is 50. `area` identifies fallback
scoring; `supplied-cost` identifies explicit prices. Totals cover the returned proposal,
not previously occupied session sheets, and exclude penalties for unplaced demand.
Invalid API proposals have no cost summary. Overflow fails instead of becoming a score.

An accepted MCP solve stores requested drawing quantities and offered stock prices;
save/reopen preserves them and existing nest metadata. Rejected/canceled proposals
change neither requirements nor options. Inventory remains request-local; saved
options are offers, not a per-sheet purchase ledger. These are cost-aware heuristics,
not global cost optimizers; validation and fulfillment remain required.
