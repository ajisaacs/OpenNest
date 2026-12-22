using System;
using System.Drawing;
using System.Windows.Forms;
using OpenNest.Desktop.Rendering;
using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.Controls
{
    /// <summary>
    /// Tools &gt; Options' dimension text sample: a part edge on the sheet colour with a placed
    /// plate dimension above it, drawn by the plate view's <see cref="DimensionPainter"/> at
    /// <see cref="TextPoints"/>, so it looks as the Dimension tool will.
    /// </summary>
    internal sealed class DimensionSample : Control
    {
        private const double Length = 12.375;
        private const int SideMargin = 24;
        private const int BottomMargin = 12;
        private const int EdgeDepthPixels = 16;

        private float textPoints = (float)PlateDimensionText.DefaultPoints;
        private DimensionPainter painter;
        private double scale = 1;

        public DimensionSample()
        {
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
                | ControlStyles.ResizeRedraw | ControlStyles.UserPaint, true);
            BackColor = Color.WhiteSmoke;
            Size = new System.Drawing.Size(280, 84);
        }

        /// <summary>The value's size in points.</summary>
        public float TextPoints
        {
            get => textPoints;
            set
            {
                if (value == textPoints)
                    return;
                textPoints = value;
                painter?.Dispose();
                painter = null;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            scale = System.Math.Max(1, Width - 2 * SideMargin) / Length;
            painter ??= new DimensionPainter(ToGraph, pixels => pixels / scale, textPoints);

            // The part below its measured top edge, then the dimension a little above it.
            var edgeLeft = ToGraph(new Vector(0, 0));
            var edgeRight = ToGraph(new Vector(Length, 0));
            using (var fill = new SolidBrush(Color.FromArgb(214, 219, 226)))
            using (var outline = new Pen(Color.FromArgb(64, 70, 80)))
            {
                var part = new RectangleF(edgeLeft.X, edgeLeft.Y, edgeRight.X - edgeLeft.X,
                    EdgeDepthPixels);
                g.FillRectangle(fill, part);
                g.DrawRectangle(outline, part.X, part.Y, part.Width, part.Height);
            }

            var edge = new Line(new Vector(0, 0), new Vector(Length, 0));
            var rise = (Height - BottomMargin - EdgeDepthPixels) * 0.45 / scale;
            var layout = DimensionBuilder.Aligned(
                LinearMeasure.Length(edge), new Vector(Length / 2, System.Math.Max(rise, 0.5)));
            using var pen = new Pen(PlateDimensionColors.Placed);
            using var brush = new SolidBrush(PlateDimensionColors.Placed);
            using var back = new SolidBrush(PlateDimensionColors.LabelBack);
            painter.Draw(g, layout, pen, brush, back, outlineLabel: true);

            using var border = new Pen(Color.FromArgb(200, 200, 200));
            g.DrawRectangle(border, 0, 0, Width - 1, Height - 1);
        }

        // Sample units to pixels: the edge spans the width between the margins, y up from the
        // part's top edge.
        private PointF ToGraph(Vector point) => new(
            (float)(SideMargin + point.X * scale),
            (float)(Height - BottomMargin - EdgeDepthPixels - point.Y * scale));

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                painter?.Dispose();
            base.Dispose(disposing);
        }
    }
}
