using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Data;
using OpenNest.IO.Bom;

namespace OpenNest.Desktop;

/// <summary>
/// The nests a BOM import makes, one per material and thickness: the plate sizes and spacing the
/// machine has for each, and the nest itself set up as File &gt; New sets one up. Import BOM and the
/// MCP server both make theirs here. See docs/bom-import.md.
/// </summary>
public static class BomGroupNests
{
    /// <summary>Every material on file across <paramref name="machines"/>.</summary>
    public static IEnumerable<MaterialConfig> Catalog(IEnumerable<MachineConfig> machines) =>
        machines.Where(m => m != null).SelectMany(m => m.Materials ?? new List<MaterialConfig>());

    /// <summary>"Steel A36" is the material Steel of grade A36 when the machines have it so.</summary>
    public static Material MaterialOf(BomImportGroup group, IEnumerable<MachineConfig> machines) =>
        BomMaterial.Resolve(group.Material, Catalog(machines));

    /// <summary>
    /// The plate sizes and spacing <paramref name="machine"/> has for the group's material and
    /// thickness, over <paramref name="defaults"/>; the defaults' plate when it lists no sizes.
    /// </summary>
    /// <param name="material">The group's material (<see cref="MaterialOf"/>).</param>
    /// <param name="listed">The sizes the machine lists; empty when it lists none.</param>
    public static BomGroupPlateSettings PlateSettings(
        BomImportGroup group,
        Material material,
        NestDefaults defaults,
        MachineConfig machine,
        out List<PlateOption> listed)
    {
        var nest = new Nest { Thickness = group.Thickness, Material = material };
        defaults.ApplyTo(nest);
        MachineCuttingDefaults.ApplySpacingTo(nest, machine);
        listed = MachineCuttingDefaults.PlateOptionsFor(machine, nest);

        var plate = NestDefaults.FromNest(nest);
        return WithSizes(
            new BomGroupPlateSettings
            {
                PartSpacing = plate.PartSpacing,
                EdgeLeft = plate.EdgeSpacing.Left,
                EdgeBottom = plate.EdgeSpacing.Bottom,
                EdgeRight = plate.EdgeSpacing.Right,
                EdgeTop = plate.EdgeSpacing.Top,
            },
            listed.Count > 0 ? listed : new List<PlateOption> { DefaultPlate(defaults) });
    }

    /// <summary>The nest defaults' plate size as a plate option.</summary>
    public static PlateOption DefaultPlate(NestDefaults defaults) =>
        new() { Width = defaults.Size.Width, Length = defaults.Size.Length };

    /// <summary>
    /// Gives <paramref name="settings"/> these plate sizes. The first is the nest's own plate; Auto
    /// Nest chooses among them all.
    /// </summary>
    public static BomGroupPlateSettings WithSizes(BomGroupPlateSettings settings, List<PlateOption> sizes)
    {
        settings.PlateSizes = sizes;
        settings.PlateWidth = sizes[0].Width;
        settings.PlateLength = sizes[0].Length;
        return settings;
    }

    /// <summary>
    /// Builds the group's nest (<see cref="BomNestBuilder.Build"/>) as New does: the saved defaults,
    /// then the machine with its clamps and <paramref name="supportGrid"/> in those units.
    /// </summary>
    public static BomNestBuildResult Build(
        BomImportGroup group,
        Material material,
        BomGroupPlateSettings plate,
        string jobName,
        NestDefaults defaults,
        MachineConfig machine,
        SupportGridSettings supportGrid,
        string madeBy) =>
        BomNestBuilder.Build(group, plate, jobName, nest =>
        {
            defaults.ApplyTo(nest);
            MachineSettingsSource.LoadClampSettings(machine).ApplyToNewNest(nest);
            MachineSettingsSource.AssignMachine(nest, machine, supportGrid);
            nest.MadeBy = madeBy;
        }, material);

    /// <summary>
    /// What Create Nests tells the user once the nests are on screen: the drawings that could
    /// not be imported, then what import said about those that were (one read from a
    /// paper-space layout, say). Null when there is neither.
    /// </summary>
    public static string ImportReport(
        int nestsCreated, IReadOnlyList<string> errors, IReadOnlyList<string> notes)
    {
        if (errors.Count == 0 && notes.Count == 0)
            return null;
        var sections = new List<string> { $"{nestsCreated} nest{Plural(nestsCreated)} created." };
        if (errors.Count > 0)
            sections.Add($"{errors.Count} drawing{Plural(errors.Count)} could not be imported:\n"
                + string.Join("\n", errors));
        if (notes.Count > 0)
            sections.Add("Check these drawings:\n" + string.Join("\n", notes));
        return string.Join("\n\n", sections);
    }

    private static string Plural(int count) => count == 1 ? "" : "s";
}
