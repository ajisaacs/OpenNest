using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;
using OpenNest.Bending;
using OpenNest.CNC;
using OpenNest.Converters;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Labels
{
    /// <summary>
    /// Where one bend's group letter is etched: the circle's center and diameter, and the index
    /// of the bend in the list the spots were placed for. <paramref name="Facing"/> is 1 when the
    /// letter's top points to the left of the bend line (from its start to its end), -1 when it
    /// points to the right, and 0 when unknown (the top then points toward the line).
    /// </summary>
    public readonly record struct BendLabelSpot(int Bend, Vector Center, double Diameter, int Facing = 0);

    /// <summary>
    /// The bend group letter etched beside each bend line, so a part whose bends fall in several
    /// groups shows which bend is which. Parallel bends close together share one letter. Down
    /// bends get none: the etched face is the outside of the bend, where the mark would show.
    /// </summary>
    /// <remarks>
    /// Each letter sits in a circle on flat material just past the bend's radius band, never on
    /// the line, where forming would deform it, and reads along the line. Placement depends only
    /// on the part and its bends (a label box is not needed, only kept clear of), so it is the
    /// same however the part is turned; only the letter depends on the part's rotation against
    /// the grain.
    /// </remarks>
    public static class BendLabels
    {
        // Bends within this angle of each other are parallel: always in one group, however the
        // part is turned against the grain.
        private static readonly double ParallelTolerance = Angle.ToRadians(1);

        /// <summary>
        /// How near a letter must be to a parallel bend's line for that bend to share it instead
        /// of getting its own: 12 inches, or 300 mm.
        /// </summary>
        public static double SharedReach(Units units) => units == Units.Millimeters ? 300 : 12;

        /// <summary>
        /// The smallest circle a set height may ask for: the smallest label text size, a quarter
        /// inch (6 mm). A letter smaller than that is too small to read.
        /// </summary>
        public static double MinimumHeight(Units units) => LabelBoxOptions.Smallest(units).Height;

        /// <summary>
        /// The circle diameters to try, largest first: the label text sizes
        /// (<see cref="LabelBoxOptions.Sizes"/>), or with a <paramref name="height"/> set (above 0)
        /// that height, raised to <see cref="MinimumHeight"/>, then the standard sizes smaller than it.
        /// </summary>
        public static List<double> Diameters(Units units, double height = 0)
        {
            var standard = LabelBoxOptions.Sizes(units).Select(size => size.Height).ToList();
            if (!(height > 0) || !double.IsFinite(height))
                return standard;
            height = System.Math.Max(height, MinimumHeight(units));
            var diameters = new List<double> { height };
            diameters.AddRange(standard.Where(size => size < height - Tolerance.Epsilon));
            return diameters;
        }

        /// <summary>
        /// A spot for each bend's letter that has room for one, in the frame of
        /// <paramref name="entities"/>, <paramref name="bends"/> and <paramref name="box"/> (the
        /// part's label box, kept clear of; null when it has none).
        /// </summary>
        /// <remarks>
        /// The circle is as big as the label text sizes (<see cref="LabelBoxOptions.Sizes"/>):
        /// half an inch across is tried first, then three eighths, then a quarter (12, 9 and
        /// 6 mm), each an eighth inch (3 mm) clear. A <paramref name="height"/> above 0 (at least a
        /// quarter inch, or 6 mm) is tried first instead, then the standard sizes smaller than it
        /// (<see cref="Diameters"/>). For each size the stations along the bend are tried in order (beside each etch dash of an up
        /// bend long enough to have two, then the middle and the quarter points), on the left of
        /// the line and then the right; the first that fits is kept. A spot fits on material a
        /// clearance inside every edge, clear of every bend's band, of scribe marks and break
        /// cuts, of the label box and of the letters placed before it. A bend with no such spot
        /// gets none. Neither does a down bend, nor a bend with a letter already placed for a
        /// parallel bend within <see cref="SharedReach"/> of its line: the two are always in one
        /// group, so they share it.
        /// </remarks>
        public static List<BendLabelSpot> Place(IEnumerable<Entity> entities, IReadOnlyList<Bend> bends, LabelBox box,
            Units units = Units.Inches, double height = 0)
        {
            var spots = new List<BendLabelSpot>();
            if (entities == null || bends == null || bends.Count == 0)
                return spots;

            var all = entities.ToList();
            var sizes = Diameters(units, height);
            var clearance = LabelBoxOptions.Default(units).Clearance;
            var tolerance = System.Math.Max(clearance / 20, System.Math.Pow(10, -ClipperBridge.Precision));
            var free = LabelBoxFinder.Material(all, clearance, tolerance, out _);
            if (free == null || free.Count == 0)
                return spots;

            var blocked = new PathsD();
            foreach (var bend in bends)
            {
                if (IsBend(bend))
                    blocked.AddRange(LabelBoxFinder.Strip(bend.StartPoint, bend.EndPoint, Band(bend, clearance), tolerance));
            }

            foreach (var mark in all.Where(e => ScribeLayerRepair.IsMarkLayer(e.Layer) || e.Layer == SpecialLayers.Break))
                blocked.AddRange(Grown(mark, clearance, tolerance));

            if (box is { IsValid: true })
            {
                var corners = new PathD(box.Corners().Select(corner => new PointD(corner.X, corner.Y)));
                blocked.AddRange(Clipper.InflatePaths(new PathsD { corners }, clearance, JoinType.Miter, EndType.Polygon, 2.0,
                    ClipperBridge.Precision, tolerance));
            }

            free = Clipper.Difference(free, blocked, FillRule.NonZero, ClipperBridge.Precision);
            if (free.Count == 0)
                return spots;

            // The part's material reaches, for turning each letter to the nearer edge.
            var extents = all.Where(e => SpecialLayers.IsMaterial(e.Layer) && !ScribeLayerRepair.IsMarkLayer(e.Layer))
                .SelectMany(e =>
                {
                    var b = e.BoundingBox;
                    return new[]
                    {
                        new Vector(b.Left, b.Bottom), new Vector(b.Right, b.Bottom),
                        new Vector(b.Right, b.Top), new Vector(b.Left, b.Top),
                    };
                }).ToList();

            // Where a circle's center may be, per size: the free region eroded by its radius.
            var centers = new PathsD[sizes.Count];
            var reach = SharedReach(units);
            for (var index = 0; index < bends.Count; index++)
            {
                var bend = bends[index];
                if (!IsBend(bend) || bend.Direction == BendDirection.Down)
                    continue;

                // A parallel bend's letter close by says this bend's group too.
                if (spots.Any(s => Parallel(bends[s.Bend], bend) && DistanceTo(bend, s.Center) <= reach))
                    continue;

                var length = bend.Length;
                var along = new Vector((bend.EndPoint.X - bend.StartPoint.X) / length, (bend.EndPoint.Y - bend.StartPoint.Y) / length);
                var left = new Vector(-along.Y, along.X);
                var stations = Stations(bend);
                var placed = false;
                for (var size = 0; size < sizes.Count && !placed; size++)
                {
                    var diameter = sizes[size];
                    var radius = diameter / 2;
                    centers[size] ??= Clipper.InflatePaths(free, -radius, JoinType.Round, EndType.Polygon, 2.0,
                        ClipperBridge.Precision, tolerance);

                    // Just past the band, so the erosion's rounding never rejects the spot.
                    var away = Band(bend, clearance) + radius + 2 * tolerance;
                    foreach (var station in stations)
                    {
                        foreach (var side in new[] { 1, -1 })
                        {
                            var center = new Vector(
                                bend.StartPoint.X + along.X * station + left.X * side * away,
                                bend.StartPoint.Y + along.Y * station + left.Y * side * away);
                            if (!Inside(centers[size], center)
                                || spots.Any(s => s.Center.DistanceTo(center) < s.Diameter / 2 + radius + clearance))
                                continue;

                            spots.Add(new BendLabelSpot(index, center, diameter, Facing(extents, center, left, side)));
                            placed = true;
                            break;
                        }
                        if (placed)
                            break;
                    }
                }
            }
            return spots;
        }

        /// <summary>
        /// The strokes of each spot's circled letter, in the spots' frame, reading along its bend
        /// line. The letter is the bend's group for a part placed at
        /// <paramref name="partRotation"/> on a sheet whose grain runs at <paramref name="grainAngle"/>;
        /// <paramref name="bends"/> are the bends the spots were placed for, unrotated.
        /// </summary>
        public static List<Stroke> Layout(IEnumerable<BendLabelSpot> spots, IReadOnlyList<Bend> bends, double partRotation,
            double grainAngle)
        {
            var strokes = new List<Stroke>();
            if (spots == null || bends == null)
                return strokes;

            foreach (var spot in spots)
            {
                if (spot.Bend < 0 || spot.Bend >= bends.Count || !IsBend(bends[spot.Bend]))
                    continue;
                var bend = bends[spot.Bend];
                var letter = PartLabels.GroupLetter(bend.LineAngle + partRotation, grainAngle);
                strokes.AddRange(PartLabels.CircledLetter(letter, spot.Center, spot.Diameter, Rotation(bend, spot)));
            }
            return strokes;
        }

        /// <summary>
        /// The spots for <paramref name="drawing"/>'s bends, in its program's frame before any
        /// rotation (the source frame less the program's offset). Empty without bends or a
        /// program; a label box is only kept clear of. The same for every part of the drawing, so callers may keep it.
        /// <paramref name="height"/> is the largest circle to try, as in <see cref="Place"/>.
        /// </summary>
        public static List<BendLabelSpot> Spots(Drawing drawing, Units units = Units.Inches, double height = 0)
        {
            if (drawing?.Program == null || drawing.Bends == null || drawing.Bends.Count == 0)
                return new List<BendLabelSpot>();
            var box = drawing.LabelBox is { IsValid: true } valid ? valid : null;

            // The program's geometry is in its own frame: the source frame less the offset, turned
            // by the program's rotation. The bends and the box go there, and the spots come back.
            var turn = drawing.Program.Rotation;
            var bends = drawing.BendsInProgramFrame();
            var spots = Place(ConvertProgram.ToGeometry(drawing.Program), bends,
                box == null ? null : new LabelBox(drawing.ToProgramFrame(box.Center), box.Width, box.Height, box.Rotation + turn),
                units, height);
            return turn == 0 ? spots : spots.ConvertAll(spot => spot with { Center = spot.Center.Rotate(-turn) });
        }

        /// <summary>
        /// The etch strokes of the bend letters at <paramref name="spots"/> (from <see cref="Spots"/>)
        /// for a part placed at <paramref name="partRotation"/>, in the drawing's program frame
        /// turned with the part.
        /// </summary>
        public static List<Stroke> Strokes(Drawing drawing, IEnumerable<BendLabelSpot> spots, double partRotation,
            double grainAngle)
        {
            if (drawing == null || !double.IsFinite(partRotation) || !double.IsFinite(grainAngle))
                return new List<Stroke>();

            // The spots are in the program's frame before rotation; the bends go there too, so each
            // letter faces its line.
            var bends = drawing.BendsInProgramFrame(turned: false);
            var strokes = Layout(spots, bends, partRotation, grainAngle);
            return partRotation == 0
                ? strokes
                : strokes.ConvertAll(stroke => stroke.Map(point => point.Rotate(partRotation)));
        }

        /// <summary>
        /// Appends the bend letters to <paramref name="program"/> as scribe (etch) moves, as
        /// <see cref="PartLabels.AddTo"/> does the label. Returns false and leaves the program
        /// unchanged when there is nothing to etch.
        /// </summary>
        public static bool AddTo(Program program, Drawing drawing, IEnumerable<BendLabelSpot> spots, double partRotation,
            double grainAngle) =>
            PartLabels.Append(program, Strokes(drawing, spots, partRotation, grainAngle));

        private static bool IsBend(Bend bend) => bend != null && bend.Length > Tolerance.Epsilon;

        // Which way a letter's top points, across its bend line: away from the nearer edge of the
        // part, measured across the line, so it reads upright from that edge. When both are as near,
        // toward the line (away from the side it sits on).
        private static int Facing(List<Vector> extents, Vector center, Vector left, int side)
        {
            if (extents.Count == 0)
                return -side;
            var toLeft = extents.Max(p => (p.X - center.X) * left.X + (p.Y - center.Y) * left.Y);
            var toRight = extents.Max(p => -((p.X - center.X) * left.X + (p.Y - center.Y) * left.Y));
            if (System.Math.Abs(toLeft - toRight) <= Tolerance.Epsilon)
                return -side;
            return toLeft < toRight ? -1 : 1;
        }

        // The letter's rotation: along the bend line, with its top as the spot faces. A spot with
        // no facing has its top toward the line.
        private static double Rotation(Bend bend, BendLabelSpot spot)
        {
            var facing = spot.Facing;
            if (facing == 0)
            {
                var dx = bend.EndPoint.X - bend.StartPoint.X;
                var dy = bend.EndPoint.Y - bend.StartPoint.Y;
                // Which side of the line, from its start to its end, the letter is on.
                var cross = dx * (spot.Center.Y - bend.StartPoint.Y) - dy * (spot.Center.X - bend.StartPoint.X);
                if (System.Math.Abs(cross) <= Tolerance.Epsilon * bend.Length)
                    return LabelBox.ReadableRotation(bend.LineAngle);
                facing = cross > 0 ? -1 : 1;
            }
            // Top to the left: the text runs from the line's start to its end; to the right, back.
            return facing > 0 ? bend.LineAngle : bend.LineAngle + System.Math.PI;
        }

        // Undirected: a line and its reverse are parallel.
        private static bool Parallel(Bend a, Bend b)
        {
            var between = System.Math.Abs(System.Math.IEEERemainder(a.LineAngle - b.LineAngle, System.Math.PI));
            return between <= ParallelTolerance;
        }

        // The distance from a point to the nearest point of a bend's line segment.
        private static double DistanceTo(Bend bend, Vector point)
        {
            var dx = bend.EndPoint.X - bend.StartPoint.X;
            var dy = bend.EndPoint.Y - bend.StartPoint.Y;
            var along = ((point.X - bend.StartPoint.X) * dx + (point.Y - bend.StartPoint.Y) * dy) / (dx * dx + dy * dy);
            along = System.Math.Clamp(along, 0, 1);
            return point.DistanceTo(new Vector(bend.StartPoint.X + dx * along, bend.StartPoint.Y + dy * along));
        }

        // Half the width kept clear along a bend line: the clearance, or half the arc the bend
        // rolls the material through when that is wider, so the letter stays on flat material.
        private static double Band(Bend bend, double clearance) =>
            bend.Radius is > 0 and var radius && bend.AngleRadians > 0
                ? System.Math.Max(clearance, radius * bend.AngleRadians / 2)
                : clearance;

        // Distances from the bend's start to try, in order.
        private static List<double> Stations(Bend bend)
        {
            var length = bend.Length;
            var stations = new List<double>();
            var dashes = bend.GetEtchEntities();
            if (dashes.Count == 2)
            {
                foreach (var dash in dashes)
                {
                    var middle = new Vector((dash.StartPoint.X + dash.EndPoint.X) / 2, (dash.StartPoint.Y + dash.EndPoint.Y) / 2);
                    stations.Add(bend.StartPoint.DistanceTo(middle));
                }
            }
            stations.Add(length / 2);
            stations.Add(length / 4);
            stations.Add(length * 3 / 4);
            return stations;
        }

        // A mark or break cut grown by the clearance. A curve is flattened outside itself and
        // closed by its chord, so it never under-covers.
        private static PathsD Grown(Entity entity, double clearance, double tolerance)
        {
            if (entity is Line line)
                return LabelBoxFinder.Strip(line.StartPoint, line.EndPoint, clearance, tolerance);

            var shape = new Shape();
            shape.Entities.Add(entity);
            var path = ClipperBridge.ToPath(ClipperBridge.Flatten(shape, tolerance, circumscribe: true), Vector.Zero);
            return path.Count < 2
                ? new PathsD()
                : Clipper.InflatePaths(new PathsD { path }, clearance, JoinType.Round, EndType.Joined, 2.0,
                    ClipperBridge.Precision, tolerance);
        }

        // Even-odd over the region's paths: inside an outline and not inside a hole in it.
        private static bool Inside(PathsD region, Vector point)
        {
            var at = new PointD(point.X, point.Y);
            var count = 0;
            foreach (var path in region)
            {
                if (Clipper.PointInPolygon(at, path) != PointInPolygonResult.IsOutside)
                    count++;
            }
            return count % 2 == 1;
        }
    }
}
