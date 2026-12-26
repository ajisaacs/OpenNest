using System.Drawing;
using OpenNest.Geometry;

namespace OpenNest.Controls
{
    public partial class EntityView
    {
        private const float CheckedSpanPenWidth = 2.5f;
        private const float CheckedSpanMarkerRadius = 4f;
        private static readonly Color CheckedSpanColor = Color.FromArgb(255, 200, 90);

        private (Vector From, Vector To)? checkedSpan;

        /// <summary>
        /// The two points the dimension selected in the Dimension Check measures between (a
        /// curve's center and a point on it for a radius or diameter), drawn over the geometry;
        /// null draws nothing.
        /// </summary>
        public (Vector From, Vector To)? CheckedSpan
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
