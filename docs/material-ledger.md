# Stock from MaterialLedger

Auto Nest can offer the sheets and drops that MaterialLedger reports as free for the
nest's material. The ledger is optional: with no URL set, or the ledger unreachable,
Auto Nest, save and post work exactly as before. OpenNest only reads from the ledger.
The stock it loads is a snapshot taken at nesting time and reserves nothing. ML's hold
batch stays the only authority, and another programmer can hold the same drop first.

Make Nests in the drawing sets window (with **Nest after release** ticked) uses the same
stock without the dialog: each released group nests on its free ledger stock first,
substitutes included, then on the plate sizes the nest's machine lists for its material and
thickness (or, when it lists none, the Nest Defaults sheet and the nest's plate-size options). See
[Make Nests](nest-storage.md#make-nests-the-release-panel-desktop) for the details.

**Setup (per PC).** Tools > Options > MaterialLedger takes the ledger URL and the API
key for ML's `Api:Keys:OpenNest`. They are stored in `%APPDATA%\OpenNest\material-ledger.json`,
with the key encrypted by DPAPI for the current Windows user. The key never goes in
`defaults.json` or a nest file. **Test** makes the same request with a material no
mapping names, so it reports the connection as working when ML answers `mapped: false`.

**Request.** **Load from ledger** below Auto Nest's sheet sizes calls
`GET {url}/api/stock/opennest?material=&grade=&thicknessIn=` with the `X-Api-Key`
header and a 5 s timeout. The request sends the nest's `Material.Name`, its `Material.Grade`
and the thickness converted to inches (rounded to 4 places). ML resolves its own
OpenNest material mapping, and OpenNest keeps no copy of it. OpenNest's grade is a shop
condition such as HR or P&O; ML's acceptance rule for the material and grade decides which
catalog grades and finishes may fill it, ranked by preference. Rank 0 is an exact mapping
override and rank 1 the rule's first entry. The best rule rank ML matched at the nest's
thickness is the preferred material, and higher ranks are substitutes, which only ever
upgrade (P&O may fill HR, never the reverse). A rule that lists sheet grades first can
match only its plate entries at plate thickness: there A36 at rank 3 is preferred and
A572 at rank 4 the substitute, as ML labels them. Specs carry `rank`, `materialFamily`,
`grade` and `finish`; items carry `rank` and arrive in rank, location code, item code order.
An older ledger that sends none of these still loads: its stock counts as rank 1, unlabeled.
The button is enabled when
the ledger is configured and the nest has a material and a thickness. The request runs
while the dialog stays usable, and closing the dialog cancels it. The client
(`src/OpenNest.Data/MaterialLedger/`) returns `NotConfigured`, `Unreachable(reason)`,
`Unauthorized` (401/403), `Unmapped` (`mapped: false`) or `Ok` and never throws for these
failures. Unknown `kind`/`shape` strings still deserialize.

**Rows.** `LedgerStockMapper` turns the items into stock rows. Ledger sizes are inches
with the short side first, and become `Size(short, long)` in nest units:

| Ledger item | Stock row |
|---|---|
| `FullSheetBundle` / `FullSheet`, free quantity N | one row, quantity N |
| `Drop` | drops of identical usable size (3-place inches) and the same spec share one row; quantity is the count |
| `IrregularConservativeRectangle` | its conservative rectangle, kept apart and marked "irregular" |
| `Unknown` or an unrecognized shape | skipped and counted in the summary |
| no part to nest fits in either orientation | skipped and counted in the summary |

Rows run in rank order. Within a rank, and within each row's item codes (one per sheet),
the ledger's own order is kept, so item assignment takes the preferred, first-listed items
first. Each row also keeps its locations for the tooltip, its rank and a label from its
spec's grade and finish (for example "A1011 P&O"). The engine sees only ordinary
`NestPlateStock` rows with ids `ledger:{n}` and finite quantities. It never sees item
codes or ranks, so it does not prefer low-rank stock; a stock priority would be a
separate `NestJob` input. `OpenNest.Engine` has no ledger reference.

**Grid.** A load replaces earlier ledger rows and keeps hand-typed rows. A ledger row's
Source shows its label, or "Ledger" when the ledger sends no grade or finish, with
"(irr.)" for an irregular drop. A substitute (a rank above the preferred one) reads, for example,
"A1011 P&O for HR" in amber, and its tooltip names the substitution and rank ahead of the
usual item codes and locations. Substitutes load ticked like other rows; untick **Use** to
keep them out of the run. Ledger rows' size and cost are read-only. You can lower a ledger
row's quantity (not above the free count) or untick **Use** to leave any row out.
The **Qty** column applies to every row: blank offers the size without limit, as
hand-typed rows always have, and a number is passed as `PlateOption.Quantity` to
`NestPlateStock.Quantity`. A summary line under the grid reports the load, for example
"Ledger: 3 sheet sizes, 7 drops, 2 substitute rows (2 skipped: 2 unknown shape)", or the failure. An
unmapped material clears the ledger rows. A failed request keeps them.

**Codes on other nests.** ML's free counts drop only once someone reserves a nest's sheets
there, so until then another nest's coded sheets still look free. The load therefore also
reads the codes on every other open server nest (Draft, Quote or To Be Cut, not deleted)
from [`/api/nests/stock-item-codes`](nest-storage.md#stock-item-codes-in-use), passing the
nest being edited as `exclude` so its own codes stay offered. `LedgerCodeFilter`
(`src/OpenNest.Data/MaterialLedger/`) takes each such code out of the mapped rows: every copy
leaves the row's item codes and locations, its quantity drops by the copies removed (a
bundle loses all its sheets), and a row left empty is dropped. The summary counts them, for
example "Ledger: 2 sheet sizes, 5 drops (3 on other nests)". When the codes cannot be read
(File mode, the nest server unreachable or too old) the stock loads whole and the summary
ends "(other nests not checked: reason)"; the load never waits more than 5 s on the server.
Gaps remain: a nest not yet saved on another PC, and stock taken in ML for other work, are
not seen.

**Persistence.** Ledger rows and quantities are request-local and are never written to
`Nest.PlateOptions`. After a kept result, the nest saves the hand-typed rows with their
typed costs, as before.

**Item codes.** After a kept result is committed, `LedgerStockAssignment` gives each
plate on a ledger row that row's next item codes, in nest plate order, one per sheet of
the plate's quantity (a bundle repeats its code). It reads each sheet's stock from
`NestPipelineCommit.PairWithStock`; a sheet Auto Nest solved with clamps removed takes its
base row's codes. Plates committed on hand-typed stock get none, and a discarded,
rejected or canceled result changes no codes. The plate keeps them as
`Plate.StockItemCodes` (saved in the nest, see the [nest file format](nest-file-format.md)),
and `/api/nests/{id}/sheets` reports them per plate so MaterialLedger can hold those exact
items. The plate list's tooltip shows "Stock: CODE (location)"; the location comes from
this window's ledger load and is never saved. A re-nest builds new plates, so it drops codes.

**Re-check before save and post.** Codes can be taken after Auto Nest: another nest is
coded with the same sheet, or ML holds or consumes it. Before a nest with any
`StockItemCodes` is saved to the server (Save or Save As in Database mode) or posted,
`LedgerCodeRecheck` rereads the ledger's free stock for the nest's material, grade and
thickness, the nest's own ML holds and the other open nests' codes (excluding this nest;
a Save As excludes nothing, since the original keeps its codes). `LedgerCodeCheck` reports
each code another open nest is coded with, and each code the ledger no longer has free for
this nest: an open hold of this nest counts as its own sheet, and a bundle short of the
sheets the nest cuts from it is reported with the count free. The **Ledger Stock Changed**
dialog lists them by plate and offers:

- **Save Anyway** / **Post Anyway**, enabled only once its acknowledgement box is ticked;
- **Remove Codes and Save** / **Post**, which takes every copy of those codes off the plates
  as one undoable edit ("Remove Ledger Codes") and keeps the layout; the uncoded sheets are
  matched by size in ML;
- **Cancel**, which stops this save or post.

Like [pre-post verification](post-verification.md), the dialog is fresh on every attempt and
its consent is never remembered. A PC without a ledger and a nest without a material or
thickness skip the check. When the ledger cannot be read (unreachable, key rejected, material
unmapped), the codes on other nests are still checked: one another nest has opens the dialog,
which says the ledger was not checked; with none, the status bar says so and the save or post
goes on. When only the other nests' codes cannot be read, the ledger is still checked and the
status bar says other nests were not. With neither readable nothing is checked, and the status
bar says why.

**Cost.** Ledger rows load without cost. A ledger `CostPerUnit` is per lot unit, and a
drop's is its source sheet's. While any ledger row is ticked, the run scores by area and
hand-typed costs are ignored. The summary line says so, and the saved options keep
those costs. Pro-rating drop cost by area is a possible later change. Area scoring does
not make drops preferred over full sheets; a stock priority would be a `NestJob` input
with its own benchmark.

MCP, Console and `OpenNest.Api` do not load ledger stock yet. The client, mapper and code
filter live in `OpenNest.Data`, so these front ends can use them.

The status bar shows a server nest's ledger holds and reminds you to close them out once
the nest is cut; see [MaterialLedger holds](nest-storage.md#materialledger-holds-desktop).
