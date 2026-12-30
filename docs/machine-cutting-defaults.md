# Machine cutting defaults

A nest's assigned machine (`Nest.Machine`, see [nest file format](nest-file-format.md))
supplies the lead-ins, lead-outs, kerf, lead-in angle rounding, tabs, pierce, cut-off settings
and spacing for the nest's material and thickness, from that machine's Tools > Machine Configuration entry (in
Database mode, the server's [shared machines](shared-settings.md) once it holds them).
`MachineCuttingDefaults` (OpenNest.Data) holds the mapping; the desktop applies it.

## Lookup

The machine's material must match the nest's material name, and its grade when the nest
has one (otherwise the first grade on file). The thickness matches within 0.001 in after
converting the nest's thickness to the machine's units, so a thickness rounded to three
decimals (PEP stores 3/16 as 0.188) finds the machine's 0.1875; the nearest one wins. With no match, or no machine on
file, nothing changes and the previous behavior applies. Lengths are converted from the
machine's units to the nest's. Edit Nest and the status bar's material label warn of a nest
whose machine has no match (`NestMaterialChoices.MachineMismatch`, amber); the dialog's one
material box lists the machine's material and grade pairs and its thickness list starts with
the machine's thicknesses for the chosen pair, while still accepting any typed value.

A thickness's **Name / Gauge** ("16 ga") is display only: the tree shows it, Edit Nest lists
the thickness under it and gives it to the nest as its thickness name (the dialog has no
name box of its own), and the Open list and nest reports show a nest
without its own name by it, before the decimal. In Machine Configuration a blank name, or one still the standard
name of the old value, follows the thickness value to its standard steel gauge or plate
fraction (`StandardThicknesses`, matched to the displayed precision); a typed name is kept.
A new thickness starts with the name of its default value. Opening Machine Configuration
names every blank thickness that matches a standard one and, when it named any, offers to
save them on close; thicknesses matching none stay blank.

## Where the Cutting Parameters dialog saves

Every setting in Plan Cutting's Cutting Parameters dialog and the Place Lead-in panel is kept on
the nest's machine thickness, where Tools > Machine Configuration shows it: leads on the Outside Cuts and Inside Cuts tabs of the thickness's cut profile, lead-in angle
rounding, tabs, [slug slicing](support-tabs.md#slug-slices), [part label etching](label-box.md#etching-the-label) (off, part number, or part number and bend groups), pierce, the [heat start limit](cutting-planner.md#heat-start-limit) and the [long-rapid safety raise](cutting-planner.md#long-rapid-safety-raise) distance (unset means 12 in) on the Tabs & Pierce tab
(`ThicknessConfig.Cutting`). So 0.25 in can
tab parts while 0.5 in tabs none, and in Database mode every workstation gets the same
settings. The dialog names what it edits above its fields ("Saved for Fiber 1 · Mild Steel A36
0.25 in") or why it edits this PC's settings instead (no machine, no material or thickness, or
a thickness the machine does not list).

Plan Cutting and Place Lead-in start from this PC's last settings (`CuttingParametersJson` in
user-settings.json), with the machine's leads and kerf laid over them, and its rounding, tabs and
pierce when the thickness sets them (a thickness whose Tabs & Pierce box is unchecked keeps this
PC's), and the machine, material, grade and thickness recorded on the parameters. A plate's own
parameters are used only when no user parameters are saved or readable, so an edit reaches nests
already planned. MCP `plan_cutting` starts from the same settings, but only when the machine has the
thickness, and a planned plate's own come first there unless `settings` is `machine`
([session setup](mcp-nest-server-tools.md#session-setup)).

The dialog saves when it is accepted and when a plan is applied, and Place Lead-in when its panel
closes after an edit. With a matching thickness the settings are written to the machine
(`MachineCuttingDefaults.WriteTo`, converted to the machine's units; inside cuts equal to the
outside ones keep following them, and kerf, cut-off, spacing and plate sizes are untouched), and
this PC's settings are left alone, so a thin job's tabs never become another job's. Matched, the
dialog offers only the leads a thickness can hold: no Line + Line, no arc sweep, no outside Clean
Hole. Without a matching thickness the settings are saved as this PC's.

When the machine cannot be saved (the nest server is offline, someone else changed the machine,
or the thickness was removed), the settings are saved as this PC's, recorded for that machine,
material, grade and thickness, and the user is told. While they are recorded for that job the
machine's settings are not laid over them, so the edit sticks on this PC; the next successful
save to the machine clears the record. Changing the settings, machine, material or thickness does
not rewrite the leads a plate was planned with: its programs and stored parameters stay until a
plan is applied.

Tools > Machine Configuration's machine menu has Copy Machine, which adds `MachineConfig.Copy`: a
deep copy of the machine as edited so far (unknown fields kept) under a new id and the first free
"<name> (copy)" / "(copy N)" name, saved with the others. Its thickness menu has Copy Tabs & Pierce To..., which copies one
thickness's Tabs & Pierce (or their absence) to the thicknesses picked, with Thinner and Thicker
shortcuts.

Each thickness holds a lead-in and lead-out for outside cuts (the Outside Cuts tab, external
contours) and, optionally, its own pair for inside cuts (the Inside Cuts tab, internal contours,
full circles included). Inside cuts use the outside pair until "Same as outside cuts" is cleared,
which starts them from a copy of it; configurations saved before the split have no inside pair
and keep applying one pair to both. Both tabs use the shared `LeadsEditor` control that the
Cutting Parameters dialog's leads use, without the fields the configuration cannot hold (an arc's sweep; a clean hole's kerf,
which comes from the thickness). Types map as follows:

| Machine type | Lead-in |
|---|---|
| None | none |
| Line | line (length, angle) |
| Arc | arc (radius; the default 180-degree half-circle sweep) |
| Line + Arc | line-arc (length, radius, angle) |
| Clean Hole | clean hole (length, radius, the thickness's kerf), inside cuts only; an outside Clean Hole (older configurations) keeps the external lead-in |
| Line + Line | not offered; an older configuration's is not mapped (it has no second segment): the lead-in it would set is kept |

Lead-outs map None, Line (length, angle) and Arc (radius); any other type is none.

Each lead also holds a Feed %: the share of the contour's cut feed the machine runs on the
lead, 10-100 %, default 100. There is one per lead type: outside lead-in, outside lead-out,
hole lead-in and hole lead-out. The thickness keeps each in its lead's `feedPercent` (left out
of the JSON at 100; a missing or out-of-range value reads as 100), unit conversion leaves it
as it is, and inside leads that match the outside ones in Feed % too keep following them.
Each placed lead keeps its value, and it saves with the nest. Machine Configuration's lead
tabs and the Cutting Parameters dialog edit it in the **Feed** box under each lead's fields;
unchecking **Same as outside cuts** copies the outside Feed % too. The Hypertherm Phoenix post
writes it as lead feed words, and the cut-time estimate times each lead at its Feed % of the
contour's feed; the Cincinnati posts ignore it by design (the machine's lead macros set lead
feeds).

## Spacing

Each thickness can set a part spacing and an edge spacing (the Spacing tab), each optional:
one left unset stays at the nest defaults' value. The machine's spacing replaces the nest's
plate defaults when Nest > Edit or Nest Information changes the material, grade or thickness
(a spacing edited in the same dialog stays), when Nest > Machine changes the machine, and when a
drawing set release creates a nest. BOM import starts each nest's row from it. File > New has
no material yet, so a new nest starts from the nest defaults; adding a library drawing to a nest
with no material or thickness gives it the record's (`LibraryDrawingInsert`), and with them this
spacing. Drawings from files carry no thickness, so they leave the nest blank. Plates are kept as they are, except
an untouched trailing empty sheet, which follows the plate defaults.

## Rates from the post's process

When the machine's post has processes to choose from (`IPostProcessChoices`, such as the Hypertherm
Phoenix post's amperages), the nest's process (`Nest.CutProcess`) supplies the kerf, feeds and pierce
time in place of the thickness's, so they are kept once, in the post's settings.
`MachineSettingsSource.LinkedMachine` returns a copy of the machine with those values filled in, for
planning and cut times only; it is never saved. A value the process does not give, and every machine
whose post has no processes, keeps the thickness's own.

## Cut profiles

A machine whose post offers no processes (the laser posts) can list them itself: each thickness's
**Cut Profiles** tab edits `ThicknessConfig.Profiles`, one `CutProfileConfig` per lens, nozzle and gas,
each with an optional kerf, feed, hole feed, etch feed, pierce time, control library and leads, in the machine's units:

```json
"profiles": [
  { "lens": "7.5", "nozzle": "2.0", "assistGas": "O2", "kerf": 0.012, "feedrate": 90, "library": "" },
  { "lens": "5", "nozzle": "1.5", "assistGas": "N2", "kerf": 0.008, "pierceSeconds": 0.2, "library": "MS250N2" }
]
```

A value a profile leaves out is the thickness's own, unless the profile `isComplete`: then it holds
everything it cuts with, and a missing feed or pierce time is not set. The first edit in Machine
Configuration (`CutProfileEditor`), and the first save of cutting settings for a nest cut with one, completes
every profile of the thickness (`MachineCutProfiles.Complete`), so an edit reaches one profile only.
The thickness's own values then stay as they were: older versions fall back to them, and they are the
leads of plates planned before (see below). Opening the tab changes nothing. A thickness without
profiles is edited directly, as **Standard**; a plasma's always is.

A profile's `leads` (`LeadSetConfig`: `leadIn`, `leadOut` and optional `insideLeadIn`,
`insideLeadOut`, which follow the outside ones when null) replace all of the thickness's; null uses
the thickness's. When any profile of a thickness has its own, cutting parameters record the profile
their leads are for (`CuttingParameters.CutProcess`), so leads recorded for one process are never
kept for another: switching the process takes the new one's leads, saving cutting settings writes to
the nest's profile (never leads recorded for another), and plates planned for the old
one are named on the switch and in the pre-post checks (`PostMachineValues.PlatesWithOtherLeads`). Without any, nothing
is recorded and nests save as before. Leads recorded for another profile still fit when the machine gives
both the same ones (`HasLeadsFor`); plates that recorded none are compared with the thickness's own leads.

`MachineCutProfiles` offers them as `IPostProcessChoices`, so the nest picks one in Nest > Edit or the
status bar exactly as it picks an amperage, and `LinkedMachine` fills in its rates as above (each
grade's thickness from its own profiles). Profiles are found exactly as the nest's other machine
settings (`MachineCuttingDefaults.Find(machine, nest)`): a grade the machine lacks has none, never
another grade's. The key a nest stores is built from the gas, lens and nozzle (`O2, 7.5 lens, 2.0
nozzle`), never its position, so reordering never changes a saved nest; the first is the
default, and profiles with the same key or none are flagged in the tab and never offered. Saving a machine
whose profiles lost a key they had on file asks first (`CutProfileEditor.LostProfiles`). A post's own
processes win over the machine's profiles; a plasma machine, and a machine that lists no profiles,
offer none and behave exactly as before: a saved kerf edit stays. With processes or profiles to
choose from for the nest's thickness, the kerf always follows the nest's choice: its own, or the thickness's when it gives
none, never the one saved with another choice.

`MachineCuttingDefaults.PostValuesFor` hands the chosen profile to `IPostProcessorMachineAware` posts
as `PostMachineValues.CutProfile`; its gas replaces the thickness's. A nest that names a profile the
machine lacks for its material, grade and thickness (including a key kept from a plasma machine,
and a nest the machine has no settings for) gets `MissingCutProfile`, and both
Cincinnati posts refuse it before writing. A thickness without profiles, on a nest that names none,
posts exactly as before.

## Process rates

The Cutting tab of a thickness's cut profiles can set the rates cut-time estimates use for it
(`ThicknessConfig.Process`, a `ProcessConfig`), each optional:

```json
"process": { "feedrate": 120, "holeFeedrate": 60, "etchFeedrate": 400, "pierceSeconds": 0.8 }
```

Feeds are in the machine's units as `CutParameters.Feedrate` takes them: inches per minute on
an inch machine, millimeters per second on a metric one; pierce time is in seconds. A rate left
blank (null) is not set and falls back to the cut-time settings on each PC; a blank hole or etch
feed means the thickness's feed. Clearing every box stores `process: null`, unless it carries
fields a newer OpenNest wrote (`Unknown`), which are kept. Cut-time estimates look the rates up
for a nest with `MachineCuttingDefaults.Find(machine, nest)?.Process` (the nest's machine, its
material and grade, and the thickness within tolerance, in any units) and convert them to the
nest's units; see [cut-time estimates](cut-time-estimates.md#inputs) for how they combine with
each PC's settings and why the dialogs never save them as that PC's values. The rates live apart from
`ThicknessConfig.Cutting`, which the Cutting Parameters dialog rebuilds on every save
(`WriteTo` keeps `Process` as it is), and they reach every PC in Database mode with the shared
machine, whose replace guard refuses a save from a build that would drop them.

The machine's rapid speed is the same for every thickness, so it lives on the machine itself:
`MachineConfig.RapidFeedrate` (General tab, **Rapid speed**), optional and in the same units as the
feeds. So does its head raise time: `MachineConfig.HeadRaiseSeconds` (**Head raise time**), the seconds
one raised rapid takes to raise and lower the head; blank adds none. Both are kept apart from `MachineConfig.Motion`, whose presence means the acceleration limits
were entered.

## Plate sizes

Each thickness's Plate Sizes tab lists the sheet sizes stocked for it: standard sizes
(`PlateSizes`, always inches) and custom ones typed as `W x L` in the machine's units.
Make Nests with Nest after release ticked nests each released nest on these, after any
MaterialLedger stock: they become the nest's plate-size options, in the nest's units, and
Auto Nest chooses among them (`MachineCuttingDefaults.ApplyPlateSizesTo`). A thickness
listing none leaves the nest's plate defaults and options as they were. File-mode
[BOM import](bom-import.md) lists them for each nest it makes, where the operator may change
them: the first becomes the nest's plate size and two or more its plate-size options. File > New
and the Auto Nest dialog do not read them.

## Cut-offs

The plate view's part clearance, overtravel, minimum segment length and direction come from
the machine's cut-off settings when a nest opens, when Nest > Machine changes the machine,
after Nest > Edit saves and, for every open nest, when Machine Configuration closes. The head-locked overcut choice is kept. Existing cut-offs are not
regenerated at that moment; they follow the settings the next time they regenerate.
