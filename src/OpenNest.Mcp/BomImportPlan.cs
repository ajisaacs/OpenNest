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
    private readonly MachineSettingsSource _source;
    private NestDefaultsStatus _defaultsStatus;

    private BomImportPlan(MachineSettingsSource source, string bomPath, string folder)
    {
        _source = source;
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
        if (!TryFindFiles(source, path, drawingsFolder, out var plan, out error)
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

    private static bool TryFindFiles(MachineSettingsSource source, string path, string drawingsFolder,
        out BomImportPlan plan, out string error)
    {
        plan = null;
        path = path?.Trim() ?? "";
        if (!Path.IsPathRooted(path))
            error = Error("give the BOM workbook's absolute path.");
        else if ((error = ToolRefusals.MissingFile(path)) == null)
        {
            var folder = drawingsFolder?.Trim() ?? Path.GetDirectoryName(path);
            if (Path.IsPathRooted(folder) && Directory.Exists(folder))
                plan = new BomImportPlan(source, path, folder);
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

    /// <summary>
    /// Puts <paramref name="overrides"/> in place of what the BOM gives and takes the skipped rows
    /// out. Null, or the first refusal; the plan is then not to be used.
    /// </summary>
    public string Apply(IReadOnlyList<BomRowInput> overrides)
    {
        var used = new HashSet<int>();
        foreach (var input in overrides ?? Array.Empty<BomRowInput>())
        {
            var row = Rows.FirstOrDefault(r => r.SheetRow == input?.Row);
            if (row == null)
                return Error($"the BOM has no part in row {input?.Row}; read_bom lists the row numbers.");
            if (!used.Add(input.Row))
                return Error($"row {input.Row} is overridden twice.");
            if (Refusal(input) is { } refusal)
                return Error($"row {input.Row}: {refusal}");
            Apply(row, input);
        }
        Rows = Rows.Except(Skipped).ToList();
        return null;
    }

    /// <summary>The rows the overrides left out.</summary>
    public List<BomPartRow> Skipped { get; } = new();

    private void Apply(BomPartRow row, BomRowInput input)
    {
        if (input.DrawingPath != null)
            row.ChooseDrawing(input.DrawingPath.Trim());
        row.Material = input.Material?.Trim() ?? row.Material;
        row.Thickness = input.Thickness ?? row.Thickness;
        // Setting it, even to what it was, says it is no longer assumed.
        if (input.Quantity is { } quantity)
            row.Qty = quantity;
        if (input.Skip)
            Skipped.Add(row);
    }

    private static string Refusal(BomRowInput input)
    {
        if (input.Quantity < 1)
            return "quantity must be 1 or more.";
        if (input.Thickness is { } thickness && !(double.IsFinite(thickness) && thickness > 0))
            return "thickness must be a number greater than zero.";
        if (input.Material != null && string.IsNullOrWhiteSpace(input.Material))
            return "material cannot be blank.";
        if (input.DrawingPath?.Trim() is not { } path)
            return null;
        var isDrawing = Path.GetExtension(path).ToLowerInvariant() is ".dxf" or ".dwg";
        return isDrawing && Path.IsPathRooted(path) && File.Exists(path)
            ? null
            : $"drawingPath must be the absolute path of an existing .dxf or .dwg file: {path}";
    }

    public Material MaterialOf(BomImportGroup group) => BomGroupNests.MaterialOf(group, Machines);

    /// <summary>The name and grade a BOM's material text stands for.</summary>
    public Material Resolve(string material) => BomMaterial.Resolve(material, BomGroupNests.Catalog(Machines));

    public BomGroupPlateSettings PlateSettings(BomImportGroup group, out List<PlateOption> listed) =>
        BomGroupNests.PlateSettings(group, MaterialOf(group), Defaults, Machine, out listed);

    /// <summary>The group's nest, not nested, as the desktop's Create Nests makes it.</summary>
    public BomNestBuildResult Build(BomImportGroup group, string jobName, string madeBy) =>
        BomGroupNests.Build(group, MaterialOf(group), PlateSettings(group, out _), jobName, Defaults, Machine,
            _source.LoadSupportGridSettings(Machine), madeBy);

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

    private static string Quantity(BomPartRow row)
    {
        if (row.QtyAssumed)
            return "qty 1 (assumed: the BOM gives none)";
        return row.Qty == null && row.UnreadQty != null ? $"qty not read: \"{row.UnreadQty}\"" : $"qty {row.Qty}";
    }

    private static string StatusOf(BomPartRow row) => row.Status switch
    {
        BomRowStatus.NoDrawing => "No drawing found: the folder has no .dxf or .dwg of this name; give drawingPath",
        BomRowStatus.SeveralDrawings => "Several drawings found: more than one subfolder has this name; give drawingPath",
        BomRowStatus.UnreadQuantity => "Needs quantity: the BOM's is not a whole number; give quantity",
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
