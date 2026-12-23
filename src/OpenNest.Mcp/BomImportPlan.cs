using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using OpenNest.Data;
using OpenNest.Desktop;
using OpenNest.IO.Bom;
using OpenNest.Mcp.Database;
using OpenNest.Mcp.Tools;
using static OpenNest.Mcp.Database.NestServerText;

namespace OpenNest.Mcp;

/// <summary>
/// A BOM read for import as the desktop's Import BOM reads it: its rows matched to drawing files,
/// and the nest defaults and machine their nests are set up with. Reading changes nothing.
/// </summary>
internal sealed class BomImportPlan
{
    private NestDefaultsStatus _defaultsStatus;

    private BomImportPlan(string bomPath, string folder)
    {
        BomPath = bomPath;
        Folder = folder;
    }

    public string BomPath { get; }

    public string Folder { get; }

    public List<BomPartRow> Rows { get; private set; }

    public NestDefaults Defaults { get; private set; }

    /// <summary>The machine the nests are for; null when none is on file.</summary>
    public MachineConfig Machine { get; private set; }

    /// <summary>Every machine on file, whose materials say what a BOM's material text stands for.</summary>
    public List<MachineConfig> Machines { get; private set; }

    public Units Units => Defaults.Units;

    public List<BomPartRow> Unresolved => Rows.Where(row => row.Status != BomRowStatus.Ready).ToList();

    public List<BomImportGroup> Groups => BomImportGroups.Build(Rows);

    /// <summary>Reads the BOM. Null, with the refusal in <paramref name="error"/>, when it cannot be.</summary>
    public static BomImportPlan Read(MachineSettingsSource source, string path, string drawingsFolder, string units,
        string machine, out string error)
    {
        if (!TryFindFiles(path, drawingsFolder, out var plan, out error)
            || !SessionNestTools.TryParseUnits(units, out var chosenUnits, out error))
            return null;

        plan.Machines = source.LoadSavedMachines();
        if (!SessionNestTools.TryFindMachine(machine, plan.Machines, out var chosen, out error))
            return null;

        plan.Defaults = source.LoadSavedNestDefaults(out plan._defaultsStatus);
        if (chosenUnits is { } unit && unit != plan.Defaults.Units)
            plan.Defaults = plan.Defaults.ConvertedTo(unit);
        plan.Defaults.MachineId = chosen?.Id ?? plan.Defaults.MachineId;
        plan.Machine = MachineSettingsSource.DefaultMachine(plan.Defaults, plan.Machines);
        return plan.TryReadRows(out error) ? plan : null;
    }

    private static bool TryFindFiles(string path, string drawingsFolder, out BomImportPlan plan, out string error)
    {
        plan = null;
        path = path?.Trim() ?? "";
        if (!Path.IsPathRooted(path))
            error = Error("give the BOM workbook's absolute path.");
        else if ((error = ToolRefusals.MissingFile(path)) == null)
        {
            var folder = drawingsFolder?.Trim() ?? Path.GetDirectoryName(path);
            if (Path.IsPathRooted(folder) && Directory.Exists(folder))
                plan = new BomImportPlan(path, folder);
            else
                error = Error($"the drawings folder must be the absolute path of an existing folder: {folder}");
        }
        return plan != null;
    }

    private bool TryReadRows(out string error)
    {
        error = null;
        try
        {
            using var reader = new BomReader(BomPath);
            Rows = BomImportRows.Build(reader.GetItems(), Folder);
        }
        catch (Exception ex)
        {
            // A file that is not a workbook fails in as many ways as there are files.
            error = Error($"could not read the BOM {BomPath}: {Echo(ex.Message)}");
            return false;
        }
        if (Rows.Count == 0)
            error = Error("the BOM has no part rows.");
        return error == null;
    }

    public Material MaterialOf(BomImportGroup group) => BomGroupNests.MaterialOf(group, Machines);

    public BomGroupPlateSettings PlateSettings(BomImportGroup group, out List<PlateOption> listed) =>
        BomGroupNests.PlateSettings(group, MaterialOf(group), Defaults, Machine, out listed);

    /// <summary>The lines every answer about the BOM starts with.</summary>
    public string DescribeSource()
    {
        var sb = new StringBuilder();
        AppendLine(sb, $"BOM: {BomPath}");
        AppendLine(sb, $"Drawings folder: {Folder}");
        AppendLine(sb, $"Machine: {Machine?.Name ?? "(none on file)"} | units {Units.ToString().ToLowerInvariant()}");
        AppendLine(sb, $"Rows ({Rows.Count}): {BomImportSummary.Describe(Rows)}");
        if (_defaultsStatus == NestDefaultsStatus.Invalid)
            sb.AppendLine("Warning: the nest defaults could not be read, so the built-in ones were used.");
        return sb.ToString();
    }

    /// <summary>One row: its number, name, quantity, material, thickness, drawing and status.</summary>
    public string Describe(BomPartRow row)
    {
        var item = row.ItemNum is { } number ? $" (item {number})" : "";
        var thickness = row.Thickness is { } t ? $"{Number(t)} {UnitText}" : "no thickness";
        return Echo($"Row {row.SheetRow}{item}: {Or(row.FileName, "no name")} | {Quantity(row)} | "
            + $"{Or(row.Material, "no material")} | {thickness} | {Or(row.DxfPath, "no drawing")} | {StatusOf(row)}");
    }

    private static string Quantity(BomPartRow row) =>
        row.QtyAssumed ? "qty 1 (assumed: the BOM gives none)" : $"qty {row.Qty}";

    private static string StatusOf(BomPartRow row) => row.Status switch
    {
        BomRowStatus.NoDrawing => "No drawing found: the folder has no .dxf or .dwg of this name; give drawingPath",
        BomRowStatus.SeveralDrawings => "Several drawings found: more than one subfolder has this name; give drawingPath",
        BomRowStatus.NoFileName => "No file name in the BOM; give drawingPath",
        _ => row.StatusText + (row.FromSubfolder ? " (drawing from a subfolder)" : ""),
    };

    /// <summary>One group's nest: its name, material, parts, plate sizes and spacing.</summary>
    public string Describe(BomImportGroup group, string jobName)
    {
        var material = MaterialOf(group);
        var plate = PlateSettings(group, out var listed);
        var types = group.Parts.Select(part => part.DxfPath).Distinct(StringComparer.OrdinalIgnoreCase).Count();
        var sizes = string.Join(", ", plate.PlateSizes.Select(size => $"{Number(size.Width)}x{Number(size.Length)}"));
        return Echo($"{BomNestBuilder.NestName(jobName, group)} | "
            + $"{NestServerText.Material(material.Name, material.Grade, group.Thickness, Units)} | "
            + $"{types} part type(s), {group.TotalQty} copies | plate sizes {sizes}"
            + (listed.Count == 0 ? " (nest default; the machine lists none)" : "")
            + $" | part spacing {Number(plate.PartSpacing)}, edge spacing left {Number(plate.EdgeLeft)}, "
            + $"bottom {Number(plate.EdgeBottom)}, right {Number(plate.EdgeRight)}, top {Number(plate.EdgeTop)}"
            + (HasMachineSettings(material, group.Thickness) ? "" : " | no machine settings for this material and thickness"));
    }

    private bool HasMachineSettings(Material material, double thickness) =>
        MachineCuttingDefaults.Find(Machine, material.Name, material.Grade, thickness, Units) != null;

    private string UnitText => UnitsHelper.GetShortString(Units);

    private static string Or(string text, string blank) => string.IsNullOrWhiteSpace(text) ? $"({blank})" : text.Trim();

    // A BOM's text may hold line breaks, which must not start a line of the answer.
    private static void AppendLine(StringBuilder sb, string text) => sb.AppendLine(Echo(text));
}
