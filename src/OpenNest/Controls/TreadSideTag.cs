using System.Drawing;

namespace OpenNest.Controls
{
    /// <summary>
    /// The way up a tread plate sheet lies ("TREAD UP"), in a white box just above the plate's
    /// upper-left corner. It keeps a fixed screen size at any zoom. See docs/tread-plate.md.
    /// </summary>
    internal static class TreadSideTag
    {
        private const float Gap = 6f;
        private const float Padding = 4f;

        /// <summary>
        /// Where a tag of <paramref name="size"/> goes, in graph coordinates: above the plate's
        /// upper-left corner, or inside the view's own edges when that is out of sight.
        /// </summary>
        public static RectangleF Bounds(DrawControl view, Plate plate, SizeF size)
        {
            var box = plate.BoundingBox(includeParts: false);
            var corner = view.PointWorldToGraph(box.X, box.Top);
            var margins = view.ViewMargins;
            var viewTopLeft = view.PointControlToGraph(margins.Left, margins.Top);
            return new RectangleF(
                System.Math.Max(corner.X, viewTopLeft.X + Gap),
                System.Math.Max(corner.Y - Gap - size.Height, viewTopLeft.Y + Gap),
                size.Width,
                size.Height);
        }

        public static void Draw(Graphics g, DrawControl view, Plate plate, string label)
        {
            using var font = new Font(view.Font.FontFamily, 11f, FontStyle.Bold);
            var text = g.MeasureString(label, font);
            var bounds = Bounds(view, plate,
                new SizeF(text.Width + 2 * Padding, text.Height + 2 * Padding));
            g.FillRectangle(Brushes.White, bounds);
            g.DrawRectangle(Pens.Black, bounds.X, bounds.Y, bounds.Width, bounds.Height);
            g.DrawString(label, font, Brushes.Black, bounds.X + Padding, bounds.Y + Padding);
        }
    }
}
