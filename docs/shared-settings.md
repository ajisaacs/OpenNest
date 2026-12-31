# Shared settings

In Database mode ([nest storage](nest-storage.md)) the nest server holds one copy of the
settings that decide what a nest gets and what a post writes, so every workstation in the
building nests and posts the same way:

| Kind | Key | What it holds | This PC's own copy |
|---|---|---|---|
| `machine` | machine id | A Tools > Machine Configuration entry: materials, grades, thicknesses, leads, kerf, lead-in rounding, tabs, pierce, cut-offs, rapid speed, head raise time, whether it cuts tread side up, motion limits, table type, post (`postProcessor`, a `post` key), plate sizes, support grid, clamps | `%APPDATA%\OpenNest\Machines\<id>.json` |
| `post` | post type name, e.g. `OpenNest.Posts.CincinnatiCIFiber.CIFiberPostProcessor` | A post's settings, as its JSON file holds them | `%APPDATA%\OpenNest\Posts\<post>.json`, else the shipped `<post>.json` beside the post DLL in `Posts\` until the first save (an update replaces the install folder, so edits are never saved there) |
| `clamps` | `default` | Legacy clamp settings, read only to copy them onto a machine once (machines now hold their clamps) | `%APPDATA%\OpenNest\clamps.json` |
| `nest-defaults` | `default` | Tools > Nest Defaults: units, sheet size, quadrant, spacing, default machine, common-line usage, part orientation | `%APPDATA%\OpenNest\defaults.json` |
| `shop-rates` | `default` | The rates [nest estimates](nest-estimates.md#money) turn into money: per machine name, the hourly rate, packing rate per pound and setup minutes; material prices per pound, material markup, labor rate, shop-wide setup minutes, remnant credit, handling (minutes to load a sheet and unload a part, and the weight and length-to-thickness limits that pick each part's unload class), and the weight unit that prices and weights are typed and shown in (pounds or kilograms; stored values are always pounds) | `%APPDATA%\OpenNest\shop-rates.json` |

File mode and the API front end use only this PC's copies. The console and MCP read the machines and a
post's settings as the desktop does, but never write or upload any: the settings are re-read before each
post, and before a [posted program is read back](posted-program-import.md), so it is read with the
settings it is posted with. A post the server holds nothing for keeps this PC's settings. When the
server's settings for a post cannot be parsed, nothing is saved, posted or read with that post. While
the server cannot be reached the last copy read is used and a `Warning:` line says so: once per run on
the console's standard error, and first in every MCP answer that posted or read a program. Both desktop
apps read these settings through `OpenNest.Desktop` (`SharedSettingsSource`, `MachineSettingsSource`); the
Avalonia app follows the storage mode in `storage.json` but does not offer uploads yet.

Shop rates are read through `MachineSettingsSource.LoadShopRates` (estimates read them only, so a
missing file is never created) and saved through `SaveShopRates`. They are the shop's own
figures: never commit real rates; tests and docs use made-up ones.

Nest defaults are saved by Tools > Nest Defaults, Tools > Save Current Plate as Defaults,
Plate > Set as Default, and Nest > Edit's Defaults tab with "Use these defaults for new nests"
checked. Without that check the tab changes only the open nest.

## Which copy is used

Each kind is read from the server once the server holds it, and from this PC's copy until
then: machines as a whole (the server's machines replace this PC's as soon as it holds
one), posts per post, clamps, nest defaults and shop rates as single documents. Saves go where the
settings were read, so editing a kind the server does not hold yet changes only this PC.

When the desktop opens in Database mode and the server lacks any of this PC's machines (all
of them, when it holds none), post settings, nest defaults or shop rates (a readable file), it lists them
and offers to upload them. The first workstation to answer Yes seeds the server; a document
the server already holds is never replaced, so later workstations only add what is missing
(a post installed on just one PC, for example). Declining keeps that PC on its own copies and
asks again at the next start.

## Freshness, offline and conflicts

The desktop keeps the last copy it read in `%APPDATA%\OpenNest\SharedSettings\<server>.json`
and re-reads the server when that copy is more than two minutes old, every time it posts
and when Tools > Machine Configuration opens. A request gives up after five seconds. Dialog
hints that must not wait on the server (Plate > Edit's sheet cost hints) read the copy as last
read, however old, through `SharedSettingsSource.Cached()`, which never contacts the server.

While the server cannot be reached, the last copy read is used (this PC's own settings when
none has been read yet), the user is told once per session, and nothing shared can be
changed: saves fail with the reason. The desktop retries the server at most once a minute.

Every document carries a revision. A save sends the revision it read; when someone else
saved first the server refuses it and the desktop takes their copy:

- Post settings: the post stops, the other workstation's settings are loaded, and posting
  again shows them. Posting without changing the settings dialog never saves a revision,
  even though the Cincinnati post records the material library the nest selected.
- Machine Configuration: the unsaved machines stay pending; reopen the window to see the
  other changes.
- Nest > Clamps and Nest > Support Bed machine defaults, nest defaults, shop rates: the save
  reports the conflict.

The window title of Tools > Machine Configuration says whether it edits the shared machines,
this PC's (not shared yet), or a read-only copy. Tools > Nest Defaults says the same beside
its buttons and disables Save while its shared copy is read-only; Tools > Shop Rates reads the
same from `SharedSettingsSource.ShopRatesSource()`.

## Server

`/api/settings` (added in schema v13) stores each document's current revision in `shared_settings`
and every revision, deletions included, in `shared_setting_revisions`, with who saved it
(the Windows user name) and when. The history has no endpoint; read it from the database to
trace or recover a change.

| Method | Path | Body | Result |
|---|---|---|---|
| GET | `/api/settings` | — | Every current document: `[{ "kind", "key", "revision", "json", "savedAt", "savedBy" }]` |
| GET | `/api/settings/{kind}/{key}` | — | The document, or 404 |
| POST | `/api/settings/{kind}/{key}` | `{ "json", "savedBy" }` | 201 created; 200 when the same JSON is stored; 409 with the stored document otherwise |
| PUT | `/api/settings/{kind}/{key}` | `{ "json", "savedBy" }`, `If-Match: "<revision>"` | The document (same JSON is a no-op); 404 when not stored; 409 with the current document when stale |
| DELETE | `/api/settings/{kind}/{key}?savedBy=` | `If-Match: "<revision>"` | 204; 404 when not stored; 409 when stale |

The server checks the key against the kind (a machine id, a post type name of letters,
digits and `._-+`, or `default`), that `json` is a JSON object of at most 512 K characters,
that a machine's JSON is a machine configuration with the key's id, and that shop rates parse
(`ShopRates.Parse`). A machine PUT that
leaves out a field the stored machine, one of its materials (by name and grade) or one of their
thicknesses (by value) holds a value for is refused with 400: it comes from an OpenNest too old
to know that setting, and saving it would erase the setting (`SharedSettingRules.GetReplaceError`).
Current builds keep the fields they do not know (`[JsonExtensionData]` on the machine
configuration classes) and write cleared settings as null, so only older builds are refused. It cannot check a
post's settings beyond that; the desktop only sends what the post serialized. Recreating a
deleted document continues its revision count. Kinds a client does not know are ignored, so
a newer server can share more.

A post takes part by implementing `IJsonConfigPostProcessor` (`SerializeConfig`,
`LoadConfig`); a configurable post without it keeps using only its own file.
