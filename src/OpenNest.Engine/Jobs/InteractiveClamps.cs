using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Clamps;
using OpenNest.CNC;
using OpenNest.Converters;
using OpenNest.Geometry;
using OpenNest.Labels;

namespace OpenNest.Engine.Jobs;

/// <summary>
/// Interactive-path clamp keep-outs (Slice 4): the inflated rectangles and static obstacle
/// parts that make the single-plate fill, push and pack surfaces respect
/// <see cref="Plate.ClampZones"/> (mapped into the placement frame) like existing parts. Zones are never material: the fake
/// obstacle parts exist only inside a single call - they are never added to
/// <see cref="Plate.Parts"/>, plates, jobs or files.
/// </summary>
internal static class InteractiveClamps
{
    /// <summary>True when the plate has clamps or grain marks placed by hand: both keep parts out.</summary>
    public static bool HasZones(Plate plate) => plate.ClampZones.Count > 0 || plate.GrainMarkSpots.Count > 0;

    /// <summary>
    /// The plate's keep-outs in the parts' placement frame: its clamp zones (stored in sheet
    /// coordinates, see <see cref="ClampZoneFrame"/>), then the box of each grain mark placed by
    /// hand (<see cref="GrainMarks.KeepOuts"/>), which parts keep off as they keep off a clamp,
    /// so none is etched.
    /// </summary>
    public static IReadOnlyList<ClampZone> PlacementZones(Plate plate)
    {
        if (!HasZones(plate))
            return Array.Empty<ClampZone>();
        var marks = GrainMarks.KeepOuts(plate);
        var clamps = ClampZoneFrame.ToPlacement(plate);
        return marks.Count == 0 ? clamps : clamps.Concat(marks).ToList();
    }

    /// <summary>
    /// Raw keep-out rectangles in the parts' placement frame (<see cref="PlacementZones"/>),
    /// detached copies, capture order.
    /// </summary>
    public static IReadOnlyList<Box> ZoneRectangles(Plate plate)
    {
        var zones = PlacementZones(plate);
        if (zones.Count == 0)
            return Array.Empty<Box>();
        var boxes = new Box[zones.Count];
        for (var i = 0; i < boxes.Length; i++)
            boxes[i] = Copy(zones[i].Bounds);
        return boxes;
    }

    /// <summary>
    /// Placement keep-outs inflated by the full <see cref="Plate.ClampClearance"/> (at least
    /// <see cref="NestTolerances.SpacingSlack"/>, see <see cref="PlacementClearance"/>) - the same
    /// convention the Rectangles lane blocks and engines honor, so fill and pack produce
    /// placements with at least that clearance from the raw zone.
    /// </summary>
    public static IReadOnlyList<Box> ClearanceRectangles(Plate plate) =>
        InflateZones(plate, PlacementClearance(plate));

    /// <summary>
    /// How far placement holds parts off a zone: the clamp clearance, but never less than
    /// <see cref="NestTolerances.SpacingSlack"/>. A placement keep-out is then always at least
    /// the slack outside the validator's (<see cref="ValidationKeepOuts"/>), which absorbs the
    /// grid rounding of its outlines. Under the slack the validator's keep-out is the bare zone,
    /// so a part placed flush on a zero-clearance zone could read as entering it.
    /// </summary>
    private static double PlacementClearance(Plate plate) =>
        System.Math.Max(plate.ClampClearance, NestTolerances.SpacingSlack);

    /// <summary>
    /// The validator's exact C1 rectangle (NestLayoutCheck: clamp clearance less the shared
    /// spacing slack). Used by the service safety net so flush engine-clear placements are
    /// never filtered by rounding.
    /// </summary>
    public static IReadOnlyList<Box> ValidationKeepOuts(Plate plate) =>
        InflateZones(plate, System.Math.Max(0, plate.ClampClearance - NestTolerances.SpacingSlack));

    private static IReadOnlyList<Box> InflateZones(Plate plate, double clearance)
    {
        var zones = PlacementZones(plate);
        if (zones.Count == 0)
            return Array.Empty<Box>();
        var boxes = new Box[zones.Count];
        for (var i = 0; i < boxes.Length; i++)
            boxes[i] = zones[i].Bounds.Offset(clearance);
        return boxes;
    }

    /// <summary>
    /// Static obstacle parts for the directional push kernels: each zone grown square by
    /// the placement clearance (<see cref="ClearanceRectangles"/>), which the kernels then
    /// hold at zero spacing (never the part spacing). A round spacing offset would let a part
    /// tuck into the keep-out's corners.
    /// </summary>
    public static List<Part> ObstacleParts(Plate plate) =>
        ObstaclePartsFor(ZoneRectangles(plate), PlacementClearance(plate));

    /// <summary>Expander walls use the clamp clearance as a fixed floor,
    /// independent of the separation target or its final achieved spacing.</summary>
    public static List<Part> WallParts(Plate plate) =>
        ObstaclePartsFor(ZoneRectangles(plate), plate.ClampClearance);

    /// <summary>The rectangles of <see cref="WallParts"/>, in the same order.</summary>
    public static IReadOnlyList<Box> WallRectangles(Plate plate) =>
        InflateZones(plate, plate.ClampClearance);

    private static List<Part> ObstaclePartsFor(IReadOnlyList<Box> rectangles, double inflate)
    {
        var parts = new List<Part>(rectangles.Count);
        foreach (var box in rectangles)
        {
            var inflated = box.Offset(inflate);
            var drawing = RectangleDrawing(inflated.Length, inflated.Width);
            parts.Add(new Part(drawing, new Vector(inflated.Left, inflated.Bottom)));
        }
        return parts;
    }

    /// <summary>
    /// Exact material overlap oracle for the service safety net: part outline with its
    /// holes subtracted against the keep-out rectangle, matching the C1 checker's verdict
    /// (positive-area overlap only - flush contact is clear).
    /// </summary>
    public static bool MaterialInKeepOut(Part part, Box keepOut) =>
        new PartMaterial(part).InKeepOut(keepOut);

    public static bool MaterialsTooClose(Part first, Part second, double spacing) =>
        new PartMaterial(first).TooClose(new PartMaterial(second), spacing);

    /// <summary>
    /// A part's material as the checks above read it, built once on first use. A certification
    /// that tests one part against many neighbors holds one of these per part, so the part's
    /// profile and polygons are not rebuilt for every pair. The part must not move or change
    /// while this is in use.
    /// </summary>
    internal sealed class PartMaterial(Part part)
    {
        private ShapeProfile profile;
        private Polygon outer;
        private List<Polygon> holes;
        private NativeContours contours;

        private ShapeProfile Profile => profile ??= new ShapeProfile(PartGeometry.GetPartEntities(part));

        private Polygon Outer => outer ??= Profile.Perimeter.ToPolygonWithTolerance(0.001);

        private List<Polygon> Holes => holes ??= HolePolygons(Profile) ?? NoHoles;

        private static readonly List<Polygon> NoHoles = new();

        private static List<Polygon> HolesOrNull(List<Polygon> holes) => holes.Count == 0 ? null : holes;

        public bool InKeepOut(Box keepOut)
        {
            if (Profile.Perimeter == null)
                return true;
            // A keep-out below the polygon tolerance collapses in the tolerant test and would
            // read as clear (PM b0062c73); judge it tolerance-free instead.
            if (KeepOutOverlap.NeedsToleranceFreeTest(keepOut))
                return KeepOutOverlap.ProfileEnters(Profile, new Vector(0, 0), keepOut);
            var zoneProfile = new ShapeProfile(RectangleEntities(keepOut));
            if (zoneProfile.Perimeter == null)
                return true;
            return Collision.HasOverlap(
                Outer,
                zoneProfile.Perimeter.ToPolygonWithTolerance(0.001),
                HolesOrNull(Holes),
                HolePolygons(zoneProfile));
        }

        public bool TooClose(PartMaterial other, double spacing)
        {
            if (Profile.Perimeter == null || other.Profile.Perimeter == null)
                return true;
            if (Collision.HasOverlap(Outer, other.Outer, HolesOrNull(Holes), HolesOrNull(other.Holes)))
                return true;
            if (spacing <= NestTolerances.SpacingSlack)
                return false;
            // The profiles are already in world space. Facets at the polygons' tolerance understate
            // an arc gap by more than the slack, which would reject a pair placed at the spacing.
            return Contours.TooClose(other.Contours, spacing);
        }

        private NativeContours Contours => contours ??= NativeContours.Of(Profile, new Vector(0, 0));
    }

    private static List<Polygon> HolePolygons(ShapeProfile profile)
    {
        if (profile.Cutouts.Count == 0)
            return null;
        var holes = new List<Polygon>(profile.Cutouts.Count);
        foreach (var cutout in profile.Cutouts)
            holes.Add(cutout.ToPolygonWithTolerance(0.001));
        return holes;
    }

    // Built from lines, never a program: a program's opening rapid from the origin would join
    // the outline and stretch the keep-out into a wedge back to (0, 0), rejecting clear parts.
    private static List<Entity> RectangleEntities(Box box)
    {
        var bottomLeft = new Vector(box.Left, box.Bottom);
        var bottomRight = new Vector(box.Right, box.Bottom);
        var topRight = new Vector(box.Right, box.Top);
        var topLeft = new Vector(box.Left, box.Top);
        return new List<Entity>
        {
            new Line(bottomLeft, bottomRight),
            new Line(bottomRight, topRight),
            new Line(topRight, topLeft),
            new Line(topLeft, bottomLeft),
        };
    }

    private static Box Copy(Box box) => new(box.X, box.Y, box.Length, box.Width);

    // Rectangular obstacle drawings are immutable and shared across calls; rail clamps
    // all share one size, so this stays tiny. Key equality implies identical geometry.
    private static readonly ConcurrentDictionary<(double Length, double Width), Drawing> Drawings = new();

    private static Drawing RectangleDrawing(double length, double width) =>
        Drawings.GetOrAdd((length, width), size =>
        {
            var program = new Program();
            program.MoveTo(0, 0);
            program.LineTo(size.Length, 0);
            program.LineTo(size.Length, size.Width);
            program.LineTo(0, size.Width);
            program.LineTo(0, 0);
            return new Drawing("clamp-zone-obstacle", program);
        });
}
