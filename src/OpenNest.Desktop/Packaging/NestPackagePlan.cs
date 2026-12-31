using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using OpenNest.Converters;
using OpenNest.Data;
using OpenNest.Dimensions;
using OpenNest.Geometry;
using OpenNest.IO;
using OpenNest.Math;

namespace OpenNest.Desktop.Packaging;

/// <summary>
/// One drawing as the package lists it. The same drawing in several nests of one material is one
/// part with their quantities added.
/// </summary>
public sealed record NestPackagePart
{
    /// <summary>The drawing's own name.</summary>
    public string OriginalName { get; init; } = "";

    /// <summary>The name in the part list and on the reports.</summary>
    public string Name { get; init; } = "";

    /// <summary>The part file's name without its extension; <see cref="Name"/> unless a file name cannot hold it.</summary>
    public string FileName { get; init; } = "";

    public string OriginalCustomer { get; init; } = "";

    public int Quantity { get; init; }

    public string Material { get; init; } = "";

    public string Thickness { get; init; } = "";

    /// <summary>The folder under Parts, such as "Steel A36 - 3-8 in (0.375)".</summary>
    public string Folder { get; init; } = "";

    /// <summary>The names of the nests it is in.</summary>
    public IReadOnlyList<string> NestNames { get; init; } = Array.Empty<string>();

    /// <summary>Holes smaller than the material is thick, which a laser cannot cut, as "2 x 0.2"; blank when none.</summary>
    public string SmallHoles { get; init; } = "";

    internal Drawing Drawing { get; init; }

    internal Units Units { get; init; }
}

/// <summary>
/// What a package of some nests will hold: its parts under the names they will have, the nests'
/// names, and what the sender should know first. Building one only reads the nests.
/// </summary>
public sealed class NestPackagePlan
{
    // Each listed drawing's place in Parts, by reference: two nests may hold different drawings of one name.
    private readonly IReadOnlyDictionary<Drawing, int> indexes;

    private NestPackagePlan(IReadOnlyList<NestPackagePart> parts, IReadOnlyDictionary<Drawing, int> indexes,
        IReadOnlyList<string> nestNames, IReadOnlyList<string> warnings)
    {
        this.indexes = indexes;
        Parts = parts;
        NestNames = nestNames;
        Warnings = warnings;
    }

    public IReadOnlyList<NestPackagePart> Parts { get; }

    /// <summary>Why these nests cannot be packaged at all, or null.</summary>
    internal string Refusal { get; private init; }

    /// <summary>The name each nest gets in the package, in the order given.</summary>
    public IReadOnlyList<string> NestNames { get; }

    /// <summary>What to check before sending the package; the sender's to read, with original names.</summary>
    public IReadOnlyList<string> Warnings { get; }

    /// <summary>The part <paramref name="drawing"/> of the planned nests is listed as; null when it was left out.</summary>
    internal NestPackagePart PartOf(Drawing drawing) =>
        indexes.TryGetValue(drawing, out var index) ? Parts[index] : null;

    /// <summary>Plans the package; <paramref name="machines"/> are every machine on file, for thickness names.</summary>
    public static NestPackagePlan Build(IReadOnlyList<Nest> nests, NestPackageOptions options, IReadOnlyList<MachineConfig> machines)
    {
        ArgumentNullException.ThrowIfNull(nests);
        ArgumentNullException.ThrowIfNull(options);
        machines ??= Array.Empty<MachineConfig>();
        var warnings = new List<string>();
        var parts = new List<NestPackagePart>();
        var fileNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var excluded = new HashSet<string>(options.Exclude ?? Array.Empty<string>(), StringComparer.Ordinal);
        var indexes = new Dictionary<Drawing, int>(ReferenceEqualityComparer.Instance);
        var number = 0;

        foreach (var nest in nests)
        {
            var machine = FindMachine(nest, machines);
            if (nest.Machine != null && machine == null)
                warnings.Add($"{nest.Name}: its machine ({nest.Machine.Name}) was not found, so weights may be missing from the report.");
            var material = $"{nest.Material?.Name} {nest.Material?.Grade}".Trim();
            var (folderThickness, thickness) = ThicknessLabels(nest, NestReportExport.ThicknessName(machine, nest));
            var folder = FileSafe(material.Length == 0 ? folderThickness : $"{material} - {folderThickness}");

            foreach (var drawing in nest.Drawings.Where(d => !d.IsCutOff).OrderBy(d => d.Name, StringComparer.Ordinal))
            {
                var name = drawing.Name ?? "";
                if (excluded.Contains(name))
                    continue;
                var quantity = drawing.Quantity.Required > 0 ? drawing.Quantity.Required : drawing.Quantity.Nested;
                if (quantity <= 0)
                {
                    warnings.Add($"{name} has no quantity and is not on {nest.Name}'s plates; it was left out.");
                    continue;
                }
                if (drawing.Quantity.Nested != quantity)
                    warnings.Add($"{name}: the part list asks for {quantity}, but {nest.Name}'s plates hold {drawing.Quantity.Nested}.");

                var same = parts.FindIndex(p => p.Folder == folder && p.OriginalName == name && SameGeometry(p, drawing, nest.Units)
                    && !AreOppositeOnTreadPlate(nest, p.Drawing, drawing));
                indexes[drawing] = same >= 0 ? same : parts.Count;
                var customer = string.IsNullOrWhiteSpace(drawing.Customer) ? nest.Customer?.Trim() ?? "" : drawing.Customer.Trim();
                if (same >= 0)
                {
                    parts[same] = parts[same] with
                    {
                        Quantity = parts[same].Quantity + quantity,
                        // The side one of them names is the part's, so the other side stays apart.
                        Drawing = parts[same].Drawing.TreadSide == TreadSide.NotSet ? drawing : parts[same].Drawing,
                        NestNames = parts[same].NestNames.Append(nest.Name ?? "").ToList(),
                        OriginalCustomer = string.Join(", ", parts[same].OriginalCustomer.Split(", ").Append(customer)
                            .Where(c => c.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)),
                    };
                    continue;
                }

                var shown = options.GenericPartNames ? $"{options.Name.Trim()}-{++number:00}" : name;
                var entities = drawing.Program == null ? new List<Entity>() : ConvertProgram.ToGeometry(drawing.Program);
                var smallHoles = string.Join(", ", DrillMarks.TooSmall(HoleTable.Build(entities), nest.Thickness)
                    .Select(s => $"{s.Quantity} x {Number(s.Diameter)}"));
                if (smallHoles.Length > 0)
                    warnings.Add($"{name}: holes smaller than the material is thick ({smallHoles}); a laser shop may not be able to cut them.");
                if (!options.WritesMarks && HasDrillMarks(entities))
                    warnings.Add($"{name}: its etched drill centers are left out with the other etch marks; tell the shop where to drill.");

                // The list, the reports and the files must tell every part apart the same way, so a name
                // whose file name is taken is numbered everywhere, not only on the file.
                var fileName = Unique(FileSafe(shown), fileNames);
                shown += fileName[FileSafe(shown).Length..];
                if (!options.GenericPartNames && parts.Any(p => p.OriginalName == name))
                    warnings.Add($"{name}: the nests hold different parts of this name; the one in {nest.Name} is called {shown}.");
                if (!options.GenericPartNames && options.ReplacementCustomer != null
                    && Customers(nests).FirstOrDefault(c => c.Length > 1 && name.Contains(c, StringComparison.OrdinalIgnoreCase)) is { } shows)
                    warnings.Add($"{name}: its name may give away the customer ({shows}).");

                parts.Add(new NestPackagePart
                {
                    OriginalName = name,
                    Name = shown,
                    FileName = fileName,
                    OriginalCustomer = customer,
                    Quantity = quantity,
                    Material = material,
                    Thickness = thickness,
                    Folder = folder,
                    NestNames = new[] { nest.Name ?? "" },
                    SmallHoles = smallHoles,
                    Drawing = drawing,
                    Units = nest.Units,
                });
            }
        }

        return new NestPackagePlan(parts, indexes, PackagedNestNames(nests, options), warnings.Distinct().ToList())
        {
            Refusal = TwoOfOneName(nests),
        };
    }

    /// <summary>Every customer the nests and their drawings name.</summary>
    internal static IEnumerable<string> Customers(IReadOnlyList<Nest> nests) =>
        nests.Select(n => n.Customer).Concat(nests.SelectMany(n => n.Drawings).Select(d => d.Customer))
            .Where(c => !string.IsNullOrWhiteSpace(c)).Select(c => c.Trim()).Distinct(StringComparer.OrdinalIgnoreCase);

    // Renaming a drawing can leave two of one name. A reopened nest keeps only one of them in its
    // drawings while the other's parts stay on the plates, so those parts would go missing here.
    internal static string TwoOfOneName(IReadOnlyList<Nest> nests)
    {
        foreach (var nest in nests)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            var drawings = nest.Drawings.Concat(nest.Plates.SelectMany(p => p.Parts).Select(p => p.BaseDrawing))
                .Where(d => d != null && !d.IsCutOff).Distinct<Drawing>(ReferenceEqualityComparer.Instance);
            foreach (var drawing in drawings)
                if (!names.Add(drawing.Name ?? ""))
                    return $"{nest.Name} has two drawings named '{drawing.Name}'. Rename one of them first.";
        }
        return null;
    }

    /// <summary>The nest's machine among <paramref name="machines"/>, or null.</summary>
    internal static MachineConfig FindMachine(Nest nest, IReadOnlyList<MachineConfig> machines) =>
        nest.Machine == null ? null : machines.FirstOrDefault(m => m != null && m.Id == nest.Machine.Id);

    /// <summary><paramref name="name"/> with each character a file name cannot hold made a dash.</summary>
    public static string FileSafe(string name)
    {
        // Windows' set on every system: the package is opened on other people's computers.
        var safe = new string((name ?? "").Select(c => c < ' ' || "<>:\"/\\|?*".Contains(c) ? '-' : c).ToArray()).Trim().TrimEnd('.');
        return safe.Length == 0 ? "unnamed" : safe;
    }

    /// <summary><paramref name="name"/>, or with " (2)", " (3)"... when <paramref name="taken"/> has it; adds it.</summary>
    internal static string Unique(string name, HashSet<string> taken)
    {
        var unique = name;
        for (var i = 2; !taken.Add(unique); i++)
            unique = $"{name} ({i})";
        return unique;
    }

    // A nest keeps its name unless names are being hidden; then one nest is named after the package
    // and several get a letter each.
    private static List<string> PackagedNestNames(IReadOnlyList<Nest> nests, NestPackageOptions options)
    {
        if (!options.IsAnonymous)
            return nests.Select(n => n.Name ?? "").ToList();
        var name = options.Name.Trim();
        return nests.Count == 1
            ? new List<string> { name }
            : nests.Select((_, i) => $"{name}-{Letters(i)}").ToList();
    }

    // A to Z, then AA, AB...
    private static string Letters(int index) =>
        (index >= 26 ? Letters(index / 26 - 1) : "") + (char)('A' + index % 26);

    // Cut from tread plate the other way up, the same outline is another part.
    private static bool AreOppositeOnTreadPlate(Nest nest, Drawing a, Drawing b) =>
        TreadPlate.IsTreadPlate(nest, b)
        && a.TreadSide != TreadSide.NotSet
        && a.TreadSide == TreadPlate.Flipped(b.TreadSide);

    private static bool SameGeometry(NestPackagePart part, Drawing drawing, Units units) =>
        part.Units == units && GeometryKey(part.Drawing, units) == GeometryKey(drawing, units);

    private static string GeometryKey(Drawing drawing, Units units) =>
        DrawingPackage.GeometryKey(DrawingPackage.Write(drawing, units));

    // A drill center is two equal etched lines crossing square at their middles (DrillMarks.CenterMark).
    // Its tag is not saved with the nest, so it is known by its shape.
    private static bool HasDrillMarks(IEnumerable<Entity> entities)
    {
        var marks = entities.OfType<Line>().Where(l => SpecialLayers.IsMark(l.Layer)).ToList();
        return marks.Where((a, i) => marks.Skip(i + 1).Any(b => IsCross(a, b))).Any();
    }

    private static bool IsCross(Line a, Line b)
    {
        var alongA = a.EndPoint - a.StartPoint;
        var alongB = b.EndPoint - b.StartPoint;
        var lengthA = a.StartPoint.DistanceTo(a.EndPoint);
        var lengthB = b.StartPoint.DistanceTo(b.EndPoint);
        return lengthA > Tolerance.Epsilon
            && System.Math.Abs(lengthA - lengthB) <= Tolerance.ChainTolerance
            && Middle(a).DistanceTo(Middle(b)) <= Tolerance.ChainTolerance
            && System.Math.Abs(alongA.X * alongB.X + alongA.Y * alongB.Y) <= Tolerance.ChainTolerance * lengthA;
    }

    private static Vector Middle(Line line) =>
        new((line.StartPoint.X + line.EndPoint.X) / 2, (line.StartPoint.Y + line.EndPoint.Y) / 2);

    private static string Number(double value) => value.ToString("0.####", CultureInfo.InvariantCulture);

    // "3-8 in (0.375)" for a folder and 0.375" (3/8) for the list; "16GA (0.06)" and 0.06" (16GA);
    // plain "6 mm" in a millimeter nest, whose decimal says it all.
    private static (string Folder, string List) ThicknessLabels(Nest nest, string name)
    {
        var number = nest.Thickness.ToString(nest.Units == Units.Millimeters ? "0.###" : "0.000", CultureInfo.InvariantCulture);
        if (!(nest.Thickness > 0))
            return ("thickness not set", "not set");
        if (nest.Units == Units.Millimeters)
            return ($"{number} mm", $"{number} mm");
        // Fraction names end in an inch mark (3/8"), which the labels supply themselves.
        var label = (name ?? "").Trim().TrimEnd('"').Trim();
        if (label.Length == 0)
            return ($"{number} in", $"{number}\"");
        if (label.EndsWith("ga", StringComparison.OrdinalIgnoreCase))
        {
            label = label[..^2].Trim() + "GA";
            return ($"{label} ({number})", $"{number}\" ({label})");
        }
        return ($"{label.Replace('/', '-')} in ({number})", $"{number}\" ({label})");
    }
}
