using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenNest.Data;

namespace OpenNest.Desktop;

/// <summary>
/// The nest info dialog's one material box: a material and its grade as one choice
/// ("Mild Steel HR"), the thicknesses the nest's machine has on file for it, and the warning
/// shown when the machine has no cutting settings for the nest's material and thickness.
/// </summary>
public static class NestMaterialChoices
{
    /// <summary>A material and grade as the box shows them: "Mild Steel HR", or the name alone.</summary>
    public static string Text(string? name, string? grade) =>
        string.Join(" ", new[] { name?.Trim(), grade?.Trim() }.Where(s => !string.IsNullOrEmpty(s)));

    /// <summary>
    /// The box's list: every material and grade of <paramref name="machine"/> when it has any;
    /// otherwise every one in <paramref name="catalog"/> (all machines), then the
    /// <paramref name="postNames"/> no machine has. One per text ignoring case and spacing, sorted.
    /// </summary>
    public static IReadOnlyList<string> Texts(MachineConfig? machine, IEnumerable<MaterialConfig>? catalog,
        IEnumerable<string>? postNames)
    {
        if (machine?.Materials is { Count: > 0 } own)
            return Distinct(own.Select(m => Text(m.Name, m.Grade)));

        var materials = (catalog ?? Enumerable.Empty<MaterialConfig>()).Where(m => m != null).ToList();
        var onFile = materials.Select(m => SharedListNames.Key(m.Name)).ToHashSet();
        return Distinct(materials.Select(m => Text(m.Name, m.Grade))
            .Concat((postNames ?? Enumerable.Empty<string>()).Where(name => !onFile.Contains(SharedListNames.Key(name)))));
    }

    /// <summary>
    /// Splits the box's text into a material and grade: a listed choice of <paramref name="catalog"/>
    /// is its material and grade; otherwise the longest known material name
    /// (<paramref name="catalog"/>'s or <paramref name="postNames"/>) the text starts with is the
    /// material and the rest the grade; otherwise the whole text is the material.
    /// </summary>
    public static (string Name, string Grade) Parse(string? text, IEnumerable<MaterialConfig>? catalog,
        IEnumerable<string>? postNames)
    {
        var trimmed = (text ?? "").Trim();
        var key = SharedListNames.Key(trimmed);
        if (key.Length == 0)
            return ("", "");

        var materials = (catalog ?? Enumerable.Empty<MaterialConfig>()).Where(m => m != null).ToList();
        var listed = materials.FirstOrDefault(m => SharedListNames.Key(Text(m.Name, m.Grade)) == key);
        if (listed != null)
            return (listed.Name.Trim(), (listed.Grade ?? "").Trim());

        var name = materials.Select(m => m.Name)
            .Concat(postNames ?? Enumerable.Empty<string>())
            .Where(n => !string.IsNullOrWhiteSpace(n))
            .Select(n => n.Trim())
            .Where(n => key == SharedListNames.Key(n) || key.StartsWith(SharedListNames.Key(n) + " ", StringComparison.Ordinal))
            .OrderByDescending(n => SharedListNames.Key(n).Length)
            .FirstOrDefault();
        if (name == null)
            return (trimmed, "");

        // The grade is the typed text after as many words as the name has.
        var words = trimmed.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        var nameWords = SharedListNames.Key(name).Split(' ').Length;
        return (name, string.Join(" ", words.Skip(nameWords)));
    }

    /// <summary>
    /// The thicknesses <paramref name="machine"/> has on file for <paramref name="name"/>
    /// (<paramref name="grade"/> when set, otherwise its first grade, as cutting settings are
    /// found), in <paramref name="units"/>, thinnest first, each with its configured name
    /// ("16 ga"; blank when it has none); none without a machine or match.
    /// </summary>
    public static IReadOnlyList<(double Value, string Name)> MachineThicknesses(MachineConfig? machine, string? name,
        string? grade, Units units)
    {
        if (machine == null || string.IsNullOrWhiteSpace(name))
            return Array.Empty<(double, string)>();
        var material = string.IsNullOrWhiteSpace(grade) ? machine.GetMaterial(name) : machine.GetMaterial(name, grade);
        if (material == null)
            return Array.Empty<(double, string)>();

        var scale = Scale(machine.Units, units);
        return material.Thicknesses
            .Select(t => (Value: t.Value * scale, Name: (t.Name ?? "").Trim()))
            .Where(t => double.IsFinite(t.Value) && t.Value > 0)
            .OrderBy(t => t.Value)
            .ToList();
    }

    /// <summary>
    /// Why <paramref name="machine"/> has no cutting settings for the material and thickness
    /// (<see cref="MachineCuttingDefaults.Find(MachineConfig?, string?, string?, double, Units)"/>),
    /// so this PC's are used; null when it has them, or there is no machine, material or thickness
    /// to look for.
    /// </summary>
    public static string? MachineMismatch(MachineConfig? machine, string? name, string? grade, double thickness,
        Units units, string? thicknessName = null)
    {
        if (machine == null || string.IsNullOrWhiteSpace(name) || !double.IsFinite(thickness) || thickness <= 0)
            return null;
        if (MachineCuttingDefaults.Find(machine, name, grade, thickness, units) != null)
            return null;

        var machineName = string.IsNullOrWhiteSpace(machine.Name) ? "The nest's machine" : machine.Name.Trim();
        var material = Text(name, grade);
        var hasMaterial = string.IsNullOrWhiteSpace(grade) ? machine.GetMaterial(name) : machine.GetMaterial(name, grade);
        if (hasMaterial == null)
            return $"{machineName} has no {material}; this PC's cutting settings are used.";

        var value = thickness.ToString("0.####", CultureInfo.CurrentCulture) + " " + UnitsHelper.GetShortString(units);
        var shown = string.IsNullOrWhiteSpace(thicknessName) ? value : $"{thicknessName.Trim()} ({value})";
        return $"{machineName} has no {material} in {shown}; this PC's cutting settings are used.";
    }

    private static IReadOnlyList<string> Distinct(IEnumerable<string> texts) =>
        texts.Where(t => !string.IsNullOrWhiteSpace(t))
            .GroupBy(SharedListNames.Key)
            .Select(group => group.First())
            .OrderBy(t => t, StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static double Scale(UnitSystem from, Units to) => (from, to) switch
    {
        (UnitSystem.Inches, Units.Millimeters) => 25.4,
        (UnitSystem.Millimeters, Units.Inches) => 1 / 25.4,
        _ => 1,
    };
}
