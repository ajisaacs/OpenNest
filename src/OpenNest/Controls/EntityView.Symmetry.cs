using System.Drawing;
using OpenNest.Symmetry;

namespace OpenNest.Controls
{
    public partial class EntityView
    {
        private static readonly Color SymmetryColor = Color.FromArgb(190, 150, 255);
        private static readonly Color SymmetryBendsDifferColor = Color.FromArgb(120, SymmetryColor);

        // Long and short dashes, as a centerline is drawn on a print.
        private static readonly float[] CenterlineDashes = [16, 4, 4, 4];

        /// <summary>
        /// The part's lines of symmetry, drawn as centerlines with the result in words in the
        /// corner; null draws nothing.
        /// </summary>
        public PartSymmetry Symmetry { get; set; }

        // A line the bends do not mirror across is fainter.
        private void DrawSymmetryLines(Graphics g)
        {
            if (Symmetry == null)
                return;
            foreach (var symmetry in Symmetry.Lines)
            {
                var color = symmetry.MatchesBends ? SymmetryColor : SymmetryBendsDifferColor;
                using var pen = new Pen(color, 1.5f) { DashPattern = CenterlineDashes };
                DrawLine(g, symmetry.Line, pen);
            }
        }

        // Under the line the dimensioning hint uses, so both can show.
        private void DrawSymmetrySummary(Graphics g)
        {
            if (Symmetry == null)
                return;
            var font = DimensionPainter.Font;
            var corner = new PointF(
                ViewMargins.Left + HintMarginPixels, HintMarginPixels + font.GetHeight(g) * 1.5f);
            using var brush = new SolidBrush(SymmetryColor);
            g.FillRectangle(
                labelBackBrush, new RectangleF(corner, g.MeasureString(Symmetry.Summary, font)));
            g.DrawString(Symmetry.Summary, font, brush, corner);
        }
    }
}
