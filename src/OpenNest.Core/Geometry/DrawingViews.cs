using System.Collections.Generic;
using System.Linq;
using OpenNest.Math;

namespace OpenNest.Geometry
{
    /// <summary>One closed outline on a drawing sheet that could be the part.</summary>
    public sealed class DrawingView
    {
        internal DrawingView(Shape outline, Polygon polygon, int source)
        {
            Outline = outline;
            Polygon = polygon;
            Source = source;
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

        /// <summary>Whether a block insert draws the outline, not the drawing itself.</summary>
        public bool FromBlock => Source != DrawingViews.TheDrawing;

        // Which block insert draws the outline, counted from 0; TheDrawing for none.
        internal int Source { get; }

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

        internal const int TheDrawing = -1;

        private DrawingViews(List<DrawingView> views, List<Shape> frames)
        {
            Views = views;
            Frames = frames;
            Proposed = Propose(views);
        }

        /// <summary>The candidate views, largest first.</summary>
        public IReadOnlyList<DrawingView> Views { get; }

        /// <summary>The sheet's border rectangles.</summary>
        public IReadOnlyList<Shape> Frames { get; }

        /// <summary>
        /// The largest view a dimension measures, one the drawing itself draws before one a
        /// block insert draws. With no dimension on any view, the largest block view when the
        /// drawing draws none of its own, and null otherwise.
        /// </summary>
        public DrawingView Proposed { get; }

        /// <summary>
        /// Finds the views outlined by <paramref name="outlines"/>, the cut entities as
        /// <see cref="PartBodies.Find"/> takes them. <paramref name="dimensionPoints"/> are the
        /// points the drawing's dimensions measure from, and <paramref name="textPoints"/> where
        /// its texts sit, bend notes left out: text packed into a corner is a title block.
        /// <paramref name="blocks"/> are the outlines of the drawing's block inserts, one list
        /// an insert. An insert's lines close outlines only among themselves, never with the
        /// drawing's or another insert's: a border's lines and a table block's would otherwise
        /// close a rectangle around a part.
        /// </summary>
        public static DrawingViews Find(
            IEnumerable<Entity> outlines,
            IReadOnlyCollection<Vector> dimensionPoints,
            IReadOnlyCollection<Vector> textPoints = null,
            IEnumerable<IEnumerable<Entity>> blocks = null
        )
        {
            var closed = Closed(outlines, TheDrawing)
                .Concat((blocks ?? []).SelectMany((block, insert) => Closed(block, insert)))
                .ToList();

            var sheet = Sheet(closed);
            var frames = closed
                .Where(view => IsFrame(view, closed, sheet, dimensionPoints, textPoints ?? []))
                .ToList();
            var rest = closed.Except(frames).ToList();
            var views = rest
                .Where(view => !rest.Any(other => other != view && Hides(other, view)))
                .OrderByDescending(view => view.Area)
                .ToList();
            foreach (var view in views)
                view.Dimensions = dimensionPoints.Count(point => Measures(view, point));

            return new DrawingViews(views, frames.Select(frame => frame.Outline).ToList());
        }

        /// <summary>
        /// Whether <paramref name="outlines"/> close at least one outline that
        /// <see cref="Find"/> would read.
        /// </summary>
        public static bool ClosesAnOutline(IEnumerable<Entity> outlines) =>
            Closed(outlines, TheDrawing).Any();

        private static IEnumerable<DrawingView> Closed(IEnumerable<Entity> outlines, int source) =>
            ShapeBuilder
                .GetShapes(outlines.Where(e => e is Line or Arc or Circle))
                .Where(shape => shape.IsClosed())
                .Select(shape => new DrawingView(shape, shape.ToPolygon(), source))
                .Where(view => view.Polygon.Vertices.Count >= 3 && view.Bounds.Area() > 0);

        // An outline inside another is its hole only when both are the drawing's or both
        // one insert's. A border kept in a block would otherwise swallow every view of the
        // drawing.
        private static bool Hides(DrawingView outer, DrawingView inner) =>
            outer.Source == inner.Source && Holds(outer, inner);

        // The drawing's own views come first: a block is more often a border, a table or a
        // symbol than the part. A drawing with no view of its own is drawn in its blocks, so
        // the largest of theirs is offered even with no dimension to point at it.
        private static DrawingView Propose(List<DrawingView> views) =>
            views.FirstOrDefault(view => view.Dimensions > 0 && !view.FromBlock)
            ?? views.FirstOrDefault(view => view.Dimensions > 0)
            ?? (views.All(view => view.FromBlock) ? views.FirstOrDefault() : null);

        /// <summary>
        /// Whether <paramref name="entity"/> is part of <paramref name="view"/>: on its outline
        /// or inside it, as a hole, a bend line or a mark is.
        /// </summary>
        public static bool Holds(DrawingView view, Entity entity) =>
            view.Outline.Entities.Contains(entity) || Holds(view, PointOn(entity));

        /// <summary>Whether <paramref name="point"/> is on or inside the view's outline.</summary>
        public static bool Holds(DrawingView view, Vector point) =>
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
        // block or holds views (a plate's holes are not views), and the dimensions measure what
        // is inside a frame and never the frame itself.
        private static bool IsFrame(
            DrawingView view,
            List<DrawingView> closed,
            Box sheet,
            IReadOnlyCollection<Vector> dimensionPoints,
            IReadOnlyCollection<Vector> textPoints
        ) =>
            view.Area >= RectangleFill * view.Bounds.Area()
            && view.Bounds.Area() >= SmallestFrameShare * sheet.Area()
            && (HasTitleBlock(view, textPoints) || HoldsViews(view, closed, dimensionPoints))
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

        // Several outlines, one of them a view: a plate's holes are not.
        private static bool HoldsViews(
            DrawingView view,
            List<DrawingView> closed,
            IReadOnlyCollection<Vector> dimensionPoints
        )
        {
            var held = closed.Where(other => other != view && Holds(view, other)).ToList();
            return held.Count >= FewestHeldByAFrame
                && held.Any(other => IsAView(other, view, closed, dimensionPoints));
        }

        // What a border holds and a plate does not: an outline with an outline of its own
        // inside, or a block insert whose edge a dimension measures. A plate's holes can be
        // block inserts too, but a hole is measured to its center.
        private static bool IsAView(
            DrawingView view,
            DrawingView frame,
            List<DrawingView> closed,
            IReadOnlyCollection<Vector> dimensionPoints
        ) =>
            closed.Any(other => other != view && Holds(view, other))
            || (view.Source != frame.Source
                && dimensionPoints.Any(point => IsOnEdge(view, point)));

        /// <summary>
        /// Whether a dimension measuring from <paramref name="point"/> measures the view.
        /// </summary>
        public static bool Measures(DrawingView view, Vector point) =>
            view.Bounds.Offset(Reach(view)).Contains(point);

        private static bool IsOnEdge(DrawingView view, Vector point) =>
            Measures(view, point) && !view.Bounds.Offset(-Reach(view)).Contains(point);

        private static double Reach(DrawingView view) =>
            DimensionReach * System.Math.Max(view.Bounds.Width, view.Bounds.Length);

        // The sheet is what the drawing itself draws, when it draws anything: a block left
        // beside the sheet must not make its border look small.
        private static Box Sheet(List<DrawingView> closed)
        {
            var own = closed.Where(view => !view.FromBlock).ToList();
            return Extents(own.Count > 0 ? own : closed);
        }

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
