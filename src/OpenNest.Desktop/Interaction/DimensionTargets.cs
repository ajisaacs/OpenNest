using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Converters;
using OpenNest.CutOffs;
using OpenNest.Desktop.Rendering;
using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.Desktop.Interaction;

/// <summary>What a <see cref="DimensionSnap"/> is on its entity.</summary>
public enum DimensionSnapKind
{
    /// <summary>An end of a line or arc.</summary>
    Endpoint,

    /// <summary>The middle of a line.</summary>
    Midpoint,

    /// <summary>The center of a circle or arc.</summary>
    Center,

    /// <summary>Where a circle or arc runs parallel to the line picked first.</summary>
    Tangent,
}

/// <summary>A point the Dimension tool snaps to, in plate coordinates.</summary>
public readonly record struct DimensionSnap(Vector Point, DimensionSnapKind Kind, Entity Source);

/// <summary>
/// The geometry a <see cref="DimensionPicker"/> can pick. A drawing's is the entities it is given
/// (<see cref="FromEntities"/>). A plate's is read from it once (as
/// <see cref="FreeAreaFinder"/> reads it) and kept in plate coordinates: each produced part's
/// cut and etch entities (no leads, rapids, tabs or supplied blank's outline), an edge its lead-in
/// splits as one, the cut-off lines and the sheet's edges. Snap points are the ends of lines and
/// arcs, the middles of lines and the centers of circles and arcs. A plate's entities are copies,
/// so nothing here touches it;
/// <see cref="IsCurrent"/> tells when the plate has changed since.
/// </summary>
public sealed class DimensionTargets
{
    private readonly List<Entity> entities = new();
    private readonly List<DimensionSnap> snaps = new();
    private readonly List<object> readFrom;

    /// <summary>Nothing to pick.</summary>
    public static DimensionTargets None { get; } = new(null);

    /// <summary>
    /// A drawing's lines, arcs and circles, as they are. One without an ID is left out: a stored
    /// dimension could not find it again.
    /// </summary>
    public static DimensionTargets FromEntities(IEnumerable<Entity> drawing)
    {
        var targets = new DimensionTargets(null);
        foreach (var entity in drawing.Where(e => e.Id != Guid.Empty))
            targets.Add(entity);
        return targets;
    }

    public DimensionTargets(Plate plate)
    {
        Plate = plate;
        readFrom = Fingerprint(plate);
        if (plate == null)
            return;
        foreach (var part in plate.Parts)
            AddPart(part);
        foreach (var cutOff in plate.CutOffs)
        {
            foreach (var stroke in CutOff.CutStrokes(cutOff.Drawing?.Program))
                Add(stroke);
        }
        AddSheet(plate);
    }

    /// <summary>The plate the targets were read from; null for a drawing's.</summary>
    public Plate Plate { get; }

    /// <summary>Every pickable line, arc and circle, in plate coordinates.</summary>
    public IReadOnlyList<Entity> Entities => entities;

    /// <summary>Every snap point of <see cref="Entities"/>.</summary>
    public IReadOnlyList<DimensionSnap> Snaps => snaps;

    /// <summary>
    /// Whether the plate still holds the geometry the targets were read from: the same sheet,
    /// and the same parts in the same order, places, rotations and programs (rebuilt cut-offs
    /// replace their parts, which the tool hears as plate events).
    /// </summary>
    public bool IsCurrent() => readFrom.SequenceEqual(Fingerprint(Plate));

    /// <summary>
    /// What the targets are read from, cheap to compare: every part's place, rotation and
    /// program, and the sheet's size, outline and quadrant.
    /// </summary>
    private static List<object> Fingerprint(Plate plate)
    {
        var values = new List<object>();
        if (plate == null)
            return values;
        values.AddRange(new object[] { plate.Size, plate.Outline, plate.Quadrant });
        foreach (var part in plate.Parts)
        {
            values.AddRange(new object[]
            {
                part, part.Location, part.Rotation, part.IsProduced, part.Program,
                part.Program?.Codes.Count,
            });
        }
        // Cut-offs need no entries: rebuilding them replaces their parts on the plate, which
        // raises the part events the tool already watches.
        return values;
    }

    /// <summary>
    /// The entity nearest <paramref name="world"/>, within <paramref name="tolerance"/>, or null.
    /// </summary>
    public Entity EntityAt(Vector world, double tolerance)
    {
        Entity nearest = null;
        var best = tolerance;
        foreach (var entity in entities)
        {
            var distance = entity.ClosestPointTo(world).DistanceTo(world);
            if (distance > best)
                continue;
            best = distance;
            nearest = entity;
        }
        return nearest;
    }

    /// <summary>
    /// The point nearest <paramref name="world"/>, within <paramref name="tolerance"/>, that has
    /// a distance from <paramref name="first"/> extended: a snap point or a curve's tangent
    /// point. Null when there is none.
    /// </summary>
    public DimensionSnap? SnapFrom(Line first, Vector world, double tolerance) =>
        Nearest(first, world, tolerance, snaps.Concat(
            entities.Where(e => e is not Line).SelectMany(e => Tangents(first, e))));

    /// <summary>
    /// The tangent point or center of <paramref name="curve"/> nearest <paramref name="world"/>
    /// that has a distance from <paramref name="first"/> extended, however far from the pointer;
    /// null when there is none.
    /// </summary>
    public DimensionSnap? CurveSnapFrom(Line first, Entity curve, Vector world)
    {
        return Nearest(first, world, double.PositiveInfinity,
            Centers(curve).Concat(Tangents(first, curve)));
    }

    /// <summary>
    /// The tangent point of <paramref name="curve"/> within <paramref name="tolerance"/> of
    /// <paramref name="clicked"/> (none when that is null), else its center; null when that has no
    /// distance from <paramref name="line"/> extended.
    /// </summary>
    public DimensionSnap? CurvePointFrom(Line line, Entity curve, Vector clicked, double? tolerance) =>
        (tolerance is { } near ? Nearest(line, clicked, near, Tangents(line, curve)) : null)
            ?? Nearest(line, clicked, double.PositiveInfinity, Centers(curve));

    private IEnumerable<DimensionSnap> Centers(Entity curve) =>
        snaps.Where(s => s.Kind == DimensionSnapKind.Center && ReferenceEquals(s.Source, curve));

    private static IEnumerable<DimensionSnap> Tangents(Line first, Entity curve) =>
        LinearMeasure.TangentPoints(first, curve)
            .Select(point => new DimensionSnap(point, DimensionSnapKind.Tangent, curve));

    // Of points equally near, the last one wins.
    private static DimensionSnap? Nearest(Line first, Vector world, double tolerance,
        IEnumerable<DimensionSnap> candidates)
    {
        DimensionSnap? nearest = null;
        var best = tolerance;
        foreach (var snap in candidates)
        {
            var distance = snap.Point.DistanceTo(world);
            if (distance > best || !LinearMeasure.ToPoint(first, snap.Point).IsValid)
                continue;
            best = distance;
            nearest = snap;
        }
        return nearest;
    }

    private void AddPart(Part part)
    {
        // Cut-off parts are picked as their strokes; display-only parts are never cut.
        if (!part.IsProduced || part.Program == null)
            return;
        var contour = new List<Entity>();
        foreach (var entity in ConvertProgram.ToGeometry(part.Program))
        {
            if (IsPickable(entity.Layer))
            {
                entity.Offset(part.Location);
                contour.Add(entity);
            }
            else if (entity.Layer != SpecialLayers.Tab)
                AddContour(contour);
        }
        AddContour(contour);
    }

    /// <summary>
    /// Adds the moves of one contour and empties the list. A lead-in entering in the middle of an
    /// edge splits it into the contour's first and last moves; they are added as the one edge.
    /// </summary>
    private void AddContour(List<Entity> contour)
    {
        if (contour.Count > 2 && JoinAtSeam(contour[^1], contour[0]) is { } joined)
        {
            contour[0] = joined;
            contour.RemoveAt(contour.Count - 1);
        }
        contour.ForEach(Add);
        contour.Clear();
    }

    /// <summary>
    /// The one line or arc that <paramref name="last"/> and then <paramref name="first"/> run
    /// along, or null when they do not meet or turn where they do.
    /// </summary>
    private static Entity JoinAtSeam(Entity last, Entity first)
    {
        if (last.Layer != first.Layer)
            return null;
        if (last is Line from && first is Line to)
        {
            var joined = new Line(from.StartPoint, to.EndPoint)
            {
                Layer = to.Layer,
                Color = to.Color,
            };
            // On the joined line, between its ends: the edge runs straight on through the seam.
            return from.EndPoint == to.StartPoint
                && joined.ClosestPointTo(to.StartPoint) == to.StartPoint
                ? joined
                : null;
        }
        if (last is Arc start && first is Arc end
            && start.EndPoint() == end.StartPoint()
            && start.Center == end.Center)
        {
            return new Arc(end.Center, end.Radius, start.StartAngle, end.EndAngle, end.IsReversed)
            {
                Layer = end.Layer,
                Color = end.Color,
            };
        }
        return null;
    }

    // The entities of ProgramGeometry.IsCutLayer and IsEtchLayer moves, less a supplied blank's
    // outline. Display is a cut here: applying lead-ins puts every contour on it, and a drawing's
    // display-only entities are never in its program.
    private static bool IsPickable(Layer layer) =>
        layer != SpecialLayers.Rapid
        && layer != SpecialLayers.Leadin
        && layer != SpecialLayers.Leadout
        && layer != SpecialLayers.Tab
        && layer != SpecialLayers.DisplayPerimeter;

    /// <summary>
    /// The sheet's edges: an outlined sheet's outline and obstacle edges, placed in the plate's
    /// quadrant as the plate view draws them, otherwise the sheet rectangle's.
    /// </summary>
    private void AddSheet(Plate plate)
    {
        if (plate.Outline == null)
        {
            var sheet = PlateOverlays.Sheet(plate);
            AddPolygon(new[]
            {
                new Vector(sheet.Left, sheet.Bottom),
                new Vector(sheet.Right, sheet.Bottom),
                new Vector(sheet.Right, sheet.Top),
                new Vector(sheet.Left, sheet.Top),
            });
            return;
        }
        AddPolygon(PlateOverlays.PlaceOutline(plate, plate.Outline.Points));
        foreach (var obstacle in plate.Outline.Obstacles)
            AddPolygon(PlateOverlays.PlaceOutline(plate, obstacle));
    }

    private void AddPolygon(IReadOnlyList<Vector> corners)
    {
        for (var i = 0; i < corners.Count; i++)
            Add(new Line(corners[i], corners[(i + 1) % corners.Count]));
    }

    private void Add(Entity entity)
    {
        switch (entity)
        {
            case Line line:
                if (line.StartPoint.DistanceTo(line.EndPoint) <= Math.Tolerance.Epsilon)
                    return;
                snaps.Add(new DimensionSnap(line.StartPoint, DimensionSnapKind.Endpoint, line));
                snaps.Add(new DimensionSnap(line.EndPoint, DimensionSnapKind.Endpoint, line));
                snaps.Add(new DimensionSnap(line.MidPoint, DimensionSnapKind.Midpoint, line));
                break;
            case Arc arc:
                snaps.Add(new DimensionSnap(arc.StartPoint(), DimensionSnapKind.Endpoint, arc));
                snaps.Add(new DimensionSnap(arc.EndPoint(), DimensionSnapKind.Endpoint, arc));
                snaps.Add(new DimensionSnap(arc.Center, DimensionSnapKind.Center, arc));
                break;
            case Circle circle:
                snaps.Add(new DimensionSnap(circle.Center, DimensionSnapKind.Center, circle));
                break;
            default:
                return;
        }
        // Radius and diameter layouts find their curve by ID.
        if (entity.Id == Guid.Empty)
            entity.Id = Guid.NewGuid();
        entities.Add(entity);
    }
}
