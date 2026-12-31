using System.Collections.Immutable;
using OpenNest.Bending;
using OpenNest.CNC;
using OpenNest.Converters;
using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.Reporting;

/// <summary>One part page of a printout. Values are detached from the nest.</summary>
/// <param name="Width">Bounding-box extent along Y.</param>
/// <param name="Length">Bounding-box extent along X.</param>
/// <param name="Area">Net part area (outside minus cutouts).</param>
/// <param name="CutLength">Length of every move the head cuts: cut, break, common-line and lead moves.</param>
/// <param name="PierceCount">Cut runs: each starts with a pierce after a rapid, mark or tab.</param>
/// <param name="Quantity">Required quantity; zero when the nest does not track one.</param>
/// <param name="Weight">Net weight of one part in <see cref="PartPrintoutSnapshot.WeightUnits"/>; null when unknown.</param>
public sealed record PrintoutPart(string Name, string Customer, double Width, double Length, double Area,
    double CutLength, int PierceCount, long Quantity, double? Weight, ReportGeometry Geometry)
{
    /// <summary>The radius and diameter dimensions saved with the drawing, in its program frame.</summary>
    public ImmutableArray<PrintoutRadialDimension> RadialDimensions { get; init; } = [];

    /// <summary>The length and distance dimensions saved with the drawing, in its program frame.</summary>
    public ImmutableArray<PrintoutLinearDimension> LinearDimensions { get; init; } = [];

    /// <summary>The drawing's bend lines, in its program frame.</summary>
    public ImmutableArray<PrintoutBend> Bends { get; init; } = [];

    /// <summary>
    /// The bends the press brake forms (<c>BendGroups</c>): bend lines on one line with the same
    /// direction, angle and radius are one bend.
    /// </summary>
    public ImmutableArray<PrintoutBendGroup> BendGroups { get; init; } = [];

    /// <summary>The program's etch (scribe) marks, in its program frame.</summary>
    public ImmutableArray<ReportContour> Marks { get; init; } = [];

    /// <summary>True when the part goes to forming after cutting (<c>Drawing.IsFormed</c>).</summary>
    public bool Formed { get; init; }

    /// <summary>True when the part is cut bottom side up (<c>Drawing.IsFlipped</c>).</summary>
    public bool Flipped { get; init; }

    /// <summary>
    /// Which side the tread is on, or that it is not set (<c>TreadPlate.LabelFor</c>); null when
    /// there is nothing to say.
    /// </summary>
    public string? Tread { get; init; }
}

/// <summary>
/// A bend line with its direction, its angle in degrees and its inside radius, each null when the
/// drawing does not say.
/// </summary>
public sealed record PrintoutBend(ReportPoint Start, ReportPoint End, string? Direction, double? Angle, double? Radius);

/// <summary>
/// One bend as the press brake forms it: its direction ("UP", "DOWN" or null), its overall
/// <paramref name="Span"/> from end to end and the <paramref name="BentLength"/> of material on it
/// (null when unknown), which is shorter when a notch or hole interrupts the bend.
/// </summary>
public sealed record PrintoutBendGroup(string? Direction, double Span, double? BentLength);

/// <summary>
/// A saved radius or diameter dimension, resolved against the drawing: a leader at
/// <paramref name="Angle"/> (radians) from the curve's center, ending <paramref name="Reach"/> from
/// it at the label. A radius leader starts at the center, a diameter's on the far side of the curve.
/// </summary>
public sealed record PrintoutRadialDimension(bool Diameter, ReportPoint Center, double Radius, double Angle, double Reach)
{
    public double Value => Diameter ? 2 * Radius : Radius;
}

/// <summary>
/// A saved length or distance dimension, resolved against the drawing: its line from
/// <paramref name="LineStart"/> to <paramref name="LineEnd"/>, beside the measured points.
/// <paramref name="OutsideLabel"/> is where on the line, extended, a value moved past an end sits;
/// null when it is centered.
/// </summary>
public sealed record PrintoutLinearDimension(ReportPoint MeasuredStart, ReportPoint MeasuredEnd,
    ReportPoint LineStart, ReportPoint LineEnd, ReportPoint? OutsideLabel, double Value);

/// <summary>A detached value snapshot of the parts to print, one page each.</summary>
public sealed record PartPrintoutSnapshot(string Title, string Material, double Thickness, string Units,
    DateTimeOffset GeneratedAt, ImmutableArray<PrintoutPart> Parts)
{
    /// <summary>
    /// The name the nest machine's config gives this thickness ("16 ga"), shown before the
    /// decimal; empty when it has none. The caller supplies it, as for the nest report.
    /// </summary>
    public string ThicknessName { get; init; } = "";

    /// <summary>Which bend angle the bend labels show; the caller supplies the user's choice.</summary>
    public PrintoutBendAngle BendAngle { get; init; } = PrintoutBendAngle.Both;

    /// <summary>"lb" for inch jobs, "kg" for millimeter jobs.</summary>
    public string WeightUnits => Units == "mm" ? "kg" : "lb";
}

/// <summary>
/// The angle a printout labels each bend with. A drawing stores the bend angle, measured from flat
/// as SolidWorks gives it (a right-angle bend is 90, a slight bend near 0); the press brake
/// simulator gives the included angle between the flanges, 180 less the bend angle.
/// </summary>
public enum PrintoutBendAngle
{
    /// <summary>The bend angle from flat, as SolidWorks gives it.</summary>
    Bend,

    /// <summary>The included angle between the flanges, as the press brake simulator gives it.</summary>
    Included,

    /// <summary>The bend angle, then the included angle.</summary>
    Both,
}

public static class PartPrintoutBuilder
{
    /// <summary>
    /// Captures <paramref name="drawings"/> (every non-cutoff drawing of the nest when null) in the
    /// given order. Material and thickness come from the nest, the drawing's own material being the
    /// fallback. <paramref name="catalogDensity"/> is the machine catalog density (lb/in^3) used
    /// when the nest material carries none. Capture synchronously while the drawings are stable.
    /// </summary>
    public static PartPrintoutSnapshot Capture(Nest nest, IEnumerable<Drawing>? drawings, DateTimeOffset generatedAt,
        double catalogDensity = 0)
    {
        ArgumentNullException.ThrowIfNull(nest);
        if (!double.IsFinite(nest.Thickness) || nest.Thickness < 0)
            throw new InvalidOperationException("Nest: thickness must be finite and nonnegative.");

        var selected = (drawings ?? nest.Drawings.Where(drawing => !drawing.IsCutOff)).ToList();
        if (selected.Count == 0)
            throw new InvalidOperationException("There are no drawings to print.");

        var parts = ImmutableArray.CreateBuilder<PrintoutPart>(selected.Count);
        foreach (var drawing in selected)
            parts.Add(CapturePart(drawing, nest, catalogDensity));

        var title = selected.Count == 1 ? $"{selected[0].Name} printout" : $"{nest.Name} part printouts";
        return new PartPrintoutSnapshot(title.Trim(), MaterialName(nest, selected), nest.Thickness,
            nest.Units == Units.Millimeters ? "mm" : "in", generatedAt, parts.MoveToImmutable());
    }

    private static PrintoutPart CapturePart(Drawing drawing, Nest nest, double catalogDensity)
    {
        ArgumentNullException.ThrowIfNull(drawing);
        var context = $"Drawing '{drawing.Name}'";
        var geometry = NestReportGeometry.Capture(drawing.Program, new Vector(), context);
        var (cutLength, pierces) = CutMetrics(drawing.Program);
        var area = drawing.Area;
        if (!double.IsFinite(area) || area < 0)
            throw new InvalidOperationException($"{context}: net part area is invalid.");
        var customer = string.IsNullOrWhiteSpace(drawing.Customer) ? nest.Customer : drawing.Customer;
        return new PrintoutPart(drawing.Name ?? "", customer?.Trim() ?? "", geometry.Bounds.Width,
            geometry.Bounds.Length, area, cutLength, pierces,
            System.Math.Max(drawing.Quantity.Required, 0), NestReportBuilder.PartWeight(drawing, nest, catalogDensity),
            geometry)
        {
            RadialDimensions = RadialDimensions(drawing),
            LinearDimensions = LinearDimensions(drawing),
            Bends = Bends(drawing),
            BendGroups = BendGroups(drawing, nest.Units),
            Marks = NestReportGeometry.CaptureMarks(drawing.Program!, new Vector(), context),
            Formed = drawing.IsFormed,
            Flipped = drawing.IsFlipped,
            Tread = TreadPlate.LabelFor(NestMaterial(nest, drawing), nest.Units, drawing),
        };
    }

    private static Material? NestMaterial(Nest nest, Drawing drawing) =>
        string.IsNullOrWhiteSpace($"{nest.Material?.Name}{nest.Material?.Grade}") ? drawing.Material : nest.Material;

    /// <summary>
    /// The drawing's bends mapped into its program frame (<c>Drawing.BendsInProgramFrame</c>), so
    /// they land on the part even when the program is offset or rotated. Degenerate bends and
    /// bends with nonfinite ends are left out.
    /// </summary>
    internal static ImmutableArray<PrintoutBend> Bends(Drawing drawing)
    {
        var result = ImmutableArray.CreateBuilder<PrintoutBend>();
        foreach (var bend in drawing.BendsInProgramFrame())
        {
            if (bend == null || !double.IsFinite(bend.StartPoint.X) || !double.IsFinite(bend.StartPoint.Y)
                || !double.IsFinite(bend.EndPoint.X) || !double.IsFinite(bend.EndPoint.Y)
                || bend.Length <= OpenNest.Math.Tolerance.Epsilon)
                continue;
            result.Add(new PrintoutBend(new ReportPoint(bend.StartPoint.X, bend.StartPoint.Y),
                new ReportPoint(bend.EndPoint.X, bend.EndPoint.Y),
                Direction(bend.Direction),
                bend.Angle is { } angle && double.IsFinite(angle) ? angle : null,
                bend.Radius is { } radius && double.IsFinite(radius) && radius > 0 ? radius : null));
        }
        return result.ToImmutable();
    }

    /// <summary>The bends the press brake forms from the drawing's bend lines, measured on its material.</summary>
    internal static ImmutableArray<PrintoutBendGroup> BendGroups(Drawing drawing, Units units) =>
        [
            .. OpenNest.Bending.BendGroups.Find(drawing, units).Select(group => new PrintoutBendGroup(
                Direction(group.Direction), group.Span, group.BentLength)),
        ];

    private static string? Direction(BendDirection direction) =>
        direction switch { BendDirection.Up => "UP", BendDirection.Down => "DOWN", _ => null };

    /// <summary>
    /// The drawing's saved dimensions that <paramref name="include"/> accepts, measured as the CAD
    /// Converter measures them: entities found by ID among the unsuppressed source entities with
    /// roles applied, so display-only geometry is not dimensioned. The layouts are in the source
    /// frame; <see cref="Drawing.ToProgramFrame"/> puts them on the part. Overall dimensions are
    /// always drawn, so saved ones add nothing; a dimension that cannot be resolved is left out, as
    /// the CAD Converter does not show it.
    /// </summary>
    private static List<(DrawingDimension Saved, DimensionLayout Layout)> SavedDimensions(Drawing drawing,
        Func<DrawingDimension, bool> include)
    {
        var saved = drawing.Dimensions?.Where(dimension => dimension != null && include(dimension)).ToList();
        if (saved == null || saved.Count == 0 || drawing.SourceEntities == null || drawing.Program == null)
            return [];

        var suppressed = drawing.SuppressedEntityIds ?? [];
        var entities = EntityRoles.ForProgram(
            drawing.SourceEntities.Where(entity => entity != null && !suppressed.Contains(entity.Id)), drawing.EntityRoles);
        return saved.Select(dimension => (dimension, DimensionBuilder.Layout(entities, dimension)))
            .Where(resolved => resolved.Item2.IsValid)
            .ToList();
    }

    /// <summary>The drawing's saved length and distance dimensions (<see cref="SavedDimensions"/>).</summary>
    internal static ImmutableArray<PrintoutLinearDimension> LinearDimensions(Drawing drawing)
    {
        ReportPoint Move(Vector point)
        {
            var moved = drawing.ToProgramFrame(point);
            return new ReportPoint(moved.X, moved.Y);
        }

        var result = ImmutableArray.CreateBuilder<PrintoutLinearDimension>();
        foreach (var (_, layout) in SavedDimensions(drawing, dimension => dimension.Kind == DimensionKind.Aligned))
        {
            Vector[] points = [layout.ExtensionStart, layout.ExtensionEnd, layout.LineStart, layout.LineEnd, layout.LabelPoint];
            if (points.All(point => double.IsFinite(point.X) && double.IsFinite(point.Y)))
                result.Add(new PrintoutLinearDimension(Move(layout.ExtensionStart), Move(layout.ExtensionEnd),
                    Move(layout.LineStart), Move(layout.LineEnd),
                    layout.OutsideLabel is { } outside ? Move(outside) : null, layout.Value));
        }
        return result.ToImmutable();
    }

    /// <summary>The drawing's saved radius and diameter dimensions (<see cref="SavedDimensions"/>).</summary>
    internal static ImmutableArray<PrintoutRadialDimension> RadialDimensions(Drawing drawing)
    {
        var result = ImmutableArray.CreateBuilder<PrintoutRadialDimension>();
        foreach (var (dimension, layout) in SavedDimensions(drawing, dimension => dimension.IsRadial))
        {
            var center = drawing.ToProgramFrame(layout.Center);
            var dimensioned = new PrintoutRadialDimension(layout.Kind == DimensionKind.Diameter,
                new ReportPoint(center.X, center.Y), layout.Radius, layout.Angle + drawing.Program!.Rotation,
                layout.Radius + dimension.Offset);
            if (double.IsFinite(dimensioned.Center.X) && double.IsFinite(dimensioned.Center.Y)
                && double.IsFinite(dimensioned.Radius) && double.IsFinite(dimensioned.Reach) && dimensioned.Reach > 0)
                result.Add(dimensioned);
        }
        return result.ToImmutable();
    }

    /// <summary>
    /// Walks the program as cut. Scribe/etch marks, tab spans and display-only moves are not cut,
    /// so they end a run, and the next cut move starts a new run with its own pierce. A display
    /// perimeter's tail is never cut.
    /// </summary>
    internal static (double Length, int Pierces) CutMetrics(Program program)
    {
        var length = 0.0;
        var pierces = 0;
        var cutting = false;
        foreach (var entity in ConvertProgram.ToGeometry(DisplayPerimeterTail.WithoutTail(program)))
        {
            if (!IsCut(entity.Layer))
            {
                cutting = false;
                continue;
            }
            length += entity.Length;
            if (!cutting)
                pierces++;
            cutting = true;
        }
        return (length, pierces);
    }

    private static bool IsCut(Layer layer) =>
        layer == SpecialLayers.Cut || layer == SpecialLayers.Break
        || layer == SpecialLayers.Leadin || layer == SpecialLayers.Leadout || layer == SpecialLayers.CommonLine;

    /// <summary>The nest material, else the drawings' material when they all share one.</summary>
    private static string MaterialName(Nest nest, IReadOnlyList<Drawing> drawings)
    {
        static string Name(Material? material) => $"{material?.Name} {material?.Grade}".Trim();

        var name = Name(nest.Material);
        if (name.Length > 0)
            return name;
        var names = drawings.Select(drawing => Name(drawing.Material)).Distinct().ToList();
        return names.Count == 1 ? names[0] : "";
    }
}
