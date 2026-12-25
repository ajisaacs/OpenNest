using System;
using System.Drawing;
using OpenNest.Desktop.Rendering;
using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.Controls
{
    /// <summary>
    /// Draws resolved dimensions the way the CAD Converter shows them: extension lines, arrows,
    /// radial leaders and a back-filled value. The owner supplies the view's mappings and the
    /// pens and brushes, so any view can draw dimensions with the same look. The rules shared
    /// with the Avalonia canvas live in <see cref="DimensionGeometry"/>.
    /// </summary>
    internal sealed class DimensionPainter : IDisposable
    {
        private const int ArrowLengthPixels = 9;
        private const int ArrowHalfWidthPixels = 3;
        private const int CenterMarkPixels = 4;

        private readonly Func<Vector, PointF> worldToGraph;
        private readonly Func<float, double> pixelsToWorld;

        /// <param name="worldToGraph">Maps a world point to graph (pixel) coordinates.</param>
        /// <param name="pixelsToWorld">Maps a length in pixels to a world length.</param>
        /// <param name="fontPoints">The values' size in points (the converter's 9).</param>
        internal DimensionPainter(
            Func<Vector, PointF> worldToGraph, Func<float, double> pixelsToWorld,
            float fontPoints = 9f)
        {
            ArgumentNullException.ThrowIfNull(worldToGraph);
            ArgumentNullException.ThrowIfNull(pixelsToWorld);
            this.worldToGraph = worldToGraph;
            this.pixelsToWorld = pixelsToWorld;
            Font = new Font("Segoe UI", fontPoints);
        }

        internal Font Font { get; }

        public void Dispose() => Font.Dispose();

        /// <summary>
        /// Draws one valid dimension, its value back-filled with <paramref name="labelBack"/>
        /// and, when <paramref name="outlineLabel"/>, boxed with <paramref name="pen"/>.
        /// </summary>
        internal void Draw(Graphics g, DimensionLayout layout, Pen pen, Brush brush,
            Brush labelBack, bool outlineLabel = false)
        {
            if (layout.IsRadial)
            {
                DrawRadial(g, layout, pen, brush, labelBack, outlineLabel);
                return;
            }

            var from = worldToGraph(layout.LineStart);
            var to = worldToGraph(layout.LineEnd);
            var dx = to.X - from.X;
            var dy = to.Y - from.Y;
            var length = System.Math.Sqrt(dx * dx + dy * dy);
            if (length < 1)
                return;
            var size = g.MeasureString(layout.DisplayText, Font);
            var drawing = Linear(layout, size);

            var (startTip, endTip) = ExtensionTips(layout, from, to);
            DrawExtensionLine(g, pen, startTip, from);
            DrawExtensionLine(g, pen, endTip, to);
            g.DrawLine(pen, ToPoint(drawing.LineFrom), ToPoint(drawing.LineTo));
            DrawArrow(g, brush, from, ToPoint(drawing.StartArrowTail));
            DrawArrow(g, brush, to, ToPoint(drawing.EndArrowTail));

            var center = ToPoint(drawing.LabelCenter);
            var state = g.Save();
            g.TranslateTransform(center.X, center.Y);
            var angle = LabelAngle(layout);
            if (angle != 0)
                g.RotateTransform(angle);
            var corner = new PointF(-size.Width / 2f, -size.Height / 2f);
            g.FillRectangle(labelBack, new RectangleF(corner, size));
            if (outlineLabel)
                g.DrawRectangle(pen, corner.X, corner.Y, size.Width, size.Height);
            g.DrawString(layout.DisplayText, Font, brush, corner);
            g.Restore(state);
        }

        /// <summary>
        /// Where a dimension's value is drawn, in graph coordinates (a turned value's box holds the
        /// turned text: a quarter for a vertical overall dimension, the line's angle for an
        /// aligned one). A radial label sits past the leader's
        /// end, on the side away from the curve's center.
        /// </summary>
        internal RectangleF LabelBounds(Graphics g, DimensionLayout layout)
        {
            var size = g.MeasureString(layout.DisplayText, Font);
            if (!layout.IsRadial)
            {
                var center = ToPoint(Linear(layout, size).LabelCenter);
                return CenteredAt(center.X, center.Y, Turned(size, LabelAngle(layout)));
            }

            var end = worldToGraph(layout.LineEnd);
            var reach = RadialLabelReach(size, layout.Angle);
            var cx = end.X + (float)System.Math.Cos(layout.Angle) * reach;
            var cy = end.Y - (float)System.Math.Sin(layout.Angle) * reach; // Screen Y runs down.
            return CenteredAt(cx, cy, size);
        }

        private LinearDimensionDrawing Linear(DimensionLayout layout, SizeF label) =>
            DimensionGeometry.Linear(layout, point => ToScreen(worldToGraph(point)), label.Width);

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

            var clearance = pixelsToWorld((float)DimensionGeometry.GapPixels);
            return (
                worldToGraph(layout.ExtensionTip(layout.LineStart, clearance)),
                worldToGraph(layout.ExtensionTip(layout.LineEnd, clearance)));
        }

        private static PointF GapShort(PointF witness, PointF foot) =>
            ToPoint(DimensionGeometry.GapShort(ToScreen(witness), ToScreen(foot)));

        private static ScreenPoint ToScreen(PointF point) => new(point.X, point.Y);

        private static PointF ToPoint(ScreenPoint point) => new((float)point.X, (float)point.Y);

        /// <summary>
        /// The clockwise turn of a linear dimension's value on screen, in degrees
        /// (<see cref="DimensionGeometry.LabelDegrees"/>).
        /// </summary>
        internal float LabelAngle(DimensionLayout layout)
        {
            var from = ToScreen(worldToGraph(layout.LineStart));
            var to = ToScreen(worldToGraph(layout.LineEnd));
            return (float)DimensionGeometry.LabelDegrees(layout.Kind, from, to);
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
        internal float RadialLabelReach(Graphics g, DimensionLayout layout, double angle) =>
            RadialLabelReach(g.MeasureString(layout.DisplayText, Font), angle);

        private static float RadialLabelReach(SizeF size, double angle) =>
            (float)DimensionGeometry.RadialLabelReach(size.Width, size.Height, angle);

        // A leader from the center (radius) or the far side of the curve (diameter) out to the
        // label, with arrows on the curve pointing at it from the label's side.
        private void DrawRadial(Graphics g, DimensionLayout layout, Pen pen, Brush brush,
            Brush labelBack, bool outlineLabel)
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
            if (outlineLabel)
                g.DrawRectangle(pen, box.X, box.Y, box.Width, box.Height);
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
            if (DimensionGeometry.ExtensionLine(ToScreen(from), ToScreen(to)) is { } line)
                g.DrawLine(pen, ToPoint(line.From), ToPoint(line.To));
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
