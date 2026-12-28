using System.Collections.Generic;
using System.Linq;
using ACadSharp;
using ACadSharp.Entities;
using OpenNest.Converters;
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
        /// <summary>How it compares with the geometry; null when it was not checked.</summary>
        public DimensionFinding Finding { get; init; }

        /// <summary>A point it measures from, which tells the part it belongs to.</summary>
        public Vector MeasuredPoint { get; init; }

        public List<Geometry.Entity> Lines { get; init; } = new();

        /// <summary>The corners of each filled arrowhead.</summary>
        public List<List<Vector>> Fills { get; init; } = new();
        public List<CadText> Texts { get; init; } = new();

        /// <summary>The same dimension, with another <paramref name="finding"/>.</summary>
        internal FileDimension WithFinding(DimensionFinding finding) =>
            new FileDimension
            {
                Finding = finding,
                MeasuredPoint = MeasuredPoint,
                Lines = Lines,
                Fills = Fills,
                Texts = Texts,
            };

        /// <summary>
        /// The dimension once <paramref name="transform"/> has moved the drawing, with its
        /// <paramref name="finding"/> for the new size.
        /// </summary>
        internal FileDimension Moved(DrawingTransform transform, DimensionFinding finding) =>
            new FileDimension
            {
                Finding = finding,
                MeasuredPoint = transform.Map(MeasuredPoint),
                Lines = Lines.Select(transform.Map).ToList(),
                Fills = Fills.Select(fill => fill.Select(transform.Map).ToList()).ToList(),
                Texts = Texts.Select(text => text.Moved(transform)).ToList(),
            };

        /// <summary>
        /// The dimensions a DXF or DWG shows, each with its finding in
        /// <paramref name="check"/>; none without a document.
        /// </summary>
        internal static List<FileDimension> Read(CadDocument document, DimensionCheckResult check)
        {
            var findings = new Dictionary<ulong, DimensionFinding>();
            foreach (var finding in check.Findings.Where(f => f.Dimension.Handle != 0))
                findings.TryAdd(finding.Dimension.Handle, finding);

            return DxfDimensionDrawings
                .Read(document)
                .Select(drawing => From(drawing, findings.GetValueOrDefault(drawing.Handle)))
                .ToList();
        }

        private static FileDimension From(DimensionDrawing drawing, DimensionFinding finding) =>
            new FileDimension
            {
                Finding = finding,
                MeasuredPoint = drawing.MeasuredPoint,
                Lines = drawing.Lines,
                Fills = drawing.Fills,
                Texts = drawing.Texts.Select(TextOf).ToList(),
            };

        // A dimension's text has the codes of an MTEXT even where it is drawn as a TEXT.
        private static CadText TextOf(ACadSharp.Entities.Entity text) =>
            text is MText mtext
                ? CadText.From(mtext, DrawingText.FromMText(mtext.Value))
                : CadText.From((TextEntity)text, DrawingText.FromMText(((TextEntity)text).Value));
    }
}
