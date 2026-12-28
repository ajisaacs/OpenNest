using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using OpenNest.Dimensions;
using OpenNest.Geometry;

namespace OpenNest.Controls
{
    public partial class EntityView
    {
        private const float CheckedDimensionPenWidth = 2.5f;

        private DimensionFinding checkedFinding;

        /// <summary>
        /// The dimensions the source file draws, shown only to be read, each in the color of how
        /// it compares with the geometry.
        /// </summary>
        public IReadOnlyList<FileDimension> FileDimensions { get; set; } = [];

        /// <summary>
        /// The finding selected in the Dimension Check: its dimension is drawn heavier. Null for
        /// none.
        /// </summary>
        public DimensionFinding CheckedFinding
        {
            get => checkedFinding;
            set
            {
                checkedFinding = value;
                Invalidate();
            }
        }

        private void DrawFileDimensions(Graphics g)
        {
            foreach (var dimension in FileDimensions)
                DrawFileDimension(g, dimension);
        }

        private void DrawFileDimension(Graphics g, FileDimension dimension)
        {
            var finding = dimension.Finding;
            var color = DimensionCheckColors.OnView(finding);
            using var brush = new SolidBrush(color);
            using var pen = new Pen(color);
            if (finding != null && finding == CheckedFinding)
                pen.Width = CheckedDimensionPenWidth;

            foreach (var line in dimension.Lines)
                DrawEntityShape(g, line, pen);
            foreach (var corners in dimension.Fills)
                g.FillPolygon(brush, corners.Select(PointWorldToGraph).ToArray());

            var remark = Remark(finding);
            foreach (var text in dimension.Texts)
                DrawText(g, text, brush, text == dimension.Texts[^1] ? remark : null);
        }

        // Color is not the only cue: these say why their value is not what is drawn.
        private static string Remark(DimensionFinding finding) =>
            finding?.Status switch
            {
                DimensionStatus.Differs => $"(measures {finding.MeasuredText})",
                DimensionStatus.Shortened => "(view shortened)",
                _ => null,
            };

        // What must be in view for the file's dimensions to be.
        private IEnumerable<Vector> FileDimensionExtents()
        {
            foreach (var dimension in FileDimensions)
            {
                foreach (var text in dimension.Texts)
                    yield return text.Position;
                if (dimension.Lines.Count == 0)
                    continue;

                var box = dimension.Lines.GetBoundingBox();
                yield return new Vector(box.Left, box.Bottom);
                yield return new Vector(box.Right, box.Top);
            }
        }
    }
}
