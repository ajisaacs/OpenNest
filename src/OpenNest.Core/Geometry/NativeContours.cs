using System.Collections.Generic;
using System.Linq;
using Clipper2Lib;
using OpenNest.Math;

namespace OpenNest.Geometry
{
    /// <summary>
    /// A part's native contours in world space, flattened at <see cref="ChordTolerance"/>, to
    /// confirm a part-spacing candidate that <see cref="SpacingOutline"/> found. The outline
    /// circumscribes arcs by up to its chord tolerance, more than <see cref="SpacingOutline.SpacingSlack"/>,
    /// so two convex arcs facing each other exactly at the spacing can overlap there; these
    /// contours measure that gap to within a tenth of the slack. At a positive spacing every
    /// verdict (Auto Nest's layout check, the whole-job runner's candidate validation and the
    /// pre-post review) confirms with them, so none can disagree. Without spacing only the layout
    /// check does (<see cref="Overlaps"/>); the others judge the area shared and can differ from
    /// it near contact. <see cref="Region"/> confirms an outlined sheet's edge test the same way.
    /// </summary>
    public sealed class NativeContours
    {
        /// <summary>Chord tolerance of the confirming measurement. Circumscribed on both sides, it
        /// understates a gap by at most twice this, a tenth of <see cref="SpacingOutline.SpacingSlack"/>.</summary>
        public const double ChordTolerance = SpacingOutline.SpacingSlack / 20;

        /// <summary>Chord tolerance of the contours that judge touching parts; see
        /// <see cref="Overlaps"/>.</summary>
        public const double ContactChordTolerance = Tolerance.Epsilon / 2;

        /// <summary>
        /// How deep two parts may read into each other and still count as touching: the flattening
        /// of two facing arcs, each circumscribed by up to <see cref="ContactChordTolerance"/>,
        /// plus the geometry tolerance that slides stop at. A contour also understates a concave
        /// arc by one chord tolerance, so true material never overlaps by more than this plus two
        /// of those, 0.00003.
        /// </summary>
        public const double ContactDepth = 2 * ContactChordTolerance + Tolerance.Epsilon;

        private Polygon perimeter;
        private List<Polygon> holes;
        private Vector? core;
        private List<Line> perimeterLines;
        private List<List<Line>> holeLines;

        private NativeContours() { }

        public Box Bounds { get; private set; }

        /// <summary>Flattens <paramref name="profile"/> (already rotated) at <paramref name="location"/>.</summary>
        public static NativeContours Of(ShapeProfile profile, Vector location) =>
            Of(profile, location, ChordTolerance);

        /// <summary>As <see cref="Of(ShapeProfile, Vector)"/> at a coarser
        /// <paramref name="chordTolerance"/>, for searches that confirm their answer at the fine one.</summary>
        public static NativeContours Of(ShapeProfile profile, Vector location, double chordTolerance)
        {
            var perimeter = World(profile.Perimeter, location, chordTolerance);
            var holes = profile.Cutouts.Select(cutout => World(cutout, location, chordTolerance)).ToList();
            return new NativeContours
            {
                perimeter = perimeter,
                holes = holes,
                perimeterLines = perimeter.ToLines(),
                holeLines = holes.Select(hole => hole.ToLines()).ToList(),
                Bounds = perimeter.BoundingBox,
            };
        }

        /// <summary>
        /// A perimeter (already rotated) at <paramref name="location"/> as a Clipper region, to
        /// confirm a sheet-edge candidate the <see cref="SpacingOutline"/> found on an outlined
        /// sheet. Arcs are circumscribed at <see cref="ChordTolerance"/> and the result is clipped to the
        /// perimeter's own bounds, which a circumscribed arc reaches past and the material never
        /// does. It always contains the material, so nothing past an edge is hidden, and a round
        /// part resting on a straight edge of the sheet's box is judged as a square one is.
        /// </summary>
        public static PathsD Region(Shape perimeter, Vector location)
        {
            System.ArgumentNullException.ThrowIfNull(perimeter);
            var path = ClipperBridge.ToPath(World(perimeter, location, ChordTolerance), positive: true);
            var bounds = perimeter.BoundingBox.Translate(location);
            var box = new PathD
            {
                new PointD(bounds.Left, bounds.Bottom), new PointD(bounds.Right, bounds.Bottom),
                new PointD(bounds.Right, bounds.Top), new PointD(bounds.Left, bounds.Top),
            };
            return Clipper.Intersect(new PathsD { path }, new PathsD { box }, FillRule.NonZero, ClipperBridge.Precision);
        }

        /// <summary>
        /// True when the two parts are closer than <paramref name="spacing"/> less
        /// <see cref="SpacingOutline.SpacingSlack"/>, or share material: a boundary within that
        /// gap, or one part wholly inside the other's material rather than in a cutout.
        /// </summary>
        public bool TooClose(NativeContours other, double spacing)
        {
            if (GapTo(other, spacing, out _) < spacing - SpacingOutline.SpacingSlack)
                return true;
            // No boundaries meet, so either part is wholly inside or outside the other's material.
            return Nested(other);
        }

        /// <summary>True when a vertex of either part lies in the other's material rather than in
        /// a cutout or outside: with no boundary crossing, one part is inside the other.</summary>
        public bool Nested(NativeContours other) =>
            other.InMaterial(perimeter.Vertices[0]) || InMaterial(other.perimeter.Vertices[0]);

        /// <summary>A part's contours for <see cref="Overlaps"/>, flattened at
        /// <see cref="ContactChordTolerance"/>.</summary>
        public static NativeContours ForContact(ShapeProfile profile, Vector location) =>
            Of(profile, location, ContactChordTolerance);

        /// <summary>
        /// True when two parts allowed to touch share material deeper than
        /// <see cref="ContactDepth"/>: one's boundary runs that far into the other's material, or
        /// their boundaries coincide and one lies on the other. The depth is the distance to the
        /// nearest boundary, so a corner that crosses another a hair from both tips reads as deep
        /// as the tips are wide there. Both must come from <see cref="ForContact"/>. Unlike
        /// <see cref="TooClose"/>, which measures a gap, this tells contact from overlap.
        ///
        /// One point stands for a whole part in the second test, which holds while its material
        /// stays connected <see cref="ContactDepth"/> in from every boundary. A part with a neck
        /// narrower than twice that is two parts to this test: two such parts that share one
        /// lobe exactly, and no more, can pass when their points lie in the other lobes.
        /// </summary>
        public bool Overlaps(NativeContours other) =>
            BoundsShareMoreThan(ContactDepth, other)
            && (RunsInto(other) || other.RunsInto(this)
                // Neither boundary enters the other's material: one point tells where a part lies.
                || other.InMaterial(Core) || InMaterial(other.Core));

        /// <summary>Whether the bounds overlap by more than <paramref name="depth"/> both ways. A
        /// point that deep in the other's material needs as much, so parts standing side by side
        /// need no closer look. Only a part with a side under about twice the depth differs: its
        /// inner point can lie in the other's material where the bounds share less.</summary>
        private bool BoundsShareMoreThan(double depth, NativeContours other) =>
            System.Math.Min(Bounds.Right, other.Bounds.Right)
                - System.Math.Max(Bounds.Left, other.Bounds.Left) > depth
            && System.Math.Min(Bounds.Top, other.Bounds.Top)
                - System.Math.Max(Bounds.Bottom, other.Bounds.Bottom) > depth;

        private bool RunsInto(NativeContours other)
        {
            var boundary = Near(other.Edges, Bounds, ContactDepth);
            return Near(Edges, other.Bounds, 0).Any(edge =>
                BoundaryDepth.Exceeds(edge, boundary, ContactDepth, other.InMaterial));
        }

        private IEnumerable<Line> Edges =>
            perimeterLines.Concat(holeLines.SelectMany(hole => hole));

        /// <summary>A point inside the material, farther than <see cref="ContactDepth"/> from every
        /// boundary; the deepest point when the quick way finds none.</summary>
        private Vector Core =>
            core ??= InteriorPoint.Find(Edges.ToList(), Bounds, 2 * ContactDepth) ?? DeepestPoint();

        /// <summary>How many cells the search for the deepest point has tried; zero when it was not
        /// needed.</summary>
        internal int CoreSearchCells { get; private set; }

        private Vector DeepestPoint()
        {
            var precision = PolyLabel.ThicknessPrecision(perimeter, holes);
            var point = PolyLabel.Find(perimeter, holes, precision, int.MaxValue, out var cells);
            CoreSearchCells = cells;
            return point;
        }

        /// <summary>These contours moved by <paramref name="offset"/>, reusing the flattening.</summary>
        public NativeContours Translated(Vector offset) => Transformed(0, offset);

        /// <summary>These contours turned by <paramref name="angle"/> (radians) about the origin,
        /// then moved by <paramref name="offset"/>, reusing the flattening: a rigid turn keeps
        /// every chord within its tolerance.</summary>
        public NativeContours Transformed(double angle, Vector offset)
        {
            var moved = Moved(perimeter, angle, offset);
            var movedHoles = holes.Select(hole => Moved(hole, angle, offset)).ToList();
            return new NativeContours
            {
                perimeter = moved,
                holes = movedHoles,
                perimeterLines = moved.ToLines(),
                holeLines = movedHoles.Select(hole => hole.ToLines()).ToList(),
                Bounds = moved.BoundingBox,
            };
        }

        private static Polygon Moved(Polygon polygon, double angle, Vector offset)
        {
            var moved = new Polygon();
            if (angle == 0)
                moved.Vertices.AddRange(polygon.Vertices.Select(vertex => vertex + offset));
            else
            {
                var cos = PortableMath.Cos(angle);
                var sin = PortableMath.Sin(angle);
                moved.Vertices.AddRange(polygon.Vertices.Select(vertex =>
                    new Vector(vertex.X * cos - vertex.Y * sin + offset.X, vertex.X * sin + vertex.Y * cos + offset.Y)));
            }
            moved.UpdateBounds();
            return moved;
        }

        /// <summary>Closest boundary approach between two parts, including a part inside the other's
        /// cutout; <paramref name="marker"/> is the middle of that gap. Only edges within
        /// <paramref name="reach"/> of the other part's bounds can be closer than it, so the rest are
        /// skipped. Infinity when no edges are that near.</summary>
        public double GapTo(NativeContours other, double reach, out Vector marker)
        {
            var gap = GapTo(other, reach, out var onThis, out var onOther);
            marker = double.IsPositiveInfinity(gap) ? Bounds.Center : (onThis + onOther) * 0.5;
            return gap;
        }

        /// <summary>As <see cref="GapTo(NativeContours, double, out Vector)"/>, returning the closest
        /// points themselves: the gap runs from <paramref name="onOther"/> to <paramref name="onThis"/>.</summary>
        public double GapTo(NativeContours other, double reach, out Vector onThis, out Vector onOther)
        {
            var best = double.PositiveInfinity;
            var bestThis = Bounds.Center;
            var bestOther = Bounds.Center;
            var perimeterA = Near(perimeterLines, other.Bounds, reach);
            var perimeterB = Near(other.perimeterLines, Bounds, reach);
            Measure(perimeterA, perimeterB);
            foreach (var hole in holeLines)
                Measure(Near(hole, other.Bounds, reach), perimeterB);
            foreach (var hole in other.holeLines)
                Measure(perimeterA, Near(hole, Bounds, reach));
            onThis = bestThis;
            onOther = bestOther;
            return best;

            void Measure(List<Line> ringA, List<Line> ringB)
            {
                if (ringA.Count == 0 || ringB.Count == 0)
                    return;
                var distance = Clearance.ClosestPoints(ringA, ringB, out var onA, out var onB);
                if (distance < best)
                {
                    best = distance;
                    bestThis = onA;
                    bestOther = onB;
                }
            }
        }

        private bool InMaterial(Vector point) =>
            perimeter.ContainsPoint(point) && !holes.Any(hole => hole.ContainsPoint(point));

        private static List<Line> Near(IEnumerable<Line> lines, Box other, double reach) =>
            lines.Where(line =>
                System.Math.Min(line.StartPoint.X, line.EndPoint.X) <= other.Right + reach
                && System.Math.Max(line.StartPoint.X, line.EndPoint.X) >= other.Left - reach
                && System.Math.Min(line.StartPoint.Y, line.EndPoint.Y) <= other.Top + reach
                && System.Math.Max(line.StartPoint.Y, line.EndPoint.Y) >= other.Bottom - reach).ToList();

        private static Polygon World(Shape shape, Vector location, double chordTolerance)
        {
            var polygon = ClipperBridge.Flatten(shape, chordTolerance, true);
            polygon.Offset(location);
            polygon.UpdateBounds();
            return polygon;
        }
    }
}
