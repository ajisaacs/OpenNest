using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using OpenNest.Geometry;

namespace OpenNest.Controls
{
    public partial class EntityView
    {
        // The gray of the file's own texts, apart from the green of dimensions placed here.
        private readonly Pen fileDimensionPen = new Pen(Color.FromArgb(150, 200, 200, 200));

        /// <summary>The dimensions the source file draws, shown only to be read.</summary>
        public IReadOnlyList<FileDimension> FileDimensions { get; set; } = [];

        private void DrawFileDimensions(Graphics g)
        {
            foreach (var dimension in FileDimensions)
            {
                foreach (var line in dimension.Lines)
                    DrawEntityShape(g, line, fileDimensionPen);
                foreach (var corners in dimension.Fills)
                    g.FillPolygon(textBrush, corners.Select(PointWorldToGraph).ToArray());
                foreach (var text in dimension.Texts)
                    DrawText(g, text);
            }
        }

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
