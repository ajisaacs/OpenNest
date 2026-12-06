using OpenNest.CNC.Thermal;

namespace OpenNest.Data;

/// <summary>
/// The thermal properties heat estimates use for a nest material: the family preset
/// (<see cref="ThermalMaterial.ForName"/>) with each value the machine material catalogs
/// set replacing the preset's.
/// </summary>
public static class ThermalMaterialLookup
{
    private const double KilogramsPerCubicMeterPerPoundPerCubicInch = 27679.904710191;

    /// <summary>
    /// Each of conductivity, specific heat and density is the first positive value among the
    /// nest's machine's entries, then any machine's, for the name and grade; a blank grade takes
    /// any grade of the name. Unlike <see cref="MaterialDensityLookup"/>, another grade's values
    /// are never borrowed for a given grade: conductivity differs widely between grades.
    /// </summary>
    public static ThermalMaterial Resolve(
        string? name,
        string? grade,
        MachineConfig? machine,
        IEnumerable<MaterialConfig>? catalog
    )
    {
        var preset = ThermalMaterial.ForName($"{name} {grade}");
        if (string.IsNullOrWhiteSpace(name))
            return preset;

        var nameKey = SharedListNames.Key(name);
        var gradeKey = SharedListNames.Key(grade);
        var matches = (machine?.Materials ?? Enumerable.Empty<MaterialConfig>())
            .Concat(catalog ?? Enumerable.Empty<MaterialConfig>())
            .Where(m => m != null && SharedListNames.Key(m.Name) == nameKey
                && (gradeKey.Length == 0 || SharedListNames.Key(m.Grade) == gradeKey))
            .ToList();

        double? First(Func<MaterialConfig, double> value) => matches
            .Select(m => (double?)value(m))
            .FirstOrDefault(v => v > 0 && double.IsFinite(v.Value));

        var density = First(m => m.Density) * KilogramsPerCubicMeterPerPoundPerCubicInch;
        return preset with
        {
            Conductivity = First(m => m.ThermalConductivity) ?? preset.Conductivity,
            SpecificHeat = First(m => m.SpecificHeat) ?? preset.SpecificHeat,
            Density = density ?? preset.Density,
        };
    }
}
