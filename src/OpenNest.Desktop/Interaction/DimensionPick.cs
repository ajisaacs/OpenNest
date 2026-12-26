using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.Desktop.Interaction;

/// <summary>
/// What the user picked to dimension: a circle or arc (<see cref="Curve"/>), or a
/// <see cref="Distance"/> from the line <see cref="First"/> to <see cref="Anchor"/> on
/// <see cref="Second"/>.
/// </summary>
public sealed record DimensionPick
{
    public Entity Curve { get; private init; }
    public LinearMeasurement Distance { get; private init; }
    public Line First { get; private init; }
    public Entity Second { get; private init; }
    public DimensionAnchor Anchor { get; private init; }

    /// <summary>The diameter of a circle, or the radius of an arc that is not a full one.</summary>
    public static DimensionPick OfCurve(Entity curve) => new() { Curve = curve };

    /// <summary>The length of <paramref name="line"/>.</summary>
    public static DimensionPick OfLength(Line line) =>
        new() { Distance = LinearMeasure.Length(line), First = line };

    /// <summary>The distance between two lines.</summary>
    public static DimensionPick Between(Line first, Line second) => new()
    {
        Distance = LinearMeasure.Between(first, second),
        First = first,
        Second = second,
        Anchor = DimensionAnchor.Line,
    };

    /// <summary>The distance from a line extended to a snap point.</summary>
    public static DimensionPick ToPoint(Line first, DimensionSnap snap) => new()
    {
        Distance = LinearMeasure.ToPoint(first, snap.Point),
        First = first,
        Second = snap.Source,
        Anchor = LinearMeasure.AnchorAt(first, snap.Source, snap.Point),
    };

    /// <summary>The dimension laid out with its value at <paramref name="world"/>.</summary>
    /// <param name="world">Where the value, or a radius or diameter's leader, ends.</param>
    /// <param name="radialMinimum">
    /// How far a radius or diameter label stays from its curve and center.
    /// </param>
    public DimensionLayout LayoutAt(Vector world, double radialMinimum) =>
        Curve == null
            ? DimensionBuilder.Aligned(Distance, world)
            : DimensionBuilder.Layout(new[] { Curve }, RadialAt(world, radialMinimum));

    /// <summary>
    /// The dimension as a drawing stores it, placed as <see cref="LayoutAt"/> lays it out: the
    /// measured entities' IDs and the placement, never the value.
    /// </summary>
    public DrawingDimension StoredAt(Vector world, double radialMinimum)
    {
        if (Curve != null)
            return RadialAt(world, radialMinimum);
        var (offset, along) = Distance.PlacementAt(world);
        return new DrawingDimension
        {
            Kind = DimensionKind.Aligned,
            EntityId = First.Id,
            ToEntityId = Second?.Id ?? System.Guid.Empty,
            Anchor = Anchor,
            Offset = offset,
            Along = along,
        };
    }

    private DrawingDimension RadialAt(Vector world, double minimum)
    {
        var full = Curve is Circle || Curve is Arc arc && arc.IsFullCircle();
        var dimension = new DrawingDimension
        {
            Kind = full ? DimensionKind.Diameter : DimensionKind.Radius,
            EntityId = Curve.Id,
            Offset = minimum,
        };
        var layout = DimensionBuilder.Layout(new[] { Curve }, dimension);
        if (layout.IsValid)
            (dimension.Offset, dimension.Angle) = layout.RadialPlacementAt(world, minimum);
        return dimension;
    }
}
