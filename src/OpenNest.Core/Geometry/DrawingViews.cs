using System.Collections.Generic;
using System.Linq;
using OpenNest.Math;

namespace OpenNest.Geometry
{
    /// <summary>One closed outline on a drawing sheet that could be the part.</summary>
    public sealed class DrawingView
    {
        internal DrawingView(Shape outline, Polygon polygon)
        {
            Outline = outline;
            Polygon = polygon;
            Bounds = outline.BoundingBox;
            Area = System.Math.Abs(outline.Area());
        }

        /// <summary>The view's outer outline.</summary>
        public Shape Outline { get; }

        public Box Bounds { get; }

        /// <summary>The area its outer outline encloses.</summary>
        public double Area { get; }

        /// <summary>How many dimension points lie on or inside the view's bounds.</summary>
        public int Dimensions { get; internal set; }

        internal Polygon Polygon { get; }
    }

    /// <summary>
    /// The views on a full drawing: the closed outlines left once the sheet's frames are set
    /// aside, each a candidate for the part. A drawing also holds a title block, tables, edge
    /// views and details, so the views are only candidates and <see cref="Proposed"/> is only a
    /// first guess for a person to confirm.
    /// </summary>
    public sealed class DrawingViews
    {
        // A frame is a rectangle at least this share of the whole sheet.
        private const double SmallestFrameShare = 0.5;

        // How much of its bounds a rectangle fills; corner radii and chamfers fill less.
        private const double RectangleFill = 0.999;

        // A frame holds the drawing: at least a view and a title block.
        private const int FewestHeldByAFrame = 2;

        // A title block packs at least this many texts into one corner of its border, a corner
        // being this share of each side. Etched or noted plates have one or two.
        private const int FewestTitleBlockTexts = 5;
        private const double CornerShare = 1.0 / 3;

        // A dimension point this share of a view's larger side outside its bounds still counts.
        private const double DimensionReach = 0.002;

        private DrawingViews(List<DrawingView> views, List<Shape> frames)
        {
            Views = views;
            Frames = frames;
            Proposed = views.FirstOrDefault(view => view.Dimensions > 0);
        }

        /// <summary>The candidate views, largest first.</summary>
        public IReadOnlyList<DrawingView> Views { get; }

        /// <summary>The sheet's border rectangles.</summary>
        public IReadOnlyList<Shape> Frames { get; }

        /// <summary>
        /// The largest view a dimension measures; null when no dimension measures any view.
        /// </summary>
        public DrawingView Proposed { get; }

        /// <summary>
        /// Finds the views outlined by <paramref name="outlines"/>, the cut entities as
        /// <see cref="PartBodies.Find"/> takes them. <paramref name="dimensionPoints"/> are the
        /// points the drawing's dimensions measure from, and <paramref name="textPoints"/> where
        /// its texts sit, bend notes left out: text packed into a corner is a title block.
        /// </summary>
        public static DrawingViews Find(
            IEnumerable<Entity> outlines,
            IReadOnlyCollection<Vector> dimensionPoints,
            IReadOnlyCollection<Vector> textPoints = null
        )
        {
            var closed = ShapeBuilder
                .GetShapes(outlines.Where(e => e is Line or Arc or Circle))
                .Where(shape => shape.IsClosed())
                .Select(shape => new DrawingView(shape, shape.ToPolygon()))
                .Where(view => view.Polygon.Vertices.Count >= 3 && view.Bounds.Area() > 0)
                .ToList();

            var sheet = Extents(closed);
            var frames = closed
                .Where(view => IsFrame(view, closed, sheet, dimensionPoints, textPoints ?? []))
                .ToList();
            var rest = closed.Except(frames).ToList();
            var views = rest
                .Where(view => !rest.Any(other => other != view && Holds(other, view)))
                .OrderByDescending(view => view.Area)
                .ToList();
            foreach (var view in views)
                view.Dimensions = dimensionPoints.Count(point => Measures(view, point));

            return new DrawingViews(views, frames.Select(frame => frame.Outline).ToList());
        }

        /// <summary>
        /// Whether <paramref name="entity"/> is part of <paramref name="view"/>: on its outline
        /// or inside it, as a hole, a bend line or a mark is.
        /// </summary>
        public static bool Holds(DrawingView view, Entity entity) =>
            view.Outline.Entities.Contains(entity) || Holds(view, PointOn(entity));

        private static bool Holds(DrawingView view, Vector point) =>
            view.Bounds.Offset(Tolerance.Epsilon).Contains(point)
            && (view.Polygon.ContainsPoint(point) || IsOnOutline(view, point));

        // A second copy of an edge lies on the boundary, where the polygon test can go either
        // way.
        private static bool IsOnOutline(DrawingView view, Vector point) =>
            view.Outline.ClosestPointTo(point, out _).DistanceTo(point) <= Tolerance.Epsilon;

        private static bool Holds(DrawingView outer, DrawingView inner) =>
            outer.Area > inner.Area && outer.Bounds.Contains(inner.Bounds);

        // A rectangle most of the sheet wide with the drawing inside it. A rectangular plate
        // with holes looks the same, so two things must tell them apart: a frame has a title
        // block or holds views, and the dimensions measure what is inside a frame and never the
        // frame itself.
        private static bool IsFrame(
            DrawingView view,
            List<DrawingView> closed,
            Box sheet,
            IReadOnlyCollection<Vector> dimensionPoints,
            IReadOnlyCollection<Vector> textPoints
        ) =>
            view.Area >= RectangleFill * view.Bounds.Area()
            && view.Bounds.Area() >= SmallestFrameShare * sheet.Area()
            && (HasTitleBlock(view, textPoints) || HoldsViews(view, closed))
            && dimensionPoints.Any(point => Measures(view, point))
            && !dimensionPoints.Any(point => IsOnEdge(view, point));

        private static bool HasTitleBlock(
            DrawingView view, IReadOnlyCollection<Vector> textPoints) =>
            Corners(view.Bounds)
                .Any(corner => textPoints.Count(corner.Contains) >= FewestTitleBlockTexts);

        private static IEnumerable<Box> Corners(Box bounds)
        {
            var length = CornerShare * bounds.Length;
            var width = CornerShare * bounds.Width;
            yield return new Box(bounds.Left, bounds.Bottom, length, width);
            yield return new Box(bounds.Right - length, bounds.Bottom, length, width);
            yield return new Box(bounds.Left, bounds.Top - width, length, width);
            yield return new Box(bounds.Right - length, bounds.Top - width, length, width);
        }

        // Several outlines, one with an outline of its own inside: a plate's holes hold nothing.
        private static bool HoldsViews(DrawingView view, List<DrawingView> closed)
        {
            var held = closed.Where(other => other != view && Holds(view, other)).ToList();
            return held.Count >= FewestHeldByAFrame && held.Any(other => HoldsAny(other, closed));
        }

        private static bool HoldsAny(DrawingView view, List<DrawingView> closed) =>
            closed.Any(other => other != view && Holds(view, other));

        private static bool Measures(DrawingView view, Vector point) =>
            view.Bounds.Offset(Reach(view)).Contains(point);

        private static bool IsOnEdge(DrawingView view, Vector point) =>
            Measures(view, point) && !view.Bounds.Offset(-Reach(view)).Contains(point);

        private static double Reach(DrawingView view) =>
            DimensionReach * System.Math.Max(view.Bounds.Width, view.Bounds.Length);

        private static Box Extents(List<DrawingView> closed)
        {
            if (closed.Count == 0)
                return new Box();
            var left = closed.Min(view => view.Bounds.Left);
            var bottom = closed.Min(view => view.Bounds.Bottom);
            var right = closed.Max(view => view.Bounds.Right);
            var top = closed.Max(view => view.Bounds.Top);
            return new Box(left, bottom, right - left, top - bottom);
        }

        private static Vector PointOn(Entity entity) =>
            entity switch
            {
                Line line => line.MidPoint,
                Arc arc => arc.MidPoint(),
                Circle circle => circle.Center,
                _ => entity.BoundingBox.Center,
            };
    }
}
