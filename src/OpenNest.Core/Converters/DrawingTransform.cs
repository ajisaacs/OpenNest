using System;
using System.Collections.Generic;
using System.Linq;
using OpenNest.Bending;
using OpenNest.Breakoffs;
using OpenNest.CNC.CuttingStrategy;
using OpenNest.Dimensions;
using OpenNest.Geometry;
using OpenNest.Labels;
using OpenNest.Math;
using OpenNest.TabbedCutouts;

namespace OpenNest.Converters
{
    /// <summary>
    /// Resizes a drawing being edited, or turns it over so it is cut bottom side up. It maps
    /// everything a drawing keeps in its source frame. Nothing is changed in place: every result
    /// is a copy, because the entities being edited can still belong to a drawing in the nest.
    /// See docs/scale-and-flip.md.
    /// </summary>
    public sealed class DrawingTransform
    {
        private readonly Vector anchor;

        private DrawingTransform(double factor, double dimensionFactor, bool isFlip, Vector anchor)
        {
            Factor = factor;
            DimensionFactor = dimensionFactor;
            IsFlip = isFlip;
            this.anchor = anchor;
        }

        /// <summary>
        /// Makes the drawing <paramref name="factor"/> times its size, keeping
        /// <paramref name="anchor"/> where it is.
        /// </summary>
        public static DrawingTransform Scale(double factor, Vector anchor) =>
            new(Usable(factor), factor, false, anchor);

        /// <summary>
        /// As <see cref="Scale"/>, for a file drawn in other units: the part stays the size its
        /// dimensions state, which go on being read in the file's units.
        /// </summary>
        public static DrawingTransform ConvertUnits(double factor, Vector anchor) =>
            new(Usable(factor), 1, false, anchor);

        /// <summary>
        /// Turns the drawing over left to right, like a page, about the vertical line through
        /// <paramref name="center"/>.
        /// </summary>
        public static DrawingTransform Flip(Vector center) => new(1, 1, true, center);

        /// <summary>How many times its size the drawing becomes; 1 for a flip.</summary>
        public double Factor { get; }

        /// <summary>
        /// How many times larger the part becomes against what its file's dimensions state;
        /// 1 for a flip and a change of units.
        /// </summary>
        public double DimensionFactor { get; }

        /// <summary>True when it turns the drawing over.</summary>
        public bool IsFlip { get; }

        public Vector Map(Vector point) =>
            IsFlip ? new Vector(2 * anchor.X - point.X, point.Y) : point.Scale(Factor, anchor);

        /// <summary>Where a direction, in radians, points afterwards.</summary>
        public double MapDirection(double angle) => IsFlip ? System.Math.PI - angle : angle;

        /// <summary>
        /// A copy of <paramref name="entity"/>, moved, with its ID, layer and style. A flipped
        /// line keeps its start and end; a flipped arc swaps them, so it runs the same way round.
        /// </summary>
        public Entity Map(Entity entity)
        {
            var copy = entity.Clone();
            copy.Id = entity.Id;
            if (!IsFlip)
            {
                copy.Scale(Factor, anchor);
                return copy;
            }

            switch (copy)
            {
                case Line line:
                    line.StartPoint = Map(line.StartPoint);
                    line.EndPoint = Map(line.EndPoint);
                    return line;
                case Circle circle:
                    circle.Center = Map(circle.Center);
                    return circle;
                case Arc arc:
                    return Flipped(arc);
                default:
                    throw new NotSupportedException($"A {entity.Type} cannot be flipped.");
            }
        }

        private Arc Flipped(Arc arc)
        {
            var isFullCircle = arc.IsFullCircle();
            var start = Angle.NormalizeRad(MapDirection(arc.EndAngle));
            var end = Angle.NormalizeRad(MapDirection(arc.StartAngle));
            // A full turn's ends normalize to one angle, which would read as no arc at all.
            if (isFullCircle)
                end = arc.IsReversed ? start - Angle.TwoPI : start + Angle.TwoPI;

            var flipped = new Arc(Map(arc.Center), arc.Radius, start, end, arc.IsReversed)
            {
                Id = arc.Id,
                Color = arc.Color,
                Layer = arc.Layer,
                LineTypeName = arc.LineTypeName,
                IsVisible = arc.IsVisible,
                Tag = arc.Tag,
            };
            return flipped;
        }

        public Box Map(Box box)
        {
            var a = Map(new Vector(box.Left, box.Bottom));
            var b = Map(new Vector(box.Right, box.Top));
            var left = System.Math.Min(a.X, b.X);
            return new Box(left, a.Y, System.Math.Abs(b.X - a.X), b.Y - a.Y);
        }

        /// <summary>
        /// The bend moved, and turned over by a flip: up becomes down. Its angle and radius are
        /// the press brake's, so they do not scale. The import-only source entity and note
        /// handle are left for the caller, as <see cref="Bend.Map"/> does.
        /// </summary>
        public Bend Map(Bend bend)
        {
            var moved = bend.Map(Map);
            return IsFlip ? moved.TurnedOver() : moved;
        }

        /// <summary>
        /// The label box moved, reading left to right or upward still. Scaling down shrinks it
        /// with the part, so it stays clear of what it was clear of; scaling up leaves its size,
        /// which is the text's.
        /// </summary>
        public LabelBox Map(LabelBox box)
        {
            var size = System.Math.Min(1, Factor);
            var moved =
                new LabelBox(Map(box.Center), box.Width * size, box.Height * size, box.Rotation);
            return IsFlip ? moved.WithRotation(-box.Rotation) : moved;
        }

        /// <summary>The pin entering its contour at the same place, with the same leads.</summary>
        public ContourCutPin Map(ContourCutPin pin) =>
            new(Map(pin.Point), pin.LeadIn, pin.LeadOut, pin.Tab);

        /// <summary>
        /// The dimension placed where it was on the part. <paramref name="find"/> gives the
        /// entity an ID names, or null.
        /// </summary>
        public DrawingDimension Map(DrawingDimension dimension, Func<Guid, Entity> find)
        {
            var moved = dimension.Clone();
            moved.Offset *= Factor;
            moved.Along *= Factor;
            if (!IsFlip)
                return moved;

            if (dimension.IsRadial)
                moved.Angle = Angle.NormalizeRad(MapDirection(dimension.Angle));
            // Right of the part, or left of a measured line, is the other side once it is over.
            else if (dimension.Kind != DimensionKind.OverallHorizontal)
                moved.Offset = -moved.Offset;
            moved.Anchor = Flipped(dimension.Anchor, find(dimension.ToEntityId));
            return moved;
        }

        private static DimensionAnchor Flipped(DimensionAnchor anchor, Entity on) =>
            anchor switch
            {
                DimensionAnchor.TangentLeft => DimensionAnchor.TangentRight,
                DimensionAnchor.TangentRight => DimensionAnchor.TangentLeft,
                // A flipped arc's ends are swapped; a line's are not.
                DimensionAnchor.Start when on is Arc => DimensionAnchor.End,
                DimensionAnchor.End when on is Arc => DimensionAnchor.Start,
                _ => anchor,
            };

        /// <summary>
        /// The breakoffs and tabbed cutouts with every tab where it was on the part. Tabs keep
        /// their width, which is set for the material and not the part's size, so a tab at the end
        /// of a joining line stays at its end, and tabs that would run into each other are spaced
        /// evenly instead. One too small for its tabs even then no longer resolves.
        /// <paramref name="before"/> and <paramref name="after"/> are the entities the program is
        /// built from, unmoved and moved.
        /// </summary>
        public (List<Breakoff> Breakoffs, List<TabbedCutout> Cutouts) Map(
            IReadOnlyList<Breakoff> breakoffs,
            IReadOnlyList<TabbedCutout> cutouts,
            IReadOnlyList<Entity> before,
            IReadOnlyList<Entity> after)
        {
            var edges = breakoffs.SelectMany(b => b.EdgeIds).ToList();
            var movedBreakoffs = breakoffs.Select(b => Map(b, edges, before, after)).ToList();
            if (cutouts.Count == 0)
                return (movedBreakoffs, new List<TabbedCutout>());

            var cutBefore = BreakoffBuilder.Apply(before, breakoffs, out _);
            var cutAfter = BreakoffBuilder.Apply(after, movedBreakoffs, out _);
            return (movedBreakoffs, cutouts.Select(c => Map(c, cutBefore, cutAfter)).ToList());
        }

        private Breakoff Map(Breakoff breakoff, List<Guid> edges, IReadOnlyList<Entity> before,
            IReadOnlyList<Entity> after)
        {
            var moved = breakoff.Clone();
            var was = BreakoffBuilder.Layout(before, breakoff, edges);
            if (!was.IsValid)
            {
                moved.TabCenters = moved.TabCenters.Select(center => center * Factor).ToList();
                return moved;
            }

            // Laid out with evenly spaced tabs first, to find where the joining line starts now.
            moved.TabCenters = BreakoffBuilder.EvenTabCenters(
                was.Length * Factor, was.TabCenters.Count, was.TabWidth);
            var now = BreakoffBuilder.Layout(after, moved, edges);
            if (!now.IsValid)
                return moved;

            if (!HasSameScrap(was, now))
                moved.Flip = !moved.Flip;
            var placed = moved.Clone();
            placed.TabCenters = was.TabCenters
                .Select(center => MovedTab(center, was, now))
                .OrderBy(center => center)
                .ToList();
            return BreakoffBuilder.Layout(after, placed, edges).IsValid ? placed : moved;
        }

        private double MovedTab(double center, BreakoffLayout was, BreakoffLayout now)
        {
            var half = was.TabWidth / 2;
            var moved = now.DistanceOf(Map(was.PointAt(center)));
            var toEnd = System.Math.Min(center, was.Length - center);
            if (toEnd <= half + BreakoffBuilder.JoinTolerance)
                return moved < now.Length / 2 ? half : now.Length - half;
            return System.Math.Clamp(moved, half, now.Length - half);
        }

        // Between sides of one size, rounding or the outline's direction picks the scrap. A point
        // of the scrap's edge away from the joining line lies on that side alone.
        private bool HasSameScrap(BreakoffLayout was, BreakoffLayout now)
        {
            var point = Map(was.Scrap
                .Select(MiddleOf)
                .OrderByDescending(middle => DistanceTo(was.BreakLine, middle))
                .First());
            var tolerance = BreakoffBuilder.JoinTolerance * System.Math.Max(1, Factor);
            return DistanceTo(now.Scrap, point) <= tolerance;
        }

        private static Vector MiddleOf(Entity entity) =>
            entity is Arc arc ? arc.MidPoint() : ((Line)entity).MidPoint;

        private static double DistanceTo(IEnumerable<Entity> path, Vector point) =>
            path.Min(entity => entity.ClosestPointTo(point).DistanceTo(point));

        private TabbedCutout Map(TabbedCutout cutout, IReadOnlyList<Entity> before,
            IReadOnlyList<Entity> after)
        {
            var moved = cutout.Clone();
            var was = TabbedCutoutBuilder.Layout(before, cutout);
            if (!was.IsValid)
            {
                moved.TabCenters = moved.TabCenters.Select(center => center * Factor).ToList();
                return moved;
            }

            // Tab centers run counterclockwise from the lowest-left corner, which a flip changes.
            moved.TabCenters = was.EvenTabCenters(was.TabCenters.Count)
                .Select(center => center * Factor)
                .ToList();
            var now = TabbedCutoutBuilder.Layout(after, moved);
            if (!now.IsValid)
                return moved;

            var placed = moved.Clone();
            placed.TabCenters = was.TabCenters
                .Select(center =>
                    IsFlip ? now.DistanceOf(Map(was.PointAt(center))) : center * Factor)
                .OrderBy(center => center)
                .ToList();
            return TabbedCutoutBuilder.Layout(after, placed).IsValid ? placed : moved;
        }

        private static double Usable(double factor) =>
            double.IsFinite(factor) && factor > 0
                ? factor
                : throw new ArgumentOutOfRangeException(nameof(factor), factor,
                    "A scale must be a number above zero.");
    }
}
