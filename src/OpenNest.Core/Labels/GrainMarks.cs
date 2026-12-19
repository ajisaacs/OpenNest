using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Clamps;
using OpenNest.CNC;
using OpenNest.CutOffs;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest.Labels
{
    /// <summary>
    /// One drop's grain mark: the piece the plate's cut-offs free with no part material in it,
    /// and the etch stroke (a line along the grain with a barb at each end, on opposite sides) in
    /// plate coordinates, in the edge spacing along one of the drop's edges. <see cref="Strokes"/> is
    /// null, with a <see cref="Reason"/>, when the drop has no clear spot for the mark.
    /// </summary>
    public sealed record GrainMark(Box Drop, IReadOnlyList<Stroke> Strokes, string Reason)
    {
        public bool Fits => Strokes != null;
    }

    /// <summary>
    /// Grain marks on drops (see docs/grain-marks.md): with
    /// <see cref="CNC.CuttingStrategy.CuttingParameters.EtchGrainMarks"/> on in the plate's cutting
    /// settings, every drop its cut-offs free gets the plate's grain direction etched on it, so a drop
    /// cut down again and again still shows which way its grain runs. The marks are derived from the
    /// plate as it stands (sheet, grain, parts, cut-offs, clamps), never stored, and posts etch them
    /// before anything on the sheet is cut. Marks placed by hand (<see cref="Plate.GrainMarkSpots"/>)
    /// are etched with them, setting or not.
    /// </summary>
    public static class GrainMarks
    {
        /// <summary>The name posts give the marks' program.</summary>
        public const string Name = "GRAIN";

        // Sizes in inches, scaled for a millimeter plate. The mark is as tall as its barbs spread: as tall
        // as the edge spacing holds clear of the kerf, up to the most; under the least, the least
        // centered on the spacing line.
        private const double MaxHeight = 0.25;
        private const double MinHeight = 0.08;
        // Arrow lengths tried along an edge, longest first.
        private static readonly double[] Lengths = [3.0, 2.0];
        // The mark keeps this far from a cut or sheet edge, clear of the kerf.
        private const double EdgeClearance = 0.03;

        /// <summary>Whether the plate's cutting settings ask for grain marks on its drops.</summary>
        public static bool IsOn(Plate plate) => plate?.CuttingParameters?.EtchGrainMarks == true;

        /// <summary>
        /// Every drop of <paramref name="plate"/> with its mark, nearest the plate origin first,
        /// whether or not the setting is on. Empty for a plate with no parts, no cut-off, or an
        /// outline.
        /// </summary>
        public static IReadOnlyList<GrainMark> For(Plate plate)
        {
            var drops = Drops(plate);
            if (drops.Count == 0)
                return [];

            var scale = plate.Units == Units.Millimeters ? 25.4 : 1.0;
            var clearance = EdgeClearance * scale;
            var keepOuts = KeepOuts(plate, clearance);
            var band = EdgeBand(plate);
            var grain = Plate.NormalizeGrainAngle(plate.GrainAngle);
            // The arrow lies along an edge, so it runs with the grain only on a square grain.
            bool? alongX = System.Math.Abs(PortableMath.Sin(grain)) <= GrainTolerance ? true
                : System.Math.Abs(PortableMath.Cos(grain)) <= GrainTolerance ? false
                : null;
            var marks = new List<GrainMark>();
            foreach (var (outline, edges) in drops)
            {
                if (alongX == null)
                {
                    marks.Add(new GrainMark(outline, null, NotSquare));
                    continue;
                }
                if (!(band > 0))
                {
                    marks.Add(new GrainMark(outline, null, NoEdgeSpacing));
                    continue;
                }
                if (band < clearance + MinHeight * scale / 2 - Tolerance.Epsilon)
                {
                    marks.Add(new GrainMark(outline, null, NarrowEdgeSpacing));
                    continue;
                }
                var runs = edges.Where(edge => edge.Horizontal == alongX).ToList();
                var strokes = Place(runs, band, clearance, scale, keepOuts);
                marks.Add(new GrainMark(outline, strokes, strokes == null ? NoClearSpot : null));
            }
            return marks;
        }

        /// <summary>Why a drop gets no mark: no edge spacing clear of clamps and cuts holds it.</summary>
        public const string NoClearSpot = "the drop's edge spacing has no clear spot for the grain mark";

        /// <summary>Why no drop gets a mark: parts nest flush to the edges, so no spot is clear of them.</summary>
        public const string NoEdgeSpacing = "the plate has no edge spacing to hold the grain mark";

        /// <summary>
        /// Why no drop gets a mark: the edge spacing is too narrow for even the smallest mark centered
        /// on its line to keep clear of the edge's kerf.
        /// </summary>
        public const string NarrowEdgeSpacing = "the plate's edge spacing is too narrow for the grain mark";

        /// <summary>Why no drop gets a mark: an arrow along an edge cannot show a slanted grain.</summary>
        public const string NotSquare = "the grain is not square to the sheet edges";

        // How far from square the grain may be for an arrow along an edge to show it.
        private const double GrainTolerance = 1e-6;

        /// <summary>
        /// One straight stretch of a drop's boundary: a cut-off line or the sheet's origin-side edge
        /// (its far edges are left out: oversize stock puts the real edge beyond them). The stretch
        /// runs along X when <see cref="Horizontal"/>, at <see cref="At"/>, from
        /// <see cref="From"/> to <see cref="To"/>; the drop lies on its <see cref="Inward"/> side
        /// (+1 or -1) at least <see cref="Depth"/> deep.
        /// </summary>
        internal sealed record DropEdge(bool Horizontal, double At, int Inward, double From, double To, double Depth,
            bool IsCut);

        // The plate's edge spacing, which a drop used again keeps clear of parts: its narrowest
        // side, since the drop may be loaded either way round.
        private static double EdgeBand(Plate plate)
        {
            var sides = new[] { plate.EdgeSpacing.Left, plate.EdgeSpacing.Bottom, plate.EdgeSpacing.Right, plate.EdgeSpacing.Top };
            return sides.All(side => double.IsFinite(side) && side > 0) ? sides.Min() : 0;
        }

        /// <summary>
        /// The mark along the first of <paramref name="edges"/> that holds it, in the edge spacing
        /// (<paramref name="band"/>): as tall as the band holds clear of the edge's kerf, up to the
        /// largest height, or under the smallest, the smallest centered on the spacing line, where a
        /// part nested against the spacing is cut over it. Cut edges come before the sheet's, longer before shorter; along an edge the
        /// middle is tried first, then spots out from it. Null when none is clear of the keep-outs.
        /// </summary>
        private static List<Stroke> Place(List<DropEdge> edges, double band, double clearance, double scale,
            List<Box> keepOuts)
        {
            var ordered = edges.OrderByDescending(edge => edge.IsCut).ThenByDescending(edge => edge.To - edge.From).ToList();
            var fits = System.Math.Min(MaxHeight * scale, band - clearance);
            var tries = new[]
            {
                fits >= MinHeight * scale
                    ? (Height: fits, Offset: clearance + (band - clearance) / 2)
                    : (Height: MinHeight * scale, Offset: band),
            };

            foreach (var (height, offset) in tries)
                foreach (var length in Lengths.Select(length => length * scale))
                    foreach (var edge in ordered)
                    {
                        // The mark's center line across the edge, and its reach along it.
                        if (offset + height / 2 > edge.Depth - clearance + Tolerance.Epsilon)
                            continue;
                        var low = edge.From + clearance + length / 2;
                        var high = edge.To - clearance - length / 2;
                        if (high < low - Tolerance.Epsilon)
                            continue;
                        var middle = (low + high) / 2;
                        var step = length / 4;
                        for (var k = 0; middle - k * step >= low - Tolerance.Epsilon || middle + k * step <= high + Tolerance.Epsilon; k++)
                            foreach (var along in k == 0 ? new[] { middle } : new[] { middle - k * step, middle + k * step })
                            {
                                if (along < low - Tolerance.Epsilon || along > high + Tolerance.Epsilon)
                                    continue;
                                var across = edge.At + edge.Inward * offset;
                                var placed = Mark(height, length, edge.Horizontal
                                    ? new Vector(along, across)
                                    : new Vector(across, along), edge.Horizontal ? 0 : Angle.HalfPI);
                                var bounds = Bounds(placed);
                                if (!keepOuts.Any(keepOut => Overlaps(keepOut, bounds)))
                                    return placed;
                            }
                    }
            return null;
        }

        /// <summary>
        /// Every stroke <paramref name="plate"/>'s post etches before anything is cut: each fitting
        /// drop mark when the setting is on (<see cref="IsOn"/>), then each hand-placed mark
        /// (<see cref="Plate.GrainMarkSpots"/>, on the sheet), whatever the setting.
        /// </summary>
        public static IReadOnlyList<Stroke> Strokes(Plate plate)
        {
            if (plate == null)
                return [];
            var strokes = new List<Stroke>();
            if (IsOn(plate))
                strokes.AddRange(For(plate).Where(m => m.Fits).SelectMany(m => m.Strokes));
            foreach (var spot in PlacedSpots(plate))
                strokes.AddRange(PlacedMark(plate, spot));
            return strokes;
        }

        /// <summary>
        /// The hand-placed marks of <paramref name="plate"/> that are etched: those lying wholly on
        /// the sheet's material (<see cref="PlacedMarkFits"/>), in the order they were placed. A mark
        /// a resize, a turn of the grain or a new outline leaves past the material is kept on the
        /// plate but etched nowhere.
        /// </summary>
        public static IReadOnlyList<Vector> PlacedSpots(Plate plate)
        {
            if (plate == null || plate.GrainMarkSpots.Count == 0)
                return [];
            return plate.GrainMarkSpots.Where(spot => PlacedMarkFits(plate, spot)).ToList();
        }

        /// <summary>
        /// Whether the mark placed at <paramref name="center"/> lies wholly on the sheet's material:
        /// every point of its stroke on the sheet, and on an outlined sheet
        /// (<see cref="Plate.Outline"/>) its whole box inside the outline and clear of its
        /// obstacles. The head never etches past the material's edge.
        /// </summary>
        public static bool PlacedMarkFits(Plate plate, Vector center)
        {
            ArgumentNullException.ThrowIfNull(plate);
            if (!double.IsFinite(center.X) || !double.IsFinite(center.Y))
                return false;
            var sheet = plate.BoundingBox(includeParts: false);
            var points = PlacedMark(plate, center).SelectMany(s => s.Points()).ToList();
            if (points.Any(p => p.X < sheet.Left - Tolerance.Epsilon || p.X > sheet.Right + Tolerance.Epsilon
                    || p.Y < sheet.Bottom - Tolerance.Epsilon || p.Y > sheet.Top + Tolerance.Epsilon))
                return false;
            if (plate.Outline is not { } outline)
                return true;
            var (height, length, angle) = PlacedSize(plate);
            var along = new Vector(length / 2, 0).Rotate(angle);
            var across = new Vector(0, height / 2).Rotate(angle);
            var box = new Clipper2Lib.PathD
            {
                Point(center - along - across), Point(center + along - across),
                Point(center + along + across), Point(center - along + across),
            };
            return outline.Holds(new Clipper2Lib.PathsD { box }, 0, outline.PlacementOrigin(plate.Quadrant), 0);

            static Clipper2Lib.PointD Point(Vector v) => new(v.X, v.Y);
        }

        /// <summary>
        /// The mark placed by hand at <paramref name="center"/> on <paramref name="plate"/>: the
        /// grain symbol at its full size (3 in long, 0.25 in tall, times 25.4 on a millimeter plate),
        /// centered there and running along <see cref="Plate.GrainAngle"/>, at any angle.
        /// </summary>
        public static IReadOnlyList<Stroke> PlacedMark(Plate plate, Vector center)
        {
            ArgumentNullException.ThrowIfNull(plate);
            var (height, length, angle) = PlacedSize(plate);
            return Mark(height, length, center, angle);
        }

        /// <summary>The id prefix of the keep-outs <see cref="KeepOuts"/> makes.</summary>
        public const string KeepOutIdPrefix = "grain-mark-";

        /// <summary>True when <paramref name="zone"/> is a hand-placed mark's keep-out
        /// (<see cref="KeepOuts"/>), not a clamp.</summary>
        public static bool IsKeepOut(ClampZone zone) =>
            zone?.Id != null && zone.Id.StartsWith(KeepOutIdPrefix, StringComparison.Ordinal);

        /// <summary>
        /// The box each etched hand-placed mark of <paramref name="plate"/> covers
        /// (<see cref="PlacedSpots"/>), in the parts' frame, as a keep-out zone named
        /// <c>grain-mark-n</c> after the mark's place in <see cref="Plate.GrainMarkSpots"/>.
        /// Placement holds parts off it by the plate's clamp clearance, as off a clamp, so no
        /// part is etched (docs/grain-marks.md). A mark at an angle keeps out its whole upright
        /// box. Empty when no mark is etched.
        /// </summary>
        public static IReadOnlyList<ClampZone> KeepOuts(Plate plate)
        {
            if (plate == null || plate.GrainMarkSpots.Count == 0)
                return [];
            var (height, length, angle) = PlacedSize(plate);
            var along = new Vector(length / 2, 0).Rotate(angle);
            var across = new Vector(0, height / 2).Rotate(angle);
            var halfX = System.Math.Abs(along.X) + System.Math.Abs(across.X);
            var halfY = System.Math.Abs(along.Y) + System.Math.Abs(across.Y);
            var zones = new List<ClampZone>();
            for (var i = 0; i < plate.GrainMarkSpots.Count; i++)
            {
                var spot = plate.GrainMarkSpots[i];
                if (PlacedMarkFits(plate, spot))
                    zones.Add(new ClampZone(KeepOutIdPrefix + (i + 1),
                        new Box(spot.X - halfX, spot.Y - halfY, 2 * halfX, 2 * halfY)));
            }
            return zones;
        }

        /// <summary>True when <paramref name="a"/> and <paramref name="b"/> are the same keep-outs,
        /// ids and exact bounds, in order: a layout made around one set does not fit the other.</summary>
        public static bool SameKeepOuts(IReadOnlyList<ClampZone> a, IReadOnlyList<ClampZone> b) =>
            a.Count == b.Count
            && a.Zip(b).All(pair => pair.First.Id == pair.Second.Id
                && pair.First.Bounds.X == pair.Second.Bounds.X && pair.First.Bounds.Y == pair.Second.Bounds.Y
                && pair.First.Bounds.Length == pair.Second.Bounds.Length
                && pair.First.Bounds.Width == pair.Second.Bounds.Width);

        /// <summary>
        /// <see cref="KeepOuts"/> in the sheet's own frame (origin at the plate corner), the frame
        /// of <see cref="Plate.ClampZones"/>, for stock built from the plate.
        /// </summary>
        public static IReadOnlyList<ClampZone> SheetKeepOuts(Plate plate)
        {
            var zones = KeepOuts(plate);
            if (zones.Count == 0)
                return zones;
            // The inverse of ClampZoneFrame.ToPlacement's shift.
            var left = plate.Quadrant is 2 or 3 ? -plate.Size.Length : 0;
            var bottom = plate.Quadrant is 3 or 4 ? -plate.Size.Width : 0;
            return zones.Select(z => new ClampZone(z.Id, z.Bounds.Translate(-left, -bottom))).ToList();
        }

        /// <summary>
        /// The index in <see cref="Plate.GrainMarkSpots"/> of the hand-placed mark under
        /// <paramref name="point"/>, within <paramref name="tolerance"/> of its outline; the last
        /// placed wins where marks overlap. -1 when none is.
        /// </summary>
        public static int PlacedMarkAt(Plate plate, Vector point, double tolerance)
        {
            if (plate == null)
                return -1;
            var (height, length, angle) = PlacedSize(plate);
            for (var i = plate.GrainMarkSpots.Count - 1; i >= 0; i--)
            {
                var local = (point - plate.GrainMarkSpots[i]).Rotate(-angle);
                if (System.Math.Abs(local.X) <= length / 2 + tolerance && System.Math.Abs(local.Y) <= height / 2 + tolerance)
                    return i;
            }
            return -1;
        }

        private static (double Height, double Length, double Angle) PlacedSize(Plate plate)
        {
            var scale = plate.Units == Units.Millimeters ? 25.4 : 1.0;
            return (MaxHeight * scale, Lengths[0] * scale, Plate.NormalizeGrainAngle(plate.GrainAngle));
        }

        /// <summary>
        /// The marks <paramref name="plate"/>'s post etches first (<see cref="Strokes"/>), as a
        /// detached part at the plate origin whose program holds them as scribe moves; null when the
        /// plate has no parts or no mark. The part belongs to no plate: it never counts as a part. Its rapids longer
        /// than <see cref="SafetyRaiseDistance"/>, measured from the plate origin for the first, are
        /// marked for the safety raise (<see cref="HeadRaise.SafetyMarker"/>), as Plan Cutting marks
        /// its own; the post marks the rapid on to the first part (<see cref="ArrivalNeedsSafetyRaise"/>).
        /// </summary>
        public static Part PostPart(Plate plate)
        {
            if (plate == null || plate.Parts.Count == 0)
                return null;
            var strokes = Strokes(plate);
            if (strokes.Count == 0)
                return null;
            var program = new Program(Mode.Absolute);
            PartLabels.Append(program, strokes.ToList());

            var limit = SafetyRaiseDistance(plate);
            if (limit > 0)
            {
                var position = Vector.Zero;
                var longRapids = new List<int>();
                for (var i = 0; i < program.Codes.Count; i++)
                {
                    if (program.Codes[i] is not Motion motion)
                        continue;
                    if (motion is RapidMove && position.DistanceTo(motion.EndPoint) > limit)
                        longRapids.Add(i);
                    position = motion.EndPoint;
                }
                if (longRapids.Count > 0)
                    program = HeadRaise.MarkSafety(program, longRapids);
            }
            return new Part(new Drawing(Name, program), Vector.Zero);
        }

        /// <summary>
        /// The length over which a rapid the marks add takes the machine's safety raise: the plate's
        /// <see cref="CNC.CuttingStrategy.CuttingParameters.LongRapidRaiseDistance"/>, or 0 (never).
        /// </summary>
        public static double SafetyRaiseDistance(Plate plate) =>
            plate?.CuttingParameters?.LongRapidRaiseDistance is double distance && double.IsFinite(distance)
                && distance > 0 ? distance : 0;

        /// <summary>
        /// Whether the rapid from where the marks end, <paramref name="from"/>, to the first part's first
        /// target, <paramref name="to"/>, takes the safety raise. Plan Cutting measured that part's
        /// arrival from the machine's start, so a post that etches the marks first decides it again.
        /// </summary>
        public static bool ArrivalNeedsSafetyRaise(Plate plate, Vector from, Vector to) =>
            ArrivalNeedsSafetyRaise(plate, from.DistanceTo(to));

        /// <summary>
        /// Whether a head-down trip of <paramref name="distance"/> from where the marks end to the
        /// first part's pierce (by way of a sub-program corner, say) takes the safety raise.
        /// </summary>
        public static bool ArrivalNeedsSafetyRaise(Plate plate, double distance)
        {
            var limit = SafetyRaiseDistance(plate);
            return limit > 0 && distance > limit;
        }

        /// <summary>
        /// The pieces the plate's cut-off lines cut free that no part material reaches into, each as
        /// its bounding box and its boundary stretches (<see cref="DropEdge"/>). The sheet is split into cells along
        /// every cut-off line; neighbors stay joined unless a cut-off covers their whole shared edge
        /// (a gap or a limit short of it leaves them joined). A piece of joined cells with no part
        /// material is a drop.
        /// </summary>
        internal static List<(Box Outline, List<DropEdge> Edges)> Drops(Plate plate)
        {
            var drops = new List<(Box, List<DropEdge>)>();
            if (plate == null || plate.Outline != null || plate.CutOffs.Count == 0
                || !plate.Parts.Any(p => p?.BaseDrawing != null && !p.BaseDrawing.IsCutOff))
                return drops;

            var sheet = plate.BoundingBox(includeParts: false);
            if (!(sheet.Length > 0) || !(sheet.Width > 0) || !double.IsFinite(sheet.Length) || !double.IsFinite(sheet.Width))
                return drops;

            var cutOffs = plate.CutOffs.Where(c => c != null).ToList();
            var xs = Coordinates(sheet.Left, sheet.Right,
                cutOffs.Where(c => c.Axis == CutOffAxis.Vertical).Select(c => c.Position.X));
            var ys = Coordinates(sheet.Bottom, sheet.Top,
                cutOffs.Where(c => c.Axis == CutOffAxis.Horizontal).Select(c => c.Position.Y));
            var columns = xs.Count - 1;
            var rows = ys.Count - 1;
            if (columns * rows < 2)
                return drops;

            var parent = Enumerable.Range(0, columns * rows).ToArray();
            int Find(int cell) => parent[cell] == cell ? cell : parent[cell] = Find(parent[cell]);
            void Join(int a, int b) => parent[Find(a)] = Find(b);

            // Whether the edge to the right of / above cell (i, j) is uncut.
            var openRight = new bool[columns, rows];
            var openUp = new bool[columns, rows];
            for (var i = 0; i < columns; i++)
            {
                for (var j = 0; j < rows; j++)
                {
                    if (i + 1 < columns && !Cut(cutOffs, CutOffAxis.Vertical, xs[i + 1], ys[j], ys[j + 1], sheet))
                    {
                        openRight[i, j] = true;
                        Join(i * rows + j, (i + 1) * rows + j);
                    }
                    if (j + 1 < rows && !Cut(cutOffs, CutOffAxis.Horizontal, ys[j + 1], xs[i], xs[i + 1], sheet))
                    {
                        openUp[i, j] = true;
                        Join(i * rows + j, i * rows + j + 1);
                    }
                }
            }

            var pieces = new Dictionary<int, List<(int I, int J)>>();
            for (var i = 0; i < columns; i++)
                for (var j = 0; j < rows; j++)
                {
                    var root = Find(i * rows + j);
                    if (!pieces.TryGetValue(root, out var cells))
                        pieces[root] = cells = [];
                    cells.Add((i, j));
                }
            if (pieces.Count < 2)
                return drops;

            var parts = plate.Parts.Where(p => p?.BaseDrawing != null && !p.BaseDrawing.IsCutOff && p.Program != null)
                .ToList();
            var origin = new Vector(plate.Quadrant is 2 or 3 ? sheet.Right : sheet.Left,
                plate.Quadrant is 3 or 4 ? sheet.Top : sheet.Bottom);
            foreach (var (root, indices) in pieces)
            {
                var cells = indices.ConvertAll(c => new Box(xs[c.I], ys[c.J], xs[c.I + 1] - xs[c.I], ys[c.J + 1] - ys[c.J]));
                var (left, right) = (indices.Min(c => c.I), indices.Max(c => c.I) + 1);
                var (bottom, top) = (indices.Min(c => c.J), indices.Max(c => c.J) + 1);
                var outline = new Box(xs[left], ys[bottom], xs[right] - xs[left], ys[top] - ys[bottom]);
                if (!HoldsMaterial(parts, cells, outline))
                    drops.Add((outline, Edges(xs, ys, indices, (i, j) => Find(i * rows + j) == root,
                        openRight, openUp, origin)));
            }
            return drops.OrderBy(d => d.Item1.Center.DistanceTo(origin)).ToList();
        }

        /// <summary>
        /// The boundary of a drop made of grid <paramref name="cells"/> as straight stretches: each
        /// cell side on the sheet's origin-side edge or on a cut with a cell of another piece beyond
        /// it, joined with the next along the same line. Far sheet edges are left out, and so is a
        /// line that stops inside the drop: the drop lies on both its sides. Each side's depth is how
        /// far the drop reaches in from it through open cell edges.
        /// </summary>
        private static List<DropEdge> Edges(List<double> xs, List<double> ys, List<(int I, int J)> cells,
            Func<int, int, bool> inside, bool[,] openRight, bool[,] openUp, Vector origin)
        {
            var columns = xs.Count - 1;
            var rows = ys.Count - 1;
            // Key: along X, the grid line, the inward side.
            var sides = new Dictionary<(bool, int, int), List<(int From, int To, double Depth, bool Cut)>>();
            void Add(bool horizontal, int line, int inward, int from, double depth, bool cut, bool keep)
            {
                if (!keep)
                    return;
                if (!sides.TryGetValue((horizontal, line, inward), out var list))
                    sides[(horizontal, line, inward)] = list = [];
                list.Add((from, from + 1, depth, cut));
            }
            // How far the drop reaches from cell (i, j) on through open edges, one step at a time.
            double Up(int i, int j)
            {
                var k = j;
                while (k + 1 < rows && openUp[i, k] && inside(i, k + 1))
                    k++;
                return ys[k + 1] - ys[j];
            }
            double Down(int i, int j)
            {
                var k = j;
                while (k > 0 && openUp[i, k - 1] && inside(i, k - 1))
                    k--;
                return ys[j + 1] - ys[k];
            }
            double Right(int i, int j)
            {
                var k = i;
                while (k + 1 < columns && openRight[k, j] && inside(k + 1, j))
                    k++;
                return xs[k + 1] - xs[i];
            }
            double Left(int i, int j)
            {
                var k = i;
                while (k > 0 && openRight[k - 1, j] && inside(k - 1, j))
                    k--;
                return xs[i + 1] - xs[k];
            }

            foreach (var (i, j) in cells)
            {
                Add(true, j, 1, i, Up(i, j), j > 0,
                    j > 0 ? !openUp[i, j - 1] && !inside(i, j - 1) : ys[0] == origin.Y);
                Add(true, j + 1, -1, i, Down(i, j), j + 1 < rows,
                    j + 1 < rows ? !openUp[i, j] && !inside(i, j + 1) : ys[rows] == origin.Y);
                Add(false, i, 1, j, Right(i, j), i > 0,
                    i > 0 ? !openRight[i - 1, j] && !inside(i - 1, j) : xs[0] == origin.X);
                Add(false, i + 1, -1, j, Left(i, j), i + 1 < columns,
                    i + 1 < columns ? !openRight[i, j] && !inside(i + 1, j) : xs[columns] == origin.X);
            }

            var edges = new List<DropEdge>();
            foreach (var ((horizontal, line, inward), list) in sides)
            {
                var along = horizontal ? xs : ys;
                var at = horizontal ? ys[line] : xs[line];
                list.Sort((a, b) => a.From.CompareTo(b.From));
                var (from, to, depth, cut) = list[0];
                foreach (var next in list.Skip(1))
                {
                    if (next.From == to)
                    {
                        (to, depth) = (next.To, System.Math.Min(depth, next.Depth));
                        continue;
                    }
                    edges.Add(new DropEdge(horizontal, at, inward, along[from], along[to], depth, cut));
                    (from, to, depth) = (next.From, next.To, next.Depth);
                }
                edges.Add(new DropEdge(horizontal, at, inward, along[from], along[to], depth, cut));
            }
            return edges;
        }

        // The sheet edges and every cut-off line strictly inside them, sorted and without repeats.
        private static List<double> Coordinates(double low, double high, IEnumerable<double> lines)
        {
            var values = new List<double> { low };
            foreach (var at in lines.Where(double.IsFinite).OrderBy(at => at))
                if (at > low + Tolerance.Epsilon && at < high - Tolerance.Epsilon
                    && at - values[^1] > Tolerance.Epsilon)
                    values.Add(at);
            values.Add(high);
            return values;
        }

        // Whether a cut-off on this axis at this coordinate cuts the whole edge from..to along it.
        private static bool Cut(List<CutOff> cutOffs, CutOffAxis axis, double at, double from, double to, Box sheet)
        {
            var vertical = axis == CutOffAxis.Vertical;
            var alongMin = vertical ? sheet.Bottom : sheet.Left;
            var alongMax = vertical ? sheet.Top : sheet.Right;
            foreach (var cutOff in cutOffs)
            {
                if (cutOff.Axis != axis
                    || !(System.Math.Abs((vertical ? cutOff.Position.X : cutOff.Position.Y) - at) <= Tolerance.Epsilon))
                    continue;
                var first = cutOff.StartLimit ?? alongMin;
                var last = cutOff.EndLimit ?? alongMax;
                var (start, end) = (System.Math.Min(first, last), System.Math.Max(first, last));
                if (start <= from + Tolerance.Epsilon && end >= to - Tolerance.Epsilon
                    && !cutOff.Gaps.Any(gap => gap.End > from + Tolerance.Epsilon && gap.Start < to - Tolerance.Epsilon))
                    return true;
            }
            return false;
        }

        // Whether any part's material reaches into one of the cells. Marks are not material.
        private static bool HoldsMaterial(List<Part> parts, List<Box> cells, Box outline)
        {
            foreach (var part in parts)
            {
                // Program bounds hold the material, so only a part reaching the piece is measured.
                if (part.BoundingBox is not { } bounds || !Overlaps(bounds, outline))
                    continue;
                // A part with no material (marks only) yields an empty box, which bounds nothing.
                if (PlateRemnant.MaterialBounds(part) is not { } material || !(material.Length > 0 || material.Width > 0))
                    continue;
                if (cells.Any(cell => Overlaps(material, cell)))
                    return true;
            }
            return false;
        }

        private static bool Overlaps(Box a, Box b) =>
            a.Right > b.Left + Tolerance.Epsilon && a.Left < b.Right - Tolerance.Epsilon
            && a.Top > b.Bottom + Tolerance.Epsilon && a.Bottom < b.Top - Tolerance.Epsilon;

        // Clamp footprints and their clearance, which no mark is etched over, and every stretch a
        // cut-off cuts, kept margin clear for its kerf: a line that stops inside a drop still runs
        // into it.
        private static List<Box> KeepOuts(Plate plate, double margin)
        {
            var keepOuts = new List<Box>();
            try
            {
                var clearance = plate.ClampClearance;
                keepOuts.AddRange(ClampZoneFrame.ToPlacement(plate)
                    .Select(zone => new Box(zone.Bounds.Left - clearance, zone.Bounds.Bottom - clearance,
                        zone.Bounds.Length + 2 * clearance, zone.Bounds.Width + 2 * clearance)));
            }
            catch (ArgumentException)
            {
                // A malformed zone is reported by the clamp checks; the marks ignore it.
            }

            var sheet = plate.BoundingBox(includeParts: false);
            foreach (var cutOff in plate.CutOffs.Where(c => c != null))
            {
                var vertical = cutOff.Axis == CutOffAxis.Vertical;
                var at = vertical ? cutOff.Position.X : cutOff.Position.Y;
                var (alongMin, alongMax) = vertical ? (sheet.Bottom, sheet.Top) : (sheet.Left, sheet.Right);
                var first = cutOff.StartLimit ?? alongMin;
                var last = cutOff.EndLimit ?? alongMax;
                var start = System.Math.Max(alongMin, System.Math.Min(first, last));
                var end = System.Math.Min(alongMax, System.Math.Max(first, last));
                if (!double.IsFinite(at) || !double.IsFinite(start) || !double.IsFinite(end))
                    continue;
                foreach (var gap in cutOff.Gaps.Where(g => g.End > start && g.Start < end).OrderBy(g => g.Start))
                {
                    Span(start, System.Math.Min(gap.Start, end));
                    start = System.Math.Max(start, gap.End);
                }
                Span(start, end);

                void Span(double from, double to)
                {
                    if (!(to > from))
                        return;
                    keepOuts.Add(vertical
                        ? new Box(at - margin, from - margin, 2 * margin, to - from + 2 * margin)
                        : new Box(from - margin, at - margin, to - from + 2 * margin, 2 * margin));
                }
            }
            return keepOuts;
        }

        /// <summary>
        /// The mark, <paramref name="height"/> tall and <paramref name="length"/> long, centered on
        /// <paramref name="center"/> and turned by <paramref name="angle"/> (0 along X, a quarter turn
        /// to run upward along Y): a line along the grain with one barb back from each end, the
        /// first on one side and the last on the other, etched in a single stroke. No text: at
        /// the size the edge spacing allows it would not be legible.
        /// </summary>
        private static List<Stroke> Mark(double height, double length, Vector center, double angle)
        {
            var half = height / 2;
            var head = System.Math.Min(2 * height, length / 4);
            var stroke = Line(new Vector(head, half), new Vector(0, 0), new Vector(length, 0),
                new Vector(length - head, -half));

            var middle = new Vector(length / 2, 0);
            return [stroke.Map(point => center + (point - middle).Rotate(angle))];
        }

        private static Stroke Line(Vector start, params Vector[] points)
        {
            var stroke = new Stroke(start);
            foreach (var point in points)
                stroke.Segments.Add(new StrokeSegment(point));
            return stroke;
        }

        private static Box Bounds(IEnumerable<Stroke> strokes)
        {
            var points = strokes.SelectMany(s => s.Points()).ToList();
            var left = points.Min(p => p.X);
            var bottom = points.Min(p => p.Y);
            return new Box(left, bottom, points.Max(p => p.X) - left, points.Max(p => p.Y) - bottom);
        }
    }
}
