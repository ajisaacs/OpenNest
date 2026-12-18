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
    /// and the etch strokes (a double-headed arrow along the grain with "GRAIN" beside it) in plate
    /// coordinates. <see cref="Strokes"/> is null, with a <see cref="Reason"/>, when the drop has no
    /// clear spot for the mark.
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
    /// before anything on the sheet is cut.
    /// </summary>
    public static class GrainMarks
    {
        /// <summary>The name posts give the marks' program.</summary>
        public const string Name = "GRAIN";

        // Sizes in inches, scaled for a millimeter plate.
        private const double ShaftLength = 3.0;
        private const double HeadLength = 0.3;
        private const double HeadHalfWidth = 0.15;
        private const double TextHeight = 0.25;
        private const double TextGap = 0.12;
        // The mark keeps this far inside its drop's edges, clear of the cut-off kerf.
        private const double DropMargin = 0.5;
        // Where the full-size mark does not fit, these smaller sizes are tried.
        private static readonly double[] Scales = [1.0, 0.75, 0.5];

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
            var keepOuts = KeepOuts(plate, DropMargin * scale);
            var angle = Readable(Plate.NormalizeGrainAngle(plate.GrainAngle));
            var marks = new List<GrainMark>();
            foreach (var (outline, rooms) in drops)
            {
                // Rectangles wholly inside the drop, largest first: a strip line stopping at a
                // separator splits the grid without cutting the drop, so cells are joined first.
                // The largest size that fits anywhere wins over a larger rectangle.
                List<Stroke> strokes = null;
                foreach (var size in Scales)
                {
                    foreach (var room in rooms)
                        if ((strokes = Place(room, angle, scale, size, keepOuts)) != null)
                            break;
                    if (strokes != null)
                        break;
                }
                marks.Add(new GrainMark(outline, strokes, strokes == null
                    ? "the drop has no clear spot for the grain mark"
                    : null));
            }
            return marks;
        }

        /// <summary>
        /// The marks <paramref name="plate"/>'s post etches first, as a detached part at the plate
        /// origin whose program holds every fitting mark as scribe moves; null when the setting is off
        /// or no mark fits. The part belongs to no plate: it never counts as a part. Its rapids longer
        /// than <see cref="SafetyRaiseDistance"/>, measured from the plate origin for the first, are
        /// marked for the safety raise (<see cref="HeadRaise.SafetyMarker"/>), as Plan Cutting marks
        /// its own; the post marks the rapid on to the first part (<see cref="ArrivalNeedsSafetyRaise"/>).
        /// </summary>
        public static Part PostPart(Plate plate)
        {
            if (!IsOn(plate) || plate.Parts.Count == 0)
                return null;
            var strokes = For(plate).Where(m => m.Fits).SelectMany(m => m.Strokes).ToList();
            if (strokes.Count == 0)
                return null;
            var program = new Program(Mode.Absolute);
            PartLabels.Append(program, strokes);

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
        /// its bounding box and the rectangles of joined cells inside it (<see cref="Rooms"/>). The sheet is split into cells along
        /// every cut-off line; neighbors stay joined unless a cut-off covers their whole shared edge
        /// (a gap or a limit short of it leaves them joined). A piece of joined cells with no part
        /// material is a drop.
        /// </summary>
        internal static List<(Box Outline, List<Box> Rooms)> Drops(Plate plate)
        {
            var drops = new List<(Box, List<Box>)>();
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
                    drops.Add((outline, Rooms(xs, ys, left, right, (i, j) => Find(i * rows + j) == root, openRight, openUp)));
            }
            return drops.OrderBy(d => d.Item1.Center.DistanceTo(origin)).ToList();
        }

        // At most this many of a drop's rectangles are tried for its mark.
        private const int MaxRectangles = 64;

        /// <summary>
        /// The rectangles of a drop's grid cells (columns <paramref name="left"/> to
        /// <paramref name="right"/>) joined only across uncut edges, so none spans a cut, each as
        /// tall as its column span allows, largest first.
        /// </summary>
        private static List<Box> Rooms(List<double> xs, List<double> ys, int left, int right,
            Func<int, int, bool> inside, bool[,] openRight, bool[,] openUp)
        {
            var rows = ys.Count - 1;
            var found = new List<Box>();
            var covered = new bool[rows];
            // Whether rows j and j + 1 are joined across every column of the span.
            var joined = new bool[rows];
            for (var first = left; first < right; first++)
            {
                for (var j = 0; j < rows; j++)
                {
                    covered[j] = inside(first, j);
                    joined[j] = j + 1 < rows && openUp[first, j];
                }
                for (var last = first; last < right; last++)
                {
                    var any = false;
                    for (var j = 0; j < rows; j++)
                    {
                        if (last > first)
                        {
                            covered[j] &= inside(last, j) && openRight[last - 1, j];
                            joined[j] &= j + 1 < rows && openUp[last, j];
                        }
                        any |= covered[j];
                    }
                    if (!any)
                        break;
                    // Each run of covered rows joined across the span is one rectangle.
                    for (var j = 0; j < rows; j++)
                    {
                        if (!covered[j] || j > 0 && covered[j - 1] && joined[j - 1])
                            continue;
                        var top = j;
                        while (top + 1 < rows && covered[top + 1] && joined[top])
                            top++;
                        found.Add(new Box(xs[first], ys[j], xs[last + 1] - xs[first], ys[top + 1] - ys[j]));
                    }
                }
            }
            return found.OrderByDescending(box => box.Area()).Take(MaxRectangles).ToList();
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

        // Clamp footprints and their clearance, which no mark is etched over,
        // and every stretch a cut-off cuts, kept margin clear: a line that stops inside a drop's
        // rectangle still runs into it.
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

        // The grain as a direction that reads left to right or upward: a line has two.
        private static double Readable(double angle) =>
            angle > Angle.HalfPI + Tolerance.Epsilon ? angle - System.Math.PI : angle;

        // The mark at one size centered in the rectangle along the grain, when it fits clear of
        // the rectangle's edges and the keep-outs; null when it does not.
        private static List<Stroke> Place(Box cell, double angle, double scale, double size, List<Box> keepOuts)
        {
            var margin = DropMargin * scale;
            var room = new Box(cell.Left + margin, cell.Bottom + margin, cell.Length - 2 * margin, cell.Width - 2 * margin);
            if (!(room.Length > 0) || !(room.Width > 0))
                return null;
            var strokes = Mark(size * scale);
            var center = Bounds(strokes).Center;
            var placed = strokes.ConvertAll(stroke => stroke.Map(point =>
                room.Center + (point - center).Rotate(angle)));
            var bounds = Bounds(placed);
            return room.Contains(bounds) && !keepOuts.Any(keepOut => Overlaps(keepOut, bounds)) ? placed : null;
        }

        // The mark at one size, in its own frame: the arrow along X, "GRAIN" centered above it.
        private static List<Stroke> Mark(double size)
        {
            var length = ShaftLength * size;
            var head = HeadLength * size;
            var half = HeadHalfWidth * size;
            var a = new Vector(0, 0);
            var b = new Vector(length, 0);

            var strokes = new List<Stroke>();
            var textHeight = TextHeight * size;
            var textLeft = (length - StrokeFont.Measure(Name) * textHeight) / 2;
            var textBottom = half + TextGap * size;
            foreach (var stroke in StrokeFont.Strokes(Name, textHeight))
                strokes.Add(stroke.Map(point => new Vector(point.X + textLeft, point.Y + textBottom)));

            // The arrow in three strokes, each short rapid moving on along it.
            strokes.Add(Line(new Vector(head, -half), a));
            strokes.Add(Line(new Vector(head, half), a, b, new Vector(length - head, half)));
            strokes.Add(Line(new Vector(length - head, -half), b));
            return strokes;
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
