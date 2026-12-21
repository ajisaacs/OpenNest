using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Converters;
using OpenNest.CutOffs;
using OpenNest.Desktop.Rendering;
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
}

/// <summary>A point the Dimension tool snaps to, in plate coordinates.</summary>
public readonly record struct DimensionSnap(Vector Point, DimensionSnapKind Kind, Entity Source);

/// <summary>
/// The geometry the plate Dimension tool can pick, read from a plate once (as
/// <see cref="FreeAreaFinder"/> reads it) and kept in plate coordinates: each produced part's
/// cut and etch entities (no leads, rapids, tabs or display-only geometry), the cut-off lines and
/// the sheet's edges. Snap points are the ends of lines and arcs, the middles of lines and the
/// centers of circles and arcs. Entities are copies, so nothing here touches the plate;
/// <see cref="IsCurrent"/> tells when the plate has changed since.
/// </summary>
public sealed class DimensionTargets
{
    private readonly List<Entity> entities = new();
    private readonly List<DimensionSnap> snaps = new();
    private readonly List<object> readFrom;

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

    /// <summary>The plate the targets were read from.</summary>
    public Plate Plate { get; }

    /// <summary>Every pickable line, arc and circle, in plate coordinates.</summary>
    public IReadOnlyList<Entity> Entities => entities;

    /// <summary>Every snap point of <see cref="Entities"/>.</summary>
    public IReadOnlyList<DimensionSnap> Snaps => snaps;

    /// <summary>
    /// Whether the plate still holds the geometry the targets were read from: the same sheet,
    /// and the same parts and cut-offs in the same order, places, rotations and programs.
    /// </summary>
    public bool IsCurrent() => readFrom.SequenceEqual(Fingerprint(Plate));

    /// <summary>
    /// What the targets are read from, cheap to compare: every part's place, rotation and
    /// program, every cut-off's program, and the sheet's size, outline and quadrant.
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
        foreach (var cutOff in plate.CutOffs)
        {
            var program = cutOff.Drawing?.Program;
            values.AddRange(new object[] { cutOff, program, program?.Codes.Count });
        }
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
    /// The snap point nearest <paramref name="world"/>, within <paramref name="tolerance"/>,
    /// or null.
    /// </summary>
    public DimensionSnap? SnapAt(Vector world, double tolerance)
    {
        DimensionSnap? nearest = null;
        var best = tolerance;
        foreach (var snap in snaps)
        {
            var distance = snap.Point.DistanceTo(world);
            if (distance > best)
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
        foreach (var entity in ConvertProgram.ToGeometry(part.Program))
        {
            if (!IsPickable(entity.Layer))
                continue;
            entity.Offset(part.Location);
            Add(entity);
        }
    }

    // The entities of ProgramGeometry.IsCutLayer and IsEtchLayer moves, less display-only ones.
    private static bool IsPickable(Layer layer) =>
        layer != SpecialLayers.Rapid
        && layer != SpecialLayers.Leadin
        && layer != SpecialLayers.Leadout
        && layer != SpecialLayers.Tab
        && layer != SpecialLayers.Display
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
