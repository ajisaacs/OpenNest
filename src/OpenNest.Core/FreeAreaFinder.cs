using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;
using OpenNest.CutOffs;
using OpenNest.Geometry;
using OpenNest.Math;

namespace OpenNest
{
    /// <summary>
    /// The largest empty box around a point on a plate, for the area tools (Fill Area, Measure
    /// Area and the clone's fill): inside the plate's work area, clear of every part's nesting
    /// material grown by the part spacing and of each cut-off line held off by the spacing. Parts
    /// are read by their outlines, not their bounding boxes, so the box reaches into the notch of
    /// an L-shaped part, the pocket between two parts or a large cutout. The box grows along one
    /// axis first, as far as the material on the point's line allows, then along the other as
    /// far as the material beside that span allows. The plate is read once, when the finder is
    /// made.
    /// </summary>
    public sealed class FreeAreaFinder
    {
        private readonly Box bounds;
        private readonly List<Obstacle> obstacles = new List<Obstacle>();

        public FreeAreaFinder(Plate plate)
            : this(plate, plate.Parts) { }

        /// <summary>
        /// As <see cref="FreeAreaFinder(Plate)"/>, reading <paramref name="parts"/> in place of
        /// the plate's parts: a proposal's parts beside the occupants it must clear, without
        /// adding them to the plate. The plate still gives the work area, spacing and cut-offs.
        /// </summary>
        public FreeAreaFinder(Plate plate, IEnumerable<Part> parts)
        {
            bounds = plate.WorkArea();
            var spacing = plate.PartSpacing;
            foreach (var part in parts)
            {
                if (!part.BaseDrawing.IsCutOff)
                    obstacles.Add(Obstacle.Of(part, spacing));
            }

            // A cut-off part's bounds span from the plate origin (its program is absolute), so
            // each cut-off is a thin box along its line, from its definition.
            var plateBounds = plate.BoundingBox(includeParts: false);
            foreach (var cutOff in plate.CutOffs)
            {
                var line = cutOff.Axis == CutOffAxis.Vertical
                    ? new Box(cutOff.Position.X, plateBounds.Y, 0, plateBounds.Width)
                    : new Box(plateBounds.X, cutOff.Position.Y, plateBounds.Length, 0);
                obstacles.Add(Obstacle.Of(line.Offset(spacing)));
            }
        }

        /// <summary>
        /// The largest empty box around <paramref name="point"/>, grown up and down first, or
        /// sideways first when <paramref name="sidewaysFirst"/>; <see cref="Box.Empty"/> when the
        /// point is outside the work area or on (or within the spacing of) a part or cut-off.
        /// </summary>
        public Box LargestBox(Vector point, bool sidewaysFirst)
        {
            // Sideways first is up and down first with the axes swapped.
            var frame = new Frame(sidewaysFirst);
            var at = frame.Map(point);
            var low = frame.Map(new Vector(bounds.Left, bounds.Bottom));
            var high = frame.Map(new Vector(bounds.Right, bounds.Top));
            if (at.X <= low.X || at.X >= high.X || at.Y <= low.Y || at.Y >= high.Y)
                return Box.Empty;
            if (obstacles.Any(obstacle => obstacle.Contains(point)))
                return Box.Empty;

            var bottom = low.Y;
            var top = high.Y;
            foreach (var obstacle in obstacles)
                obstacle.LimitAlong(frame, at, ref bottom, ref top);

            var left = low.X;
            var right = high.X;
            foreach (var obstacle in obstacles)
                obstacle.LimitAcross(frame, at.X, bottom, top, ref left, ref right);

            if (top - bottom <= Tolerance.Epsilon || right - left <= Tolerance.Epsilon)
                return Box.Empty;
            var corner = frame.Map(new Vector(left, bottom));
            var opposite = frame.Map(new Vector(right, top));
            return new Box(corner.X, corner.Y, opposite.X - corner.X, opposite.Y - corner.Y);
        }

        /// <summary>The plate's axes, or the plate's axes swapped (its own inverse).</summary>
        private readonly struct Frame
        {
            private readonly bool swapped;

            public Frame(bool swapped) => this.swapped = swapped;

            public Vector Map(Vector point) => swapped ? new Vector(point.Y, point.X) : point;

            public Box Map(Box box) => swapped ? new Box(box.Y, box.X, box.Width, box.Length) : box;
        }

        /// <summary>
        /// The room one part or cut-off takes: closed rings, outers counterclockwise and holes
        /// clockwise, already grown by the part spacing.
        /// </summary>
        private sealed class Obstacle
        {
            /// <summary>
            /// How far a flattened arc may stand off the true curve, always on the material's
            /// side: room the box gives up beside a curve, kept coarse so a full plate reads
            /// quickly when an area tool starts.
            /// </summary>
            private const double ChordTolerance = 0.01;

            /// <summary>Clipper's miter limit; square joins do not read it.</summary>
            private const double MiterLimit = 2;

            /// <summary>Decimal places the offset keeps: finer than the flattening, so its
            /// rounding never eats into the spacing noticeably.</summary>
            private const int Precision = 6;

            private readonly List<Vector[]> outers;
            private readonly List<Vector[]> holes;
            private readonly Box extent;

            private Obstacle(List<Vector[]> outers, List<Vector[]> holes)
            {
                this.outers = outers;
                this.holes = holes;
                extent = outers.SelectMany(ring => ring).ToList().GetBoundingBox();
            }

            /// <summary>
            /// A part's nesting material grown by <paramref name="spacing"/>, never under the true
            /// offset, so the box keeps the spacing from it; its cutouts, shrunk by the spacing,
            /// stay open. A part with no closed perimeter takes its grown bounding box.
            /// </summary>
            public static Obstacle Of(Part part, double spacing)
            {
                // The engines' material rule: no leads, a tabbed perimeter closed across its tab.
                var entities = PartGeometry.MaterialEntities(part.Program);
                var profile = entities.Count == 0 ? null : new ShapeProfile(entities);
                if (profile?.Perimeter == null)
                    return Of(part.BoundingBox.Offset(spacing));

                // Each arc is flattened on the side that keeps the material whole: outside the
                // perimeter and inside each cutout, whichever way the arc bulges.
                var material = new PathsD(profile.Cutouts.Count + 1)
                {
                    ClipperBridge.ToPath(ClipperBridge.FlattenOneSided(profile.Perimeter, ChordTolerance, inside: false), part.Location),
                };
                foreach (var cutout in profile.Cutouts)
                    material.Add(ClipperBridge.ToPath(ClipperBridge.FlattenOneSided(cutout, ChordTolerance, inside: true), part.Location));

                // Square joins cut each corner flat at the spacing, so they enclose the round
                // offset without reaching past it along a corner's bisector, and keep straight
                // edges exact: an unrotated rectangle takes its bounding box grown by the spacing.
                var grown = Clipper.InflatePaths(Clipper.BooleanOp(ClipType.Union, material, null, FillRule.EvenOdd, Precision),
                    spacing, JoinType.Square, EndType.Polygon, MiterLimit, Precision);
                var outers = Rings(grown.Where(Clipper.IsPositive));
                if (outers.Count == 0)
                    return Of(part.BoundingBox.Offset(spacing));
                return new Obstacle(outers, Rings(grown.Where(path => !Clipper.IsPositive(path))));
            }

            public static Obstacle Of(Box box) => new Obstacle(
                new List<Vector[]>
                {
                    new[]
                    {
                        new Vector(box.Left, box.Bottom),
                        new Vector(box.Right, box.Bottom),
                        new Vector(box.Right, box.Top),
                        new Vector(box.Left, box.Top),
                    },
                },
                new List<Vector[]>());

            private static List<Vector[]> Rings(IEnumerable<PathD> paths) =>
                paths.Where(path => path.Count >= 3)
                    .Select(path => path.Select(point => new Vector(point.x, point.y)).ToArray())
                    .ToList();

            /// <summary>Whether <paramref name="point"/> lies in the grown material.</summary>
            public bool Contains(Vector point)
            {
                if (point.X < extent.Left || point.X > extent.Right
                    || point.Y < extent.Bottom || point.Y > extent.Top)
                    return false;
                // An island in a hole lies in an outer, the hole and the island's outer.
                return outers.Count(ring => Encloses(ring, point)) > holes.Count(ring => Encloses(ring, point));
            }

            /// <summary>
            /// Brings <paramref name="bottom"/> and <paramref name="top"/> (in
            /// <paramref name="frame"/>) in to the nearest boundary crossing below and above
            /// <paramref name="at"/> on its vertical line.
            /// </summary>
            public void LimitAlong(Frame frame, Vector at, ref double bottom, ref double top)
            {
                var span = frame.Map(extent);
                if (at.X < span.Left || at.X > span.Right)
                    return;
                foreach (var (a, b) in Edges(frame))
                {
                    if (System.Math.Min(a.X, b.X) > at.X || System.Math.Max(a.X, b.X) < at.X)
                        continue;
                    if (a.X == b.X)
                    {
                        Limit(a.Y, at.Y, ref bottom, ref top);
                        Limit(b.Y, at.Y, ref bottom, ref top);
                    }
                    else
                        Limit(a.Y + (at.X - a.X) * (b.Y - a.Y) / (b.X - a.X), at.Y, ref bottom, ref top);
                }
            }

            private static void Limit(double y, double at, ref double bottom, ref double top)
            {
                if (y >= at)
                    top = System.Math.Min(top, y);
                if (y <= at)
                    bottom = System.Math.Max(bottom, y);
            }

            /// <summary>
            /// Brings <paramref name="left"/> and <paramref name="right"/> (in
            /// <paramref name="frame"/>) in to the material inside the band between
            /// <paramref name="bottom"/> and <paramref name="top"/> on either side of the
            /// vertical line at <paramref name="atX"/>. No material crosses that line inside the
            /// band, as <see cref="LimitAlong"/> found the band's ends on it, so each piece of
            /// boundary in the band lies wholly on one side; a boundary only touching the band's
            /// ends is outside it. The band is read <see cref="Tolerance.Epsilon"/> in from its
            /// ends, so rounding never pins the box to the pointer; a boundary sloping away from
            /// an end may then come that much inside the spacing, far under the layout check's
            /// spacing slack.
            /// </summary>
            public void LimitAcross(Frame frame, double atX, double bottom, double top,
                ref double left, ref double right)
            {
                var low = bottom + Tolerance.Epsilon;
                var high = top - Tolerance.Epsilon;
                var span = frame.Map(extent);
                if (span.Top <= low || span.Bottom >= high || span.Right <= left || span.Left >= right)
                    return;
                foreach (var (a, b) in Edges(frame))
                {
                    var (lower, upper) = a.Y <= b.Y ? (a, b) : (b, a);
                    if (upper.Y <= low || lower.Y >= high)
                        continue;
                    double start, end;
                    if (lower.Y == upper.Y)
                        (start, end) = (lower.X, upper.X);
                    else
                    {
                        start = XAt(lower, upper, System.Math.Max(low, lower.Y));
                        end = XAt(lower, upper, System.Math.Min(high, upper.Y));
                    }
                    var middle = (start + end) / 2;
                    if (middle <= atX)
                        left = System.Math.Max(left, System.Math.Max(start, end));
                    if (middle >= atX)
                        right = System.Math.Min(right, System.Math.Min(start, end));
                }
            }

            private static double XAt(Vector lower, Vector upper, double y) =>
                lower.X + (y - lower.Y) * (upper.X - lower.X) / (upper.Y - lower.Y);

            private IEnumerable<(Vector, Vector)> Edges(Frame frame)
            {
                foreach (var ring in outers.Concat(holes))
                {
                    for (var i = 0; i < ring.Length; i++)
                        yield return (frame.Map(ring[i]), frame.Map(ring[(i + 1) % ring.Length]));
                }
            }

            /// <summary>Even-odd test of <paramref name="point"/> against one ring.</summary>
            private static bool Encloses(Vector[] ring, Vector point)
            {
                var inside = false;
                for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
                {
                    var a = ring[i];
                    var b = ring[j];
                    if ((a.Y > point.Y) != (b.Y > point.Y)
                        && point.X < a.X + (point.Y - a.Y) * (b.X - a.X) / (b.Y - a.Y))
                        inside = !inside;
                }
                return inside;
            }
        }
    }
}
