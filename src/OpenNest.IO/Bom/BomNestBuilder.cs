using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using OpenNest.Geometry;

namespace OpenNest.IO.Bom;

/// <summary>Plate sizes and spacing for one group's nest.</summary>
public sealed class BomGroupPlateSettings
{
    /// <summary>The width of the nest's plates, and of its first plate.</summary>
    public double PlateWidth { get; set; }

    public double PlateLength { get; set; }

    /// <summary>
    /// The sizes Auto Nest chooses among, as the machine lists them for the group's material
    /// and thickness; fewer than two leave the nest with its one plate size.
    /// </summary>
    public List<PlateOption> PlateSizes { get; set; } = new();

    public double PartSpacing { get; set; }

    public double EdgeLeft { get; set; }

    public double EdgeBottom { get; set; }

    public double EdgeRight { get; set; }

    public double EdgeTop { get; set; }
}

/// <summary>
/// The nest built for one group, or none when no drawing imported, plus a
/// message for every drawing that could not be imported.
/// </summary>
public sealed class BomNestBuildResult
{
    public BomNestBuildResult(
        Nest nest, IReadOnlyList<string> errors, IReadOnlyList<string> notes = null)
    {
        Nest = nest;
        Errors = errors;
        Notes = notes ?? Array.Empty<string>();
    }

    /// <summary>The new nest, or null when none of the group's drawings imported.</summary>
    public Nest Nest { get; }

    public IReadOnlyList<string> Errors { get; }

    /// <summary>
    /// What import said about a drawing that is in the nest (one read from a paper-space
    /// layout, say), worded as <see cref="Errors"/> are: "file: note".
    /// </summary>
    public IReadOnlyList<string> Notes { get; }
}

/// <summary>Builds the nest for one BOM import group.</summary>
public static class BomNestBuilder
{
    /// <summary>The name of a group's nest: "job - thickness material".</summary>
    public static string NestName(string jobName, BomImportGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        return $"{jobName} - {group.Thickness:0.###} {group.Material}";
    }

    /// <summary>
    /// Creates a nest named "<paramref name="jobName"/> - thickness material".
    /// <paramref name="applySavedDefaults"/> runs first (units, quadrant,
    /// plate), then the group's plate size and spacing, material and
    /// thickness are set, and its plate sizes become the nest's plate-size
    /// options. Each drawing file is imported once, needing the total
    /// quantity of the rows that name it (a blank quantity counts as 1); a
    /// second file whose drawing has the name of one already in the nest is
    /// reported, not added. The nest gets one plate when at least one
    /// drawing imported.
    /// </summary>
    /// <param name="material">
    /// The group's material with its grade apart, when the caller knows it; null names the
    /// material as the BOM spells it, with no grade.
    /// </param>
    public static BomNestBuildResult Build(
        BomImportGroup group,
        BomGroupPlateSettings plate,
        string jobName,
        Action<Nest> applySavedDefaults,
        Material material = null
    )
    {
        ArgumentNullException.ThrowIfNull(group);
        ArgumentNullException.ThrowIfNull(plate);

        material ??= new Material(group.Material);
        var thickness = group.Thickness;
        var errors = new List<string>();
        var notes = new List<string>();

        var nest = new Nest(NestName(jobName, group));
        nest.DateCreated = DateTime.Now;
        nest.DateLastModified = DateTime.Now;
        // Saved defaults first (units, quadrant, plate), as New does;
        // then the group's own plate size and spacing.
        applySavedDefaults?.Invoke(nest);
        nest.PlateDefaults.Size = new Size(plate.PlateWidth, plate.PlateLength);
        nest.PlateOptions = plate.PlateSizes is { Count: > 1 } sizes
            ? sizes.Select(s => new PlateOption { Width = s.Width, Length = s.Length, Cost = s.Cost }).ToList()
            : new List<PlateOption>();
        nest.Thickness = thickness;
        nest.Material = new Material(material.Name, material.Grade, material.Density);
        nest.PlateDefaults.PartSpacing = plate.PartSpacing;
        nest.PlateDefaults.EdgeSpacing = new Spacing(
            plate.EdgeLeft,
            plate.EdgeBottom,
            plate.EdgeRight,
            plate.EdgeTop
        );

        // Rows naming the same drawing file become one drawing that needs
        // their total: the nest's drawing set is keyed by drawing name.
        foreach (var rows in group.Parts.GroupBy(p => p.DxfPath, StringComparer.OrdinalIgnoreCase))
        {
            var part = rows.First();
            if (!File.Exists(part.DxfPath))
            {
                errors.Add($"{part.FileName}: DXF file not found");
                continue;
            }

            try
            {
                var drawing = CadImporter.ImportDrawing(
                    part.DxfPath,
                    new CadImportOptions { Quantity = rows.Sum(p => p.Qty ?? 1) },
                    out var warnings
                );
                drawing.Material = new Material(material.Name, material.Grade, material.Density);
                // Two files of one name (one chosen by hand from another folder) cannot share a nest.
                if (!nest.Drawings.Add(drawing))
                    errors.Add($"{part.FileName}: the nest already has a drawing named {drawing.Name}, from another file");
                else
                    notes.AddRange(warnings.Select(warning => $"{part.FileName}: {warning}"));
            }
            catch (Exception ex)
            {
                errors.Add($"{part.FileName}: {ex.Message}");
            }
        }

        if (nest.Drawings.Count == 0)
            return new BomNestBuildResult(null, errors, notes);

        nest.CreatePlate();
        return new BomNestBuildResult(nest, errors, notes);
    }
}
