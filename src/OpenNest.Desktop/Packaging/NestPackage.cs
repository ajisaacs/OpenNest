using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using ClosedXML.Excel;
using OpenNest.Data;
using OpenNest.IO;
using OpenNest.Reporting;

namespace OpenNest.Desktop.Packaging;

/// <summary>What <see cref="NestPackage.Write"/> wrote.</summary>
/// <param name="ZipPath">The package.</param>
/// <param name="NameListPath">The list of original part names beside it, not for sending; null when names were kept.</param>
/// <param name="Plan">The parts and nests in the package.</param>
/// <param name="Sheets">Sheets to cut, one count per nest.</param>
public sealed record NestPackageResult(string ZipPath, string NameListPath, NestPackagePlan Plan, IReadOnlyList<long> Sheets)
{
    /// <summary>What the generic part names stand for, to keep in an <see cref="ExportedPackageLog"/>; null when names were kept.</summary>
    public ExportedPackage Record { get; init; }
}

/// <summary>
/// Writes nests as one zip to email or store: a part list workbook, a DXF of each part and the
/// nest reports, under the real names or with the customer and part numbers replaced. Works on
/// copies, so the nests never change. See docs/nest-packages.md.
/// </summary>
public static class NestPackage
{
    /// <summary>Where the list of original names for the package at <paramref name="zipPath"/> goes.</summary>
    public static string NameListPath(string zipPath) =>
        Path.Combine(Path.GetDirectoryName(Path.GetFullPath(zipPath))!,
            Path.GetFileNameWithoutExtension(zipPath) + " Original Names - INTERNAL.xlsx");

    /// <summary>The files <see cref="Write"/> would write with these options that are there already.</summary>
    public static IReadOnlyList<string> ExistingFiles(string zipPath, NestPackageOptions options) =>
        (options.GenericPartNames ? new[] { zipPath, NameListPath(zipPath) } : new[] { zipPath })
            .Where(File.Exists).ToList();

    /// <summary>Why a package cannot be made with these options, or null.</summary>
    public static string Problem(NestPackageOptions options, NestPackagePlan plan)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(plan);
        if (string.IsNullOrWhiteSpace(options.Name))
            return "Give the package a name.";
        if (NestPackagePlan.FileSafe(options.Name) != options.Name.Trim())
            return "The package name holds a character a file name cannot.";
        if (plan.Refusal != null)
            return plan.Refusal;
        if (plan.Parts.Count == 0)
            return "There are no parts to put in the package.";
        return null;
    }

    /// <summary>
    /// Writes the package to <paramref name="zipPath"/>, replacing an existing one only once the new
    /// one is complete, and with generic part names the list of original names beside it. Throws
    /// <see cref="InvalidOperationException"/> when <see cref="Problem"/> finds one, and
    /// <see cref="NestPackageLeakException"/> when a name to hide is still in it; neither writes anything.
    /// </summary>
    /// <param name="machines">Every machine on file, for thickness names and material weights.</param>
    public static NestPackageResult Write(IReadOnlyList<Nest> nests, NestPackageOptions options,
        IReadOnlyList<MachineConfig> machines, DateTimeOffset now, string zipPath)
    {
        ArgumentNullException.ThrowIfNull(nests);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentException.ThrowIfNullOrWhiteSpace(zipPath);
        machines ??= Array.Empty<MachineConfig>();
        zipPath = Path.GetFullPath(zipPath);

        // Checked on the nests themselves too: a copy may already have lost one of the two.
        if (NestPackagePlan.TwoOfOneName(nests) is { } refusal)
            throw new InvalidOperationException(refusal);
        var copies = nests.Select(n => NestSnapshot.Capture(n).Restore()).ToList();
        var plan = NestPackagePlan.Build(copies, options, machines);
        if (Problem(options, plan) is { } problem)
            throw new InvalidOperationException(problem);

        var name = options.Name.Trim();
        var check = new PackageLeakCheck(copies, options);
        var work = Path.Combine(Path.GetTempPath(), "OpenNest", "Package", Guid.NewGuid().ToString("N"));
        var content = Path.Combine(work, "content");
        Directory.CreateDirectory(content);
        try
        {
            check.Check("the package name", name);
            check.Check("the file name", Path.GetFileNameWithoutExtension(zipPath));
            WritePartList(Path.Combine(content, $"{name} Part List.xlsx"), name, plan);
            foreach (var part in plan.Parts)
            {
                // Generic names are made here from the package name, so only real ones are checked.
                if (!options.GenericPartNames)
                    check.CheckCustomer("a part name", part.Name);
                check.CheckCustomer("a folder name", part.Folder);
                WritePart(Path.Combine(content, "Parts", part.Folder), part, options, check);
            }

            var sheets = new List<long>();
            var reportNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < copies.Count; i++)
            {
                var machine = NestPackagePlan.FindMachine(copies[i], machines);
                ShowPackageNames(copies[i], plan.NestNames[i], plan, options);
                // No cut times: the shop the package goes to has its own. With generic names the
                // plates show only each drawing's own etch, as its part file does: Plan Cutting
                // etches the real part number into the placed parts alone.
                var report = NestReportExport.Capture(copies[i], now, machine,
                    machines.Where(m => m != null).SelectMany(m => m.Materials ?? new List<MaterialConfig>()), null,
                    drawingMarksOnly: options.GenericPartNames);
                // The report draws etch only when the part files carry it: an etched label could
                // spell a hidden name, and no check can read strokes.
                if (!options.WritesMarks)
                    report = report.WithoutMarks();
                sheets.Add(report.TotalSheets);
                if (!options.IncludeReports)
                    continue;
                CheckReport(check, report);
                var folder = Path.Combine(content, "Nest Reports");
                Directory.CreateDirectory(folder);
                var file = NestPackagePlan.Unique(NestPackagePlan.FileSafe(plan.NestNames[i]), reportNames);
                NestReportExport.Write(report, Path.Combine(folder, file + ".report.pdf"));
            }
            check.ThrowIfAny();

            var zip = Path.Combine(work, "package.zip");
            ZipFile.CreateFromDirectory(content, zip);
            string nameList = null;
            ExportedPackage record = null;
            if (options.GenericPartNames)
            {
                nameList = NameListPath(zipPath);
                var list = Path.Combine(work, "names.xlsx");
                record = Record(plan, options, now);
                WriteNameList(list, record);
                PlaceWithNameList(zip, zipPath, list, nameList);
            }
            else
            {
                Place(zip, zipPath);
            }
            return new NestPackageResult(zipPath, nameList, plan, sheets) { Record = record };
        }
        finally
        {
            try { Directory.Delete(work, true); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    private static void WritePart(string folder, NestPackagePart part, NestPackageOptions options, PackageLeakCheck check)
    {
        // A bend note naming the part or customer is replaced by one built from the bend itself.
        foreach (var bend in part.Drawing.Bends.Where(b => b != null && check.Contains(b.NoteText)))
            bend.NoteText = "";

        Directory.CreateDirectory(folder);
        CadExporter.ExportDrawing(Path.Combine(folder, part.FileName + ".dxf"), part.Drawing, part.Units,
            Dxf.DefaultExportVersion, new DrawingExportOptions { IncludeMarks = options.WritesMarks });
    }

    // Turns the copy into the nest the report shows: its package names, and none of the left-out parts.
    private static void ShowPackageNames(Nest nest, string nestName, NestPackagePlan plan, NestPackageOptions options)
    {
        foreach (var plate in nest.Plates.ToList())
        {
            var left = plate.Parts.Where(p => p.DisplayOnly || !p.BaseDrawing.IsCutOff && plan.PartOf(p.BaseDrawing) == null).ToList();
            foreach (var part in left)
                plate.Parts.Remove(part);
            if (left.Count > 0 && plate.Parts.All(p => p.BaseDrawing.IsCutOff))
                nest.Plates.Remove(plate);
        }

        // Drawings are hashed by name, so they are renamed outside the collection.
        var drawings = nest.Drawings.ToList();
        nest.Drawings.Clear();
        foreach (var drawing in drawings)
        {
            if (!drawing.IsCutOff)
            {
                if (plan.PartOf(drawing) is not { } part)
                    continue;
                drawing.Name = part.Name;
            }
            nest.Drawings.Add(drawing);
        }

        nest.Name = nestName;
        if (!options.IncludeNotes)
            nest.Notes = "";
        if (options.ReplacementCustomer != null)
            nest.Customer = options.ReplacementCustomer.Trim();
        if (options.IsAnonymous)
            nest.JobNumber = "";
    }

    private static void CheckReport(PackageLeakCheck check, NestReportSnapshot report)
    {
        foreach (var (what, text) in new[]
        {
            ("name", report.Name), ("customer", report.Customer), ("notes", report.Notes), ("job number", report.JobNumber),
        })
            check.Check($"a nest report's {what}", text);
        // The material shows the same in every package; a drawing that happens to be named "A36" does not make it a leak.
        foreach (var (what, text) in new[]
        {
            ("material", report.Material), ("grade", report.Grade), ("thickness", report.ThicknessName),
        })
            check.CheckCustomer($"a nest report's {what}", text);
    }

    private static void WritePartList(string path, string name, NestPackagePlan plan) =>
        WriteTable(path, name, new[] { "Part Name", "Qty", "Material", "Thickness" }, new[] { 30.0, 8, 30, 18 },
            plan.Parts.Select(p => new XLCellValue[] { p.Name, p.Quantity, p.Material, p.Thickness }));

    private static ExportedPackage Record(NestPackagePlan plan, NestPackageOptions options, DateTimeOffset now) => new()
    {
        Id = Guid.NewGuid(),
        Name = options.Name.Trim(),
        ExportedAt = now,
        ReplacementCustomer = options.ReplacementCustomer?.Trim(),
        Parts = plan.Parts.Select(p => new ExportedPackagePart
        {
            Name = p.Name,
            OriginalName = p.OriginalName,
            Customer = p.OriginalCustomer,
            Nests = string.Join(", ", p.NestNames),
            Material = p.Material,
            Thickness = p.Thickness,
            Quantity = p.Quantity,
        }).ToList(),
    };

    /// <summary>
    /// Writes the workbook of original part names; internal, never for sending. Saved beside each
    /// package with generic names, and again from its record.
    /// </summary>
    public static void WriteNameList(string path, ExportedPackage package) =>
        WriteTable(path, "Original Names", new[] { "Package Name", "Original Name", "Customer", "Nests", "Material", "Thickness", "Qty" },
            new[] { 18.0, 36, 24, 24, 30, 18, 8 },
            package.Parts.Select(p => new XLCellValue[]
            {
                p.Name, p.OriginalName, p.Customer, p.Nests, p.Material, p.Thickness, p.Quantity,
            }));

    private static void WriteTable(string path, string sheetName, string[] headers, double[] widths, IEnumerable<XLCellValue[]> rows)
    {
        using var workbook = new XLWorkbook();
        // Excel allows 31 characters in a sheet name, and not these.
        var safe = new string(sheetName.Select(c => "[]:*?/\\'".Contains(c) ? '-' : c).ToArray());
        var sheet = workbook.Worksheets.Add(safe.Length > 31 ? safe[..31].Trim() : safe);
        for (var column = 0; column < headers.Length; column++)
        {
            sheet.Cell(1, column + 1).Value = headers[column];
            sheet.Column(column + 1).Width = widths[column];
        }
        sheet.Row(1).Style.Font.Bold = true;
        var row = 2;
        foreach (var values in rows)
        {
            for (var column = 0; column < values.Length; column++)
                sheet.Cell(row, column + 1).Value = values[column];
            row++;
        }
        sheet.SheetView.FreezeRows(1);
        workbook.SaveAs(path);
    }

    // The list names the parts of exactly this package, so either both are replaced or neither is.
    private static void PlaceWithNameList(string zip, string zipPath, string list, string listPath)
    {
        var earlier = File.Exists(listPath) ? File.ReadAllBytes(listPath) : null;
        Place(list, listPath);
        try
        {
            Place(zip, zipPath);
        }
        catch
        {
            if (earlier == null)
                File.Delete(listPath);
            else
                File.WriteAllBytes(listPath, earlier);
            throw;
        }
    }

    // Copied beside the destination first, so an interrupted copy never leaves half a package under its name.
    private static void Place(string file, string destination)
    {
        var partial = destination + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            File.Copy(file, partial);
            File.Move(partial, destination, overwrite: true);
        }
        finally
        {
            File.Delete(partial);
        }
    }
}
