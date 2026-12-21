using System;
using System.Drawing;
using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.Controls
{
    /// <summary>
    /// Draws resolved dimensions the way the CAD Converter shows them: extension lines, arrows,
    /// radial leaders and a back-filled value. The owner supplies the view's mappings and the
    /// pens and brushes, so any view can draw dimensions with the same look.
    /// </summary>
    public sealed class DimensionPainter : IDisposable
    {
        private const int GapPixels = 6;
        private const int OvershootPixels = 5;
        private const int ArrowLengthPixels = 9;
        private const int ArrowHalfWidthPixels = 3;
        private const int CenterMarkPixels = 4;

        private readonly Func<Vector, PointF> worldToGraph;
        private readonly Func<float, double> pixelsToWorld;

        /// <param name="worldToGraph">Maps a world point to graph (pixel) coordinates.</param>
        /// <param name="pixelsToWorld">Maps a length in pixels to a world length.</param>
        public DimensionPainter(
            Func<Vector, PointF> worldToGraph, Func<float, double> pixelsToWorld)
        {
            ArgumentNullException.ThrowIfNull(worldToGraph);
            ArgumentNullException.ThrowIfNull(pixelsToWorld);
            this.worldToGraph = worldToGraph;
            this.pixelsToWorld = pixelsToWorld;
        }

        public Font Font { get; } = new Font("Segoe UI", 9f);

        public void Dispose() => Font.Dispose();

        /// <summary>
        /// Draws one valid dimension, its value back-filled with <paramref name="labelBack"/>.
        /// </summary>
        public void Draw(Graphics g, DimensionLayout layout, Pen pen, Brush brush, Brush labelBack)
        {
            if (layout.IsRadial)
            {
                DrawRadial(g, layout, pen, brush, labelBack);
                return;
            }

            var from = worldToGraph(layout.LineStart);
            var to = worldToGraph(layout.LineEnd);
            var dx = to.X - from.X;
            var dy = to.Y - from.Y;
            var length = System.Math.Sqrt(dx * dx + dy * dy);
            if (length < 1)
                return;
            var along = new PointF((float)(dx / length), (float)(dy / length));

            var (startTip, endTip) = ExtensionTips(layout, from, to);
            DrawExtensionLine(g, pen, startTip, from);
            DrawExtensionLine(g, pen, endTip, to);
            g.DrawLine(pen, from, to);
            DrawArrow(g, brush, from, along);
            DrawArrow(g, brush, to, new PointF(-along.X, -along.Y));

            var mid = worldToGraph(layout.MidPoint);
            var size = g.MeasureString(layout.DisplayText, Font);
            var state = g.Save();
            g.TranslateTransform(mid.X, mid.Y);
            var angle = LabelAngle(layout);
            if (angle != 0)
                g.RotateTransform(angle);
            var corner = new PointF(-size.Width / 2f, -size.Height / 2f);
            g.FillRectangle(labelBack, new RectangleF(corner, size));
            g.DrawString(layout.DisplayText, Font, brush, corner);
            g.Restore(state);
        }

        /// <summary>
        /// Where a dimension's value is drawn, in graph coordinates (a turned value's box holds the
        /// turned text: a quarter for a vertical overall dimension, the line's angle for an
        /// aligned one). A radial label sits past the leader's
        /// end, on the side away from the curve's center.
        /// </summary>
        public RectangleF LabelBounds(Graphics g, DimensionLayout layout)
        {
            var size = g.MeasureString(layout.DisplayText, Font);
            if (!layout.IsRadial)
            {
                var mid = worldToGraph(layout.MidPoint);
                return CenteredAt(mid.X, mid.Y, Turned(size, LabelAngle(layout)));
            }

            var end = worldToGraph(layout.LineEnd);
            var reach = RadialLabelReach(size, layout.Angle);
            var cx = end.X + (float)System.Math.Cos(layout.Angle) * reach;
            var cy = end.Y - (float)System.Math.Sin(layout.Angle) * reach; // Screen Y runs down.
            return CenteredAt(cx, cy, size);
        }

        private static RectangleF CenteredAt(float x, float y, SizeF size) =>
            new(x - size.Width / 2f, y - size.Height / 2f, size.Width, size.Height);

        /// <summary>
        /// Where the extension lines start, in graph coordinates. An overall dimension's start
        /// where they first come within the gap of the part; an aligned one's start the gap
        /// short of the measured points, or at the dimension line when that is nearer.
        /// </summary>
        private (PointF Start, PointF End) ExtensionTips(
            DimensionLayout layout, PointF from, PointF to)
        {
            if (layout.Kind == DimensionKind.Aligned)
            {
                return (
                    GapShort(worldToGraph(layout.ExtensionStart), from),
                    GapShort(worldToGraph(layout.ExtensionEnd), to));
            }

            var clearance = pixelsToWorld(GapPixels);
            return (
                worldToGraph(layout.ExtensionTip(layout.LineStart, clearance)),
                worldToGraph(layout.ExtensionTip(layout.LineEnd, clearance)));
        }

        // The point the gap away from witness toward foot, or foot when it is nearer than that.
        private static PointF GapShort(PointF witness, PointF foot)
        {
            var dx = foot.X - witness.X;
            var dy = foot.Y - witness.Y;
            var length = (float)System.Math.Sqrt(dx * dx + dy * dy);
            if (length <= GapPixels)
                return foot;
            return new PointF(
                witness.X + dx / length * GapPixels, witness.Y + dy / length * GapPixels);
        }

        /// <summary>
        /// The clockwise turn of a linear dimension's value on screen, in degrees: a quarter
        /// back for a vertical overall dimension, the line's own angle for an aligned one, turned
        /// half a circle when needed so the text never reads upside down (a vertical line reads
        /// bottom to top, like a vertical overall dimension).
        /// </summary>
        internal float LabelAngle(DimensionLayout layout)
        {
            if (layout.Kind == DimensionKind.OverallVertical)
                return -90f;
            if (layout.Kind != DimensionKind.Aligned)
                return 0f;

            var from = worldToGraph(layout.LineStart);
            var to = worldToGraph(layout.LineEnd);
            var degrees = System.Math.Atan2(to.Y - from.Y, to.X - from.X) * 180 / System.Math.PI;
            return (float)UprightDegrees(degrees);
        }

        /// <summary>
        /// <paramref name="degrees"/> turned by half a circle when needed to fall in [-90, 90),
        /// so text drawn at that angle is never upside down.
        /// </summary>
        internal static double UprightDegrees(double degrees)
        {
            const double nearlyQuarter = 90 - 1e-3;
            if (degrees >= nearlyQuarter)
                return degrees - 180;
            if (degrees < -90)
                return degrees + 180;
            return degrees;
        }

        // The box that holds one of the given size turned by degrees.
        private static SizeF Turned(SizeF size, float degrees)
        {
            if (degrees == 0)
                return size;
            if (System.Math.Abs(degrees) == 90f)
                return new SizeF(size.Height, size.Width);
            var radians = degrees * System.Math.PI / 180;
            var cos = System.Math.Abs(System.Math.Cos(radians));
            var sin = System.Math.Abs(System.Math.Sin(radians));
            return new SizeF(
                (float)(cos * size.Width + sin * size.Height),
                (float)(sin * size.Width + cos * size.Height));
        }

        /// <summary>
        /// How far past the leader's end a radial label's center sits, in pixels, for a leader at
        /// <paramref name="angle"/>.
        /// </summary>
        public float RadialLabelReach(Graphics g, DimensionLayout layout, double angle) =>
            RadialLabelReach(g.MeasureString(layout.DisplayText, Font), angle);

        private static float RadialLabelReach(SizeF size, double angle) =>
            (float)(System.Math.Abs(System.Math.Cos(angle)) * size.Width / 2
                + System.Math.Abs(System.Math.Sin(angle)) * size.Height / 2) + 2;

        // A leader from the center (radius) or the far side of the curve (diameter) out to the
        // label, with arrows on the curve pointing at it from the label's side.
        private void DrawRadial(
            Graphics g, DimensionLayout layout, Pen pen, Brush brush, Brush labelBack)
        {
            var start = worldToGraph(layout.LineStart);
            var label = worldToGraph(layout.LineEnd);
            var arrow = worldToGraph(layout.ArrowPoint);
            g.DrawLine(pen, start, label);

            var center = worldToGraph(layout.Center);
            if (layout.Kind == DimensionKind.Diameter)
            {
                // Both tips on the curve, tails across the circle, the label beyond one end.
                DrawArrowAt(g, brush, arrow, center);
                DrawArrowAt(g, brush, worldToGraph(layout.FarArrowPoint), center);
            }
            else
            {
                // The tail runs along the leader toward the label, outside or inside the curve.
                var outside = layout.LineEnd.DistanceTo(layout.Center) >= layout.Radius;
                DrawArrowAt(g, brush, arrow, outside ? label : center);
                DrawCenterMark(g, pen, center);
            }

            var box = LabelBounds(g, layout);
            g.FillRectangle(labelBack, box);
            g.DrawString(layout.DisplayText, Font, brush, box.Left, box.Top);
        }

        private static void DrawCenterMark(Graphics g, Pen pen, PointF center)
        {
            const int mark = CenterMarkPixels;
            g.DrawLine(pen, center.X - mark, center.Y, center.X + mark, center.Y);
            g.DrawLine(pen, center.X, center.Y - mark, center.X, center.Y + mark);
        }

        // An arrow with its tip at tip and its tail toward toward.
        private static void DrawArrowAt(Graphics g, Brush brush, PointF tip, PointF toward)
        {
            var dx = toward.X - tip.X;
            var dy = toward.Y - tip.Y;
            var length = (float)System.Math.Sqrt(dx * dx + dy * dy);
            if (length < 1)
                return;
            DrawArrow(g, brush, tip, new PointF(dx / length, dy / length));
        }

        // Runs a little past the dimension line, the way drafted extension lines do.
        private static void DrawExtensionLine(Graphics g, Pen pen, PointF from, PointF to)
        {
            var dx = to.X - from.X;
            var dy = to.Y - from.Y;
            var length = (float)System.Math.Sqrt(dx * dx + dy * dy);
            if (length < 1)
                return;
            var end = new PointF(
                to.X + dx / length * OvershootPixels, to.Y + dy / length * OvershootPixels);
            g.DrawLine(pen, from, end);
        }

        private static void DrawArrow(Graphics g, Brush brush, PointF tip, PointF direction)
        {
            var baseX = tip.X + direction.X * ArrowLengthPixels;
            var baseY = tip.Y + direction.Y * ArrowLengthPixels;
            var sideX = -direction.Y * ArrowHalfWidthPixels;
            var sideY = direction.X * ArrowHalfWidthPixels;
            g.FillPolygon(brush, new[]
            {
                tip,
                new PointF(baseX + sideX, baseY + sideY),
                new PointF(baseX - sideX, baseY - sideY),
            });
        }
    }
}
