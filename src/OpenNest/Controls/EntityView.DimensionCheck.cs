using System.Drawing;
using System.Drawing.Drawing2D;
using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.Controls
{
    public partial class EntityView
    {
        private const float CheckedSpanPenWidth = 2.5f;
        private const float CheckedSpanMarkerRadius = 4f;
        private static readonly Color CheckedSpanColor = Color.FromArgb(255, 200, 90);

        private MeasuredSpan? checkedSpan;

        /// <summary>
        /// The line the dimension selected in the Dimension Check was measured along, drawn over
        /// the geometry; null draws nothing.
        /// </summary>
        public MeasuredSpan? CheckedSpan
        {
            get => checkedSpan;
            set
            {
                checkedSpan = value;
                Invalidate();
            }
        }

        private void DrawCheckedSpan(Graphics g)
        {
            if (checkedSpan is not { } span)
                return;

            var from = PointWorldToGraph(span.From);
            var to = PointWorldToGraph(span.To);
            using var pen = new Pen(CheckedSpanColor, CheckedSpanPenWidth);
            g.DrawLine(pen, from, to);
            DrawCheckedSpanMarker(g, pen, from);
            DrawCheckedSpanMarker(g, pen, to);
            if (span.Feature != span.To)
                DrawCheckedSpanFeature(g, to, span.Feature);
        }

        // Ties the line's end to the measured point it is level with.
        private void DrawCheckedSpanFeature(Graphics g, PointF to, Vector feature)
        {
            using var pen = new Pen(CheckedSpanColor) { DashStyle = DashStyle.Dash };
            g.DrawLine(pen, to, PointWorldToGraph(feature));
        }

        private static void DrawCheckedSpanMarker(Graphics g, Pen pen, PointF center) =>
            g.DrawEllipse(
                pen,
                center.X - CheckedSpanMarkerRadius,
                center.Y - CheckedSpanMarkerRadius,
                2 * CheckedSpanMarkerRadius,
                2 * CheckedSpanMarkerRadius
            );
    }
}
