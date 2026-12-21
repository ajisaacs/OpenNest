# Nest packages

**File > Export Package...** (WinForms) and the MCP tool `export_package` write nests as one zip to
email or store, such as for an outside quote. Both call `NestPackage.Write`
(`src/OpenNest.Desktop/Packaging/`), which works on copies (`NestSnapshot`), so an open nest, its
dirty state and its drawing library links never change. The desktop packages the active nest; the
MCP tool takes several.

## Layout

```
<Name> Part List.xlsx                  Part Name | Qty | Material | Thickness
Parts/<Material Grade> - <thickness>/  one DXF per part (DXF 2004, CadExporter.ExportDrawing)
Nest Reports/<nest>.report.pdf         when IncludeReports
```

- A part's quantity is the drawing's required quantity, or the number nested when none is
  required; a drawing with neither is left out with a warning. Cut-offs are not parts.
- The same drawing (name, material, thickness and `DrawingPackage.GeometryKey`) in several nests is
  one part with its quantities added. A different drawing of the same name, or one whose file name
  is taken, is called `<name> (2)` in the list, the reports and the file alike, with a warning.
- A nest with two drawings of one name is refused: reading it back keeps only one of them.
- Excluded drawings are left off the reports' layouts too, and a plate left with none is dropped.
- Reports carry no estimated cut times, and no nest notes unless `IncludeNotes`.
- The part list imports back as it is: unzip the package and choose the list in **File > Import
  BOM...** ([BOM import](bom-import.md#nest-packages-read-back)). Changing the list's sheet, columns,
  thickness text or folders means changing what `BomReader` and `DrawingFileIndex` read with it.
- The `.nest` file itself is never in the package: **File > Save Copy as .nest File...** writes one, and it
  holds names that hidden names could not clean reliably (etched labels, source paths, library links).

## Hidden names

`GenericPartNames` names the parts `<Name>-01`, `-02`... in name order, and
`ReplacementCustomer` shows another customer (blank shows none). With either, the nests are named
after the package (`<Name>`, or `<Name>-A`, `-B`... for several) and their job numbers are cleared.

- Etch marks are left out of the DXFs with generic names unless asked for: an etched label is
  strokes, which no check can read. The nest reports follow the part files (`WritesMarks`): they
  draw etch marks only when the DXFs carry them (`NestReportSnapshot.WithoutMarks` otherwise).
- With generic names and etch marks asked for, a report's plates show each drawing's own marks,
  turned and moved with the part, never the marks only its placed program holds
  (`NestReportBuilder.Capture(..., drawingMarksOnly: true)`): Plan Cutting etches the real part
  number into the placed parts alone, so the DXFs never carry it and the reports must not draw it.
- `PackageLeakCheck` looks for every original name that should be hidden in the package and zip file
  names, part and folder names and the report's text fields, as whole words with case ignored. Any
  hit throws `NestPackageLeakException` and nothing is written. Real part names, folders and the
  material are checked only for customers: a part name often starts with the job number, and a
  drawing may be named like a material. A bend note holding a hidden name is
  replaced by one built from the bend.
- A customer run into a part name ("ACME1001") is not a whole word, so it is a warning instead.
- With generic part names, `<zip name> Original Names - INTERNAL.xlsx` is written beside the zip,
  never in it: package name, original name, customer, nests, material, thickness and quantity. The
  same list is kept as a past package (below), so the file is safe to delete. Drawings have no
  alias, because one drawing can go to several shops under different names.

## Past packages

Each export with generic part names is recorded as an `ExportedPackage` (`NestPackageResult.Record`):
the package name, time, Windows user, replacement customer and, per part, what the name list holds.
Records are only added, each under its own id, because neutral names (`RFQ1211`) repeat every year.
They hold the names a package hides, so they never go in a zip or a `.nest`.

- `ExportedPackageLog` keeps them on the nest server in Database mode (`/api/exported-packages`,
  [nest storage](nest-storage.md#exported-package-endpoints)) and in
  `%APPDATA%\OpenNest\ExportedPackages\<id>.json` (`ExportedPackageFiles`) in File mode.
- In Database mode the record is written to that folder first, marked with its server, and removed
  once the server has it. A record the server did not take (it was down, too old or refused it)
  waits there and is sent to that same server the next time a package is exported or Past
  Packages opens.
  File-mode records are never sent. Past Packages says how many are waiting.
- A record that cannot be saved never fails the export: the desktop and the tool say where it is,
  or to keep the Original Names file when it is nowhere.
- **File > Past Packages...** (`PastPackagesForm`) lists the server's and this PC's records, finds
  them by package name, either part name, customer or nest, and saves the name list again. With
  the server unreachable it shows only this PC's, and says so.
- A generic package name already used is a warning in the dialog and the tool, not a refusal:
  exporting a package again is normal.

## Warnings

`NestPackagePlan.Warnings` (the dialog's **Check before sending**, the tool's result) lists holes
smaller than the material is thick (`DrillMarks.TooSmall`), etched drill centers left out with the
other marks, quantities the plates do not hold, drawings with no quantity and a nest machine that
was not found. They never stop the export.

Files are built in a temp folder and put in place only when complete, so a failure leaves an
existing package as it was. Tests: `tests/OpenNest.Desktop.Tests/Packaging/NestPackageTests.cs`,
`ExportPackageFormTests` and `PastPackagesFormTests` (WinForms), `McpExportPackageTests` and
`ExportedPackageTests` (Server).
