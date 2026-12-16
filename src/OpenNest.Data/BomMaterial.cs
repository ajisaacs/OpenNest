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
}
