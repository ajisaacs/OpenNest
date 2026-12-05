using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using OpenNest.Geometry;

namespace OpenNest.Controls
{
    public abstract class DrawControl : Control
    {
        protected PointF origin;
        protected Point lastPoint;
        protected System.Drawing.Size lastSize;

        public Vector LastPoint { get; protected set; }
        public Vector CurrentPoint { get; protected set; }

        public float ViewScale { get; protected set; }
        public float ViewScaleMin { get; protected set; }
        public float ViewScaleMax { get; protected set; }

        internal Matrix Matrix { get; set; }

        protected const int BorderWidth = 50;
        protected const float ZoomInFactor = 1.15f;
        protected const float ZoomOutFactor = 1.0f / ZoomInFactor;

        protected DrawControl()
        {
            ViewScale = 1.0f;
            ViewScaleMin = 0.3f;
            ViewScaleMax = 10000;
            origin = new PointF(100, 100);
        }

        /// <summary>
        /// Returns a point with coordinates relative to the control from the graph.
        /// </summary>
        /// <param name="x"></param>
        /// <param name="y"></param>
        /// <returns></returns>
        public Point PointGraphToControl(float x, float y)
        {
            return new Point((int)(x + origin.X), (int)(y + origin.Y));
        }

        /// <summary>
        /// Returns a point with coordinates relative to the control from the graph.
        /// </summary>
        /// <param name="pt"></param>
        /// <returns></returns>
        public Point PointGraphToControl(PointF pt)
        {
            return PointGraphToControl(pt.X, pt.Y);
        }

        /// <summary>
        /// Returns a point with coordinates relative to the control from the world.
        /// </summary>
        /// <param name="x"></param>
        /// <param name="y"></param>
        /// <returns></returns>
        public Point PointWorldToControl(double x, double y)
        {
            return PointGraphToControl(PointWorldToGraph(x, y));
        }

        /// <summary>
        /// Returns a point with coordinates relative to the control from the world.
        /// </summary>
        /// <param name="pt"></param>
        /// <returns></returns>
        public Point PointWorldToControl(Vector pt)
        {
            return PointGraphToControl(PointWorldToGraph(pt.X, pt.Y));
        }

        /// <summary>
        /// Returns a point with coordinates relative to the graph from the control.
        /// </summary>
        /// <param name="x"></param>
        /// <param name="y"></param>
        /// <returns></returns>
        public PointF PointControlToGraph(int x, int y)
        {
            return new PointF(x - origin.X, y - origin.Y);
        }

        /// <summary>
        /// Returns a point with coordinates relative to the graph from the control.
        /// </summary>
        /// <param name="pt"></param>
        /// <returns></returns>
        public PointF PointControlToGraph(Point pt)
        {
            return PointControlToGraph(pt.X, pt.Y);
        }

        /// <summary>
        /// Returns a point with coordinates relative to the graph from the world.
        /// </summary>
        /// <param name="x"></param>
        /// <param name="y"></param>
        /// <returns></returns>
        public PointF PointWorldToGraph(double x, double y)
        {
            return new PointF(ViewScale * (float)x, -ViewScale * (float)y);
        }

        /// <summary>
        /// Returns a point with coordinates relative to the graph from the world.
        /// </summary>
        /// <param name="pt"></param>
        /// <returns></returns>
        public PointF PointWorldToGraph(Vector pt)
        {
            return PointWorldToGraph(pt.X, pt.Y);
        }

        /// <summary>
        /// Returns a point with coordinates relative to the world from the control.
        /// </summary>
        /// <param name="x"></param>
        /// <param name="y"></param>
        /// <returns></returns>
        public Vector PointControlToWorld(int x, int y)
        {
            return PointGraphToWorld(PointControlToGraph(x, y));
        }

        /// <summary>
        /// Returns a point with coordinates relative to the world from the control.
        /// </summary>
        /// <param name="pt"></param>
        /// <returns></returns>
        public Vector PointControlToWorld(Point pt)
        {
            return PointGraphToWorld(PointControlToGraph(pt.X, pt.Y));
        }

        /// <summary>
        /// Returns a point with coordinates relative to the world from the graph.
        /// </summary>
        /// <param name="x"></param>
        /// <param name="y"></param>
        /// <returns></returns>
        public Vector PointGraphToWorld(float x, float y)
        {
            return new Vector(x / ViewScale, y / -ViewScale);
        }

        /// <summary>
        /// Returns a point with coordinates relative to the world from the graph.
        /// </summary>
        /// <param name="pt"></param>
        /// <returns></returns>
        public Vector PointGraphToWorld(PointF pt)
        {
            return PointGraphToWorld(pt.X, pt.Y);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);

            if (CanScaleOnResize(lastSize) && CanScaleOnResize(Size))
                ScaleViewToSize();
            else
            {
                origin.X += (Size.Width - lastSize.Width) * 0.5f;
                origin.Y += (Size.Height - lastSize.Height) * 0.5f;
            }

            lastSize = Size;
            Invalidate();
        }

        // The view the resize scaling is measured from: the control size and scale when the
        // user last zoomed. Measuring from it, not from the previous size, lets a panel that
        // opens and closes beside the view hand back exactly the zoom it took away.
        private System.Drawing.Size resizeReferenceSize;
        private float resizeReferenceScale;
        private float resizeAppliedScale = float.NaN;

        private static bool CanScaleOnResize(System.Drawing.Size size) =>
            size.Width > BorderWidth && size.Height > BorderWidth;

        /// <summary>
        /// Keeps what the user was looking at in view as the control resizes: the world point at
        /// the center stays at the center, and the scale follows the control's usable size, so a
        /// view that fit the plate still fits it when a side panel takes part of the width.
        /// </summary>
        private void ScaleViewToSize()
        {
            if (ViewScale != resizeAppliedScale || !CanScaleOnResize(resizeReferenceSize))
            {
                resizeReferenceSize = lastSize;
                resizeReferenceScale = ViewScale;
            }

            var center = PointControlToWorld(lastSize.Width / 2, lastSize.Height / 2);
            var ratio = System.Math.Min(
                (Size.Width - BorderWidth) / (float)(resizeReferenceSize.Width - BorderWidth),
                (Size.Height - BorderWidth) / (float)(resizeReferenceSize.Height - BorderWidth));
            var scale = System.Math.Clamp(resizeReferenceScale * ratio, ViewScaleMin, ViewScaleMax);

            ViewScale = scale;
            origin.X = Size.Width * 0.5f - (float)center.X * scale;
            origin.Y = Size.Height * 0.5f + (float)center.Y * scale;
            UpdateMatrix();
            resizeAppliedScale = ViewScale;
        }

        public float LengthWorldToGui(double length)
        {
            return ViewScale * (float)length;
        }

        public double LengthGuiToWorld(float length)
        {
            return length / ViewScale;
        }

        public virtual void ZoomToControlPoint(Point pt, float zoomFactor, bool redraw = true)
        {
            var pt2 = PointControlToWorld(pt);
            ZoomToPoint(pt2, zoomFactor, redraw);
        }

        public virtual void ZoomToPoint(Vector pt, float zoomFactor, bool redraw = true)
        {
            var newScale = ViewScale * zoomFactor;

            if (newScale < ViewScaleMin)
                zoomFactor = ViewScaleMin / ViewScale;
            else if (newScale > ViewScaleMax)
                zoomFactor = ViewScaleMax / ViewScale;

            origin.X -= (float)(pt.X * zoomFactor - pt.X) * ViewScale;
            origin.Y += (float)(pt.Y * zoomFactor - pt.Y) * ViewScale;

            ViewScale *= zoomFactor;
            UpdateMatrix();

            if (redraw)
                Invalidate();
        }

        public virtual void ZoomToArea(Box box, bool redraw = true)
        {
            ZoomToArea(box.X, box.Y, box.Length, box.Width, redraw);
        }

        public virtual void ZoomToArea(
            double x,
            double y,
            double width,
            double height,
            bool redraw = true
        )
        {
            if (width <= 0 || height <= 0)
                return;

            var margins = ViewMargins;
            var viewWidth = Width - margins.Horizontal;
            var viewHeight = Height - margins.Vertical;
            var scale = (float)System.Math.Min(
                (viewHeight - BorderWidth) / height,
                (viewWidth - BorderWidth) / width);
            ViewScale = System.Math.Clamp(scale, ViewScaleMin, ViewScaleMax);

            origin.X = margins.Left + (viewWidth - LengthWorldToGui(width)) * 0.5f - LengthWorldToGui(x);
            origin.Y = margins.Top + (viewHeight + LengthWorldToGui(height)) * 0.5f + LengthWorldToGui(y);

            UpdateMatrix();

            if (redraw)
                Invalidate();
        }

        /// <summary>
        /// Control edges covered by chrome drawn over the view, such as rulers: zooming to an
        /// area fits it in what remains.
        /// </summary>
        public virtual Padding ViewMargins => Padding.Empty;

        protected virtual void UpdateMatrix()
        {
            if (Matrix != null)
                Matrix.Dispose();

            Matrix = new Matrix();
            Matrix.Scale(ViewScale, -ViewScale);
        }
    }
}
