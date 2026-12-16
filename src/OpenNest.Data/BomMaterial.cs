namespace OpenNest.Data;

/// <summary>
/// The material a BOM's one material cell stands for. A nest package's part list writes the
/// name and grade together ("Steel A36"), and machine settings are found by the two apart.
/// </summary>
public static class BomMaterial
{
    /// <summary>
    /// <paramref name="text"/> as a material name, unless only a name and grade on file
    /// together spell it (compared by <see cref="SharedListNames.Key"/>); then that name and grade.
    /// </summary>
    /// <param name="catalog">Materials on file, for example every machine's.</param>
    public static Material Resolve(string? text, IEnumerable<MaterialConfig?>? catalog)
    {
        var name = (text ?? "").Trim();
        var key = SharedListNames.Key(name);
        var materials = (catalog ?? []).OfType<MaterialConfig>().ToList();
        if (key.Length == 0 || materials.Any(m => SharedListNames.Key(m.Name) == key))
            return new Material(name);

        var match = materials.FirstOrDefault(m =>
            !string.IsNullOrWhiteSpace(m.Grade) && SharedListNames.Key($"{m.Name} {m.Grade}") == key);
        return match == null ? new Material(name) : new Material(match.Name.Trim(), match.Grade.Trim());
    }

    /// <summary>
    /// What a BOM may call the materials on file, for suggesting as the operator types:
    /// each name alone and with each of its grades, without repeats.
    /// </summary>
    public static IReadOnlyList<string> Names(IEnumerable<MaterialConfig?>? catalog)
    {
        var names = new List<string>();
        var seen = new HashSet<string>();
        foreach (var material in (catalog ?? []).OfType<MaterialConfig>())
        {
            foreach (var name in new[] { material.Name, $"{material.Name} {material.Grade}" })
            {
                if (!string.IsNullOrWhiteSpace(name) && seen.Add(SharedListNames.Key(name)))
                    names.Add(name.Trim());
            }
        }
        return names;
    }

    /// <summary>The material names on file, each once, for choosing one from a list.</summary>
    public static IReadOnlyList<string> MaterialNames(IEnumerable<MaterialConfig?>? catalog) =>
        Distinct((catalog ?? []).OfType<MaterialConfig>().Select(m => m.Name));

    /// <summary>
    /// The grades on file for the material <paramref name="text"/> stands for, whatever grade
    /// it names itself, each once; none when the material is not on file. A grade is left out
    /// when the name and grade together spell another material's name: one cell cannot say
    /// which is meant, and <see cref="Resolve"/> reads it as that name.
    /// </summary>
    public static IReadOnlyList<string> Grades(string? text, IEnumerable<MaterialConfig?>? catalog)
    {
        var materials = (catalog ?? []).OfType<MaterialConfig>().ToList();
        var name = Resolve(text, materials).Name;
        var key = SharedListNames.Key(name);
        if (key.Length == 0)
            return [];

        var names = materials.Select(m => SharedListNames.Key(m.Name)).ToHashSet();
        return Distinct(materials
            .Where(m => SharedListNames.Key(m.Name) == key)
            .Select(m => m.Grade)
            .Where(grade => !names.Contains(SharedListNames.Key($"{name} {grade}"))));
    }

    /// <summary>
    /// <paramref name="text"/> with <paramref name="grade"/> in place of any grade it names:
    /// the name and grade together, as <see cref="Resolve"/> reads them. A blank grade leaves
    /// the name alone.
    /// </summary>
    public static string WithGrade(string? text, string? grade, IEnumerable<MaterialConfig?>? catalog)
    {
        var name = Resolve(text, catalog).Name;
        return string.IsNullOrWhiteSpace(grade) ? name : $"{name} {grade.Trim()}";
    }

    /// <summary>
    /// The thicknesses <paramref name="machines"/> have on file for the materials
    /// <paramref name="texts"/> stand for (a text that names no grade takes every grade's),
    /// in <paramref name="units"/> whatever units each machine is set up in, ascending and
    /// each once. Every thickness on file when none of them is on file with a thickness, so
    /// there is always a list to choose from.
    /// </summary>
    public static IReadOnlyList<double> Thicknesses(
        IEnumerable<string?>? texts,
        IEnumerable<MachineConfig?>? machines,
        Units units)
    {
        var onFile = (machines ?? [])
            .OfType<MachineConfig>()
            .SelectMany(machine => (machine.Materials ?? [])
                .OfType<MaterialConfig>()
                .Select(material => (Material: material, Scale: MachineCuttingDefaults.Scale(machine.Units, units))))
            .ToList();
        var catalog = onFile.Select(m => m.Material).ToList();
        var wanted = (texts ?? []).Select(text => Resolve(text, catalog)).ToList();
        var theirs = onFile.Where(m => wanted.Any(w =>
            SharedListNames.Key(w.Name) == SharedListNames.Key(m.Material.Name)
            && (string.IsNullOrWhiteSpace(w.Grade)
                || SharedListNames.Key(w.Grade) == SharedListNames.Key(m.Material.Grade))));
        var values = Values(theirs);
        return values.Count > 0 ? values : Values(onFile);

        // Two machines' settings for one sheet are one choice, however their units round.
        static List<double> Values(IEnumerable<(MaterialConfig Material, double Scale)> from) =>
            from.SelectMany(m => (m.Material.Thicknesses ?? []).Select(t => t.Value * m.Scale))
                .Where(v => double.IsFinite(v) && v > 0)
                .GroupBy(v => System.Math.Round(v, 6))
                .Select(same => same.First())
                .OrderBy(v => v)
                .ToList();
    }

    private static List<string> Distinct(IEnumerable<string?> names)
    {
        var distinct = new List<string>();
        var seen = new HashSet<string>();
        foreach (var name in names)
        {
            if (!string.IsNullOrWhiteSpace(name) && seen.Add(SharedListNames.Key(name)))
                distinct.Add(name.Trim());
        }
        return distinct;
    }
}
