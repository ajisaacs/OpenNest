using System.Collections.Generic;
using System.Linq;
using ACadSharp;
using ACadSharp.Entities;
using OpenNest.Dimensions;
using OpenNest.Geometry;
using OpenNest.IO;

namespace OpenNest.Controls
{
    /// <summary>
    /// A dimension the source file draws, shown in the view as the file draws it. It is a
    /// picture only: <see cref="DrawingDimension"/> is a dimension placed in OpenNest.
    /// </summary>
    public sealed class FileDimension
    {
        /// <summary>A point it measures from, which tells the part it belongs to.</summary>
        public Vector MeasuredPoint { get; init; }

        public List<Geometry.Entity> Lines { get; init; } = new();

        /// <summary>The corners of each filled arrowhead.</summary>
        public List<List<Vector>> Fills { get; init; } = new();
        public List<CadText> Texts { get; init; } = new();

        /// <summary>The dimensions a DXF or DWG shows; none without a document.</summary>
        internal static List<FileDimension> Read(CadDocument document) =>
            DxfDimensionDrawings.Read(document).Select(From).ToList();

        private static FileDimension From(DimensionDrawing drawing) =>
            new FileDimension
            {
                MeasuredPoint = drawing.MeasuredPoint,
                Lines = drawing.Lines,
                Fills = drawing.Fills,
                Texts = drawing.Texts.Select(TextOf).ToList(),
            };

        private static CadText TextOf(ACadSharp.Entities.Entity text) =>
            text is MText mtext
                ? CadText.From(mtext, DimensionText.Shown(mtext.Value))
                : CadText.From((TextEntity)text, DimensionText.Shown(((TextEntity)text).Value));
    }
}
