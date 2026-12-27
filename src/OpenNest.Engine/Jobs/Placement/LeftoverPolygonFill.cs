#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using Clipper2Lib;
using OpenNest.Clamps;
using OpenNest.Engine.Jobs.Adapters;
using OpenNest.Engine.NestingEngines.Irregular;
using OpenNest.Geometry;

namespace OpenNest.Engine.Jobs.Placement;

/// <summary>
/// The leftover fill's polygon pass: packs what the free-rectangle pass left unplaced into the
/// plate's true free space. The free rectangles treat each part's whole bounding box as full,
/// so room inside an L-shaped part, between curved edges or under a box's overhang is never
/// offered; here the plate's work area less the keep-outs and the real outline of every part
/// already on it (grown by the part spacing) is the Irregular engine's
/// <see cref="PackBoundary"/>, packed by its <see cref="FrontierPacker"/> as an outlined sheet
/// is. Each packing is certified clear (<see cref="PlateFillService.CertifyClear"/>) exactly as
/// the rectangle pass's fills are, the keep-outs included; the variant certifying the most part
/// area wins, priority by priority (<see cref="Better"/>).
/// </summary>
internal static class LeftoverPolygonFill
{
    /// <summary>Part area two packings may differ by and still tie; the earlier variant keeps it.</summary>
    private const double AreaTie = 1e-9;

    /// <summary>Most a part already on the plate is flattened outside its arcs: room the pass
    /// gives up next to a curve, far less than the bounding boxes the free rectangles take.</summary>
    private const double OccupiedTolerance = 0.01;

    /// <summary>Miter limit of the occupants' offset; a sharper corner is squared off at the
    /// offset distance, still enclosing the round offset.</summary>
    private const double MiterLimit = 2;

    /// <summary>
    /// Certified parts for <paramref name="items"/> (each quantity the copies still wanted) in
    /// the free space of <paramref name="plate"/> beside its parts, <paramref name="accepted"/>
    /// and <paramref name="keepOuts"/> (rectangles in the parts' frame, already grown by their
    /// clearance). Neither the plate nor <paramref name="accepted"/> is changed.
    /// </summary>
    public static List<Part> Fill(Plate plate, IReadOnlyList<NestItem> items, IReadOnlyList<Box> keepOuts,
        IReadOnlyList<Part> accepted, CancellationToken token)
    {
        ArgumentNullException.ThrowIfNull(plate);
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(keepOuts);
        ArgumentNullException.ThrowIfNull(accepted);
        var demand = items.Where(i => i?.Drawing != null && i.Quantity > 0).ToList();
        if (demand.Count == 0)
            return new List<Part>();
        var spacing = System.Math.Max(0, plate.PartSpacing);
        var work = plate.WorkArea();
        if (work.Length <= 0 || work.Width <= 0)
            return new List<Part>();
        var stock = KeepOutStock(work, spacing, keepOuts);
        var flush = FlushSides.Apply(stock);
        var free = FreeMaterial(plate, work, accepted, spacing, flush);
        var room = new FreeRoom(Clipper.Difference(free, new PathsD(keepOuts.Select(Rectangle)), FillRule.NonZero,
            NoFitCache.Precision));
        demand.RemoveAll(item => !room.MayHold(item.Drawing));
        if (demand.Count == 0)
            return new List<Part>();
        token.ThrowIfCancellationRequested();

        var drawings = new Dictionary<string, Drawing>(StringComparer.Ordinal);
        var jobParts = new List<NestJobPart>(demand.Count);
        for (var i = 0; i < demand.Count; i++)
        {
            var id = $"leftover-{i}";
            drawings[id] = demand[i].Drawing;
            jobParts.Add(DrawingJobMapper.FromItem(id, demand[i]));
        }
        var types = PartCatalog.Build(new NestJob(jobParts, new[] { stock }), flush);
        if (types.All(t => t.Orientations.Count == 0))
            return new List<Part>();

        var nfps = new NoFitCache(spacing);
        // The edge clearance is zero: the work area already leaves the edge spacing, and the
        // occupants were grown by the part spacing, and by the margin when sides may touch.
        var boundary = new PackBoundary(free, 0, work, nfps, flush);
        var pairs = new Dictionary<int, IReadOnlyList<PairPose>>();
        var counter = new WorkCounter();
        var quantities = types.Select(t => t.Part.Quantity).ToArray();
        var previouslyPlaced = accepted.ToList();
        var certified = PerDrawing(demand);

        var priorities = PriorityOf(demand);
        var best = new List<Part>();
        var bestScore = Score(best, priorities);
        foreach (var (axis, beta) in IrregularNestingEngine.Variants)
        {
            token.ThrowIfCancellationRequested();
            var packer = new FrontierPacker(types, nfps, pairs, stock, axis, beta, counter, boundary: boundary);
            var fill = packer.Fill(quantities, token);
            if (fill.Parts.Count == 0)
                continue;
            var proposed = Bind(fill, types, stock, drawings);
            var clear = PlateFillService.CertifyClear(plate, work, proposed, previouslyPlaced, certified, keepOuts);
            var score = Score(clear, priorities);
            if (Better(score, bestScore))
            {
                best = clear;
                bestScore = score;
            }
        }
        return best;
    }

    /// <summary>
    /// The packer's stock: the work area's size at the part spacing, carrying
    /// <paramref name="keepOuts"/> as clamp zones in the parts' frame (the stock is in the first
    /// quadrant with no edge spacing, so they are not moved, and its clamp clearance is zero, as
    /// they are grown already). The packer keeps every part outline out of each rectangle
    /// exactly, corners included, as the Irregular engine keeps clamps out.
    /// </summary>
    private static NestPlateStock KeepOutStock(Box work, double spacing, IReadOnlyList<Box> keepOuts)
    {
        var zones = keepOuts.Select((box, i) => new ClampZone($"keep-out-{i}", box)).ToList();
        return new NestPlateStock("leftover", new Size(work.Width, work.Length), 1, spacing, clampZones: zones);
    }

    /// <summary>Each drawing's highest item priority.</summary>
    private static Dictionary<Drawing, int> PriorityOf(IReadOnlyList<NestItem> demand)
    {
        var priorities = new Dictionary<Drawing, int>(ReferenceEqualityComparer.Instance);
        foreach (var item in demand)
            priorities[item.Drawing] = priorities.TryGetValue(item.Drawing, out var priority)
                ? System.Math.Max(priority, item.Priority) : item.Priority;
        return priorities;
    }

    /// <summary>The part area <paramref name="parts"/> place at each priority, highest first.</summary>
    private static double[] Score(IReadOnlyList<Part> parts, IReadOnlyDictionary<Drawing, int> priorities) =>
        priorities.Values.Distinct().OrderDescending()
            .Select(priority => parts.Where(part => priorities[part.BaseDrawing] == priority)
                .Sum(part => part.BaseDrawing.Area))
            .ToArray();

    /// <summary>True when <paramref name="score"/> places more area at the highest priority where
    /// the two differ, as the rectangle pass fills items by priority; a tie keeps the earlier
    /// variant.</summary>
    private static bool Better(double[] score, double[] best)
    {
        for (var i = 0; i < score.Length; i++)
        {
            if (score[i] > best[i] + AreaTie)
                return true;
            if (score[i] < best[i] - AreaTie)
                return false;
        }
        return false;
    }

    /// <summary>One demand per drawing, its items' quantities summed: certification lets a
    /// part in while any item of its drawing has room, counting every copy of the drawing.</summary>
    private static List<NestItem> PerDrawing(IReadOnlyList<NestItem> demand) =>
        demand.GroupBy(item => item.Drawing, ReferenceEqualityComparer.Instance)
            .Select(group => group.First().WithQuantity(group.Sum(item => item.Quantity)))
            .ToList();

    /// <summary>
    /// Where new parts may lie, in the parts' frame: the work area less the outline of every
    /// part on the plate or already accepted, grown by the part spacing (outer paths positive,
    /// holes negative). A part's cutouts count as full. The keep-outs are the stock's clamps.
    /// With <paramref name="flush"/> the outlines let straight sides touch.
    /// </summary>
    private static PathsD FreeMaterial(Plate plate, Box work, IReadOnlyList<Part> accepted,
        double spacing, bool flush)
    {
        var occupied = new PathsD();
        foreach (var part in plate.Parts.Where(p => !p.BaseDrawing.IsCutOff).Concat(accepted))
            occupied.AddRange(flush ? FlushOccupied(part) : Occupied(part, spacing));
        return Clipper.Difference(new PathsD { Rectangle(work) }, occupied, FillRule.NonZero,
            NoFitCache.Precision);
    }

    /// <summary>
    /// The room <paramref name="part"/> takes from its neighbors: its clean nesting material's
    /// perimeter grown by <paramref name="spacing"/>, never under the true offset; its bounding
    /// box so grown when it has no closed perimeter. Coarse on purpose: the packer's inner fits
    /// cost the product of footprint and boundary vertices, so arcs are flattened outside the
    /// curve at <see cref="OccupiedTolerance"/> and corners grown square (miter joins, which
    /// enclose the round offset) rather than by many-vertex round joins.
    /// </summary>
    private static IEnumerable<PathD> Occupied(Part part, double spacing)
    {
        var profile = NestLayoutCheck.Profile(part);
        if (profile == null)
            return new[] { Rectangle(part.BoundingBox.Offset(spacing)) };
        var outline = ClipperBridge.ToPath(
            ClipperBridge.FlattenOneSided(profile.Perimeter, OccupiedTolerance, inside: false), part.Location);
        if (outline.Count < 3)
            return new[] { Rectangle(part.BoundingBox.Offset(spacing)) };
        // A hole the offset leaves inside a curled perimeter stays full.
        return Clipper.InflatePaths(new PathsD { outline }, spacing, JoinType.Miter, EndType.Polygon,
                MiterLimit, NoFitCache.Precision)
            .Where(path => path.Count >= 3 && Clipper.IsPositive(path));
    }

    /// <summary>
    /// The room <paramref name="part"/> takes on a sheet without part spacing: its outline as
    /// <see cref="Occupied"/> gives it, grown by the margin the boundary then need not add, and
    /// cut to its exact box as the new parts' footprints are. Flattened arcs and that margin
    /// reach past the part only on curves, slants and notches inside the box.
    /// </summary>
    /// <remarks>
    /// Rounding, in grid units: the cut puts each side 1.5 to 2.5 past the part's, wherever the
    /// part stands, and a new part's footprint reaches 1.5 to 2.5 past its own. Both are on the
    /// grid, so the inner fit adds nothing and the two parts start 3 to 5 apart: never
    /// overlapping, and within the 7 that <see cref="SeamCloser"/> closes. A sheet edge off the
    /// grid is rounded by 1/2, so a new part starts 1 to 3 from it.
    /// </remarks>
    private static IEnumerable<PathD> FlushOccupied(Part part)
    {
        var box = NestLayoutCheck.Profile(part)?.Perimeter.BoundingBox
            .Translate(part.Location) ?? part.BoundingBox;
        return Occupied(part, PackBoundary.Margin).Select(path => FlushSides.Cut(path, box));
    }

    /// <summary>
    /// A cheap test, before the packer's inner fits, of whether a drawing could lie anywhere in
    /// the free space: its area must not exceed the free area, and the largest disk inside its
    /// material must fit in it. Long slivers between packed parts then cost nothing, while
    /// every part that fits passes: its own disk lies in the free space with it.
    /// </summary>
    private sealed class FreeRoom(PathsD free)
    {
        /// <summary>Bisection steps of the inscribed radius; the bound found stays below the true one.</summary>
        private const int RadiusSteps = 12;

        /// <summary>How far under the inscribed radius the free space is eroded, covering the
        /// flattening of both and the grid.</summary>
        private const double Margin = 0.005;

        private readonly double area = Clipper.Area(free);

        public bool MayHold(Drawing drawing)
        {
            if (drawing.Area > area)
                return false;
            var radius = InscribedRadius(drawing) - Margin;
            return radius <= 0 || Erode(free, radius).Count > 0;
        }

        /// <summary>A radius at most the largest disk inside the drawing's nesting material
        /// (perimeter inscribed, cutouts circumscribed); zero when it has no closed perimeter.</summary>
        private static double InscribedRadius(Drawing drawing)
        {
            var profile = NestLayoutCheck.Profile(new Part(drawing));
            if (profile == null)
                return 0;
            var material = ClipperBridge.ToRegion(profile, SpacingOutline.ChordTolerance, circumscribe: false);
            var bounds = Clipper.GetBounds(material);
            double inside = 0, outside = System.Math.Min(bounds.Width, bounds.Height) / 2;
            for (var step = 0; step < RadiusSteps; step++)
            {
                var radius = (inside + outside) / 2;
                if (Erode(material, radius).Count > 0)
                    inside = radius;
                else
                    outside = radius;
            }
            return inside;
        }

        private static PathsD Erode(PathsD region, double radius)
        {
            var eroded = Clipper.InflatePaths(region, -radius, JoinType.Round, EndType.Polygon, 2.0,
                NoFitCache.Precision);
            eroded.RemoveAll(path => path.Count < 3);
            return eroded;
        }
    }

    /// <summary>The packed poses as parts of the caller's drawings, posed as Auto Nest binds
    /// an engine's result.</summary>
    private static List<Part> Bind(SheetFill fill, IReadOnlyList<NestingEngines.Irregular.PartType> types, NestPlateStock stock,
        IReadOnlyDictionary<string, Drawing> drawings)
    {
        var poses = fill.Parts.Select(placed => new NestJobPlacement(
            types[placed.Orientation.TypeIndex].Part.Id, 0, placed.X, placed.Y, placed.Orientation.Rotation));
        return NestResultBinder.Bind(new NestJobPlateResult(0, stock, poses), drawings).ToList();
    }

    private static PathD Rectangle(Box box) => new()
    {
        new PointD(box.Left, box.Bottom),
        new PointD(box.Right, box.Bottom),
        new PointD(box.Right, box.Top),
        new PointD(box.Left, box.Top),
    };
}
