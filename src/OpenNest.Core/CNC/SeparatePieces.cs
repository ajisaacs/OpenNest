using System.Collections.Generic;
using System.Linq;
using OpenNest.CNC.Posting;
using OpenNest.Converters;
using OpenNest.Geometry;

namespace OpenNest.CNC;

/// <summary>
/// Recognizes a drawing of several separate pieces, by the rule the posts pick outsides with
/// (<see cref="SeparateOutlines"/>). Lead-ins are placed for one outside with holes in it, so any
/// other piece would be pierced in its own material: no tool that chooses leads accepts one.
/// </summary>
public static class SeparatePieces
{
    /// <summary>Why nothing places lead-ins on such a drawing, and what to do instead.</summary>
    public const string LeadInRefusal =
        "This drawing holds separate pieces that would be cut as one part, with lead-ins starting inside "
        + "the smaller ones. On the Drawings tab, choose Edit Drawings in Converter and click Separate "
        + "to make each piece its own drawing, then place those instead of the combined part.";

    private const double ChordTolerance = 0.001;

    /// <summary>Whether the clean <paramref name="program"/> cuts separate pieces.</summary>
    public static bool In(Program program) => In(program.ToGeometry());

    /// <summary>
    /// Whether <paramref name="entities"/> outline separate pieces: a closed outline that nothing
    /// encloses, crosses or touches, besides the largest. The island a cut-through letter leaves in
    /// its hole, a hole that runs over the part's edge and a hole in an outline that does not close
    /// are not pieces. A supplied blank's cutouts lie in an outline that is never cut, so they are
    /// never pieces.
    /// </summary>
    public static bool In(IReadOnlyCollection<Entity> entities)
    {
        if (entities.Any(e => e.Layer == SpecialLayers.DisplayPerimeter))
            return false;
        var shapes = ShapeBuilder.GetShapes(entities.Where(IsOutline));
        if (shapes.Count < 2)
            return false;

        var largest = shapes.IndexOf(shapes.MaxBy(shape => shape.BoundingBox.Area()));
        var separate = SeparateOutlines.Find(shapes.Select(OutlineOf).ToList(), largest);
        return shapes.Where((_, i) => separate[i]).Any(piece => StandsApart(piece, shapes));
    }

    private static OutlinePath OutlineOf(Shape shape) =>
        new(shape.ToPolygonWithTolerance(ChordTolerance).Vertices, shape.IsClosed());

    private static bool StandsApart(Shape piece, List<Shape> shapes) =>
        shapes.All(other => other == piece
            || !other.Intersects(piece) && (other.IsClosed() || !other.BoundingBox.Contains(piece.BoundingBox)));

    private static bool IsOutline(Entity entity) =>
        entity.Layer == SpecialLayers.Cut || entity.Layer == SpecialLayers.Display || entity.Layer == SpecialLayers.Tab;
}
